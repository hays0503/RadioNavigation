using System;
using System.Reflection;
using DWS.Common.InjectionFramework;
using DWS.Common.Tweening;
using HarmonyLib;
using UBOAT.Game.Core.Data;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Interactions;
using UBOAT.Game.UI;
using UnityEngine;
using UnityEngine.Rendering;
using GameMainCamera = UBOAT.Game.Scene.Camera.MainCamera;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Isolates GameUI.ModeChanged teardown/handoff exceptions strictly during active DF
    /// GenericCameraController exits and the exact MainCamera.OnFaded / async LoadingTask
    /// transition token initiated from DF, while preserving native cleanup on fallback replay.
    /// </summary>
    internal static class RadioDFStopControllerPatch
    {
        private const string LogPrefix = "[RadioNav][DF]";

        private static bool reflectionInitialized;
        private static FieldInfo interfaceShownField;
        private static FieldInfo disabledObjectsField;
        private static FieldInfo disabledRenderersField;
        private static FieldInfo musicVolumeModifierField;
        private static FieldInfo localCameraField;
        private static FieldInfo originalPostProcessingProfileField;
        private static FieldInfo enteredFromMapField;
        private static FieldInfo fppStopCurrentActionFlagField;
        private static FieldInfo modeChangeTokenField;
        private static FieldInfo gameUiModeChangedField;
        private static Type postProcessingBehaviourType;
        private static FieldInfo postProcessingProfileField;

        private static readonly RadioDFTransitionUiGuard transitionUiGuard = new RadioDFTransitionUiGuard();

        internal static bool Apply(Harmony harmony)
        {
            if (harmony == null)
                return false;

            bool onFadedPatched = PatchMainCameraOnFaded(harmony);
            bool stopPatched = PatchGenericStop(harmony);
            bool genericStartPatched = PatchGenericStart(harmony);
            bool mapPatched = PatchMapStart(harmony);
            bool tppPatched = PatchTppStart(harmony);
            bool fppStartPatched = PatchFppStart(harmony);
            bool fppSetCharacterPatched = PatchFppSetCharacter(harmony);
            bool sectionPatched = PatchSectionViewStart(harmony);
            bool freeFlyPatched = PatchFreeFlyStart(harmony);
            bool dialoguePatched = PatchDialogueStart(harmony);
            bool uiPatched = PatchGameUiSetMode(harmony);

            Debug.Log(LogPrefix + " Camera handoff patches applied: onFaded=" + onFadedPatched
                + " stop=" + stopPatched + " generic=" + genericStartPatched + " map=" + mapPatched
                + " tpp=" + tppPatched + " fpp=" + fppStartPatched
                + " fppSetChar=" + fppSetCharacterPatched
                + " section=" + sectionPatched + " freeFly=" + freeFlyPatched
                + " dialogue=" + dialoguePatched + " ui=" + uiPatched);
            return stopPatched || uiPatched;
        }

        private static bool PatchMainCameraOnFaded(Harmony harmony)
        {
            MethodInfo target = typeof(GameMainCamera).GetMethod(
                "OnFaded",
                BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeMainCameraOnFaded",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterMainCameraOnFaded",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " MainCamera.OnFaded patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch MainCamera.OnFaded: " + ex.Message);
                return false;
            }
        }

        private static bool PatchGenericStop(Harmony harmony)
        {
            MethodInfo target = typeof(GenericCameraController).GetMethod(
                "StopController",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                new[] { typeof(CameraModeDescriptor) },
                null);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeGenericStop",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterScopedUiGuard",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " GenericCameraController.StopController patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch GenericCameraController.StopController: " + ex.Message);
                return false;
            }
        }

        private static bool PatchGenericStart(Harmony harmony)
        {
            MethodInfo target = typeof(GenericCameraController).GetMethod(
                "StartController",
                BindingFlags.Public | BindingFlags.Instance);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeGenericStart",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterScopedUiGuard",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " GenericCameraController.StartController patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch GenericCameraController.StartController: " + ex.Message);
                return false;
            }
        }

        private static bool PatchMapStart(Harmony harmony)
        {
            MethodInfo target = typeof(MapCameraController).GetMethod(
                "StartController",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeMapStart",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterScopedUiGuard",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " MapCameraController.StartController patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch MapCameraController.StartController: " + ex.Message);
                return false;
            }
        }

        private static bool PatchTppStart(Harmony harmony)
        {
            MethodInfo target = typeof(TPPCameraController).GetMethod(
                "StartController",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                new[] { typeof(PlayableCharacter) },
                null);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeTppStart",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterScopedUiGuard",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " TPPCameraController.StartController patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch TPPCameraController.StartController: " + ex.Message);
                return false;
            }
        }

        private static bool PatchFppStart(Harmony harmony)
        {
            MethodInfo target = typeof(FPPCameraController).GetMethod(
                "StartController",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                new[] { typeof(PlayableCharacter), typeof(bool), typeof(bool) },
                null);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeFppStart",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterScopedUiGuard",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " FPPCameraController.StartController patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch FPPCameraController.StartController: " + ex.Message);
                return false;
            }
        }

        private static bool PatchFppSetCharacter(Harmony harmony)
        {
            MethodInfo target = typeof(FPPCameraController).GetMethod(
                "SetCharacter",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                new[] { typeof(PlayableCharacter), typeof(bool) },
                null);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeFppSetCharacter",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterFppSetCharacter",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " FPPCameraController.SetCharacter patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch FPPCameraController.SetCharacter: " + ex.Message);
                return false;
            }
        }

        private static bool PatchSectionViewStart(Harmony harmony)
        {
            MethodInfo target = typeof(SectionViewCameraController).GetMethod(
                "StartController",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeSectionViewStart",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterScopedUiGuard",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " SectionViewCameraController.StartController patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch SectionViewCameraController.StartController: " + ex.Message);
                return false;
            }
        }

        private static bool PatchFreeFlyStart(Harmony harmony)
        {
            MethodInfo target = typeof(FreeFlyCameraController).GetMethod(
                "StartController",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeFreeFlyStart",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterScopedUiGuard",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " FreeFlyCameraController.StartController patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch FreeFlyCameraController.StartController: " + ex.Message);
                return false;
            }
        }

        private static bool PatchDialogueStart(Harmony harmony)
        {
            MethodInfo target = typeof(DialogueCameraController).GetMethod(
                "StartController",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeDialogueStart",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterScopedUiGuard",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " DialogueCameraController.StartController patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch DialogueCameraController.StartController: " + ex.Message);
                return false;
            }
        }

        private static bool PatchGameUiSetMode(Harmony harmony)
        {
            MethodInfo target = typeof(GameUI).GetMethod(
                "SetMode",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                new[] { typeof(GameUI.Mode) },
                null);
            MethodInfo prefix = typeof(RadioDFStopControllerPatch).GetMethod(
                "BeforeGameUiSetMode",
                BindingFlags.Public | BindingFlags.Static);
            MethodInfo finalizer = typeof(RadioDFStopControllerPatch).GetMethod(
                "AfterGameUiSetMode",
                BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || finalizer == null)
            {
                Debug.LogWarning(LogPrefix + " GameUI.SetMode patch skipped.");
                return false;
            }

            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch GameUI.SetMode: " + ex.Message);
                return false;
            }
        }

        [HarmonyPrefix]
        public static void BeforeMainCameraOnFaded(
            GameMainCamera __instance,
            ref RadioDFTransitionUiGuard.OnFadedFrame __state)
        {
            if (__instance == null)
            {
                __state = default(RadioDFTransitionUiGuard.OnFadedFrame);
                return;
            }

            bool currentIsDf = RadioDirectionFinderController.IsKnownDfExternalProxy(
                __instance.CurrentModeDescriptor.ExternalController);
            bool targetIsDf = RadioDirectionFinderController.IsKnownDfExternalProxy(
                __instance.TransitionTargetModeDescriptor.ExternalController);
            __state = transitionUiGuard.BeginMainCameraOnFaded(
                currentIsDf,
                targetIsDf,
                ReadModeChangeToken(__instance));
        }

        [HarmonyFinalizer]
        public static Exception AfterMainCameraOnFaded(
            GameMainCamera __instance,
            RadioDFTransitionUiGuard.OnFadedFrame __state,
            Exception __exception)
        {
            if (__instance == null)
                return __exception;

            transitionUiGuard.EndMainCameraOnFaded(
                __state,
                __exception != null,
                ReadModeChangeToken(__instance),
                __exception);
            return __exception;
        }

        [HarmonyPrefix]
        public static void BeforeGenericStop(GenericCameraController __instance, ref bool __state)
        {
            if (__instance == null)
            {
                __state = false;
                return;
            }

            __state = transitionUiGuard.BeginGenericStop(
                RadioDirectionFinderController.IsKnownDfExternalProxy(__instance.ExternalController));
            if (!__state || !__instance.IsFullInterfaceVisible)
                return;

            EnsureReflection();
            if (interfaceShownField == null)
                return;

            CursorManager cursorManager = GetService<CursorManager>();
            GameUI gameUI = GetService<GameUI>();
            RadioDFStationExitPolicy.PrepareFullHudCloseBeforeStop(
                true,
                () => RemoveCursorFlag(cursorManager, __instance),
                () => interfaceShownField.SetValue(__instance, false),
                () => SetDeviceManualMode(gameUI),
                LogFullHudCloseError);
        }

        [HarmonyPrefix]
        public static void BeforeGenericStart(GenericCameraController __instance, ref bool __state)
        {
            GameMainCamera mainCam = ResolveMainCamera(__instance);
            bool currentIsDf = false;
            if (mainCam != null)
                currentIsDf = RadioDirectionFinderController.IsKnownDfExternalProxy(mainCam.CurrentModeDescriptor.ExternalController);

            __state = transitionUiGuard.BeginControllerStart(currentIsDf, ReadModeChangeToken(mainCam));
        }

        [HarmonyPrefix]
        public static void BeforeMapStart(ref bool __state)
        {
            BeginNonGenericTargetStart(ref __state);
        }

        [HarmonyPrefix]
        public static void BeforeTppStart(ref bool __state)
        {
            BeginNonGenericTargetStart(ref __state);
        }

        [HarmonyPrefix]
        public static void BeforeFppStart(ref bool __state)
        {
            BeginNonGenericTargetStart(ref __state);
        }

        [HarmonyPrefix]
        public static void BeforeFppSetCharacter(
            bool isFPPBeingEnabled,
            ref RadioDFTransitionUiGuard.DirectFppSwapFrame __state)
        {
            __state = transitionUiGuard.BeginDirectFppSetCharacter(isFPPBeingEnabled);
        }

        [HarmonyFinalizer]
        public static Exception AfterFppSetCharacter(
            RadioDFTransitionUiGuard.DirectFppSwapFrame __state,
            Exception __exception)
        {
            transitionUiGuard.EndDirectFppSetCharacter(__state, __exception);
            return __exception;
        }

        [HarmonyPrefix]
        public static void BeforeSectionViewStart(ref bool __state)
        {
            BeginNonGenericTargetStart(ref __state);
        }

        [HarmonyPrefix]
        public static void BeforeFreeFlyStart(ref bool __state)
        {
            BeginNonGenericTargetStart(ref __state);
        }

        [HarmonyPrefix]
        public static void BeforeDialogueStart(ref bool __state)
        {
            BeginNonGenericTargetStart(ref __state);
        }

        [HarmonyFinalizer]
        public static Exception AfterScopedUiGuard(bool __state, Exception __exception)
        {
            transitionUiGuard.EndScopedGuard(__state);
            return __exception;
        }

        [HarmonyPrefix]
        public static void BeforeGameUiSetMode(
            GameUI __instance,
            GameUI.Mode uiMode,
            ref RadioDFTransitionUiGuard.GameUiSetModeProbe __state)
        {
            __state = null;
            if (__instance == null || uiMode == __instance.CurrentMode)
                return;

            EnsureReflection();
            FieldInfo modeChangedField = gameUiModeChangedField;
            RadioDFTransitionUiGuard.GameUiSetModeProbe probe =
                transitionUiGuard.BeginGameUiSetMode(modeChangedField != null);
            if (probe == null)
                return;

            if (probe.ArmedForIsolation && modeChangedField != null)
            {
                Action sentinel = () => transitionUiGuard.MarkGameUiModeChangedEntered(probe);
                probe.Sentinel = sentinel;
                Action existing = modeChangedField.GetValue(__instance) as Action;
                modeChangedField.SetValue(__instance, (Action)Delegate.Combine(sentinel, existing));
            }

            __state = probe;
        }

        [HarmonyFinalizer]
        public static Exception AfterGameUiSetMode(
            GameUI __instance,
            RadioDFTransitionUiGuard.GameUiSetModeProbe __state,
            Exception __exception)
        {
            FieldInfo modeChangedField = gameUiModeChangedField;
            if (__state != null && __instance != null && __state.Sentinel != null && modeChangedField != null)
            {
                Action current = modeChangedField.GetValue(__instance) as Action;
                modeChangedField.SetValue(__instance, (Action)Delegate.Remove(current, __state.Sentinel));
            }

            return transitionUiGuard.EndGameUiSetMode(__state, __exception, LogGuardedUiModeError);
        }

        private static void BeginNonGenericTargetStart(ref bool state)
        {
            GameMainCamera mainCam = GameMainCamera.Instance;
            state = transitionUiGuard.BeginControllerStart(false, ReadModeChangeToken(mainCam));
        }

        private static object ReadModeChangeToken(GameMainCamera mainCam)
        {
            if (mainCam == null)
                return null;
            EnsureReflection();
            if (modeChangeTokenField == null)
                return null;
            return modeChangeTokenField.GetValue(mainCam);
        }

        private static GameMainCamera ResolveMainCamera(GenericCameraController controller)
        {
            if (controller != null)
            {
                GameMainCamera fromCtrl = controller.MainCamera;
                if (fromCtrl != null)
                    return fromCtrl;
            }
            return GameMainCamera.Instance;
        }

        internal static bool ReadPendingFppStopCurrentActionFlag(GameMainCamera mainCam)
        {
            if (mainCam == null)
                return false;
            EnsureReflection();
            if (fppStopCurrentActionFlagField == null)
                return false;
            return fppStopCurrentActionFlagField.GetValue(mainCam) is bool stopFlag && stopFlag;
        }

        internal static bool ShouldRestoreEnteredFromMapFppDescriptors(GenericCameraController controller)
        {
            if (controller == null)
                return false;
            EnsureReflection();
            if (enteredFromMapField == null)
                return false;
            if (!(enteredFromMapField.GetValue(controller) is bool enteredFromMap) || !enteredFromMap)
                return false;

            UserSettings settings = GetService<UserSettings>();
            if (settings == null)
                return false;
            GameplaySettings gameplay = settings.GameplaySettings;
            if (gameplay == null)
                return false;
            return gameplay.gameplayMode >= GameplayMode.FPPOnly;
        }

        internal static void ApplyEnteredFromMapFppDescriptors(GameMainCamera mainCam)
        {
            if (mainCam == null)
                return;
            CameraModeDescriptor fppDescriptor = new CameraModeDescriptor(CameraMode.FPP);
            mainCam.PreviousModeDescriptor = fppDescriptor;
            mainCam.FallbackModeDescriptor = fppDescriptor;
        }

        internal static bool CompleteAbortedGenericCleanup(GenericCameraController controller)
        {
            if (controller == null)
                return false;
            if (controller.Enabled)
                return false;

            EnsureReflection();
            if (musicVolumeModifierField == null)
                return false;

            Modifier mod = musicVolumeModifierField.GetValue(controller) as Modifier;
            return RadioDFStationExitPolicy.CompleteAbortedGenericCleanup(
                true,
                mod != null,
                () => RestoreSceneAndCharacter(controller),
                () => RemoveMusicVolumeModifier(controller, mod),
                () => TryRunCleanupStep(() => RestoreOriginalPostProcessingProfile(controller), "PostProcessingProfile"),
                () => RestoreInteractionsAndDescriptors(controller));
        }

        private static void EnsureReflection()
        {
            if (reflectionInitialized)
                return;
            reflectionInitialized = true;

            const BindingFlags instFlags = BindingFlags.Instance | BindingFlags.NonPublic;
            Type ctrlType = typeof(GenericCameraController);
            interfaceShownField = ctrlType.GetField("interfaceShown", instFlags);
            disabledObjectsField = ctrlType.GetField("disabledObjectsCTRL", instFlags);
            disabledRenderersField = ctrlType.GetField("disabledRenderers", instFlags);
            musicVolumeModifierField = ctrlType.GetField("musicVolumeModifier", instFlags);
            localCameraField = ctrlType.GetField("localCamera", instFlags);
            originalPostProcessingProfileField = ctrlType.GetField("originalPostProcessingProfile", instFlags);
            enteredFromMapField = ctrlType.GetField("enteredFromMap", instFlags);

            Type mainCamType = typeof(GameMainCamera);
            fppStopCurrentActionFlagField = mainCamType.GetField("fppStopCurrentActionFlag", instFlags);
            modeChangeTokenField = mainCamType.GetField("modeChangeCancellationTokenSource", instFlags);
            gameUiModeChangedField = typeof(GameUI).GetField("ModeChanged", instFlags);

            postProcessingBehaviourType = GameTypeCache.Resolve(
                "UnityEngine.PostProcessing.PostProcessingBehaviour",
                "com.unity.postprocessingv1.Runtime");
            if (postProcessingBehaviourType != null)
            {
                postProcessingProfileField = postProcessingBehaviourType.GetField(
                    "profile", BindingFlags.Public | BindingFlags.Instance);
            }
        }

        private static T GetService<T>() where T : class
        {
            InjectionFramework framework = InjectionFramework.Instance;
            return framework != null ? framework.GetInstance<T>() : null;
        }

        private static void RemoveCursorFlag(CursorManager cursorManager, GenericCameraController controller)
        {
            if (cursorManager == null || controller == null)
                return;
            cursorManager.RemoveCursorVisibilityFlag(controller);
        }

        private static void SetDeviceManualMode(GameUI gameUI)
        {
            if (gameUI == null)
                return;
            gameUI.SetMode(GameUI.Mode.DeviceManualMode);
        }

        private static void LogFullHudCloseError(Exception ex)
        {
            if (ex == null)
                return;
            Debug.LogWarning(LogPrefix + " GameUI.SetMode(DeviceManualMode) failed before StopController: " + ex.Message);
        }

        private static void LogGuardedUiModeError(Exception ex)
        {
            if (ex == null)
                return;
            Debug.LogWarning(LogPrefix + " GameUI.SetMode subscriber error isolated during DF camera transition: " + ex.Message);
        }

        private static void RestoreSceneAndCharacter(GenericCameraController controller)
        {
            TryRunCleanupStep(() => ClearImpersonationAndTweens(controller), "ImpersonationAndTweens");
            TryRunCleanupStep(() => RestoreDisabledObjects(controller), "DisabledObjectsCTRL");
            TryRunCleanupStep(() => RestoreDisabledRenderers(controller), "DisabledRenderers");
        }

        private static void ClearImpersonationAndTweens(GenericCameraController controller)
        {
            if (controller == null)
                return;
            PlayableCharacter ch = controller.Character;
            if (ch != null)
                ch.IsImpersonated = false;
            Tweens.RemoveTweensOf(controller);
        }

        private static void RestoreDisabledObjects(GenericCameraController controller)
        {
            if (controller == null || disabledObjectsField == null)
                return;
            if (!(disabledObjectsField.GetValue(controller) is GameObject[] objects))
                return;
            for (int i = objects.Length - 1; i >= 0; i--)
            {
                GameObject go = objects[i];
                if (go.IsNotNull())
                    go.SetActive(true);
            }
        }

        private static void RestoreDisabledRenderers(GenericCameraController controller)
        {
            if (controller == null || disabledRenderersField == null)
                return;
            if (!(disabledRenderersField.GetValue(controller) is MeshRenderer[] renderers))
                return;
            for (int i = renderers.Length - 1; i >= 0; i--)
            {
                MeshRenderer renderer = renderers[i];
                if (renderer.IsNotNull())
                    renderer.shadowCastingMode = ShadowCastingMode.On;
            }
        }

        private static void RemoveMusicVolumeModifier(GenericCameraController controller, Modifier mod)
        {
            try
            {
                mod?.Remove();
            }
            catch (Exception ex)
            {
                LogCleanupError("MusicVolumeModifier", ex);
            }
            finally
            {
                if (controller != null && musicVolumeModifierField != null)
                    musicVolumeModifierField.SetValue(controller, null);
            }
        }

        private static void RestoreOriginalPostProcessingProfile(GenericCameraController controller)
        {
            if (controller == null)
                return;
            if (localCameraField == null || originalPostProcessingProfileField == null)
                return;
            if (postProcessingBehaviourType == null || postProcessingProfileField == null)
                return;

            if (!(localCameraField.GetValue(controller) is UnityEngine.Camera localCam) || !localCam.IsNotNull())
                return;

            Component behaviour = localCam.GetComponent(postProcessingBehaviourType);
            if (!behaviour.IsNotNull())
                return;

            object originalProfile = originalPostProcessingProfileField.GetValue(controller);
            postProcessingProfileField.SetValue(behaviour, originalProfile);
        }

        private static void RestoreInteractionsAndDescriptors(GenericCameraController controller)
        {
            TryRunCleanupStep(ClearSceneInteractingCharacter, "SceneInteractingCharacter");
            TryRunCleanupStep(() => RestoreEnteredFromMapDescriptors(controller), "EnteredFromMapDescriptors");
        }

        private static void ClearSceneInteractingCharacter()
        {
            SceneInteractionsController sic = GetService<SceneInteractionsController>();
            if (sic != null)
                sic.InteractingCharacter = null;
        }

        private static void RestoreEnteredFromMapDescriptors(GenericCameraController controller)
        {
            if (!ShouldRestoreEnteredFromMapFppDescriptors(controller))
                return;
            ApplyEnteredFromMapFppDescriptors(ResolveMainCamera(controller));
        }

        private static void TryRunCleanupStep(Action step, string stepName)
        {
            try
            {
                step?.Invoke();
            }
            catch (Exception ex)
            {
                LogCleanupError(stepName, ex);
            }
        }

        private static void LogCleanupError(string stepName, Exception ex)
        {
            if (ex == null)
                return;
            Debug.LogWarning(LogPrefix + " Fallback cleanup step '" + stepName + "' failed: " + ex.Message);
        }
    }
}
