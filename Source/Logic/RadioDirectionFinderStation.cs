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
    /// Activator mounted on the radio room stool that offers the seated direction finder view in FPP.
    /// </summary>
    public sealed class RadioDirectionFinderActivator : Activator
    {
        private SitAtDirectionFinderAction actionTemplate;
        private SitAtDirectionFinderAction enigmaTemplate;
        internal bool CipherOnly { get; set; }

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

            if (CipherOnly)
            {
                if (enigmaTemplate == null) enigmaTemplate = new SitAtEnigmaAction(this);
                ActionStateData state = enigmaTemplate.GetState(this, character, false, isPlayerOrder, context);
                if (state.ActionState != ActionState.Hidden)
                    actions.Add(new CharacterActionInfo(enigmaTemplate, state.ActionState));
                return;
            }

            if (actionTemplate == null) actionTemplate = new SitAtDirectionFinderAction(this);
            ActionStateData radioState = actionTemplate.GetState(this, character, false, isPlayerOrder, context);
            if (radioState.ActionState != ActionState.Hidden)
                actions.Add(new CharacterActionInfo(actionTemplate, radioState.ActionState));
        }
    }

    /// <summary>
    /// Seats the impersonated character on the radio stool facing T3 PLL 38 and activates
    /// the mouse-look direction finder camera until the player presses Esc.
    /// </summary>
    public class SitAtDirectionFinderAction : SingleCharacterAction
    {
        private bool reachedStation;
        private readonly bool enigmaSeat;

        public SitAtDirectionFinderAction(Activator activator, bool enigmaSeat = false)
            : base(activator)
        {
            this.enigmaSeat = enigmaSeat;
        }

        public SitAtDirectionFinderAction(SitAtDirectionFinderAction source, Activator activator)
            : base(source, activator)
        {
            enigmaSeat = source.enigmaSeat;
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
            if (!(activator is RadioDirectionFinderActivator seat) || seat.CipherOnly != enigmaSeat || character.IsNull() || !character.IsImpersonated || character.Health <= 0f)
                return ActionState.Hidden;

            MainCamera mainCamera = GetMainCamera();
            if (mainCamera != null)
            {
                if (mainCamera.CurrentMode != CameraMode.FPP)
                    return ActionState.Hidden;
            }

            if (character.Action is SitAtDirectionFinderAction)
                return ActionState.Hidden;

            if (!HasUsableSeatController(activator) || !HasFreeInteractableSlot(activator, character))
                return ActionState.Hidden;

            if (enigmaSeat && activator.GetComponent<RadioDirectionFinderController>().EnigmaTarget == null)
                return ActionState.Hidden;

            return ActionState.Enabled;
        }

        private static bool IsControllerReady(RadioDirectionFinderController controller)
        {
            if (controller == null)
                return false;
            return controller.IsSeatReady;
        }

        private static bool HasUsableSeatController(Activator activator)
        {
            if (activator == null)
                return false;
            return IsControllerReady(activator.GetComponent<RadioDirectionFinderController>());
        }

        private static bool HasFreeInteractableSlot(Activator activator, PlayableCharacter character)
        {
            Interactable interactable = activator.GetComponent<Interactable>();
            if (interactable.IsNull() || interactable.Slots == null || interactable.Slots.Length == 0)
                return false;

            InteractableSlot slot = interactable.Slots[0];
            return !slot.IsNull() && !(slot.Character.IsNotNull() && slot.Character != character);
        }

        public override LocalizedString GetLocalizedName(
            Activator activator,
            PlayableCharacter character,
            ActionActivationContext activationContext)
        {
            string language = GetCurrentLanguage();
            if (enigmaSeat)
                return LocalizedString.CreateUnlocalized(GameText.Pick(
                    language, "Сесть за «Энигму»", "An die Enigma setzen", "Sit at Enigma"));
            return LocalizedString.CreateUnlocalized(RadioDFPoseMath.GetSitActionLabel(language));
        }

        public override string GetLocalizedDescription(Activator activator, PlayableCharacter character)
        {
            string language = GetCurrentLanguage();
            if (enigmaSeat)
                return GameText.Pick(
                    language,
                    "Сесть за шифровальную машину. F5 — ключи, F7 — бланк, F9 — архив. Приём Морзе на соседнем месте радиста.",
                    "An die Schlüsselmaschine setzen. F5 Schlüssel, F7 Formular, F9 Archiv. Morseempfang am anderen Funkplatz.",
                    "Use the cipher desk. F5 keys, F7 form, F9 archive. Receive Morse at the other radio seat.");
            return RadioDFPoseMath.GetSitActionDescription(language);
        }

        public override string GetIconName(Activator activator, PlayableCharacter character)
        {
            return enigmaSeat ? "Use Navigation Table" : "Radio Listen";
        }

        private static string GetCurrentLanguage()
        {
            InjectionFramework framework = InjectionFramework.Instance;
            if (framework != null)
            {
                ILocale loc = framework.GetInstance<ILocale>();
                if (loc != null && !string.IsNullOrEmpty(loc.Language))
                    return loc.Language;
                Locale concrete = framework.GetInstance<Locale>();
                if (concrete != null && !string.IsNullOrEmpty(concrete.Language))
                    return concrete.Language;
            }
            return RadioLocale.GetCurrentLanguage();
        }

        public override string GetLocalizationKeyword(Activator activator, PlayableCharacter character)
        {
            return "Use";
        }

        protected override void StartMainCharacter(PlayableCharacter character)
        {
            if (character == null)
                return;

            RadioDirectionFinderController controller = Activator.IsNotNull()
                ? Activator.GetComponent<RadioDirectionFinderController>()
                : null;
            if (!IsControllerReady(controller))
            {
                character.StopCurrentAction();
                return;
            }

            controller.OrientSeatFor(enigmaSeat);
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

            RadioDirectionFinderController controller = Activator.IsNotNull()
                ? Activator.GetComponent<RadioDirectionFinderController>()
                : null;
            if (controller.IsNotNull())
                controller.ClearMapSuspendedOperator(character);
        }

        public override void GetStageViewActions(List<LocalizedString> actions)
        {
            if (actions == null || Character.IsNull() || !HasUsableSeatController(Activator))
                return;

            actions.Add(new LocalizedString("Manual Mode"));
        }

        public override void OnStageViewActionActivated(
            int actionIndex,
            CameraTransitionType transitionType = CameraTransitionType.FadeInOut)
        {
            if (actionIndex != 0 || Character.IsNull() || Activator.IsNull())
                return;

            RadioDirectionFinderController controller = Activator.GetComponent<RadioDirectionFinderController>();
            if (!IsControllerReady(controller))
                return;

            ActivateCamera(controller, Character, ResolveStageViewTransition(transitionType));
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

        private void ActivateCamera(
            RadioDirectionFinderController controller,
            PlayableCharacter character,
            CameraTransitionType transitionType = CameraTransitionType.Instant)
        {
            if (!IsControllerReady(controller))
                return;

            MainCamera mainCamera = GetMainCamera();
            if (mainCamera == null)
                return;

            if (!controller.SelectDeskView(enigmaSeat))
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
            RadioDirectionFinderController controller = Activator.IsNotNull()
                ? Activator.GetComponent<RadioDirectionFinderController>()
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
    public sealed class SitAtEnigmaAction : SitAtDirectionFinderAction
    {
        public SitAtEnigmaAction(Activator activator) : base(activator, true) { }
        public SitAtEnigmaAction(SitAtEnigmaAction source, Activator activator) : base(source, activator) { }
    }
}
