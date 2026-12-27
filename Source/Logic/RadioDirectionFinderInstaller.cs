using System;
using System.Reflection;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.AI.Behaviours;
using UBOAT.Game.Core.Serialization;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Characters.Activators;
using UBOAT.Game.Scene.Effects;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Interactions;
using UBOAT.Game.Scene.Items;
using UBOAT.Game.Scene.Selectables;
using UBOAT.Game.Scene.Spaces;
using UnityEngine;
using Activator = UBOAT.Game.Scene.Characters.Activators.Activator;
using GameMainCamera = UBOAT.Game.Scene.Camera.MainCamera;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Attaches the seated radio direction finder station to the player submarine's Radio Room stool.
    /// Survives boat swaps (port upgrades) and hot reloads without duplicating scene objects.
    /// </summary>
    public sealed class RadioDirectionFinderInstaller : MonoBehaviour
    {
        private const string RunnerName = "RadioDFInstaller";
        private const string SeatObjectName = EnigmaBridge.SeatObjectName;
        private const string SlotObjectName = "Slot: Work DF";
        private const string CamAnchorName = "RadioDFCamAnchor";
        private const string DofAnchorName = "RadioDFDofTarget";
        private const string AnimOriginName = "RadioDFAnimOrigin";
        private const float PollIntervalSeconds = 0.5f;
        private const float DeferredExitRetryIntervalSeconds = 0.25f;
        private const float MaxTransitionPauseSeconds = 1.5f;
        private const int InteriorLayer = 23;

        private static bool reflectionInitialized;
        private static FieldInfo interactableSlotsField;
        private static FieldInfo interactableMaxCharactersField;
        private static FieldInfo interactableOrderedSlotsField;
        private static FieldInfo interactableWorkerInteractablesField;
        private static FieldInfo slotAnimatorParamField;
        private static FieldInfo slotInteractionTypeField;
        private static FieldInfo slotTeleportLocationField;
        private static FieldInfo slotAlignModeField;
        private static FieldInfo slotAgentModeField;
        private static FieldInfo slotTriggerAnimField;
        private static FieldInfo slotMinTimeField;
        private static FieldInfo slotProvidesPerfField;
        private static FieldInfo slotDisabledInteractablesField;
        private static FieldInfo slotSynchronizedAnimatorsField;
        private static FieldInfo highlightStyleField;
        private static FieldInfo highlightRenderersField;
        private static FieldInfo highlightIgnoreRenderersStateField;
        private static FieldInfo selectableHighlightField;
        private static FieldInfo selectableTypeField;
        private static FieldInfo selectableTriggersField;
        private static FieldInfo selectableAcceptInputField;
        private static FieldInfo activatorBannerPointField;
        private static FieldInfo activatorSectionBannerPointField;

        private static readonly RadioDFPendingCameraExit<object, GenericCameraController, PlayableCharacter> pendingCameraExit =
            new RadioDFPendingCameraExit<object, GenericCameraController, PlayableCharacter>();

        private PlayerShip lastInstalledShip;
        private Transform lastInstalledStool;
        private Transform lastBoxesRadioRoom;
        private T3PLLa38Rig lastReceiverRig;
        private T3StubCutoutBoxes lastBoxes;
        private bool hasLastBoxes;
        private float nextCompassRetryTime;
        private float nextPollTime;
        private readonly T3PLLa38SavePersistence persistence = new T3PLLa38SavePersistence();

        internal static void ScheduleDeferredCameraExit(
            object proxy,
            GenericCameraController controller,
            PlayableCharacter character,
            Action onAbortedHandoffRestore = null)
        {
            pendingCameraExit.Arm(proxy, controller, character, onAbortedHandoffRestore);
        }

        internal static void ClearDeferredCameraExit()
        {
            pendingCameraExit.Clear();
        }

        internal static void EnsureRunning()
        {
            GameObject existing = GameObject.Find(RunnerName);
            if (existing.IsNotNull())
            {
                if (existing.GetComponent<RadioDirectionFinderInstaller>().IsNotNull())
                    return;

                existing.SetActive(false);
                Object.Destroy(existing);
            }

            GameObject go = new GameObject(RunnerName);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.AddComponent<RadioDirectionFinderInstaller>();
        }

        public void Start()
        {
            persistence.Install();
            nextPollTime = 0f;
            TryInstallOnCurrentShip();
        }

        public void Update()
        {
            StepDeferredCameraExit();
            if (Time.unscaledTime < nextPollTime)
                return;
            nextPollTime = Time.unscaledTime + PollIntervalSeconds;
            TryInstallOnCurrentShip();
        }

        public void OnDestroy()
        {
            persistence.Uninstall();
            ClearDeferredCameraExit();
        }

        private static void StepDeferredCameraExit()
        {
            if (!pendingCameraExit.IsArmed)
                return;

            GameMainCamera mainCam = GameMainCamera.Instance;
            SavesManager saves = GetService<SavesManager>();
            pendingCameraExit.Step(
                proxy => IsProxyStillActiveInGeneric(mainCam, proxy),
                ctrl => IsGenericControllerEnabled(mainCam, ctrl),
                () => IsSaveLoading(saves),
                () => RadioDirectionFinderController.IsHealthyTransitionAwayFromProxy(mainCam, pendingCameraExit.ActiveProxy),
                (ctrl, ch) => RetryExitFromGameCamera(mainCam, pendingCameraExit.ActiveProxy, ctrl, ch),
                Time.unscaledTime,
                DeferredExitRetryIntervalSeconds,
                MaxTransitionPauseSeconds);
        }

        private static bool IsGenericControllerEnabled(GameMainCamera mainCam, GenericCameraController storedController)
        {
            GenericCameraController activeCtrl = storedController;
            if (activeCtrl == null)
            {
                if (mainCam != null)
                    activeCtrl = mainCam.GenericController;
            }
            if (activeCtrl == null)
                return false;
            return activeCtrl.Enabled;
        }

        private static bool IsSaveLoading(SavesManager saves)
        {
            if (saves == null)
                return false;
            return saves.IsLoading;
        }

        private static bool IsProxyStillActiveInGeneric(GameMainCamera mainCam, object proxy)
        {
            if (!mainCam.IsNotNull())
                return false;
            return RadioDirectionFinderController.IsProxyOwningGenericCamera(mainCam, proxy);
        }

        private static bool RetryExitFromGameCamera(
            GameMainCamera mainCam,
            object proxy,
            GenericCameraController storedController,
            PlayableCharacter character)
        {
            GenericCameraController activeCtrl = storedController ?? (mainCam.IsNotNull() ? mainCam.GenericController : null);
            bool exited = RadioDirectionFinderController.TryForceExitGameCamera(proxy, activeCtrl, character, false, false);
            if (exited)
                Debug.Log("[RadioNav][DF] Completed deferred camera exit.");
            return exited;
        }

        private static T GetService<T>() where T : class
        {
            InjectionFramework framework = InjectionFramework.Instance;
            return framework != null ? framework.GetInstance<T>() : null;
        }

        private void TryInstallOnCurrentShip()
        {
            if (persistence.IsLoading)
                return;

            IPlayerShipProxy proxy = GetService<IPlayerShipProxy>();
            PlayerShip ship = proxy != null ? proxy.CurrentShip : GetService<PlayerShip>();
            if (ship == null)
                return;

            PlayerShipRadio radio = ship.GetEquipment<PlayerShipRadio>();
            if (radio == null && ship.Interior != null)
                radio = ship.Interior.GetComponentInChildren<PlayerShipRadio>(true);
            if (radio == null)
                return;

            Transform radioRoom = radio.transform;
            Transform stool = radioRoom.Find("Stool");
            if (stool == null)
                TryFindTypeIIStation(radio.transform, ref radioRoom, out stool);

            ResetSavedBoxesIfRoomChanged(radioRoom);
            if (stool == null)
            {
                lastInstalledShip = ship;
                lastInstalledStool = null;
                return;
            }

            if (!stool.gameObject.activeInHierarchy)
                return;

            RemoveLegacySaveObjects(radioRoom, stool);
            InstallOrRefreshStation(ship, radioRoom, stool);
            persistence.RestorePending(lastReceiverRig);
        }

        private static void TryFindTypeIIStation(Transform radio, ref Transform room, out Transform stool)
        {
            stool = null;
            Transform controlRoom = radio.parent;
            if (radio.name != "Radio Room" || controlRoom == null || controlRoom.name != "Control Room")
                return;

            Transform listeningRoom = controlRoom.Find("Control Room IIA/Listening Room.");
            if (listeningRoom == null)
                return;

            Transform receiver = listeningRoom.Find("Radio.");
            Transform radioStool = listeningRoom.Find("Stool");
            if (receiver == null || radioStool == null)
                return;

            room = receiver;
            stool = radioStool;
        }

        private void InstallOrRefreshStation(PlayerShip ship, Transform radioRoom, Transform stool)
        {
            if (ship == lastInstalledShip && stool == lastInstalledStool && HasCurrentSeat(stool))
            {
                TryRetryMissingRigOrCompass(radioRoom, stool);
                InstallCipherSeat(stool);
                return;
            }

            RadioDFSeatInstallMode installMode = ResolveSeatInstallMode(radioRoom);
            InstallOnStool(radioRoom, stool, installMode, ref lastReceiverRig, ref lastBoxes, ref hasLastBoxes);
            if (hasLastBoxes)
                lastBoxesRadioRoom = radioRoom;
            nextCompassRetryTime = Time.unscaledTime + 5f;
            lastInstalledShip = ship;
            lastInstalledStool = stool;
        }

        private void ResetSavedBoxesIfRoomChanged(Transform radioRoom)
        {
            if (ReferenceEquals(radioRoom, lastBoxesRadioRoom))
                return;

            lastBoxesRadioRoom = null;
            hasLastBoxes = false;
            lastBoxes = default(T3StubCutoutBoxes);
            lastReceiverRig = null;
        }

        private RadioDFSeatInstallMode ResolveSeatInstallMode(Transform radioRoom)
        {
            bool sameRadioRoom = hasLastBoxes && ReferenceEquals(radioRoom, lastBoxesRadioRoom);
            if (sameRadioRoom && lastReceiverRig == null)
                lastReceiverRig = radioRoom.GetComponentInChildren<T3PLLa38Rig>(true);

            return RadioDFPoseMath.DecideSeatInstallMode(
                sameRadioRoom,
                hasLastBoxes,
                lastReceiverRig != null);
        }

        private void TryRetryMissingRigOrCompass(Transform radioRoom, Transform stool)
        {
            RadioDFRetryAction action = RadioDFPoseMath.DecideInstallRetry(
                lastReceiverRig.IsNotNull(),
                lastReceiverRig.IsNotNull() && lastReceiverRig.HasCompassRig,
                hasLastBoxes);
            if (action == RadioDFRetryAction.None)
                return;
            if (Time.unscaledTime < nextCompassRetryTime)
                return;
            nextCompassRetryTime = Time.unscaledTime + 5f;

            if (action == RadioDFRetryAction.RetryCompassOnly)
            {
                RetryInstallCompassOnly(radioRoom, lastReceiverRig, lastBoxes);
                return;
            }

            if (action == RadioDFRetryAction.ReinstallRigFromSavedBoxes)
            {
                lastReceiverRig = InstallRigAndCompassFromBoxes(radioRoom, lastBoxes);
            }
            else
            {
                TryBuildReceiverAndCompass(radioRoom, out lastReceiverRig, out lastBoxes, out hasLastBoxes);
                if (hasLastBoxes)
                    lastBoxesRadioRoom = radioRoom;
            }

            AttachRecoveredRigToSeat(stool, lastReceiverRig);
        }

        private static void AttachRecoveredRigToSeat(Transform stool, T3PLLa38Rig rig)
        {
            if (rig == null)
            {
                if (WarnOnce.ShouldLog("RadioDirectionFinderInstaller.RigRetryFailed"))
                    Debug.LogWarning("[RadioNav][DF] T3PLLa38 rig unavailable; will keep retrying.");
                return;
            }

            Transform existingSeat = stool.Find(SeatObjectName);
            RadioDirectionFinderController ctrl = existingSeat.IsNotNull()
                ? existingSeat.GetComponent<RadioDirectionFinderController>()
                : null;
            if (ctrl.IsNotNull())
                ctrl.AttachReceiverRig(rig);
            Debug.Log("[RadioNav][DF] Recovered missing T3PLLa38 rig on retry.");
        }

        private static void RetryInstallCompassOnly(
            Transform radioRoom,
            T3PLLa38Rig rig,
            T3StubCutoutBoxes boxes)
        {
            FunkpeilCompassRig compassRig = FunkpeilCompassRig.Install(radioRoom, boxes, rig.FrontSignZ);
            if (compassRig != null)
            {
                rig.AttachCompassRig(compassRig);
                Debug.Log("[RadioNav][Funkpeil] Recovered missing desk compass rig on retry.");
            }
            else if (WarnOnce.ShouldLog("RadioDirectionFinderInstaller.CompassRetryFailed"))
            {
                Debug.LogWarning("[RadioNav][Funkpeil] Desk compass rig unavailable; will keep retrying.");
            }
        }

        private static bool HasCurrentSeat(Transform stool)
        {
            Transform existingSeat = stool.Find(SeatObjectName);
            if (existingSeat == null)
                return false;
            if (!existingSeat.gameObject.activeInHierarchy)
                return false;
            RadioDirectionFinderController ctrl = existingSeat.GetComponent<RadioDirectionFinderController>();
            if (ctrl == null)
                return false;
            return ctrl.IsSeatReady;
        }

        private static void TryBuildReceiverAndCompass(
            Transform radioRoom,
            out T3PLLa38Rig receiverRig,
            out T3StubCutoutBoxes boxes,
            out bool boxesResolved)
        {
            if (radioRoom.name == "Radio.")
            {
                boxesResolved = TryComputeTypeIIPlacement(radioRoom, out boxes);
                receiverRig = boxesResolved ? InstallRigAndCompassFromBoxes(radioRoom, boxes) : null;
                return;
            }

            BoxCollider t3Collider = FindT3PllCollider(radioRoom);
            boxes = default(T3StubCutoutBoxes);
            boxesResolved = false;
            receiverRig = null;

            GameObject prefab;
            Shader stubShader;
            if (!t3Collider.IsNotNull() || !T3PLLa38AssetLoader.TryLoadAssets(out prefab, out stubShader))
                return;

            if (!RadioDFStubRemover.Apply(radioRoom, t3Collider, stubShader, out boxes))
                return;

            ConfigureTypeIXCompassPlacement(radioRoom, ref boxes);
            boxesResolved = true;
            receiverRig = InstallRigAndCompassFromBoxes(radioRoom, boxes);
        }

        private static void ConfigureTypeIXCompassPlacement(Transform radioRoom, ref T3StubCutoutBoxes boxes)
        {
            Transform visualRoom = RadioDFStubRemover.FindTypeIXVisualRoom(radioRoom);
            Transform repeater = radioRoom.Find("Gyrocompass Repeater Radio Room");
            if (visualRoom == null || repeater == null)
                return;

            Vector3 seat = radioRoom.InverseTransformPoint(repeater.position);
            // The tabletop lip is 32 mm above the original repeater pivot.
            boxes.SetDeskPosition(seat.x, seat.y + 0.032f, seat.z, 0.70f);
        }

        private static bool TryComputeTypeIIPlacement(Transform mount, out T3StubCutoutBoxes boxes)
        {
            boxes = default(T3StubCutoutBoxes);
            Transform radioMesh = mount.Find("Radio");
            MeshFilter filter = radioMesh != null ? radioMesh.GetComponent<MeshFilter>() : null;
            if (filter == null || filter.sharedMesh == null)
                return false;

            Bounds bounds = filter.sharedMesh.bounds;
            Vector3 center = mount.InverseTransformPoint(radioMesh.TransformPoint(bounds.center));
            // Shared IIA/IID table. Use the open span of the long wing,
            // next to the radio stool and clear of the corner cupboard.
            Vector3 desk = mount.InverseTransformPoint(mount.parent.TransformPoint(
                new Vector3(-1.620f, -1.442f, -1.95f)));
            boxes.OrigCenterX = boxes.MountX = center.x;
            boxes.OrigCenterY = center.y;
            boxes.OrigCenterZ = boxes.MountZ = center.z;
            boxes.MountY = desk.y + 0.002f;
            boxes.MountScale = 0.92f;
            boxes.SetDeskPosition(desk.x, desk.y + 0.010f, desk.z, 0.66f);
            return true;
        }

        private static T3PLLa38Rig InstallRigAndCompassFromBoxes(Transform radioRoom, T3StubCutoutBoxes boxes)
        {
            T3PLLa38Rig receiverRig = T3PLLa38Rig.Install(radioRoom, boxes);
            if (receiverRig != null)
            {
                FunkpeilCompassRig compassRig = FunkpeilCompassRig.Install(radioRoom, boxes, receiverRig.FrontSignZ);
                receiverRig.AttachCompassRig(compassRig);
            }
            return receiverRig;
        }

        private static void InstallOnStool(
            Transform radioRoom,
            Transform stool,
            RadioDFSeatInstallMode installMode,
            ref T3PLLa38Rig receiverRig,
            ref T3StubCutoutBoxes boxes,
            ref bool boxesResolved)
        {
            EnsureReflectionFields();
            DestroyStaleChildren(radioRoom, stool);

            RadioDFPosedAnchor pose = ComputePoseForRadioRoom(
                radioRoom,
                stool,
                boxes,
                installMode != RadioDFSeatInstallMode.FullBuildFromCollider);
            EnsureReceiverAndCompassForSeat(radioRoom, installMode, ref receiverRig, ref boxes, ref boxesResolved);

            Transform camAnchor = CreateChildTransform(radioRoom, CamAnchorName,
                new Vector3(pose.EyeX, pose.EyeY, pose.EyeZ), Quaternion.identity);
            float focusY = receiverRig != null ? boxes.MountY + (T3PLLa38ControlMath.CabinetHeightM * boxes.MountScale * 0.56f) : pose.TargetY;
            Vector3 lookDir = new Vector3(pose.TargetX - pose.EyeX, focusY - pose.EyeY, pose.TargetZ - pose.EyeZ);
            if (lookDir.sqrMagnitude > 1e-6f)
                camAnchor.localRotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);

            Transform dofAnchor = CreateChildTransform(radioRoom, DofAnchorName,
                new Vector3(pose.DofX, focusY, pose.DofZ), Quaternion.identity);

            Transform animOrigin = CreateAnimOrigin(radioRoom, stool, pose);

            GameObject seatGo = new GameObject(SeatObjectName);
            seatGo.hideFlags |= HideFlags.DontSaveInBuild;
            seatGo.layer = InteriorLayer;
            seatGo.transform.SetParent(stool, false);
            seatGo.transform.localPosition = Vector3.zero;
            seatGo.transform.localRotation = Quaternion.identity;
            seatGo.SetActive(false);

            ConfigureCollider(seatGo, stool);
            HighlightEffect highlight = ConfigureHighlight(seatGo, stool);
            InteractableSlot slot = CreateSlot(seatGo, animOrigin);
            ConfigureInteractable(seatGo, slot);
            RadioDirectionFinderController dfController = seatGo.AddComponent<RadioDirectionFinderController>();
            dfController.Configure(camAnchor, dofAnchor, camAnchor.localRotation, receiverRig);
            float bookFrontSignZ = receiverRig != null ? receiverRig.FrontSignZ : 1f;
            DeskBookRig deskBook = DeskBookRig.InstallOnRadioDesk(radioRoom, boxes, bookFrontSignZ);
            if (deskBook != null)
                dfController.AttachDeskBook(deskBook);
            dfController.AttachOkmDeskBook(DeskBookRig.InstallOnRadioDesk(radioRoom, boxes, bookFrontSignZ, true));
            DeskNotepadRig deskNotepad = DeskNotepadRig.InstallOnRadioDesk(radioRoom, boxes, bookFrontSignZ, receiverRig);
            if (deskNotepad != null)
                dfController.AttachDeskNotepad(deskNotepad);
            ConfigureActivator(seatGo, stool);
            ConfigureSelectable(seatGo, highlight);

            seatGo.SetActive(true);
            InstallCipherSeat(stool);
            Debug.Log("[RadioNav][DF] Installed seated direction finder station on Radio Room/Stool" + (receiverRig != null ? " with T3PLLa38 rig" : ""));
        }

        private static void InstallCipherSeat(Transform receiverStool)
        {
            // Type II mounts the receiver under Radio., but both stools are siblings in Listening Room.
            Transform stool = receiverStool.parent != null ? receiverStool.parent.Find("Stool (1)") : null;
            if (stool == null || stool == receiverStool || !stool.gameObject.activeInHierarchy || HasCurrentSeat(stool))
                return;

            DestroyChildIfExists(stool, SeatObjectName);
            DestroyChildIfExists(stool, AnimOriginName);
            Transform animOrigin = CreateChildTransform(stool, AnimOriginName, Vector3.zero, Quaternion.identity);

            GameObject seatGo = new GameObject(SeatObjectName);
            seatGo.hideFlags = HideFlags.DontSaveInBuild;
            seatGo.layer = InteriorLayer;
            seatGo.SetActive(false);
            seatGo.transform.SetParent(stool, false);

            Transform eye = CreateChildTransform(seatGo.transform, CamAnchorName, Vector3.up * 1.115f, Quaternion.identity);
            Transform focus = CreateChildTransform(seatGo.transform, DofAnchorName, Vector3.up * .73f, Quaternion.identity);
            ConfigureCollider(seatGo, stool);
            HighlightEffect highlight = ConfigureHighlight(seatGo, stool);
            ConfigureInteractable(seatGo, CreateSlot(seatGo, animOrigin));
            RadioDirectionFinderController controller = seatGo.AddComponent<RadioDirectionFinderController>();
            controller.Configure(eye, focus, Quaternion.identity, null);
            ConfigureActivator(seatGo, stool, true);
            ConfigureSelectable(seatGo, highlight);
            seatGo.SetActive(true);
        }

        private static void EnsureReceiverAndCompassForSeat(
            Transform radioRoom,
            RadioDFSeatInstallMode installMode,
            ref T3PLLa38Rig receiverRig,
            ref T3StubCutoutBoxes boxes,
            ref bool boxesResolved)
        {
            switch (installMode)
            {
                case RadioDFSeatInstallMode.ReuseExistingRigAndSavedBoxes:
                    boxesResolved = true;
                    if (receiverRig == null)
                        return;
                    if (!receiverRig.HasCompassRig)
                        RetryInstallCompassOnly(radioRoom, receiverRig, boxes);
                    return;
                case RadioDFSeatInstallMode.RebuildRigFromSavedBoxes:
                    boxesResolved = true;
                    receiverRig = InstallRigAndCompassFromBoxes(radioRoom, boxes);
                    return;
                default:
                    TryBuildReceiverAndCompass(radioRoom, out receiverRig, out boxes, out boxesResolved);
                    return;
            }
        }

        private static void DestroyStaleChildren(Transform radioRoom, Transform stool)
        {
            DestroyChildIfExists(stool, SeatObjectName);
            DestroyChildIfExists(stool, AnimOriginName);
            DestroyChildIfExists(radioRoom, CamAnchorName);
            DestroyChildIfExists(radioRoom, DofAnchorName);
            DeskBookRig.DestroyExisting(radioRoom, DeskBookRig.ElektraSonneObjectName);
            DeskBookRig.DestroyExisting(radioRoom, DeskBookRig.OkmBookObjectName);
            DeskNotepadRig.DestroyExisting(radioRoom, DeskNotepadRig.NotepadObjectName);
        }

        private static void RemoveLegacySaveObjects(Transform radioRoom, Transform stool)
        {
            DestroyChildIfExists(stool, SeatObjectName, true);
            DestroyChildIfExists(stool, AnimOriginName, true);
            DestroyChildIfExists(radioRoom, CamAnchorName, true);
            DestroyChildIfExists(radioRoom, DofAnchorName, true);
            DestroyChildIfExists(radioRoom, T3PLLa38Rig.RigObjectName, true);
            DestroyChildIfExists(radioRoom, FunkpeilCompassRig.RigObjectName, true);
        }

        private static void DestroyChildIfExists(Transform parent, string name, bool legacyOnly = false)
        {
            if (parent == null)
                return;

            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child == null)
                    continue;
                if (child.name != name)
                    continue;
                if (legacyOnly && (child.gameObject.hideFlags & HideFlags.DontSaveInBuild) != 0)
                    continue;
                child.gameObject.SetActive(false);
                child.name = name + "_Stale";
                Object.Destroy(child.gameObject);
            }
        }

        private static Transform CreateChildTransform(Transform parent, string name, Vector3 localPos, Quaternion localRot)
        {
            GameObject go = new GameObject(name);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.layer = InteriorLayer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            return go.transform;
        }

        private static Transform CreateAnimOrigin(Transform radioRoom, Transform stool, RadioDFPosedAnchor pose)
        {
            Vector3 stoolLocal = radioRoom.InverseTransformPoint(stool.position);
            Vector3 lookFlat = new Vector3(pose.TargetX - stoolLocal.x, 0f, pose.TargetZ - stoolLocal.z);
            Quaternion worldDir = lookFlat.sqrMagnitude > 1e-6f
                ? radioRoom.rotation * Quaternion.LookRotation(lookFlat.normalized, Vector3.up)
                : stool.rotation;

            GameObject originGo = new GameObject(AnimOriginName);
            originGo.hideFlags |= HideFlags.DontSaveInBuild;
            originGo.layer = InteriorLayer;
            originGo.transform.SetParent(stool, false);
            originGo.transform.rotation = worldDir;
            originGo.transform.position = stool.position - (worldDir * Vector3.forward) * 0.30f;
            return originGo.transform;
        }

        private static void ConfigureCollider(GameObject seatGo, Transform stool)
        {
            MeshFilter mf = stool.GetComponent<MeshFilter>();
            bool hasBounds = mf.IsNotNull() && mf.sharedMesh.IsNotNull();
            Bounds b = hasBounds ? mf.sharedMesh.bounds : new Bounds();
            RadioDFStoolColliderBounds fitted = RadioDFPoseMath.ComputeColliderBounds(
                hasBounds, b.center.x, b.center.y, b.center.z, b.size.x, b.size.y, b.size.z);

            BoxCollider col = seatGo.AddComponent<BoxCollider>();
            col.center = new Vector3(fitted.CenterX, fitted.CenterY, fitted.CenterZ);
            col.size = new Vector3(fitted.SizeX, fitted.SizeY, fitted.SizeZ);
            col.isTrigger = false;
        }

        private static HighlightEffect ConfigureHighlight(GameObject seatGo, Transform stool)
        {
            HighlightEffect.SetOutline(seatGo, 1.8f, new Color(0.95f, 0.75f, 0.25f, 1f), 0.25f);
            HighlightEffect highlight = seatGo.GetComponent<HighlightEffect>();
            SetFieldValue(highlightStyleField, highlight, "Device");
            SetFieldValue(highlightIgnoreRenderersStateField, highlight, false);

            MeshRenderer stoolRenderer = stool.GetComponent<MeshRenderer>();
            if (stoolRenderer.IsNotNull())
                SetFieldValue(highlightRenderersField, highlight, new Renderer[] { stoolRenderer });
            if (highlight.IsNotNull())
                highlight.enabled = false;
            return highlight;
        }

        private static InteractableSlot CreateSlot(GameObject seatGo, Transform animOrigin)
        {
            GameObject slotGo = new GameObject(SlotObjectName);
            slotGo.layer = InteriorLayer;
            slotGo.transform.SetParent(seatGo.transform, false);
            slotGo.transform.localPosition = Vector3.zero;
            slotGo.transform.localRotation = Quaternion.identity;

            InteractableSlot slot = slotGo.AddComponent<InteractableSlot>();
            slot.DisabledSlots = new InteractableSlot[0];
            SetFieldValue(slotAnimatorParamField, slot, "Radio");
            SetFieldValue(slotInteractionTypeField, slot, 232);
            SetFieldValue(slotTeleportLocationField, slot, animOrigin);
            SetFieldValue(slotAlignModeField, slot, AlignBehaviour.Mode.AlignPosition | AlignBehaviour.Mode.AlignRotation);
            SetFieldValue(slotTriggerAnimField, slot, false);
            SetFieldValue(slotMinTimeField, slot, 1000000f);
            SetFieldValue(slotProvidesPerfField, slot, false);
            SetFieldValue(slotDisabledInteractablesField, slot, new Interactable[0]);
            SetFieldValue(slotSynchronizedAnimatorsField, slot, new Animator[0]);
            if (slotAgentModeField != null)
            {
                object normalAgent = Enum.ToObject(slotAgentModeField.FieldType, 1);
                slotAgentModeField.SetValue(slot, normalAgent);
            }
            return slot;
        }

        private static void ConfigureInteractable(GameObject seatGo, InteractableSlot slot)
        {
            Interactable interactable = seatGo.AddComponent<Interactable>();
            SetFieldValue(interactableSlotsField, interactable, new InteractableSlot[] { slot });
            SetFieldValue(interactableMaxCharactersField, interactable, 1);
            SetFieldValue(interactableOrderedSlotsField, interactable, false);
            SetFieldValue(interactableWorkerInteractablesField, interactable, new Interactable[0]);
        }

        private static void ConfigureActivator(GameObject seatGo, Transform stool, bool cipherOnly = false)
        {
            RadioDirectionFinderActivator activator = seatGo.AddComponent<RadioDirectionFinderActivator>();
            activator.CipherOnly = cipherOnly;
            SetFieldValue(activatorBannerPointField, activator, stool);
            SetFieldValue(activatorSectionBannerPointField, activator, stool);
        }

        private static void ConfigureSelectable(GameObject seatGo, HighlightEffect highlight)
        {
            RaycastSelectable selectable = seatGo.AddComponent<RaycastSelectable>();
            SetFieldValue(selectableHighlightField, selectable, highlight);
            SetFieldValue(selectableTypeField, selectable, RaycastSelectable.SelectableType.Interactable);
            SetFieldValue(selectableTriggersField, selectable, RaycastSelectable.TriggersVisibility.FPP);
            SetFieldValue(selectableAcceptInputField, selectable, true);
        }

        private static RadioDFPosedAnchor ComputePoseForRadioRoom(
            Transform radioRoom,
            Transform stool,
            T3StubCutoutBoxes savedBoxes,
            bool useSavedBoxes)
        {
            if (!useSavedBoxes && radioRoom.name == "Radio.")
                useSavedBoxes = TryComputeTypeIIPlacement(radioRoom, out savedBoxes);

            BoxCollider t3Collider = useSavedBoxes ? null : FindT3PllCollider(radioRoom);
            Vector3 colCenter = t3Collider != null ? t3Collider.center : Vector3.zero;
            float t3X;
            float t3Y;
            float t3Z;
            bool hasT3 = RadioDFPoseMath.ResolveT3PoseCenter(
                useSavedBoxes,
                savedBoxes.OrigCenterX,
                savedBoxes.OrigCenterY,
                savedBoxes.OrigCenterZ,
                t3Collider != null,
                colCenter.x,
                colCenter.y,
                colCenter.z,
                out t3X,
                out t3Y,
                out t3Z);

            Transform clockTr = FindClockTransform(radioRoom);
            bool hasClock = clockTr != null;
            Vector3 clockPos = clockTr != null ? radioRoom.InverseTransformPoint(clockTr.position) : Vector3.zero;

            GyrocompassRepeater repeater = radioRoom.GetComponentInChildren<GyrocompassRepeater>(true);
            bool hasRep = repeater != null;
            Vector3 repPos = repeater != null ? radioRoom.InverseTransformPoint(repeater.transform.position) : Vector3.zero;

            Vector3 stoolLocal = radioRoom.InverseTransformPoint(stool.position);
            return RadioDFPoseMath.ComputeStationAnchor(
                stoolLocal.x, stoolLocal.y, stoolLocal.z,
                hasT3, t3X, t3Y, t3Z,
                hasClock, clockPos.x, clockPos.y, clockPos.z,
                hasRep, repPos.x, repPos.y, repPos.z);
        }

        private static BoxCollider FindT3PllCollider(Transform radioRoom)
        {
            BoxCollider[] colliders = radioRoom.GetComponents<BoxCollider>();
            BoxCollider best = null;
            float bestHeight = 0f;
            for (int i = 0; i < colliders.Length; i++)
            {
                BoxCollider col = colliders[i];
                if (col.IsNull())
                    continue;
                if (col.size.y > 0.55f && col.size.z < 0.35f && col.center.y > 0.8f && col.size.y > bestHeight)
                {
                    bestHeight = col.size.y;
                    best = col;
                }
            }
            return best;
        }

        private static Transform FindClockTransform(Transform radioRoom)
        {
            Transform direct = radioRoom.Find("Kriegsmarine Ship's Clock BR2");
            if (direct.IsNotNull())
                return direct;

            for (int i = 0; i < radioRoom.childCount; i++)
            {
                Transform child = radioRoom.GetChild(i);
                if (child.name.IndexOf("Clock", StringComparison.OrdinalIgnoreCase) >= 0)
                    return child;
            }
            return null;
        }

        private static void EnsureReflectionFields()
        {
            if (reflectionInitialized)
                return;
            reflectionInitialized = true;

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            interactableSlotsField = typeof(Interactable).GetField("slots", flags);
            interactableMaxCharactersField = typeof(Interactable).GetField("maxCharacters", flags);
            interactableOrderedSlotsField = typeof(Interactable).GetField("orderedCrewSlotsUse", flags);
            interactableWorkerInteractablesField = typeof(Interactable).GetField("workerInteractables", flags);

            slotAnimatorParamField = typeof(InteractableSlot).GetField("animatorParameter", flags);
            slotInteractionTypeField = typeof(InteractableSlot).GetField("interactionType", flags);
            slotTeleportLocationField = typeof(InteractableSlot).GetField("teleportLocation", flags);
            slotAlignModeField = typeof(InteractableSlot).GetField("alignMode", flags);
            slotAgentModeField = typeof(InteractableSlot).GetField("agentMode", flags);
            slotTriggerAnimField = typeof(InteractableSlot).GetField("triggerAnimation", flags);
            slotMinTimeField = typeof(InteractableSlot).GetField("minInteractionTime", flags);
            slotProvidesPerfField = typeof(InteractableSlot).GetField("providesPerformance", flags);
            slotDisabledInteractablesField = typeof(InteractableSlot).GetField("disabledInteractables", flags);
            slotSynchronizedAnimatorsField = typeof(InteractableSlot).GetField("synchronizedAnimators", flags);

            highlightStyleField = typeof(HighlightEffect).GetField("style", flags);
            highlightRenderersField = typeof(HighlightEffect).GetField("renderers", flags);
            highlightIgnoreRenderersStateField = typeof(HighlightEffect).GetField("ignoreRenderersState", flags);

            selectableHighlightField = typeof(RaycastSelectable).GetField("highlightEffect", flags);
            selectableTypeField = typeof(RaycastSelectable).GetField("type", flags);
            selectableTriggersField = typeof(RaycastSelectable).GetField("triggersVisibility", flags);
            selectableAcceptInputField = typeof(RaycastSelectable).GetField("acceptUserInput", flags);

            activatorBannerPointField = typeof(Activator).GetField("bannerAttachmentPoint", flags);
            activatorSectionBannerPointField = typeof(Activator).GetField("sectionBannerAttachmentPoint", flags);
        }

        private static void SetFieldValue(FieldInfo field, object target, object value)
        {
            if (field != null && target != null)
                field.SetValue(target, value);
        }
    }
}
