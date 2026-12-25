using System;
using System.Reflection;
using HarmonyLib;
using UBOAT.Game.Core.Input;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Suppresses UBOAT's vanilla 2D chronometer shortcut while Shift is held so
    /// Shift + Open Chronometer Tool exclusively toggles the 3D U-Jagd-Stoppuhr.
    /// Non-fatal: a missing target leaves the vanilla shortcut intact.
    /// </summary>
    internal static class UJagdChronometerShortcutPatch
    {
        private const string LogPrefix = "[RadioNav][UJagd]";
        private const string ChronometerAxisName = "Open Chronometer Tool";

        internal static void Apply(Harmony harmony)
        {
            try
            {
                MethodInfo target = typeof(InputAxis).GetMethod(
                    "get_JustPressed",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    Type.EmptyTypes,
                    null);
                MethodInfo postfix = typeof(UJagdChronometerShortcutPatch).GetMethod(
                    nameof(SuppressChronometerWhenShiftHeld),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (target == null || postfix == null)
                {
                    Debug.LogWarning(LogPrefix + " InputAxis.get_JustPressed patch skipped.");
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
                Debug.Log(LogPrefix + " Patched InputAxis.get_JustPressed (Shift+Chronometer suppression)");
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch InputAxis.get_JustPressed: " + ex.Message);
            }
        }

        private static void SuppressChronometerWhenShiftHeld(InputAxis __instance, ref bool __result)
        {
            if (!__result || __instance == null)
                return;
            if (!Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift))
                return;
            if (string.Equals(__instance.Name, ChronometerAxisName, StringComparison.Ordinal))
                __result = false;
        }
    }
}
