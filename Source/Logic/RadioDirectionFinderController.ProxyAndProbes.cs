using System;
using System.Reflection;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Characters.Actions;
using UBOAT.Game.Scene.Characters.Activators;
using UBOAT.Game.Scene.Characters.Navigation;
using UBOAT.Game.Scene.Selectables;
using UnityEngine;
using GameMainCamera = UBOAT.Game.Scene.Camera.MainCamera;

namespace UBOAT.Mods.RadioNavigation
{
    public sealed partial class RadioDirectionFinderController
    {
        private static RadioDirectionFinderActivator FindProbeStation(bool atEnigma)
        {
            foreach (var activator in FindObjectsOfType<RadioDirectionFinderActivator>())
                if (activator.CipherOnly == atEnigma)
                    return activator;
            return null;
        }

        private static RadioDirectionFinderController FindProbeController()
        {
            if (IsPlayerAtChair) return seatedInstance;
            var radio = FindProbeStation(false);
            return radio != null ? radio.GetComponent<RadioDirectionFinderController>() : null;
        }

        public static string ProbeAimAtStool() => AimAtProbeStool(false);
        public static string ProbeAimAtEnigmaStool() => AimAtProbeStool(true);
        private static string AimAtProbeStool(bool atEnigma)
        {
            var station = FindProbeStation(atEnigma);
            var ctrl = station != null ? station.GetComponent<RadioDirectionFinderController>() : null;
            GameMainCamera cam = GameMainCamera.Instance;
            if (ctrl == null || cam == null)
                return "missing-controller-or-cam";
            if (cam.FPPController == null)
                return "missing-fpp";

            PlayableCharacter ch = cam.FPPController.Character;
            if (ch == null)
                return "no-fpp-character";

            Vector3 stoolWorld = ctrl.transform.position + new Vector3(0f, 0.42f, 0f);
            Vector3 toChar = ch.transform.position - ctrl.transform.position;
            toChar.y = 0f;
            if (toChar.sqrMagnitude < 0.45f)
            {
                Vector3 backSpot = ctrl.transform.position + new Vector3(-0.35f, 0f, 0.55f);
                NavMeshNavigator nav = ch.Navigator;
                if (nav.IsNotNull())
                    nav.Warp(backSpot, LayerLookupMode.Auto);
                ch.transform.position = backSpot;
            }

            Vector3 headPos = ch.transform.position + new Vector3(0f, 1.48f, 0f);
            Vector3 localDir = ch.transform.InverseTransformDirection((stoolWorld - headPos).normalized);
            float yaw = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(localDir.y, -1f, 1f)) * Mathf.Rad2Deg, -80f, 65f);

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo fx = typeof(FPPCameraController).GetField("fppX", flags);
            FieldInfo fy = typeof(FPPCameraController).GetField("fppY", flags);
            fx?.SetValue(cam.FPPController, yaw);
            fy?.SetValue(cam.FPPController, pitch);

