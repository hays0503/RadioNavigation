using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Interactive MHR1 cylindrical slide rule stowed inside its closed wooden case on the
    /// Navigation Table. Opens the lid, lifts the rule into the reader's hands, lets the player
    /// operate both tubes and locking knob manually (no digital readout), folds extended tubes,
    /// and stows the rule back inside the case. Rebuilds opaque materials onto Standard (DWS),
    /// disables the unblendable PlexiglasCursor strips, and mounts opaque Standard (DWS) 3D red
    /// pointer triangle + black hairline meshes directly on MHR1_OuterCursorTube at the exact
    /// COS_Z0 / COT_Z_MAX reading apexes so the 4K scales stay 100% clear in UBOAT's SRP interior pass.
    /// </summary>
    internal sealed class SlideRuleRig : MonoBehaviour
    {
        internal const string RuleObjectName = "RadioNav_MHR1";
        internal const string CaseObjectName = "RadioNav_MHR1Case";
        private const string BundleName = "mhr1";
        private const string RulePrefab = "assets/mhr1/game/mhr1_table.prefab";
        private const string CasePrefab = "assets/mhr1/game/mhr1_case.prefab";
        private const int InteriorLayer = 23;
        private const int TransparentQueue = 3000;
        private const float SpiralTurnsPerPx = 0.0022f;
        private const float FreeLiftTurnsPerPx = 0.0030f;
        private const float ReadingZoomPerNotch = 0.12f;
        private const float KnobBiasM = 0.004f;
        private const float RaycastMaxDistM = 2.5f;

        /// <summary>
        /// Rule prefab axes: +Z base to knob, +Y out of both windows. Inside the case the windows
        /// sit turned 45 degrees toward the front lock (+X), knob at +Z.
        /// </summary>
        private static readonly Quaternion StowedRuleRotation = Quaternion.Euler(0f, 0f, -45f);

        private enum DragPart
        {
            None = 0,
            OuterCursor = 1,
            InnerTube = 2
        }

        private readonly List<Material> ownedMaterials = new List<Material>();
        private readonly List<Mesh> ownedMeshes = new List<Mesh>();
        private readonly List<AudioClip> ownedClips = new List<AudioClip>();
        private readonly SlideRuleKinematics kinematics = new SlideRuleKinematics();
        private readonly SlideRuleAnimState anim = new SlideRuleAnimState();

        private GameObject ruleGo;
        private Transform lidTf;
        private Transform outerTubeTf;
        private Transform innerTubeTf;
        private Transform lockingKnobTf;
        private Quaternion lidClosedLocalRot = Quaternion.identity;
        private Vector3 lidParentHingeAxis = Vector3.forward;
        private float lidOpenSign = 1f;

        private Vector3 stowedRuleLocalPos;
        private float windowILocalZ;
        private float windowIILocalZ;
        private float smoothFocusOffsetZ;

        private BoxCollider caseCollider;
        private BoxCollider baseCollider;
        private BoxCollider outerCollider;
        private BoxCollider innerCollider;
        private BoxCollider knobCollider;

        private SlideRuleViewFocus viewFocus = SlideRuleViewFocus.Overview;
        private float readingDistM = SlideRuleAnimState.DefaultReadingDistanceM;
        private float smoothReadingDistM = SlideRuleAnimState.DefaultReadingDistanceM;
        private float handPanRightM;
        private float handPanUpM;
        private float smoothPanRightM;
        private float smoothPanUpM;
        private float smoothKnobDeg;

        private DragPart draggingPart;
        private Vector2 lastDragMouse;
        private AudioSource audioSource;
        private AudioClip latchOpenClip;
        private AudioClip lidCloseClip;
        private AudioClip lockClickClip;

        internal bool IsActiveForReader
        {
            get { return anim.IsActiveForReader; }
        }

        internal bool IsInHand
        {
            get { return anim.IsInHand; }
        }

        internal bool IsClosedInCase
        {
            get { return anim.State == SlideRuleState.InCaseClosed; }
        }

        internal bool Locked
        {
            get { return kinematics.Locked; }
        }

        internal SlideRuleViewFocus ViewFocus
        {
            get { return viewFocus; }
        }

        /// <summary>Installs the closed wooden case and stowed MHR1 slide rule on the Navigation Table.</summary>
        internal static SlideRuleRig InstallOnTable(Transform navTable, NavigationTableBookLayout layout)
        {
            try
            {
                object bundle = AssetBundles.FindOrLoad(BundleName, ModPaths.Combine("MHR1", BundleName));
                GameObject casePrefab = AssetBundles.LoadAsset(bundle, CasePrefab) as GameObject;
                GameObject rulePrefab = AssetBundles.LoadAsset(bundle, RulePrefab) as GameObject;
                if (casePrefab == null || rulePrefab == null)
                    return null;

                GameObject caseGo = InstantiateProp(casePrefab, navTable, CaseObjectName,
                    new Vector3(layout.CaseX, layout.CaseY, layout.CaseZ), Quaternion.identity);
                GameObject spawnedRule = InstantiateProp(rulePrefab, navTable, RuleObjectName,
                    new Vector3(layout.RuleX, layout.RuleY, layout.RuleZ), StowedRuleRotation);

                SlideRuleRig rig = caseGo.AddComponent<SlideRuleRig>();
                rig.Initialize(spawnedRule, new Vector3(layout.RuleX, layout.RuleY, layout.RuleZ));
                Debug.Log("[RadioNav][MHR1] Interactive case and slide rule placed on the Navigation Table");
                return rig;
            }
            catch (Exception e)
            {
                Debug.LogError("[RadioNav][MHR1] SlideRuleRig not installed: " + e.Message);
                return null;
            }
        }

        internal Renderer[] GetCaseHighlightRenderers()
        {
            return GetComponentsInChildren<Renderer>(true);
        }

        internal void TakeFromCase()
        {
            if (anim.State == SlideRuleState.InCaseClosed || anim.State == SlideRuleState.ClosingCase)
                PlayClip(latchOpenClip);
            anim.TakeFromCase();
            SyncColliders();
        }

        internal void ReturnToCase()
        {
            draggingPart = DragPart.None;
            bool needsFold = !kinematics.IsFolded;
            if (needsFold)
                kinematics.CaptureFoldStart();
            anim.ReturnToCase(needsFold);
            SyncColliders();
        }

        internal void ForceStowImmediate()
        {
            draggingPart = DragPart.None;
            anim.ForceStowImmediate();
            kinematics.ResetZero();
            smoothKnobDeg = 0f;
            viewFocus = SlideRuleViewFocus.Overview;
            readingDistM = SlideRuleAnimState.DefaultReadingDistanceM;
            smoothReadingDistM = readingDistM;
            handPanRightM = 0f;
            handPanUpM = 0f;
            smoothPanRightM = 0f;
            smoothPanUpM = 0f;
            smoothFocusOffsetZ = 0f;
            ApplyLidRotation();
            ApplyKinematicsVisuals();
            if (ruleGo.IsNotNull())
            {
                ruleGo.transform.localPosition = stowedRuleLocalPos;
                ruleGo.transform.localRotation = StowedRuleRotation;
            }
            SyncColliders();
        }

        internal void SetFocus(SlideRuleViewFocus focus)
        {
            viewFocus = focus;
            readingDistM = focus == SlideRuleViewFocus.Overview
                ? SlideRuleAnimState.DefaultReadingDistanceM
                : SlideRuleAnimState.WindowReadingDistanceM;
            handPanRightM = 0f;
            handPanUpM = 0f;
        }

        internal void ToggleLock()
        {
            kinematics.SetLocked(!kinematics.Locked);
            PlayClip(lockClickClip);
        }

        internal void PanInHands(float deltaPxX, float deltaPxY, float screenHeightPx, float cameraFovDeg)
        {
            if (!anim.IsInHand)
                return;
            BookHandPanMath.StepPan(
                ref handPanRightM,
                ref handPanUpM,
                deltaPxX,
                deltaPxY,
                readingDistM,
                screenHeightPx,
                cameraFovDeg);
        }

        internal void AdjustReadingZoom(float scrollDelta)
        {
            if (!anim.IsActiveForReader || Mathf.Abs(scrollDelta) <= 0.0001f)
                return;
            float factor = 1f - Mathf.Clamp(scrollDelta * 10f, -3f, 3f) * ReadingZoomPerNotch;
            readingDistM = Mathf.Clamp(readingDistM * factor,
                SlideRuleAnimState.MinReadingDistanceM,
                SlideRuleAnimState.MaxReadingDistanceM);
        }

        internal void StepRule(float dt, UnityEngine.Camera readerCam)
        {
            bool lidOpened;
            bool lidClosed;
            anim.Step(dt, out lidOpened, out lidClosed);
            if (lidClosed)
                PlayClip(lidCloseClip);

            if (anim.State == SlideRuleState.FoldingForCase)
                kinematics.ApplyFoldFraction(anim.Fold01);
            else if (anim.State == SlideRuleState.InCaseClosed && !kinematics.IsFolded)
                kinematics.ResetZero();

            float targetKnobDeg = kinematics.Locked ? -45f : 0f;
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            float blend = 1f - Mathf.Exp(-18f * safeDt);
            smoothKnobDeg = Mathf.Lerp(smoothKnobDeg, targetKnobDeg, blend);
            smoothReadingDistM = Mathf.Lerp(smoothReadingDistM, readingDistM, 1f - Mathf.Exp(-14f * safeDt));
            smoothPanRightM = Mathf.Lerp(smoothPanRightM, handPanRightM, 1f - Mathf.Exp(-14f * safeDt));
            smoothPanUpM = Mathf.Lerp(smoothPanUpM, handPanUpM, 1f - Mathf.Exp(-14f * safeDt));
            smoothFocusOffsetZ = Mathf.Lerp(smoothFocusOffsetZ, ComputeTargetFocusZ(), 1f - Mathf.Exp(-14f * safeDt));

            ApplyLidRotation();
            ApplyKinematicsVisuals();
            UpdateRulePose(readerCam);
            SyncColliders();
        }

        internal bool TryHoverClosedCase(Ray ray, string langCode, out float dist, out string tooltip)
        {
            dist = float.MaxValue;
            tooltip = null;
            if (!IsClosedInCase || !caseCollider.IsNotNull() || !caseCollider.enabled)
                return false;
            RaycastHit hit;
            if (!caseCollider.Raycast(ray, out hit, RaycastMaxDistM))
                return false;
            dist = hit.distance;
            tooltip = SlideRuleActionBarLabels.ClosedCaseTooltip(langCode);
            return true;
        }

        internal bool TryHandleInHandPointer(
            Ray ray,
            Vector2 mouseScreenPos,
            bool mouseDown,
            bool mouseHeld,
            bool mouseUp,
            string langCode,
            out string tooltip)
        {
            tooltip = null;
            if (!anim.IsInHand)
            {
                draggingPart = DragPart.None;
                return false;
            }

            if (draggingPart != DragPart.None)
            {
                StepActiveDrag(mouseScreenPos, mouseHeld, mouseUp, langCode, out tooltip);
                return true;
            }

            string hitPart = RaycastRulePart(ray);
            if (hitPart == null)
                return false;

            tooltip = TooltipForPart(hitPart, langCode);
            if (!mouseDown)
                return true;

            if (hitPart == "knob")
            {
                ToggleLock();
                tooltip = TooltipForPart(hitPart, langCode);
                return true;
            }
            if (hitPart == "outer" || hitPart == "inner")
            {
                draggingPart = hitPart == "outer" ? DragPart.OuterCursor : DragPart.InnerTube;
                lastDragMouse = mouseScreenPos;
            }
            return true;
        }

        internal string ProbeAction(string action)
        {
            if (string.IsNullOrEmpty(action))
                return "empty";
            if (action == "take") { TakeFromCase(); return "state=" + anim.State; }
            if (action == "stow") { ReturnToCase(); return "state=" + anim.State; }
            if (action == "state") return DescribeState();
            if (action == "toggle_lock") { ToggleLock(); return DescribeState(); }
            if (action == "focus:overview") { SetFocus(SlideRuleViewFocus.Overview); return DescribeState(); }
            if (action == "focus:window_i") { SetFocus(SlideRuleViewFocus.WindowI); return DescribeState(); }
            if (action == "focus:window_ii") { SetFocus(SlideRuleViewFocus.WindowII); return DescribeState(); }
            return ProbeParameterized(action);
        }

        private string ProbeParameterized(string action)
        {
            double deg;
            if (action.StartsWith("set_i:", StringComparison.Ordinal)
                && double.TryParse(action.Substring(6), NumberStyles.Float, CultureInfo.InvariantCulture, out deg))
            {
                bool ok = kinematics.SetI(deg);
                ApplyKinematicsVisuals();
                return ok ? DescribeState() : "rejected";
            }
            if (action.StartsWith("set_ii:", StringComparison.Ordinal)
                && double.TryParse(action.Substring(7), NumberStyles.Float, CultureInfo.InvariantCulture, out deg))
            {
                bool ok = kinematics.SetII(deg);
                ApplyKinematicsVisuals();
                return ok ? DescribeState() : "rejected";
            }
            if (action == "lock:1" || action == "lock:0")
            {
                kinematics.SetLocked(action == "lock:1");
                smoothKnobDeg = kinematics.Locked ? -45f : 0f;
                ApplyKinematicsVisuals();
                return DescribeState();
            }
            return "unknown";
        }

        private string DescribeState()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "state={0} lid={1:0.0} lift={2:0.00} focus={3} locked={4} cLift={5:0.000} iLift={6:0.000}",
                anim.State, anim.LidAngleDeg, anim.Lift01, viewFocus, kinematics.Locked,
                kinematics.CursorLift, kinematics.InnerLift);
        }

        private void StepActiveDrag(Vector2 mousePos, bool mouseHeld, bool mouseUp, string langCode, out string tooltip)
        {
            tooltip = draggingPart == DragPart.OuterCursor
                ? SlideRuleActionBarLabels.OuterCursorTooltip(langCode)
                : SlideRuleActionBarLabels.InnerTubeTooltip(langCode, kinematics.Locked);

            if (mouseUp || !mouseHeld)
            {
                draggingPart = DragPart.None;
                return;
            }

            Vector2 delta = mousePos - lastDragMouse;
            lastDragMouse = mousePos;
            if (delta.sqrMagnitude < 0.001f)
                return;

            float mod = ResolveDragSpeedMultiplier();
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            double dLift;
            double dTurn;
            if (alt)
            {
                dTurn = delta.x * SpiralTurnsPerPx * mod;
                dLift = delta.y * FreeLiftTurnsPerPx * mod;
            }
            else
            {
                double spiral = (delta.x + delta.y * 0.35f) * SpiralTurnsPerPx * mod;
                dLift = spiral;
                dTurn = spiral;
            }

            if (draggingPart == DragPart.OuterCursor)
                kinematics.DragCursor(dLift, dTurn);
            else
                kinematics.DragInner(dLift, dTurn);
            ApplyKinematicsVisuals();
        }

        private static float ResolveDragSpeedMultiplier()
        {
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                return 0.12f;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                return 4.0f;
            return 1.0f;
        }

        private string RaycastRulePart(Ray ray)
        {
            float bestDist = float.MaxValue;
            string bestPart = null;
            TryPickCollider(knobCollider, ray, "knob", KnobBiasM, ref bestDist, ref bestPart);
            TryPickCollider(outerCollider, ray, "outer", 0f, ref bestDist, ref bestPart);
            TryPickCollider(innerCollider, ray, "inner", 0f, ref bestDist, ref bestPart);
            TryPickCollider(baseCollider, ray, "base", 0f, ref bestDist, ref bestPart);
            return bestPart;
        }

        private static void TryPickCollider(
            BoxCollider col,
            Ray ray,
            string partName,
            float biasM,
            ref float bestDist,
            ref string bestPart)
        {
            if (!col.IsNotNull() || !col.enabled)
                return;
            RaycastHit hit;
            if (!col.Raycast(ray, out hit, RaycastMaxDistM))
                return;
            float scored = hit.distance - biasM;
            if (scored < bestDist)
            {
                bestDist = scored;
                bestPart = partName;
            }
        }

        private string TooltipForPart(string part, string langCode)
        {
            if (part == "knob") return SlideRuleActionBarLabels.LockingKnobTooltip(langCode, kinematics.Locked);
            if (part == "outer") return SlideRuleActionBarLabels.OuterCursorTooltip(langCode);
            if (part == "inner") return SlideRuleActionBarLabels.InnerTubeTooltip(langCode, kinematics.Locked);
            return SlideRuleActionBarLabels.BaseGripTooltip(langCode);
        }

        private void Initialize(GameObject spawnedRule, Vector3 restRuleLocalPos)
        {
            ruleGo = spawnedRule;
            stowedRuleLocalPos = restRuleLocalPos;
            ApplyInteriorMaterials(gameObject);
            ApplyInteriorMaterials(ruleGo);
            BindCaseLid();
            BindRuleTransforms();
            BuildColliders();
            BuildCursorPointers();
            BuildAudio();
            ApplyLidRotation();
            ApplyKinematicsVisuals();
            SyncColliders();
        }

        private void BindCaseLid()
        {
            lidTf = FindChildRecursive(transform, "MHR1_CaseLid");
            if (lidTf == null || lidTf.parent == null)
                return;
            lidClosedLocalRot = lidTf.localRotation;
            Vector3 worldAxis = transform.TransformDirection(Vector3.forward);
            lidParentHingeAxis = lidTf.parent.InverseTransformDirection(worldAxis).normalized;

            Vector3 frontLocal = lidTf.InverseTransformDirection(transform.TransformDirection(Vector3.right));
            Vector3 upWorld = transform.TransformDirection(Vector3.up);
            lidTf.localRotation = Quaternion.AngleAxis(15f, lidParentHingeAxis) * lidClosedLocalRot;
            float dot = Vector3.Dot(lidTf.TransformDirection(frontLocal), upWorld);
            lidOpenSign = dot >= 0f ? 1f : -1f;
            lidTf.localRotation = lidClosedLocalRot;
        }

        private void BindRuleTransforms()
        {
            if (!ruleGo.IsNotNull())
                return;
            outerTubeTf = FindChildRecursive(ruleGo.transform, "MHR1_OuterCursorTube");
            innerTubeTf = FindChildRecursive(ruleGo.transform, "MHR1_InnerTube");
            lockingKnobTf = FindChildRecursive(ruleGo.transform, "MHR1_LockingKnob");

            windowILocalZ = MeasureWindowAxisZ("MHR1_CursorWindow_I");
            windowIILocalZ = MeasureWindowAxisZ("MHR1_CursorWindow_II");
        }

        private float MeasureWindowAxisZ(string windowName)
        {
            Transform winTf = FindChildRecursive(ruleGo.transform, windowName);
            if (winTf == null)
                return 0f;
            MeshFilter mf = winTf.GetComponent<MeshFilter>();
            Vector3 sampleWorld = mf.IsNotNull() && mf.sharedMesh != null
                ? winTf.TransformPoint(mf.sharedMesh.bounds.center)
                : winTf.position;
            return ruleGo.transform.InverseTransformPoint(sampleWorld).z;
        }

        private void BuildColliders()
        {
            caseCollider = gameObject.AddComponent<BoxCollider>();
            caseCollider.center = new Vector3(0.003f, 0.042f, 0f);
            caseCollider.size = new Vector3(0.116f, 0.084f, 0.310f);
            // Trigger so it never blocks FPP raycasts aimed at RadioNav_MHR1CaseSeat; Collider.Raycast still hits it.
            caseCollider.isTrigger = true;

            Transform baseTf = FindChildRecursive(ruleGo.transform, "MHR1_IntermediateTube");
            baseCollider = baseTf != null ? FitPartBoxCollider(baseTf, null) : null;
            outerCollider = outerTubeTf != null ? FitPartBoxCollider(outerTubeTf, null) : null;
            innerCollider = innerTubeTf != null ? FitPartBoxCollider(innerTubeTf, lockingKnobTf) : null;
            knobCollider = lockingKnobTf != null ? FitPartBoxCollider(lockingKnobTf, null) : null;
        }

        private static BoxCollider FitPartBoxCollider(Transform partTf, Transform excludeBranch)
        {
            if (partTf == null)
                return null;
            MeshFilter[] filters = partTf.GetComponentsInChildren<MeshFilter>(true);
            bool hasAny = false;
            Vector3 min = Vector3.zero;
            Vector3 max = Vector3.zero;
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                if (mf == null || mf.sharedMesh == null)
                    continue;
                if (excludeBranch != null && (mf.transform == excludeBranch || mf.transform.IsChildOf(excludeBranch)))
                    continue;
                AccumulateLocalBounds(partTf, mf, ref hasAny, ref min, ref max);
            }
            if (!hasAny)
                return null;
            BoxCollider col = partTf.gameObject.AddComponent<BoxCollider>();
            col.center = (min + max) * 0.5f;
            col.size = max - min;
            col.isTrigger = false;
            return col;
        }

        private static void AccumulateLocalBounds(Transform space, MeshFilter mf, ref bool hasAny, ref Vector3 min, ref Vector3 max)
        {
            Vector3[] verts = mf.sharedMesh.vertices;
            for (int j = 0; j < verts.Length; j++)
            {
                Vector3 p = space.InverseTransformPoint(mf.transform.TransformPoint(verts[j]));
                if (!hasAny)
                {
                    min = p;
                    max = p;
                    hasAny = true;
                }
                else
                {
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
        }

        private void SyncColliders()
        {
            bool caseEnabled = IsClosedInCase;
            bool ruleEnabled = anim.IsInHand;
            if (caseCollider.IsNotNull()) caseCollider.enabled = caseEnabled;
            if (baseCollider.IsNotNull()) baseCollider.enabled = ruleEnabled;
            if (outerCollider.IsNotNull()) outerCollider.enabled = ruleEnabled;
            if (innerCollider.IsNotNull()) innerCollider.enabled = ruleEnabled;
            if (knobCollider.IsNotNull()) knobCollider.enabled = ruleEnabled;
        }

        private void ApplyLidRotation()
        {
            if (!lidTf.IsNotNull())
                return;
            lidTf.localRotation = Quaternion.AngleAxis(lidOpenSign * anim.LidAngleDeg, lidParentHingeAxis) * lidClosedLocalRot;
        }

        private void ApplyKinematicsVisuals()
        {
            if (outerTubeTf.IsNotNull())
            {
                outerTubeTf.localPosition = Vector3.forward * (float)(kinematics.CursorLift * SlideRuleKinematics.Pitch);
                outerTubeTf.localRotation = Quaternion.AngleAxis((float)(-360.0 * (kinematics.CursorTurn % 1.0)), Vector3.forward);
            }
            if (innerTubeTf.IsNotNull())
            {
                innerTubeTf.localPosition = Vector3.forward * (float)(kinematics.InnerLift * SlideRuleKinematics.Pitch);
                innerTubeTf.localRotation = Quaternion.AngleAxis((float)(-360.0 * (kinematics.InnerTurn % 1.0)), Vector3.forward);
            }
            if (lockingKnobTf.IsNotNull())
                lockingKnobTf.localRotation = Quaternion.AngleAxis(smoothKnobDeg, Vector3.forward);
        }

        private float ComputeTargetFocusZ()
        {
            float cursorZ = (float)(kinematics.CursorLift * SlideRuleKinematics.Pitch);
            if (viewFocus == SlideRuleViewFocus.WindowI)
                return windowILocalZ + cursorZ;
            if (viewFocus == SlideRuleViewFocus.WindowII)
                return windowIILocalZ + cursorZ;
            return (float)(kinematics.InnerLift * SlideRuleKinematics.Pitch * 0.5);
        }

        private void UpdateRulePose(UnityEngine.Camera readerCam)
        {
            if (!ruleGo.IsNotNull())
                return;
            float lift = anim.Lift01;
            if (lift <= 0.0001f || !readerCam.IsNotNull() || ruleGo.transform.parent == null)
            {
                ruleGo.transform.localPosition = stowedRuleLocalPos;
                ruleGo.transform.localRotation = StowedRuleRotation;
                return;
            }

            Transform camTf = readerCam.transform;
            Transform tableTf = ruleGo.transform.parent;
            Vector3 handWorldPos = camTf.position
                + camTf.forward * smoothReadingDistM
                + camTf.right * smoothPanRightM
                + camTf.up * (smoothPanUpM - smoothFocusOffsetZ);
            Quaternion handWorldRot = Quaternion.LookRotation(camTf.up, -camTf.forward)
                * Quaternion.AngleAxis((float)(360.0 * (kinematics.CursorTurn % 1.0)), Vector3.forward);

            Vector3 handLocalPos = tableTf.InverseTransformPoint(handWorldPos);
            Quaternion handLocalRot = Quaternion.Inverse(tableTf.rotation) * handWorldRot;

            float x;
            float y;
            float z;
            SlideRuleAnimState.EvaluateLiftPosition(
                lift,
                stowedRuleLocalPos.x, stowedRuleLocalPos.y, stowedRuleLocalPos.z,
                handLocalPos.x, handLocalPos.y, handLocalPos.z,
                out x, out y, out z);
            ruleGo.transform.localPosition = new Vector3(x, y, z);
            ruleGo.transform.localRotation = Quaternion.Slerp(
                StowedRuleRotation, handLocalRot, SlideRuleAnimState.ComputeRotationBlend01(lift));
        }

        private void ApplyInteriorMaterials(GameObject root)
        {
            Shader dws = FunkpeilCompassRig.ResolveStandardDwsShader();
            if (dws == null || !root.IsNotNull())
                return;
            var converted = new Dictionary<Material, Material>();
            foreach (Renderer part in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] slots = part.sharedMaterials;
                bool isTransparentStrip = false;
                for (int i = 0; i < slots.Length; i++)
                {
                    Material source = slots[i];
                    if (source == null)
                        continue;
                    if (source.renderQueue >= TransparentQueue)
                    {
                        isTransparentStrip = true;
                        break;
                    }
                    Material mat;
                    if (!converted.TryGetValue(source, out mat))
                    {
                        mat = BuildOpaqueMaterial(dws, source);
                        converted.Add(source, mat);
                    }
                    slots[i] = mat;
                }
                if (isTransparentStrip)
                    part.enabled = false;
                else
                    part.sharedMaterials = slots;
            }
        }

        private Material BuildOpaqueMaterial(Shader dws, Material source)
        {
            var material = new Material(dws) { name = source.name };
            ownedMaterials.Add(material);
            material.color = source.color;
            material.mainTexture = source.mainTexture;
            material.EnableKeyword("_NORMALMAP");
            material.SetTexture("_BumpMap", source.GetTexture("_BumpMap"));
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_METALLICGLOSSMAP");
            material.SetTexture("_MetallicGlossMap", source.GetTexture("_MetallicGlossMap"));
            material.DisableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Color.black);
            FunkpeilCompassRig.ApplyDwsDefaults(material);
            return material;
        }

        /// <summary>
        /// Mounts micrometer-calibrated opaque Standard (DWS) red pointer triangles and crisp black
        /// vertical hairlines directly on MHR1_OuterCursorTube at COS_Z0 (0.12300 m) and COT_Z_MAX
        /// (0.24600 m), matching PlexiglasCursor_BaseColor.png measurements without blocking scales.
        /// </summary>
        private void BuildCursorPointers()
        {
            Shader dws = FunkpeilCompassRig.ResolveStandardDwsShader();
            if (dws == null || outerTubeTf == null)
                return;

            Material redMat = BuildFlatDwsMaterial(dws, "MHR1_PointerRed", new Color(201f / 255f, 36f / 255f, 27f / 255f, 1f));
            Material hairMat = BuildFlatDwsMaterial(dws, "MHR1_PointerHairline", new Color(0.08f, 0.07f, 0.07f, 1f));
            CreateCursorPointerObject("RadioNav_MHR1Pointer_I", -0.02960f, 0.12300f, redMat, hairMat);
            CreateCursorPointerObject("RadioNav_MHR1Pointer_II", -0.02760f, 0.24600f, redMat, hairMat);
        }

        private Material BuildFlatDwsMaterial(Shader dws, string matName, Color tint)
        {
            var material = new Material(dws) { name = matName };
            ownedMaterials.Add(material);
            material.color = tint;
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Glossiness", 0.25f);
            material.DisableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", Color.black);
            FunkpeilCompassRig.ApplyDwsDefaults(material);
            return material;
        }

        private void CreateCursorPointerObject(string objName, float y, float apexZ, Material redMat, Material hairMat)
        {
            const float halfW = 0.00156f;
            const float triHeight = 0.00271f;
            const float hairHalfW = 0.00008f;
            const float hairHeight = 0.00382f;
            const float backOffset = 0.00002f;

            float zBase = apexZ - triHeight;
            float zTop = apexZ + hairHeight;
            float yBack = y + backOffset;

            var mesh = new Mesh { name = objName };
            mesh.vertices = new[]
            {
                // Submesh 0: red pointer triangle (front -Y, back +Y)
                new Vector3(-halfW, y, zBase),
                new Vector3(halfW, y, zBase),
                new Vector3(0f, y, apexZ),
                new Vector3(-halfW, yBack, zBase),
                new Vector3(halfW, yBack, zBase),
                new Vector3(0f, yBack, apexZ),
                // Submesh 1: black vertical hairline (front -Y, back +Y)
                new Vector3(-hairHalfW, y, apexZ),
                new Vector3(hairHalfW, y, apexZ),
                new Vector3(hairHalfW, y, zTop),
                new Vector3(-hairHalfW, y, zTop),
                new Vector3(-hairHalfW, yBack, apexZ),
                new Vector3(hairHalfW, yBack, apexZ),
                new Vector3(hairHalfW, yBack, zTop),
                new Vector3(-hairHalfW, yBack, zTop)
            };
            mesh.normals = new[]
            {
                Vector3.down, Vector3.down, Vector3.down,
                Vector3.up, Vector3.up, Vector3.up,
                Vector3.down, Vector3.down, Vector3.down, Vector3.down,
                Vector3.up, Vector3.up, Vector3.up, Vector3.up
            };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2, 3, 5, 4 }, 0);
            mesh.SetTriangles(new[] { 6, 7, 8, 6, 8, 9, 10, 12, 11, 10, 13, 12 }, 1);
            mesh.RecalculateBounds();
            ownedMeshes.Add(mesh);

            GameObject go = new GameObject(objName);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.layer = InteriorLayer;
            go.transform.SetParent(outerTubeTf, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new[] { redMat, hairMat };
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            OcclusionExemptRenderers.Attach(go);
        }

        private void BuildAudio()
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
            audioSource.volume = 0.22f;
            latchOpenClip = CreateToneNoiseClip("MHR1_LatchOpen", 0.09f, 520f, 0.35f);
            lidCloseClip = CreateToneNoiseClip("MHR1_LidClose", 0.11f, 180f, 0.50f);
            lockClickClip = CreateToneNoiseClip("MHR1_LockClick", 0.04f, 1400f, 0.25f);
            ownedClips.Add(latchOpenClip);
            ownedClips.Add(lidCloseClip);
            ownedClips.Add(lockClickClip);
        }

        private static AudioClip CreateToneNoiseClip(string name, float durationSec, float freqHz, float noiseMix)
        {
            const int rate = 44100;
            int count = Mathf.Max(1, Mathf.RoundToInt(durationSec * rate));
            float[] samples = new float[count];
            var rng = new System.Random(name.GetHashCode());
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / rate;
                float env = Mathf.Exp(-t * 36f / Math.Max(0.04f, durationSec * 1.2f));
                float tone = Mathf.Sin(2f * Mathf.PI * freqHz * t);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                samples[i] = ((1f - noiseMix) * tone + noiseMix * noise) * env * 0.6f;
            }
            AudioClip clip = AudioClip.Create(name, count, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private void PlayClip(AudioClip clip)
        {
            if (audioSource.IsNotNull() && clip.IsNotNull())
                audioSource.PlayOneShot(clip);
        }

        private static GameObject InstantiateProp(
            GameObject prefab,
            Transform parent,
            string objectName,
            Vector3 localPos,
            Quaternion localRot)
        {
            GameObject go = Object.Instantiate(prefab, parent, false);
            go.name = objectName;
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            foreach (Transform node in go.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = InteriorLayer;
            OcclusionExemptRenderers.Attach(go);
            return go;
        }

        private static Transform FindChildRecursive(Transform root, string targetName)
        {
            if (!root.IsNotNull())
                return null;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child.name == targetName)
                    return child;
                Transform nested = FindChildRecursive(child, targetName);
                if (nested != null)
                    return nested;
            }
            return null;
        }

        public void OnDestroy()
        {
            if (ruleGo.IsNotNull())
                Object.Destroy(ruleGo);
            for (int i = 0; i < ownedMaterials.Count; i++)
                Object.Destroy(ownedMaterials[i]);
            ownedMaterials.Clear();
            for (int i = 0; i < ownedMeshes.Count; i++)
                Object.Destroy(ownedMeshes[i]);
            ownedMeshes.Clear();
            for (int i = 0; i < ownedClips.Count; i++)
                Object.Destroy(ownedClips[i]);
            ownedClips.Clear();
        }
    }
}
