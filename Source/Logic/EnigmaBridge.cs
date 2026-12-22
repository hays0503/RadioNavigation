using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// RadioNavigation's half of the contract with the Enigma mod. The two mods
    /// are separate assemblies and never reference each other: they match
    /// GameObject names and type/member names as strings, and Enigma reaches the
    /// members below through reflection. Renaming any of them breaks Enigma
    /// without a compile error, so they are pinned here.
    ///
    /// Enigma's half is Enigma/Source/Funkraum/RadioNavigationBridge.cs; the
    /// SourceCheck gate EnigmaContract_BothModsAgree compares the two.
    ///
    /// Used by Enigma:
    ///  * the stool seat GameObject <see cref="SeatObjectName"/> with
    ///    RadioDirectionFinderController.IsEnigmaView (public): the Enigma desk is
    ///    worked only while it is true;
    ///  * the notepad GameObject <see cref="NotepadObjectName"/> with
    ///    DeskNotepadRig.OfferEnigmaRadioTraffic / ReadEnigmaRadioTraffic /
    ///    ClearEnigmaRadioTraffic (public) and IsFocusedInHands (non-public instance);
    ///    TakeManualEnigmaCommand (public) lends the page buttons to its Morse draft.
    ///    SetManualEnigmaWave (public) names the channel its traffic is keyed on.
    /// Used from Enigma: the seat focus Transform under the machine model
    /// (<see cref="MachineModelPrefix"/> + "M3"/"M4", child <see cref="SeatFocusName"/>).
    /// </summary>
    internal static class EnigmaBridge
    {
        internal const string SeatObjectName = "RadioDFSeat";
        internal const string NotepadObjectName = "RadioNav_MorseNotepad";
        internal const string SeatTypeName = "UBOAT.Mods.RadioNavigation." + nameof(RadioDirectionFinderController);
        internal const string SeatEnigmaViewProperty = nameof(RadioDirectionFinderController.IsEnigmaView);
        internal const string NotepadTypeName = "UBOAT.Mods.RadioNavigation." + nameof(DeskNotepadRig);
        internal const string NotepadInHandsProperty = nameof(DeskNotepadRig.IsFocusedInHands);
        internal const string NotepadOfferMethod = nameof(DeskNotepadRig.OfferEnigmaRadioTraffic);
        internal const string NotepadReadMethod = nameof(DeskNotepadRig.ReadEnigmaRadioTraffic);
        internal const string NotepadClearMethod = nameof(DeskNotepadRig.ClearEnigmaRadioTraffic);
        internal const string NotepadCommandMethod = nameof(DeskNotepadRig.TakeManualEnigmaCommand);
        internal const string NotepadWaveMethod = nameof(DeskNotepadRig.SetManualEnigmaWave);
        internal const string MachineModelPrefix = "Funkraum Enigma ";
        internal const string SeatFocusName = "Enigma_SeatFocus";

        private static readonly string[] MachineTypes = { "M3", "M4" };
        private static System.Func<object> deskCameraBlockadeOwner;
        private static System.Func<bool> wheelCaptured;
        private static float nextDeskContractLookup;

        private static void ResolveDeskContract()
        {
            if (deskCameraBlockadeOwner == null && Time.unscaledTime >= nextDeskContractLookup)
            {
                nextDeskContractLookup = Time.unscaledTime + 1f;
                foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name != "EnigmaMod")
                        continue;
                    var type = assembly.GetType("EnigmaMod.UI.FunkraumEnigma", false);
                    var method = type?.GetMethod("GetDeskCameraBlockadeOwner",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    if (method == null)
                        continue;

                    deskCameraBlockadeOwner = System.Delegate.CreateDelegate(typeof(System.Func<object>),
                        method, false) as System.Func<object>;
                    if (deskCameraBlockadeOwner == null)
                        continue;

                    // Older Enigma versions only expose the keyboard-capture contract.
                    var hover = type.GetMethod("IsWheelCaptured",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    if (hover != null)
                        wheelCaptured = System.Delegate.CreateDelegate(typeof(System.Func<bool>),
                            hover, false) as System.Func<bool>;
                    break;
                }
            }
        }

        /// <summary>True while the Enigma desk uses the mouse wheel itself (key book,
        /// message form, hovered rotor), so the seat camera must not zoom.</summary>
        internal static bool IsWheelCaptured()
        {
            ResolveDeskContract();
            return wheelCaptured != null && wheelCaptured();
        }

        // Only the Enigma instance may name its own keyboard-capture token.
        internal static object GetDeskCameraBlockadeOwner()
        {
            ResolveDeskContract();
            return deskCameraBlockadeOwner?.Invoke();
        }

        /// <summary>The active seat focus of the installed Enigma machine (M3
        /// or M4) under <paramref name="radio"/>, or null without Enigma.</summary>
        internal static Transform FindSeatFocus(Transform radio)
        {
            if (radio == null)
                return null;
            for (int i = 0; i < MachineTypes.Length; i++)
            {
                Transform focus = radio.Find(MachineModelPrefix + MachineTypes[i] + "/" + SeatFocusName);
                if (focus != null && focus.gameObject.activeInHierarchy)
                    return focus;
            }
            return null;
        }
    }
}
