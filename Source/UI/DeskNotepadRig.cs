using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UBOAT.Game.Scene;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Interactive 3D Kriegsmarine Morse radio notepad ("Funk-Notizblock") mounted on
    /// the radio room desk beside T3PLLa38 and Funkpeil: live handwritten Morse ink
    /// capture (Elektra-Sonne + Naval CW beacons), animated 3D pencil, forward/backward
    /// page flip, perforated tear-out deletion animation, and auto-stop on frequency,
    /// band, or power change.
    /// </summary>
    internal sealed class DeskNotepadRig : MonoBehaviour
    {
        internal const string NotepadObjectName = EnigmaBridge.NotepadObjectName;
        private const int InteriorLayer = 23;
        private const float MinAudibleGain = 0.015f;
        internal const float MinTubeAudioGain = 0.05f;
        private const float DefaultReadingDistanceM = 0.255f;
        private const float MinReadingDistanceM = 0.18f;
        private const float MaxReadingDistanceM = 0.36f;
        private const float ReadingDownOffsetM = 0.015f;

        private readonly MorseNotepadState state = new MorseNotepadState();
        private readonly NotepadHandPoseState handPose = new NotepadHandPoseState();
        private readonly CwPatternSymbolTracker cwTracker = new CwPatternSymbolTracker();
        // Radiogram reception for the Enigma mod. The three public methods below
        // are its contract (Enigma calls them by reflection, see EnigmaBridge).
        private readonly TelegramReception telegram = new TelegramReception();
        private Action<char> inkMark;
        private Action<NotepadStopReason> notifyStop;

        public bool WritingManualEnigma => telegram.ManualCopy && state.IsRecording;
        public bool ManualAudioUnavailable => telegram.AudioUnavailable;
        public bool ManualTone => WritingManualEnigma && telegram.Tone;
        public bool RetryManualEnigma => telegram.NeedsRetry && !WritingManualEnigma;
        public string ManualHeardMarks => WritingManualEnigma ? telegram.HeardMarks : null;

        /// <summary>Screen-space action bar drawn for this pad by the seated controller.</summary>
        internal DeskNotepadActionBar ActionBar;

        /// <summary>The screen point is on one of the pad's action-bar buttons. The Enigma Morse key
        /// uses it so a click on «Записать»/«На стол» never also keys a dot on the sheet.</summary>
        public bool PointerOnActionBar(Vector2 screenPoint) => ActionBar != null && ActionBar.IsPointerOverButtons(screenPoint);

        public bool OfferManualEnigmaRadioTraffic(string id, byte[] pattern, bool training)
        {
            return telegram.Offer(receiverRig, audioSource, id, pattern, training, true);
        }

        /// <summary>Puts the Enigma traffic on a channel. Returns where the receiver finds it, {band,
        /// degree of the Grad circle under the pointer}, or null when no band has the frequency.</summary>
        public string[] SetManualEnigmaWave(float kHz)
        {
            if (!telegram.SetWave(kHz)) return null;
            int band = DialConfig.BandOf(kHz);
            return new[]
            {
                DialConfig.Bands[band].Id,
                T3PLLa38ControlMath.PointerGrad(DialConfig.FrequencyToAngle(kHz, band)).ToString("F0", System.Globalization.CultureInfo.InvariantCulture)
            };
        }

        private NotepadPage workingSheet;
        private int sheetNumber, sheetCount;
        private NotepadPage DisplayPage => workingSheet ?? state.CurrentPage;
        public bool RecordingOtherTraffic => state.IsRecording && !telegram.ManualCopy;

        // This is a view of operator input. Keep the underlying page and every REC
        // buffer intact until the complete message has been checked.
        public void PreviewManualEnigmaMarks(string date, Func<int, string> writtenGroup, int group, int total, int pen)
        {
            if (!IsFocusedInHands || state.IsAnimating || RecordingOtherTraffic) return;
            workingSheet = NotepadPage.Draft(date + " " + DialConfig.FormatFrequency(telegram.WaveKHz, telegram.WaveBand), writtenGroup, group, total, pen);
            sheetNumber = 1 + group / NotepadPage.MaxLinesPerPage;
            sheetCount = 1 + (total - 1) / NotepadPage.MaxLinesPerPage;
            draftGroup = group;
            draftGroups = total;
            pencilWritePulse = 1f;
            lastRenderedVersion = -1;
        }

        // While Enigma asks for them every frame, the page buttons work on its draft instead:
        // '<' and '>' go to the previous and next group, '\b' erases. '\0' when nothing was pressed.
        private int draftGroup, draftGroups, draftPolledFrame = -2;
        private char draftCommand;
        internal bool EditsManualDraft => workingSheet != null && Time.frameCount - draftPolledFrame <= 1;

        public char TakeManualEnigmaCommand()
        {
            char command = EditsManualDraft ? draftCommand : '\0';
            draftCommand = '\0';
            draftPolledFrame = Time.frameCount;
            return command;
        }

        internal bool CanCommandDraft(char command) => EditsManualDraft &&
            (command == '<' ? draftGroup > 0 : command != '>' || draftGroup + 1 < draftGroups);

        internal void CommandDraft(char command) { draftCommand = command; }

        private void CloseWorkingSheet()
        {
            if (workingSheet == null) return;
            workingSheet = null;
            lastRenderedVersion = -1;
        }

        // Commit only the dots and dashes the operator has actually written and checked.
        // Keep existing pad pages intact, including an unrelated beacon recording.
        public bool FileManualEnigmaMarks(string marks, string date)
        {
            CloseWorkingSheet();
            if (!WriteCheckedMarks(state, marks, date, telegram.WaveKHz, telegram.WaveBand)) return false;
            if (state.IsAnimating) PrepareAnimSheetTexture();
            pencilWritePulse = 1f;
            RefreshTexturesIfDirty();
            return true;
        }

        private static bool ValidMarkLine(string line)
        {
            if (line.Length == 0 || line.Length > NotepadPage.MaxColsPerLine) return false;
            foreach (char c in line) if (c != '.' && c != '-' && c != ' ') return false;
            return true;
        }

        internal static bool WriteCheckedMarks(MorseNotepadState pad, string marks, string date, float kHz, int band)
        {
            if (pad.IsAnimating || pad.IsRecording || string.IsNullOrEmpty(marks)) return false;
            var lines = marks.Split('/');
            for (int i = 0; i < lines.Length; ++i)
            {
                lines[i] = lines[i].Trim();
                if (!ValidMarkLine(lines[i])) return false;
            }
            const int rows = NotepadPage.MaxLinesPerPage;
            int additional = (lines.Length + rows - 1) / rows - (pad.CurrentPage.HasRecordedContent ? 0 : 1);
            if (pad.PageCount + additional > MorseNotepadState.MaxPages) return false;
            string header = date + " " + DialConfig.FormatFrequency(kHz, band) + " QTC";
            if (header == pad.CurrentPage.HeaderLine) header = "CW " + header;
            if (!pad.StartRecording(kHz, band, header)) return false;
            foreach (char c in string.Join("\n", lines))
                if (!pad.AppendMorseSymbol(c)) return false;
            return pad.StopRecording(NotepadStopReason.UserRequested);
        }

        public bool OfferEnigmaRadioTraffic(string id, byte[] pattern, bool training)
        {
            return telegram.Offer(receiverRig, audioSource, id, pattern, training);
        }

        public void ClearEnigmaRadioTraffic()
        {
            telegram.Clear();
            // The Enigma desk dropped its radiogram (filed, switched to training, save loaded):
            // its draft sheet must go too, or Back/Forward/Tear stay disabled while the pad is in hands.
            CloseWorkingSheet();
        }

        public string[] ReadEnigmaRadioTraffic(string id)
        {
            return telegram.Read(id);
        }

        private void StepTelegramInk()
        {
            // Cached: this runs every frame while a radiogram is copied.
            if (inkMark == null)
                inkMark = AppendRecordedSymbol;
            if (notifyStop == null)
                notifyStop = reason => NotifyFeedback(reason);
            if (telegram.StepInk(state, inkMark, notifyStop))
                RefreshTexturesIfDirty();
        }

        private readonly NotepadSonneCallsignTracker sonneCallsignTracker = new NotepadSonneCallsignTracker();
        private readonly List<char> tempCwSymbols = new List<char>(16);
        private int lastSyncedCwDecodedVersion = -1;
        private int lastSyncedSonneDecodedVersion = -1;
        private readonly List<Mesh> ownedMeshes = new List<Mesh>();
        private readonly List<Material> ownedMaterials = new List<Material>();
        private readonly List<Texture2D> ownedTextures = new List<Texture2D>();

        private Vector3 restLocalPos;
        private Quaternion restLocalRot;
        private float readingDistanceM = DefaultReadingDistanceM;
        private float handPanRightM;
        private float handPanUpM;
        private float smoothPanRightM;
        private float smoothPanUpM;
        private MeshRenderer hiddenVanillaPaperRenderer;
        private bool hiddenVanillaPaperWasEnabled;
        private Collider hiddenVanillaPaperCollider;
        private bool hiddenVanillaPaperColliderWasEnabled;

        private NotepadPageRenderer renderer2D;
        private Texture2D topSheetTex;
        private Texture2D animSheetTex;
        private Mesh dynamicSheetMesh;
        private Vector3[] dynamicSheetVerts;
        private Transform paperStackTf;
        private Transform topSheetTf;
        private GameObject dynamicSheetGo;
        private Transform pencilTf;
        private Collider hitCollider;

        private AudioSource audioSource;
        private AudioClip flipClip;
        private AudioClip tearClip;
        private AudioClip pencilClip;
        private float lastPencilSoundTime = -10f;

        private T3PLLa38Rig receiverRig;
        private Action<string> onFeedback;
        private SonneController subscribedSonne;
        private int lastRenderedVersion = -1;
        private string lastRenderedLangCode;
        private int lastAnimSheetPageId = -1;
        private float pencilWritePulse;
        private Vector3 pencilRestPos;
        private Quaternion pencilRestRot;
        private float topSurfaceY;

        internal bool IsRecording { get { return state.IsRecording; } }
        internal bool IsAnimating { get { return state.IsAnimating; } }
        internal bool IsReadingOrTransitioning { get { return handPose.IsReadingOrTransitioning; } }
        internal bool IsFocusedInHands { get { return handPose.IsFocusedInHands; } }
        internal bool CanFlipForward => workingSheet == null && state.CanFlipForward;
        internal bool CanFlipBackward => workingSheet == null && state.CanFlipBackward;
        internal bool CanTearCurrent => workingSheet == null && state.CanTearCurrent;
        internal int CurrentPageOneBased => workingSheet == null ? state.CurrentPageIndex + 1 : sheetNumber;
        internal int PageCount => workingSheet == null ? state.PageCount : sheetCount;

        internal static DeskNotepadRig InstallOnRadioDesk(
            Transform radioRoom,
            T3StubCutoutBoxes t3Boxes,
            float t3FrontSignZ,
            T3PLLa38Rig receiver)
        {
            if (radioRoom == null)
                return null;

            DestroyExisting(radioRoom, NotepadObjectName);

            Vector3 wallDir = new Vector3(0f, 0f, t3FrontSignZ < 0f ? 1f : -1f);
            Vector3 deskRight = Vector3.Cross(Vector3.up, wallDir).normalized;

            string interior = radioRoom.gameObject.scene.name;
            bool typeVII = radioRoom.name == "Radio Room" && radioRoom.Find("Desk (2)") != null &&
                (interior == "Type VIIB Interior" || interior == "Type VIIC Interior" || interior == "Type VIIC41 Interior");

            Vector3 anchor;
            float deskY;
            if (t3Boxes.HasDeskPosition)
            {
                anchor = new Vector3(t3Boxes.DeskX, t3Boxes.DeskY, t3Boxes.DeskZ);
                deskY = t3Boxes.DeskY;
            }
            else
            {
                anchor = new Vector3(t3Boxes.MountX, t3Boxes.MinY - 0.14f, t3Boxes.MountZ);
                deskY = anchor.y;
            }

            if (typeVII) deskY = .6728f; // Measured top of the Type VII desk main plane.

            // Replace the vanilla grey grid pad ("Paper 1 (1)") in front of the radio operator;
            // fall back to a centered desk position on boats without that prop (e.g. Type II).
            Transform vanillaPaper = TryFindVanillaDeskPaper(radioRoom, anchor, deskY);
            Vector3 pos;
            if (vanillaPaper != null)
            {
                Vector3 paperLocal = radioRoom.InverseTransformPoint(vanillaPaper.position);
                pos = new Vector3(paperLocal.x, deskY + 0.0022f, paperLocal.z);
            }
            else
            {
                pos = anchor - deskRight * 0.22f - wallDir * 0.22f;
                pos.y = deskY + 0.0022f;
            }
            Quaternion rot = Quaternion.LookRotation(wallDir, Vector3.up) * Quaternion.Euler(0f, 5f, 0f);

            GameObject go = new GameObject(NotepadObjectName);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.layer = InteriorLayer;
            go.transform.SetParent(radioRoom, false);
            OcclusionExemptRenderers.Attach(go);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;

            DeskNotepadRig rig = go.AddComponent<DeskNotepadRig>();
            rig.Build(receiver, pos, rot, vanillaPaper);
            return rig;
        }

        internal static void DestroyExisting(Transform parent, string objectName)
        {
            if (parent == null)
                return;

            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform stale = parent.GetChild(i);
                if (stale == null || !string.Equals(stale.name, objectName, StringComparison.Ordinal))
                    continue;
                DeskNotepadRig staleRig = stale.GetComponent<DeskNotepadRig>();
                if (staleRig.IsNotNull())
                    staleRig.RestoreVanillaDeskPaper();
                stale.gameObject.SetActive(false);
                Object.Destroy(stale.gameObject);
            }
        }

        private static Transform TryFindVanillaDeskPaper(Transform radioRoom, Vector3 anchor, float deskY)
        {
            Transform exact = radioRoom.Find("Paper 1 (1)");
            if (exact.IsNotNull())
                return exact;

            Transform found = FindPaperChildNearDesk(radioRoom, radioRoom, anchor, deskY);
            if (found.IsNotNull())
                return found;

            Transform visualRoom = RadioDFStubRemover.FindTypeIXVisualRoom(radioRoom);
            return visualRoom != null ? FindPaperChildNearDesk(radioRoom, visualRoom, anchor, deskY) : null;
        }

        private static Transform FindPaperChildNearDesk(Transform radioRoom, Transform container, Vector3 anchor, float deskY)
        {
            for (int i = 0; i < container.childCount; i++)
            {
                Transform child = container.GetChild(i);
                if (child == null)
                    continue;
                if (!child.name.StartsWith("Paper", StringComparison.Ordinal))
                    continue;
                if (!child.GetComponent<MeshRenderer>().IsNotNull())
                    continue;
                Vector3 localPos = radioRoom.InverseTransformPoint(child.position);
                float dy = Mathf.Abs(localPos.y - deskY);
                float dx = localPos.x - anchor.x;
                float dz = localPos.z - anchor.z;
                if (dy < 0.08f && (dx * dx + dz * dz) < 0.49f)
                    return child;
            }
            return null;
        }

        private void HideVanillaDeskPaper(Transform vanillaPaper)
        {
            if (vanillaPaper == null)
                return;

            MeshRenderer mr = vanillaPaper.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                hiddenVanillaPaperRenderer = mr;
                hiddenVanillaPaperWasEnabled = mr.enabled;
                mr.enabled = false;
            }

            Collider col = vanillaPaper.GetComponent<Collider>();
            if (col != null)
            {
                hiddenVanillaPaperCollider = col;
                hiddenVanillaPaperColliderWasEnabled = col.enabled;
                col.enabled = false;
            }
        }

        private void RestoreVanillaDeskPaper()
        {
            if (hiddenVanillaPaperRenderer.IsNotNull())
                hiddenVanillaPaperRenderer.enabled = hiddenVanillaPaperWasEnabled;
            if (hiddenVanillaPaperCollider.IsNotNull())
                hiddenVanillaPaperCollider.enabled = hiddenVanillaPaperColliderWasEnabled;
            hiddenVanillaPaperRenderer = null;
            hiddenVanillaPaperCollider = null;
        }

        internal void AttachControllerCallbacks(T3PLLa38Rig receiver, Action<string> feedbackCallback)
        {
            receiverRig = receiver;
            onFeedback = feedbackCallback;
        }

        internal bool TryHover(Ray ray, string langCode, out string tooltip)
        {
            float unusedDist;
            return TryHover(ray, langCode, out tooltip, out unusedDist);
        }

        internal bool TryHover(Ray ray, string langCode, out string tooltip, out float hitDistance)
        {
            tooltip = null;
            hitDistance = float.MaxValue;
            if (!hitCollider.IsNotNull())
                return false;

            RaycastHit hit;
            if (!hitCollider.Raycast(ray, out hit, 4f))
                return false;

            hitDistance = hit.distance;
            tooltip = NotepadActionBarLabels.FormatHoverTooltip(
                langCode, CurrentPageOneBased, PageCount, state.IsRecording, handPose.IsFocusedInHands);
            return true;
        }

        internal bool TryGetActionBarScreenPos(UnityEngine.Camera cam, out Vector2 screenPos)
        {
            screenPos = Vector2.zero;
            if (!cam.IsNotNull())
                return false;

            float zPad = handPose.IsFocusedInHands ? -0.014f : -0.012f;
            Vector3 worldAnchor = transform.TransformPoint(
                0f,
                topSurfaceY + 0.004f,
                -NotepadMeshBuilder.SheetHeightM * 0.5f + zPad);
            Vector3 pt = cam.WorldToScreenPoint(worldAnchor);
            if (pt.z <= 0.02f)
                return false;

            float yOffset = handPose.IsFocusedInHands ? -36f : 0f;
            screenPos = new Vector2(pt.x, pt.y + yOffset);
            return true;
        }

        internal bool RequestPickUp()
        {
            if (!handPose.RequestPickUp())
                return false;
            PlayClip(flipClip, 0.30f);
            return true;
        }

        internal bool RequestPutDown()
        {
            handPanRightM = 0f;
            handPanUpM = 0f;
            if (!handPose.RequestPutDown())
                return false;
            CloseWorkingSheet();
            PlayClip(flipClip, 0.28f);
            return true;
        }

        internal void ToggleHandFocus()
        {
            if (handPose.IsFocusedInHands)
                RequestPutDown();
            else
                RequestPickUp();
        }

        internal void PanInHands(float deltaPxX, float deltaPxY, float screenHeightPx, float cameraFovDeg)
        {
            if (!handPose.IsFocusedInHands)
                return;
            BookHandPanMath.StepPan(
                ref handPanRightM,
                ref handPanUpM,
                deltaPxX,
                deltaPxY,
                readingDistanceM,
                screenHeightPx,
                cameraFovDeg);
        }

        internal void AdjustReadingZoom(float scrollDelta)
        {
            if (Mathf.Abs(scrollDelta) <= 0.0001f)
                return;
            readingDistanceM = Mathf.Clamp(readingDistanceM - scrollDelta * 0.10f, MinReadingDistanceM, MaxReadingDistanceM);
        }

        internal void StepHandPose(float dt, UnityEngine.Camera readerCam)
        {
            float clampedDt = Mathf.Clamp(dt, 0f, 0.05f);
            float panLerp = 1f - Mathf.Exp(-24f * clampedDt);
            smoothPanRightM = Mathf.Lerp(smoothPanRightM, handPanRightM, panLerp);
            smoothPanUpM = Mathf.Lerp(smoothPanUpM, handPanUpM, panLerp);
            handPose.Step(clampedDt);
            UpdatePoseTransform(readerCam);
        }

        internal void ResetToDeskImmediate()
        {
            StopRecordingOnChairExit();
            readingDistanceM = DefaultReadingDistanceM;
            handPanRightM = 0f;
            handPanUpM = 0f;
            smoothPanRightM = 0f;
            smoothPanUpM = 0f;
            handPose.ForceResetToDesk();
            transform.localPosition = restLocalPos;
            transform.localRotation = restLocalRot;
        }

        private void UpdatePoseTransform(UnityEngine.Camera readerCam)
        {
            float t = NotepadHandPoseState.SmoothStep01(handPose.PoseLerp01);
            if (t <= 0.0001f || readerCam == null || transform.parent == null)
            {
                transform.localPosition = restLocalPos;
                transform.localRotation = restLocalRot;
                return;
            }

            Transform camTf = readerCam.transform;
            Vector3 readWorldPos = camTf.position
                + camTf.forward * readingDistanceM
                + camTf.right * smoothPanRightM
                - camTf.up * (ReadingDownOffsetM - smoothPanUpM);
            // Notepad +Y (sheet face) faces reader (-camTf.forward); Notepad +Z (top binding) aligns with camTf.up.
            Quaternion readWorldRot = Quaternion.LookRotation(camTf.up, -camTf.forward) * Quaternion.Euler(-6f, 0f, 0f);

            Vector3 readLocalPos = transform.parent.InverseTransformPoint(readWorldPos);
            Quaternion readLocalRot = Quaternion.Inverse(transform.parent.rotation) * readWorldRot;

            transform.localPosition = Vector3.Lerp(restLocalPos, readLocalPos, t);
            transform.localRotation = Quaternion.Slerp(restLocalRot, readLocalRot, t);
        }


        public bool ShowEnigmaNotepad(Camera cam)
        {
            if (cam == null) return false;
            if (!IsReadingOrTransitioning && !RequestPickUp()) return false;
            StepHandPose(Time.unscaledDeltaTime, cam);
            return true;
        }

        public bool StowEnigmaNotepad(Camera cam)
        {
            if (IsFocusedInHands) RequestPutDown();
            StepHandPose(Time.unscaledDeltaTime, cam);
            return IsReadingOrTransitioning;
        }

        public int BeginEnigmaTelegram(string header)
        {
            if (!IsFocusedInHands) return 0;
            int id = state.BeginTelegram(header);
            if (id != 0)
            {
                if (state.IsAnimating) PrepareAnimSheetTexture();
                RefreshTexturesIfDirty();
            }
            return id;
        }

        public bool WriteEnigmaTelegram(int pageId, string copy, string mark)
        {
            if (!IsFocusedInHands || !state.WriteTelegram(pageId, copy, mark)) return false;
            pencilWritePulse = 1f;
            if (Time.unscaledTime - lastPencilSoundTime > .075f)
            {
                lastPencilSoundTime = Time.unscaledTime;
                PlayClip(pencilClip, .40f);
            }
            return true;
        }

        internal void ToggleRecording()
        {
            if (state.IsAnimating)
                return;

            if (state.IsRecording)
            {
                state.StopRecording(NotepadStopReason.UserRequested);
                ResetFeeds();
                RefreshTexturesIfDirty();
                return;
            }

            if (!receiverRig.IsNotNull() || !receiverRig.PowerOn)
            {
                NotifyFeedback(NotepadStopReason.PowerOff);
                return;
            }

            string lang = GameLanguageResolver.GetCurrentLanguage();
            string header = BuildSessionHeader(lang);
            if (telegram.BeginCopy())
                header = header.Length > 18 ? header.Substring(0, 18) + " QTC" : header + " QTC";
            ResetFeeds();
            bool wasAnimating = state.IsAnimating;
            if (!telegram.ManualCopy) CloseWorkingSheet();
            bool started = telegram.ManualCopy
                ? state.ListenForManualCopy(receiverRig.CurrentFrequencyKHz, receiverRig.BandIndex, receiverRig.DialBlenderDeg)
                : state.StartRecording(receiverRig.CurrentFrequencyKHz, receiverRig.BandIndex, header, receiverRig.DialBlenderDeg);
            if (started)
            {
                if (!wasAnimating && state.IsAnimating)
                {
                    PrepareAnimSheetTexture(lang);
                    PlayClip(flipClip, 0.38f);
                }
                PlayClip(pencilClip, 0.25f);
                RefreshTexturesIfDirty(lang);
            }
            else if (state.LastStopReason == NotepadStopReason.PadFull)
            {
                NotifyFeedback(NotepadStopReason.PadFull);
            }
        }

        internal void StopRecordingOnChairExit()
        {
            CloseWorkingSheet();
            if (state.StopRecording(NotepadStopReason.UserRequested))
            {
                ResetFeeds();
                RefreshTexturesIfDirty();
            }
        }

        internal void FlipForward()
        {
            if (workingSheet != null || !state.RequestFlipForward())
                return;
            ResetFeeds();
            PrepareAnimSheetTexture();
            PlayClip(flipClip, 0.42f);
            RefreshTexturesIfDirty();
        }

        internal void FlipBackward()
        {
            if (workingSheet != null || !state.RequestFlipBackward())
                return;
            ResetFeeds();
            PrepareAnimSheetTexture();
            PlayClip(flipClip, 0.42f);
            RefreshTexturesIfDirty();
        }

        internal void TearCurrentPage()
        {
            if (workingSheet != null || !state.RequestTearCurrentPage())
                return;
            ResetFeeds();
            PrepareAnimSheetTexture();
            PlayClip(tearClip, 0.55f);
            RefreshTexturesIfDirty();
        }

        private void ResetFeeds()
        {
            cwTracker.Reset();
            sonneCallsignTracker.Reset();
            lastSyncedCwDecodedVersion = cwTracker.DecodedVersion;
            lastSyncedSonneDecodedVersion = sonneCallsignTracker.DecodedVersion;
        }

        private void ResetCwFeed()
        {
            cwTracker.Reset();
            lastSyncedCwDecodedVersion = cwTracker.DecodedVersion;
        }

        internal void StepNotepad(float dt, string langCode)
        {
            EnsureSonneSubscribed();
            telegram.StepAudio(dt, receiverRig, state.IsRecording);
            StepRadioAutoStopAndCwFeed(langCode);

            if (state.IsAnimating)
            {
                bool finished = state.StepAnimation(dt);
                UpdateDynamicSheetVisual(finished);
            }

            StepPencilPose(dt);
            RefreshTexturesIfDirty(langCode);
        }

        public void Update()
        {
            StepNotepad(Time.unscaledDeltaTime, GameLanguageResolver.GetCurrentLanguage());
        }

        internal string ProbeAction(string action)
        {
            if (string.Equals(action, "record", StringComparison.OrdinalIgnoreCase))
            {
                if (!state.IsRecording)
                    ToggleRecording();
            }
            else if (string.Equals(action, "stop", StringComparison.OrdinalIgnoreCase))
            {
                if (state.IsRecording)
                    ToggleRecording();
            }
            else if (string.Equals(action, "pickup", StringComparison.OrdinalIgnoreCase))
            {
                RequestPickUp();
            }
            else if (string.Equals(action, "putdown", StringComparison.OrdinalIgnoreCase))
            {
                RequestPutDown();
            }
            else if (string.Equals(action, "next", StringComparison.OrdinalIgnoreCase))
            {
                FlipForward();
            }
            else if (string.Equals(action, "prev", StringComparison.OrdinalIgnoreCase))
            {
                FlipBackward();
            }
            else if (string.Equals(action, "tear", StringComparison.OrdinalIgnoreCase))
            {
                TearCurrentPage();
            }

            return "page=" + (state.CurrentPageIndex + 1).ToString(CultureInfo.InvariantCulture)
                + "/" + state.PageCount.ToString(CultureInfo.InvariantCulture)
                + " rec=" + (state.IsRecording ? "1" : "0")
                + " hand=" + handPose.Mode
                + " anim=" + state.AnimKind
                + " dots=" + state.CurrentPage.DotCount.ToString(CultureInfo.InvariantCulture)
                + " dashes=" + state.CurrentPage.DashCount.ToString(CultureInfo.InvariantCulture);
        }

        private void Build(T3PLLa38Rig receiver, Vector3 deskPos, Quaternion deskRot, Transform vanillaPaper)
        {
            receiverRig = receiver;
            restLocalPos = deskPos;
            restLocalRot = deskRot;
            HideVanillaDeskPaper(vanillaPaper);

            string assetDir = ResolveCompiledAssetDirectory();
            renderer2D = new NotepadPageRenderer(assetDir);

            Shader dws = FunkpeilCompassRig.ResolveStandardDwsShader();
            float w = NotepadMeshBuilder.SheetWidthM;
            float h = NotepadMeshBuilder.SheetHeightM;
            float ov = NotepadMeshBuilder.BackboardOverhangM;
            float backH = NotepadMeshBuilder.BackboardThicknessM;
            float stackH = NotepadMeshBuilder.PaperStackThicknessM;
            topSurfaceY = backH + stackH;

            Texture2D backboardTex = LoadAssetTexture(assetDir, "backboard_cardboard.png");
            Texture2D stackEdgeTex = LoadAssetTexture(assetDir, "paper_edge.png");
            Texture2D bindingTex = LoadAssetTexture(assetDir, "binding_cloth.png");
            Texture2D stapleTex = LoadAssetTexture(assetDir, "staple_metal.png");
            Texture2D sheetBackTex = LoadAssetTexture(assetDir, "sheet_back.jpg");

            Material backboardMat = MakeDwsPropMat(dws, backboardTex, new Color(0.76f, 0.72f, 0.65f), 0.08f, 0f);
            Material stackMat = MakeDwsPropMat(dws, stackEdgeTex, new Color(0.92f, 0.90f, 0.86f), 0.06f, 0f);
            Material bindingMat = MakeDwsPropMat(dws, bindingTex, new Color(0.88f, 0.86f, 0.82f), 0.12f, 0.02f);
            Material stapleMat = MakeDwsPropMat(dws, stapleTex, new Color(0.78f, 0.74f, 0.68f), 0.34f, 0.62f);
            Material backPaperMat = MakeDwsTexMat(dws, sheetBackTex, 0.06f);

            topSheetTex = CreatePageTexture("NotepadTopTex");
            animSheetTex = CreatePageTexture("NotepadAnimTex");
            Material topSheetMat = MakeDwsTexMat(dws, topSheetTex, 0.06f);
            Material animFrontMat = MakeDwsTexMat(dws, animSheetTex, 0.06f);

            // 1. Aged 1939 speckled millboard backing board
            AddStaticPart("Backboard", NotepadMeshBuilder.CreateBoxMesh(
                "NotepadBackboard", -w * 0.5f - ov, w * 0.5f + ov, 0f, backH, -h * 0.5f - ov, h * 0.5f + ov),
                backboardMat, Vector3.zero);

            // 2. Stratified yellowed paper block
            GameObject stackGo = AddStaticPart("PaperStack", NotepadMeshBuilder.CreateBoxMesh(
                "NotepadPaperStack", -w * 0.5f, w * 0.5f, 0f, stackH, -h * 0.5f, h * 0.5f),
                stackMat, new Vector3(0f, backH, 0f));
            paperStackTf = stackGo.transform;

            // 3. Weathered dark bookcloth top binding strip + two oxidized iron staples
            float bindZ0 = h * 0.5f - NotepadMeshBuilder.BindingHeightM;
            float bindZ1 = h * 0.5f + ov;
            float bindTopY = topSurfaceY + NotepadMeshBuilder.BindingExtraThicknessM;
            AddStaticPart("BindingStrip", NotepadMeshBuilder.CreateBoxMesh(
                "NotepadBinding", -w * 0.5f - 0.001f, w * 0.5f + 0.001f, backH, bindTopY, bindZ0, bindZ1),
                bindingMat, Vector3.zero);

            BuildStaple("StapleLeft", -0.036f, bindTopY, h * 0.5f - 0.008f, stapleMat);
            BuildStaple("StapleRight", 0.036f, bindTopY, h * 0.5f - 0.008f, stapleMat);

            // 4. Static top writing sheet
            GameObject topGo = AddStaticPart("TopSheet", NotepadMeshBuilder.CreateStaticTopSheetMesh(w, h),
                topSheetMat, new Vector3(0f, topSurfaceY + NotepadMeshBuilder.TopSheetLiftM, 0f));
            topSheetTf = topGo.transform;

            // 5. Dynamic flip / tear sheet (inactive when idle)
            dynamicSheetMesh = NotepadMeshBuilder.CreateDynamicSheetMesh(
                NotepadMeshBuilder.DynamicSegX, NotepadMeshBuilder.DynamicSegY);
            dynamicSheetVerts = new Vector3[(NotepadMeshBuilder.DynamicSegX + 1) * (NotepadMeshBuilder.DynamicSegY + 1) * 2];
            ownedMeshes.Add(dynamicSheetMesh);
            dynamicSheetGo = new GameObject("DynamicSheet");
            dynamicSheetGo.layer = InteriorLayer;
            dynamicSheetGo.transform.SetParent(transform, false);
            dynamicSheetGo.transform.localPosition = new Vector3(0f, topSurfaceY + NotepadMeshBuilder.TopSheetLiftM * 1.5f, 0f);
            MeshFilter dynMf = dynamicSheetGo.AddComponent<MeshFilter>();
            dynMf.sharedMesh = dynamicSheetMesh;
            MeshRenderer dynMr = dynamicSheetGo.AddComponent<MeshRenderer>();
            dynMr.sharedMaterials = new[] { animFrontMat, backPaperMat };
            dynamicSheetGo.SetActive(false);

            // 6. Weathered 1939 wooden graphite pencil
            BuildPencil(dws, assetDir);

            // 7. Raycast collider covering pad footprint
            BoxCollider col = gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, topSurfaceY * 0.5f + 0.003f, 0f);
            col.size = new Vector3(w + 0.016f, topSurfaceY + 0.014f, h + 0.016f);
            hitCollider = col;

            // 8. Synthesized tactile paper & pencil audio
            BuildAudio();
            RefreshTexturesIfDirty();
        }

        private void BuildStaple(string name, float centerX, float topY, float centerZ, Material mat)
        {
            AddStaticPart(name, NotepadMeshBuilder.CreateBoxMesh(
                name, centerX - 0.006f, centerX + 0.006f, topY, topY + 0.0009f, centerZ - 0.0009f, centerZ + 0.0009f),
                mat, Vector3.zero);
        }

        private void BuildPencil(Shader dws, string assetDir)
        {
            Mesh pencilMesh = NotepadMeshBuilder.CreatePencilMesh();
            ownedMeshes.Add(pencilMesh);

            Texture2D shaftTex = LoadAssetTexture(assetDir, "pencil_wood.png");
            Texture2D coneTex = LoadAssetTexture(assetDir, "pencil_cone.png");
            Texture2D ferruleTex = LoadAssetTexture(assetDir, "pencil_ferrule.png");

            Material shaftMat = MakeDwsPropMat(dws, shaftTex, new Color(0.88f, 0.88f, 0.86f), 0.18f, 0.02f);
            Material woodMat = MakeDwsPropMat(dws, coneTex, new Color(0.92f, 0.88f, 0.82f), 0.10f, 0f);
            Material tipMat = MakeDwsMat(dws, new Color(0.12f, 0.12f, 0.13f), 0.22f, 0.12f);
            Material brassMat = MakeDwsPropMat(dws, ferruleTex, new Color(0.86f, 0.82f, 0.72f), 0.36f, 0.68f);

            GameObject pencilGo = new GameObject("Pencil");
            pencilGo.layer = InteriorLayer;
            pencilGo.transform.SetParent(transform, false);
            MeshFilter mf = pencilGo.AddComponent<MeshFilter>();
            mf.sharedMesh = pencilMesh;
            MeshRenderer mr = pencilGo.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new[] { shaftMat, woodMat, tipMat, brassMat };

            pencilRestPos = new Vector3(NotepadMeshBuilder.SheetWidthM * 0.5f + 0.022f, 0.0042f, -0.055f);
            pencilRestRot = Quaternion.Euler(0f, -6f, 0f);
            pencilGo.transform.localPosition = pencilRestPos;
            pencilGo.transform.localRotation = pencilRestRot;
            pencilTf = pencilGo.transform;
        }

        private void BuildAudio()
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
            audioSource.volume = 0.65f;
            Globals globals = Globals.Instance;
            if (globals.IsNotNull() && globals.InteriorAudioMixerGroup.IsNotNull())
                audioSource.outputAudioMixerGroup = globals.InteriorAudioMixerGroup;

            flipClip = CreatePaperNoiseClip("NotepadFlip", 0.20f, 0.18f, false);
            tearClip = CreatePaperNoiseClip("NotepadTear", 0.34f, 0.36f, true);
            pencilClip = CreatePencilScratchClip("NotepadPencil", 0.075f);
        }

        private void StepRadioAutoStopAndCwFeed(string langCode)
        {
            if (!state.IsRecording)
                return;

            if (!RadioDirectionFinderController.IsPlayerAtChair)
            {
                StopRecordingOnChairExit();
                return;
            }

            bool powerOn = receiverRig.IsNotNull() && receiverRig.PowerOn;
            float freqKHz = receiverRig.IsNotNull() ? receiverRig.CurrentFrequencyKHz : float.NaN;
            int bandIdx = receiverRig.IsNotNull() ? receiverRig.BandIndex : -1;
            float dialDeg = receiverRig.IsNotNull() ? receiverRig.DialBlenderDeg : float.NaN;

            NotepadStopReason stopReason = state.CheckRadioAutoStop(powerOn, freqKHz, bandIdx, dialDeg);
            if (stopReason != NotepadStopReason.None)
            {
                ResetFeeds();
                NotifyFeedback(stopReason, langCode);
                return;
            }

            if (telegram.IsCopying)
            {
                StepTelegramInk();
                return;
            }

            SyncSonneDominanceGuard();
            StepNavalCwStationFeed();
        }

        private void SyncSonneDominanceGuard()
        {
            SonneController sc = SonneController.Instance;
            int dom = sc.IsNotNull() ? sc.DominantStationIndex : -1;
            sonneCallsignTracker.EnforceDominanceAndAudibility(IsEffectivelyAudible(), dom);
        }

        private bool IsEffectivelyAudible()
        {
            if (!RadioDirectionFinderController.IsPlayerAtChair)
                return false;
            if (!receiverRig.IsNotNull() || !receiverRig.PowerOn)
                return false;

            T3AudioPowerSnapshot pwr = RadioPowerBus.ReadPowerSnapshot();
            if (!pwr.RadioOn || pwr.TubeAudioGain < MinTubeAudioGain)
                return false;

            SonneController sc = SonneController.Instance;
            if (!sc.IsNotNull() || sc.IsAudioSuppressedForTimeCompression)
                return false;

            return sc.OutputVolume * sc.ListeningGain > 0.001f;
        }

        private void StepNavalCwStationFeed()
        {
            StationState st;
            double cwTimeSec;
            if (!TryGetAudibleCwStation(out st, out cwTimeSec))
            {
                ResetCwFeed();
                return;
            }

            tempCwSymbols.Clear();
            cwTracker.Step(st.CwPatternUnits, cwTimeSec, CwBeaconAudioMath.DefaultDotDurationSec, tempCwSymbols);
            for (int i = 0; i < tempCwSymbols.Count && state.IsRecording; i++)
                AppendRecordedSymbol(tempCwSymbols[i]);
            if (!state.IsRecording)
                return;

            if (cwTracker.DecodedVersion != lastSyncedCwDecodedVersion)
            {
                lastSyncedCwDecodedVersion = cwTracker.DecodedVersion;
                string decoded = cwTracker.DecodedLine;
                if (!string.IsNullOrEmpty(decoded))
                    state.UpdateDecodedHint(decoded);
            }
        }

        private bool TryGetAudibleCwStation(out StationState station, out double cwTimeSec)
        {
            station = default(StationState);
            cwTimeSec = 0.0;
            if (!IsEffectivelyAudible())
                return false;

            SonneController sc = SonneController.Instance;
            if (!sc.IsNotNull() || sc.StationManager == null)
                return false;

            int dom = sc.DominantStationIndex;
            if (dom < 0 || dom >= sc.StationManager.Stations.Length)
                return false;

            StationState st = sc.StationManager.Stations[dom];
            if (!st.IsNavalCwBeacon || st.Gain < MinAudibleGain || st.CwPatternUnits == null)
                return false;

            station = st;
            cwTimeSec = sc.CurrentCwCycleTimeSec;
            return true;
        }

        private void OnSonneMorseElement(int stationIndex, NavigationElementType elemType, bool isCallsign, bool isDominantAudible)
        {
            if (!state.IsRecording || telegram.IsCopying)
                return;
            if (!IsEffectivelyAudible())
            {
                sonneCallsignTracker.ClearPendingMorse();
                return;
            }
            if (!isDominantAudible)
            {
                sonneCallsignTracker.ClearPendingForStation(stationIndex);
                return;
            }

            if (elemType == NavigationElementType.Dot)
                AppendRecordedSymbol('.');
            else if (elemType == NavigationElementType.Dash)
                AppendRecordedSymbol('-');
            else if (elemType == NavigationElementType.Equisignal)
                AppendRecordedSymbol('=');

            if (!state.IsRecording)
                return;

            sonneCallsignTracker.OnAudibleElement(stationIndex, elemType, isCallsign, ResolveExpectedCallsign(stationIndex));
            SyncSonneDecodedHintIfChanged();
        }

        private void OnSonneSequenceFinished(int stationIndex, bool isDominantAudible)
        {
            if (!state.IsRecording || telegram.IsCopying)
                return;
            if (!IsEffectivelyAudible())
            {
                sonneCallsignTracker.ClearPendingMorse();
                return;
            }
            if (!isDominantAudible)
            {
                sonneCallsignTracker.ClearPendingForStation(stationIndex);
                return;
            }

            AppendRecordedSymbol('/');
            if (!state.IsRecording)
                return;
            AppendRecordedSymbol(' ');
            if (!state.IsRecording)
                return;

            sonneCallsignTracker.OnAudibleSequenceFinished(stationIndex, ResolveExpectedCallsign(stationIndex));
            SyncSonneDecodedHintIfChanged();
        }

        private void SyncSonneDecodedHintIfChanged()
        {
            if (sonneCallsignTracker.DecodedVersion == lastSyncedSonneDecodedVersion)
                return;
            lastSyncedSonneDecodedVersion = sonneCallsignTracker.DecodedVersion;
            string decoded = sonneCallsignTracker.DecodedCallsign;
            if (!string.IsNullOrEmpty(decoded))
                state.UpdateDecodedHint(decoded);
        }

        private static string ResolveExpectedCallsign(int stationIndex)
        {
            if (stationIndex < 0 || stationIndex >= BeaconData.Stations.Length)
                return null;
            string callsign;
            return StationCallsignResolver.TryGet(BeaconData.Stations[stationIndex], out callsign) ? callsign : null;
        }

        private void AppendRecordedSymbol(char symbol)
        {
            bool wasRecording = state.IsRecording;
            bool wasAnimating = state.IsAnimating;
            if (!state.AppendMorseSymbol(symbol))
            {
                if (wasRecording && !state.IsRecording && state.LastStopReason == NotepadStopReason.PadFull)
                {
                    ResetFeeds();
                    NotifyFeedback(NotepadStopReason.PadFull);
                }
                return;
            }

            if (!wasAnimating && state.IsAnimating)
            {
                PrepareAnimSheetTexture();
                PlayClip(flipClip, 0.38f);
            }

            if (symbol == '.' || symbol == '-' || symbol == '=')
            {
                pencilWritePulse = 1f;
                if (Time.unscaledTime - lastPencilSoundTime > 0.14f)
                {
                    lastPencilSoundTime = Time.unscaledTime;
                    PlayClip(pencilClip, 0.18f);
                }
            }
        }

        private void UpdateDynamicSheetVisual(bool animationFinished)
        {
            if (!dynamicSheetGo.IsNotNull())
                return;

            if (animationFinished || !state.IsAnimating)
            {
                dynamicSheetGo.SetActive(false);
                lastAnimSheetPageId = -1;
                return;
            }

            if (!dynamicSheetGo.activeSelf)
                dynamicSheetGo.SetActive(true);

            NotepadMeshBuilder.UpdateDynamicSheetMesh(
                dynamicSheetMesh,
                dynamicSheetVerts,
                NotepadMeshBuilder.DynamicSegX,
                NotepadMeshBuilder.DynamicSegY,
                state.AnimKind,
                state.AnimProgress01,
                NotepadMeshBuilder.SheetWidthM,
                NotepadMeshBuilder.SheetHeightM);
        }

        private void StepPencilPose(float dt)
        {
            if (!pencilTf.IsNotNull())
                return;

            if (pencilWritePulse > 0f)
                pencilWritePulse = Mathf.Max(0f, pencilWritePulse - dt * 5.5f);

            Vector3 targetPos = pencilRestPos;
            Quaternion targetRot = pencilRestRot;

            if ((state.IsRecording || workingSheet != null || (pencilWritePulse > 0f && state.CurrentPage.TelegramCopy != null)) && !state.IsAnimating)
            {
                float u, v;
                NotepadPageRenderer.ComputeCursorUv(DisplayPage, out u, out v);
                float localX = (u - 0.5f) * NotepadMeshBuilder.SheetWidthM;
                float localZ = (v - 0.5f) * NotepadMeshBuilder.SheetHeightM;
                float jiggleX = Mathf.Sin(Time.unscaledTime * 42f) * 0.0022f * pencilWritePulse;
                float jiggleZ = Mathf.Cos(Time.unscaledTime * 37f) * 0.0014f * pencilWritePulse;
                float liftY = (1f - pencilWritePulse) * 0.0035f;

                targetPos = new Vector3(
                    localX + jiggleX,
                    topSurfaceY + NotepadMeshBuilder.TopSheetLiftM + 0.0006f + liftY,
                    localZ + jiggleZ);
                // Pencil mesh shaft extends along +Z from tip (0,0,0); negative X pitch tilts shaft UP into +Y above paper.
                targetRot = Quaternion.Euler(-48f, 145f, 0f);
            }

            float lerp = Mathf.Clamp01(dt * 12f);
            pencilTf.localPosition = Vector3.Lerp(pencilTf.localPosition, targetPos, lerp);
            pencilTf.localRotation = Quaternion.Slerp(pencilTf.localRotation, targetRot, lerp);
        }

        private void PrepareAnimSheetTexture(string langCode = null)
        {
            NotepadPage snap = state.AnimSheetPage;
            if (snap == null || !animSheetTex.IsNotNull())
                return;

            string lang = NotepadSheetStrings.NormalizeLanguageCode(
                string.IsNullOrEmpty(langCode) ? GameLanguageResolver.GetCurrentLanguage() : langCode);
            lastAnimSheetPageId = snap.Id;
            int snapPage = state.AnimSheetPageOneBased > 0 ? state.AnimSheetPageOneBased : state.CurrentPageIndex + 1;
            int snapTotal = state.AnimSheetTotalPages > 0 ? state.AnimSheetTotalPages : state.PageCount;
            renderer2D.RenderPage(animSheetTex, snap, snapPage, snapTotal, false, lang);
            UpdateDynamicSheetVisual(false);
        }

        private void RefreshTexturesIfDirty(string langCode = null)
        {
            string lang = NotepadSheetStrings.NormalizeLanguageCode(
                string.IsNullOrEmpty(langCode) ? GameLanguageResolver.GetCurrentLanguage() : langCode);
            if (lastRenderedVersion == state.ContentVersion
                && string.Equals(lastRenderedLangCode, lang, StringComparison.Ordinal))
            {
                return;
            }

            lastRenderedVersion = state.ContentVersion;
            lastRenderedLangCode = lang;
            if (topSheetTex.IsNotNull())
            {
                renderer2D.RenderPage(
                    topSheetTex,
                    DisplayPage,
                    CurrentPageOneBased,
                    PageCount,
                    state.IsRecording,
                    lang);
            }

            if (state.IsAnimating && state.AnimSheetPage != null && state.AnimSheetPage.Id != lastAnimSheetPageId)
                PrepareAnimSheetTexture(lang);

            UpdateStackVisualHeight();
        }

        private void UpdateStackVisualHeight()
        {
            if (!paperStackTf.IsNotNull() || !topSheetTf.IsNotNull())
                return;

            // Keep pad visually thick with subtle variation by sheet count.
            float scaleY = Mathf.Clamp(0.65f + state.PageCount * 0.05f, 0.65f, 1.05f);
            paperStackTf.localScale = new Vector3(1f, scaleY, 1f);
            topSurfaceY = NotepadMeshBuilder.BackboardThicknessM + NotepadMeshBuilder.PaperStackThicknessM * scaleY;
            topSheetTf.localPosition = new Vector3(0f, topSurfaceY + NotepadMeshBuilder.TopSheetLiftM, 0f);
            if (dynamicSheetGo.IsNotNull())
                dynamicSheetGo.transform.localPosition = new Vector3(0f, topSurfaceY + NotepadMeshBuilder.TopSheetLiftM * 1.5f, 0f);
        }

        private string BuildSessionHeader(string langCode)
        {
            DateTime utc = GameTimeResolver.GetUtcNow();
            string timeTag = utc != default(DateTime)
                ? utc.ToString("HH:mm", CultureInfo.InvariantCulture) + "Z"
                : "LIVE";

            string freqUnit = NotepadSheetStrings.FrequencyUnit(langCode);
            string freqTag = receiverRig.IsNotNull()
                ? DialConfig.Digits(receiverRig.CurrentFrequencyKHz, receiverRig.BandIndex) + freqUnit
                : "---";

            string stationTag = ResolveDominantStationShortName();
            if (!string.IsNullOrEmpty(stationTag))
            {
                string combined = timeTag + " " + freqTag + " " + stationTag;
                return combined.Length > 26 ? combined.Substring(0, 26) : combined;
            }
            return timeTag + " " + freqTag;
        }

        private static string ResolveDominantStationShortName()
        {
            SonneController sc = SonneController.Instance;
            if (!sc.IsNotNull() || sc.StationManager == null)
                return string.Empty;

            int dom = sc.DominantStationIndex;
            if (dom < 0 || dom >= BeaconData.Stations.Length)
                return string.Empty;

            BeaconStation st = BeaconData.Stations[dom];
            string callsign;
            StationCallsignResolver.TryGet(st, out callsign);
            if (!string.IsNullOrEmpty(callsign))
                return st.Name + " (" + callsign + ")";
            return st.Name ?? string.Empty;
        }

        private void NotifyFeedback(NotepadStopReason reason, string langCode = null)
        {
            if (onFeedback == null)
                return;
            string lang = string.IsNullOrEmpty(langCode) ? GameLanguageResolver.GetCurrentLanguage() : langCode;
            onFeedback(NotepadActionBarLabels.FormatStopFeedback(lang, reason));
        }

        private void EnsureSonneSubscribed()
        {
            SonneController current = SonneController.Instance;
            if (ReferenceEquals(subscribedSonne, current))
                return;

            UnsubscribeSonne();
            subscribedSonne = current;
            if (subscribedSonne.IsNotNull())
            {
                subscribedSonne.MorseElementAudible += OnSonneMorseElement;
                subscribedSonne.MorseSequenceCompleted += OnSonneSequenceFinished;
            }
        }

        private void UnsubscribeSonne()
        {
            if (subscribedSonne.IsNotNull())
            {
                subscribedSonne.MorseElementAudible -= OnSonneMorseElement;
                subscribedSonne.MorseSequenceCompleted -= OnSonneSequenceFinished;
            }
            subscribedSonne = null;
        }

        private GameObject AddStaticPart(string name, Mesh mesh, Material mat, Vector3 localPos)
        {
            ownedMeshes.Add(mesh);
            GameObject go = new GameObject(name);
            go.layer = InteriorLayer;
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            return go;
        }

        private Texture2D CreatePageTexture(string name)
        {
            Texture2D tex = new Texture2D(NotepadPageRenderer.TexWidth, NotepadPageRenderer.TexHeight, TextureFormat.RGBA32, true, false);
            tex.name = name;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;
            ownedTextures.Add(tex);
            return tex;
        }

        private static string ResolveCompiledAssetDirectory()
        {
            string dir = ModPaths.Combine("Books", "morse-notepad", "compiled");
            return Directory.Exists(dir) ? dir : null;
        }

        private Texture2D LoadAssetTexture(string assetDir, string fileName)
        {
            if (string.IsNullOrEmpty(assetDir))
                return null;
            string path = Path.Combine(assetDir, fileName);
            if (!File.Exists(path))
                return null;

            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, false);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(path)))
                {
                    Object.Destroy(tex);
                    return null;
                }
            }
            catch (Exception)
            {
                Object.Destroy(tex);
                return null;
            }
            tex.name = fileName;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;
            ownedTextures.Add(tex);
            return tex;
        }

        private Material MakeDwsPropMat(Shader shader, Texture2D tex, Color color, float smoothness, float metallic)
        {
            Material mat = new Material(shader);
            mat.mainTexture = tex;
            mat.color = color;
            mat.SetFloat("_Glossiness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            mat.DisableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
            FunkpeilCompassRig.ApplyDwsDefaults(mat);
            ownedMaterials.Add(mat);
            return mat;
        }

        private Material MakeDwsMat(Shader shader, Color color, float smoothness, float metallic)
        {
            return MakeDwsPropMat(shader, null, color, smoothness, metallic);
        }

        private Material MakeDwsTexMat(Shader shader, Texture2D tex, float smoothness)
        {
            Material mat = new Material(shader);
            mat.mainTexture = tex;
            mat.color = new Color(0.92f, 0.90f, 0.87f);
            mat.SetFloat("_Glossiness", smoothness);
            mat.SetFloat("_Metallic", 0f);
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", new Color(0.036f, 0.033f, 0.029f));
            FunkpeilCompassRig.ApplyDwsDefaults(mat);
            ownedMaterials.Add(mat);
            return mat;
        }

        private void PlayClip(AudioClip clip, float vol)
        {
            if (audioSource.IsNotNull() && clip.IsNotNull())
                audioSource.PlayOneShot(clip, vol);
        }

        private static AudioClip CreatePaperNoiseClip(string name, float durationSec, float amp, bool isTear)
        {
            const int sr = 22050;
            int samples = Mathf.Max(1, (int)(sr * durationSec));
            float[] data = new float[samples];
            uint lcg = isTear ? 0x51A7BEEFu : 0x2468ACE1u;
            float lp = 0f;
            float lp2 = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                float white = NextWhiteSample(ref lcg);

                float alpha = isTear ? (0.28f + 0.35f * Mathf.Sin(t * 24f) * Mathf.Sin(t * 24f)) : 0.14f;
                lp += (white - lp) * alpha;
                float hp = white - lp;
                lp2 += (hp - lp2) * (isTear ? 0.55f : 0.35f);

                float env = isTear
                    ? Mathf.Sin(Mathf.Pow(t, 0.7f) * Mathf.PI) * (0.55f + 0.45f * Mathf.Abs(Mathf.Sin(t * 58f)))
                    : Mathf.Sin(t * Mathf.PI) * (1f - 0.3f * t);
                data[i] = lp2 * env * amp;
            }

            AudioClip clip = AudioClip.Create(name, samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreatePencilScratchClip(string name, float durationSec)
        {
            const int sr = 22050;
            int samples = Mathf.Max(1, (int)(sr * durationSec));
            float[] data = new float[samples];
            uint lcg = 0x77331199u;
            float lp = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                float white = NextWhiteSample(ref lcg);
                lp += (white - lp) * 0.22f;
                float grain = white - lp;
                float env = Mathf.Sin(t * Mathf.PI);
                data[i] = grain * env * 0.16f;
            }

            AudioClip clip = AudioClip.Create(name, samples, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static float NextWhiteSample(ref uint rng)
        {
            unchecked
            {
                rng = rng * 1664525u + 1013904223u;
            }
            return ((rng >> 8) & 0xFFFFu) / 32768f - 1f;
        }

        public void OnDestroy()
        {
            RestoreVanillaDeskPaper();
            UnsubscribeSonne();
            // The telegram speaker lives on the receiver rig, which can outlive
            // this notepad: stop and remove it with the clip, or a reinstalled
            // pad leaves an orphan source playing and stacks another one.
            telegram.Dispose();
            for (int i = 0; i < ownedTextures.Count; i++)
                if (ownedTextures[i].IsNotNull()) Object.Destroy(ownedTextures[i]);
            for (int i = 0; i < ownedMaterials.Count; i++)
                if (ownedMaterials[i].IsNotNull()) Object.Destroy(ownedMaterials[i]);
            for (int i = 0; i < ownedMeshes.Count; i++)
                if (ownedMeshes[i].IsNotNull()) Object.Destroy(ownedMeshes[i]);
            if (flipClip.IsNotNull()) Object.Destroy(flipClip);
            if (tearClip.IsNotNull()) Object.Destroy(tearClip);
            if (pencilClip.IsNotNull()) Object.Destroy(pencilClip);
        }
    }
}
