using System;
using System.Reflection;
using HarmonyLib;
using UBOAT.Game.UI;
using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// The interaction wheel (Ctrl / queue mode) shows the delegate's portrait beside a button as
    /// <c>portraitsUI.FindPortrait(character)?.StaticPortraitTex165</c>. When no portrait exists the
    /// RawImage keeps a null texture and Unity draws it as a solid white square (author report
    /// 2026-12-08, Navigation Table wheel). The postfix hides such an empty portrait. Non-fatal:
    /// a missing target only leaves the vanilla look.
    /// </summary>
    internal static class InteractionWheelPortraitPatch
    {
        private const string LogPrefix = "[RadioNav]";
        private static FieldInfo portraitField;

        internal static void Apply(Harmony harmony)
        {
            try
            {
                const BindingFlags inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                MethodInfo target = typeof(InteractionWheelButtonUI).GetMethod("Start", inst, null, Type.EmptyTypes, null);
                portraitField = typeof(InteractionWheelButtonUI).GetField("portrait", inst);
                MethodInfo postfix = typeof(InteractionWheelPortraitPatch).GetMethod(
                    nameof(HideEmptyPortrait), BindingFlags.Static | BindingFlags.NonPublic);
                if (target == null || portraitField == null || postfix == null)
                {
                    Debug.LogWarning(LogPrefix + " InteractionWheelButtonUI.Start portrait patch skipped.");
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(postfix));
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogPrefix + " Failed to patch InteractionWheelButtonUI.Start: " + ex.Message);
            }
        }

        private static void HideEmptyPortrait(InteractionWheelButtonUI __instance)
        {
            FieldInfo field = portraitField;
            if (field == null || __instance == null)
                return;
            RawImage portrait = field.GetValue(__instance) as RawImage;
            if (portrait != null && portrait.texture == null && portrait.gameObject.activeSelf)
                portrait.gameObject.SetActive(false);
        }
    }
}
