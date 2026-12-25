using System.Collections.Generic;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core;
using UBOAT.Game.Core.AI.Behaviours;
using UBOAT.Game.Core.Data;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Characters.Actions;
using UBOAT.Game.Scene.Characters.Activators;
using UBOAT.Game.Scene.Characters.Skills;
using UBOAT.Game.Scene.Interactions;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Activator mounted on the 3D celestial navigation manual resting on PlayerShip's
    /// Navigation Table. Offers FPP reading without interfering with vanilla Map activation.
    /// </summary>
    public sealed class NavigationBookActivator : Activator
    {
        private ReadNavigationBookAction actionTemplate;

        public override string BannerPrefabPath
        {
            get { return "UI/Banners/Default Equipment Banner"; }
        }

        public void Awake()
        {
            if (BannerDisplayInfo != null)
            {
                BannerDisplayInfo.Visibility = ActivatorBannerDisplayInfo.BannerVisibility.Hidden;
                BannerDisplayInfo.CameraModesMask = (CameraMode)0;
            }
        }

        public override void AddActionInfos(
            List<CharacterActionInfo> actions,
            PlayableCharacter character,
            ActionContext context,
            bool isPlayerOrder)
        {
            if (actions == null)
                return;

            if (actionTemplate == null)
                actionTemplate = new ReadNavigationBookAction(this);

            ActionStateData state = actionTemplate.GetState(this, character, false, isPlayerOrder, context);
            if (state.ActionState != ActionState.Hidden)
                actions.Add(new CharacterActionInfo(actionTemplate, state.ActionState));
        }
    }

    /// <summary>
    /// Opens the 3D M.Dv. Nr. 655 celestial navigation manual at the Navigation Table
    /// for the impersonated officer in FPP until the player presses Esc.
    /// </summary>
    public sealed class ReadNavigationBookAction : SingleCharacterAction
    {
        private bool reachedStation;

        public ReadNavigationBookAction(Activator activator)
            : base(activator)
        {
        }

        public ReadNavigationBookAction(ReadNavigationBookAction source, Activator activator)
            : base(source, activator)
        {
        }

        public override bool AllowDelegationToOtherCharacters
        {
            get { return false; }
        }

        public override bool IsInterruptable
        {
            get { return true; }
        }

        public override ActionStateData GetState(
            Activator activator,
            PlayableCharacter character,
            bool fillDetails,
            bool isPlayerOrder,
            ActionContext actionContext)
        {
            if (!(activator is NavigationBookActivator) || character.IsNull() || !character.IsImpersonated || character.Health <= 0f)
                return ActionState.Hidden;

            MainCamera mainCamera = GetMainCamera();
            if (mainCamera != null && mainCamera.CurrentMode != CameraMode.FPP)
                return ActionState.Hidden;

            if (character.Action is ReadNavigationBookAction)
                return ActionState.Hidden;

            if (!HasUsableController(activator) || !HasFreeInteractableSlot(activator, character))
                return ActionState.Hidden;

            return ActionState.Enabled;
        }

        public override LocalizedString GetLocalizedName(
            Activator activator,
            PlayableCharacter character,
            ActionActivationContext activationContext)
        {
            string lang = GameLanguageResolver.GetCurrentLanguage();
            if (IsSlideRuleSeat(activator))
                return LocalizedString.CreateUnlocalized(NavigationTableBookMath.GetSlideRuleActionLabel(lang));
            return LocalizedString.CreateUnlocalized(
                NavigationTableBookMath.GetReadActionLabel(lang, ResolveTableBook(activator)));
        }

        public override string GetLocalizedDescription(Activator activator, PlayableCharacter character)
        {
            string lang = GameLanguageResolver.GetCurrentLanguage();
            if (IsSlideRuleSeat(activator))
                return NavigationTableBookMath.GetSlideRuleActionDescription(lang);
            return NavigationTableBookMath.GetReadActionDescription(lang, ResolveTableBook(activator));
        }

        private static bool IsSlideRuleSeat(Activator activator)
        {
            NavigationBookController controller = activator.IsNotNull()
                ? activator.GetComponent<NavigationBookController>()
                : null;
            return controller != null && controller.IsSlideRuleSeat;
        }

        private static NavigationTableBook ResolveTableBook(Activator activator)
        {
            NavigationBookController controller = activator.IsNotNull()
                ? activator.GetComponent<NavigationBookController>()
                : null;
            return controller.IsNotNull() ? controller.TableBook : NavigationTableBook.AstroManual;
        }

        public override string GetIconName(Activator activator, PlayableCharacter character)
        {
            return "Use Navigation Table";
        }

        public override string GetLocalizationKeyword(Activator activator, PlayableCharacter character)
        {
            return "Use";
        }

        protected override void StartMainCharacter(PlayableCharacter character)
        {
            if (character == null)
                return;

            NavigationBookController controller = Activator.IsNotNull()
                ? Activator.GetComponent<NavigationBookController>()
                : null;
            if (!IsControllerReady(controller))
            {
                character.StopCurrentAction();
                return;
            }

            character.CancelOrders();
            Interactable interactable = Activator.IsNotNull() ? Activator.GetComponent<Interactable>() : null;
            if (interactable.IsNotNull())
            {
                IUseable target = ResolveUseTarget(interactable);
                CompoundBehaviour useBehaviour = character.Use(target, 2.3f, this);
                GoToBehaviour goTo = useBehaviour != null ? useBehaviour.GetBehaviour<GoToBehaviour>() : null;
                if (goTo != null)
                    useBehaviour.RemoveBehaviour(goTo);
            }

            if (character.Ai.IsNotNull())
                character.Ai.UpdateAI();

            ActivateCamera(controller, character);
        }

        public override void UpdateAction()
        {
            if (Character.IsNull())
                return;

            if (reachedStation != Character.IsInteracting)
            {
                reachedStation = Character.IsInteracting;
                OnChanged();
            }

            if (!IsCameraDrivingThisCharacter(Character))
                Character.StopCurrentAction();
        }

        protected override void StopMainCharacter(PlayableCharacter character)
        {
            if (character.IsNotNull())
                character.CancelBehavioursByDirector(this);

            NavigationBookController controller = Activator.IsNotNull()
                ? Activator.GetComponent<NavigationBookController>()
                : null;
            if (controller.IsNotNull())
                controller.ClearMapSuspendedOperator(character);
        }

        public override void GetStageViewActions(List<LocalizedString> actions)
        {
            if (actions == null || Character.IsNull() || !HasUsableController(Activator))
                return;
            actions.Add(new LocalizedString("Manual Mode"));
        }

        public override void OnStageViewActionActivated(
            int actionIndex,
            CameraTransitionType transitionType = CameraTransitionType.FadeInOut)
        {
            if (actionIndex != 0 || Character.IsNull() || Activator.IsNull())
                return;

            NavigationBookController controller = Activator.GetComponent<NavigationBookController>();
            if (!IsControllerReady(controller))
                return;

            ActivateCamera(controller, Character, ResolveStageViewTransition(transitionType));
        }

        private static bool IsControllerReady(NavigationBookController controller)
        {
            if (controller == null)
                return false;
            return controller.IsStationReady;
        }

        private static bool HasUsableController(Activator activator)
        {
            if (activator == null)
                return false;
            return IsControllerReady(activator.GetComponent<NavigationBookController>());
        }

        private static bool HasFreeInteractableSlot(Activator activator, PlayableCharacter character)
        {
            Interactable interactable = activator.GetComponent<Interactable>();
            if (interactable.IsNull() || interactable.Slots == null || interactable.Slots.Length == 0)
                return false;

            InteractableSlot slot = interactable.Slots[0];
            return !slot.IsNull() && !(slot.Character.IsNotNull() && slot.Character != character);
        }

        private static CameraTransitionType ResolveStageViewTransition(CameraTransitionType requestedTransition)
        {
            MainCamera mainCamera = GetMainCamera();
            bool currentModeIsFpp = mainCamera != null && mainCamera.CurrentMode == CameraMode.FPP;
            return RadioDFStationExitPolicy.ShouldUseSynchronousStageViewHandoff(currentModeIsFpp)
                ? CameraTransitionType.InstantManualFadeOut
                : requestedTransition;
        }

        private static IUseable ResolveUseTarget(Interactable interactable)
        {
            InteractableSlot[] slots = interactable.Slots;
            if (slots == null)
                return interactable;
            return slots.Length > 0 ? (IUseable)slots[0] : interactable;
        }

        private static MainCamera GetMainCamera()
        {
            MainCamera direct = MainCamera.Instance;
            if (direct != null)
                return direct;
            InjectionFramework framework = InjectionFramework.Instance;
            return framework != null ? framework.GetInstance<MainCamera>() : null;
        }

        private static void ActivateCamera(
            NavigationBookController controller,
            PlayableCharacter character,
            CameraTransitionType transitionType = CameraTransitionType.Instant)
        {
            if (!IsControllerReady(controller))
                return;

            MainCamera mainCamera = GetMainCamera();
            if (mainCamera == null)
                return;

            object proxy = controller.ExternalControllerProxy;
            if (proxy == null)
                return;

            ExternalCameraProxyFactory.ActivateExternalCamera(mainCamera, proxy, character, transitionType);
        }

        private bool IsCameraDrivingThisCharacter(PlayableCharacter character)
        {
            MainCamera mainCamera = GetMainCamera();
            if (mainCamera == null)
                return false;

            bool transitionToGenericForChar = mainCamera.TransitionTargetMode == CameraMode.Generic
                && mainCamera.TransitionTargetModeDescriptor.Character == character;
            bool currentGenericForChar = mainCamera.CurrentMode == CameraMode.Generic
                && mainCamera.GenericController != null
                && mainCamera.GenericController.Character == character;
            bool inOrTransitioningToMap = mainCamera.CurrentMode == CameraMode.Map
                || mainCamera.TransitionTargetMode == CameraMode.Map;
            bool suspendedForMap = IsSuspendedForMapReturn(mainCamera, character);
            bool resumingFromMapViaFpp = suspendedForMap
                && IsReturningFromMapIntoFppForCharacter(mainCamera, character);

            return RadioDFStationExitPolicy.ShouldKeepStationActionAlive(
                transitionToGenericForChar,
                currentGenericForChar,
                inOrTransitioningToMap,
                suspendedForMap,
                resumingFromMapViaFpp);
        }

        private bool IsSuspendedForMapReturn(MainCamera mainCamera, PlayableCharacter character)
        {
            NavigationBookController controller = Activator.IsNotNull()
                ? Activator.GetComponent<NavigationBookController>()
                : null;
            if (controller.IsNotNull() && controller.IsOperatorSuspendedForMap(character))
                return true;

            return IsMapPreviousGenericForCharacter(mainCamera, character);
        }

        private static bool IsReturningFromMapIntoFppForCharacter(MainCamera mainCamera, PlayableCharacter character)
        {
            return mainCamera.CurrentMode == CameraMode.FPP
                && mainCamera.PreviousMode == CameraMode.Map
                && mainCamera.CurrentModeDescriptor.Character == character;
        }

        private static bool IsMapPreviousGenericForCharacter(MainCamera mainCamera, PlayableCharacter character)
        {
            CameraModeDescriptor? mapPrev = mainCamera.MapController?.PreviousCameraModeDescriptor;
            if (mapPrev.HasValue)
            {
                CameraModeDescriptor descriptor = mapPrev.Value;
                if (descriptor.Mode == CameraMode.Generic && descriptor.Character == character)
                    return true;
            }

            CameraModeDescriptor prev = mainCamera.PreviousModeDescriptor;
            return prev.Mode == CameraMode.Generic && prev.Character == character;
        }
    }
}