            RaycastSelectable sel = ctrl.GetComponent<RaycastSelectable>();
            RaycastSelectable hov = RaycastSelectable.hoveredSelectable;
            string hovered = hov != null ? hov.name : "null";
            return string.Format("aimed yaw={0:F1} pitch={1:F1} sel={2} hovered={3}", yaw, pitch, sel != null, hovered);
        }

        public static string ProbeEnterStation() => ProbeEnterSeatedView(false);

        // Drives the same native action as the FPP context menu, without mutating the desk.
        public static string ProbeEnterEnigmaStation() => ProbeEnterSeatedView(true);

        private static string ProbeEnterSeatedView(bool atEnigma)
        {
            try
            {
                RadioDirectionFinderActivator activator = FindProbeStation(atEnigma);
                GameMainCamera cam = GameMainCamera.Instance;
                if (activator == null || cam == null)
                    return "missing-activator-or-cam";
                if (cam.FPPController == null)
                    return "missing-fpp";

                PlayableCharacter ch = cam.FPPController.Character;
                if (ch == null)
                    return "no-character";

                SitAtDirectionFinderAction template = atEnigma ? new SitAtEnigmaAction(activator) : new SitAtDirectionFinderAction(activator);
                ActionStateData state = template.GetState(activator, ch, false, true, default(ActionContext));
                if (state.ActionState != ActionState.Enabled)
                    return "state=" + state.ActionState;

                CharacterAction instance = template.Duplicate(activator);
                instance.IsDirectPlayerOrder = true;
                instance.AddCharacter(ch);
                if (instance.Stage != CharacterActionStage.Completed && ch.ActionQueue != null)
                    ch.ActionQueue.ResetAndAddPreStarted(instance);
                UBOAT.Game.Core.AI.AIBehaviour topBehaviour = ch.Ai.OrNull()?.GetActiveBehaviour<UBOAT.Game.Core.AI.AIBehaviour>();
                string topAct = topBehaviour != null ? topBehaviour.GetType().Name : "none";
                return string.Format(
                    "entered cam={0} prev={1} targ={2} int={3} slot={4} res={5} act={6} topAi={7}",
                    cam.CurrentMode, cam.PreviousMode, cam.TransitionTargetMode,
                    ch.IsInteracting,
                    ch.InteractableSlot != null ? ch.InteractableSlot.name : "null",
                    ch.ReservedSlot != null ? ch.ReservedSlot.name : "null",
                    ch.Action != null ? ch.Action.GetType().Name : "null",
                    topAct);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                return "EX:" + ex.GetType().Name + ":" + ex.Message;
            }
        }

        public static string ProbeLookDelta(float deltaYaw, float deltaPitch)
        {
            RadioDirectionFinderController ctrl = FindProbeController();
            if (ctrl == null)
                return "missing-controller";
            if (ctrl.cameraAnchor == null)
                return "missing-anchor";

            RadioDFPoseMath.StepLookAngles(
                ctrl.yawDeg, ctrl.pitchDeg, deltaYaw, deltaPitch, 1f, false, out ctrl.yawDeg, out ctrl.pitchDeg);
            ctrl.cameraAnchor.localRotation = ctrl.baseLocalRotation * Quaternion.Euler(ctrl.pitchDeg, ctrl.yawDeg, 0f);
            return string.Format("yaw={0:F1} pitch={1:F1}", ctrl.yawDeg, ctrl.pitchDeg);
        }

        public static string ProbeRequestExit()
        {
            RadioDirectionFinderController ctrl = FindProbeController();
            GameMainCamera cam = GameMainCamera.Instance;
            if (ctrl == null || cam == null)
                return "missing-controller-or-cam";
            if (cam.GenericController == null)
                return "not-in-generic";

            ctrl.OnUserExitRequest();

            PlayableCharacter ch = cam.GenericController.Character;
            cam.SetFPPController(ch, CameraTransitionType.FadeInOut, true);
            return "exited";
        }

        public static string ProbeNotepadAction(string action)
        {
            RadioDirectionFinderController ctrl = FindProbeController();
            if (ctrl == null)
                return "missing-controller";
            if (!ctrl.deskNotepad.IsNotNull())
                return "missing-notepad";
            return ctrl.deskNotepad.ProbeAction(action);
        }

        public static string ProbeNotepadScreenPos()
        {
            RadioDirectionFinderController ctrl = FindProbeController();
            if (ctrl == null)
                return "missing";
            if (!ctrl.deskNotepad.IsNotNull())
                return "missing";
            UnityEngine.Camera cam = ctrl.ResolveRaycastCamera(ctrl.activeController);
            if (!cam.IsNotNull())
                return "no-cam";
            Vector3 pt = cam.WorldToScreenPoint(ctrl.deskNotepad.transform.position);
            return string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0:F1},{1:F1},{2:F2},{3},{4}",
                pt.x, pt.y, pt.z, Screen.width, Screen.height);
        }
    }
}
