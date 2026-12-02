using System;
using System.Reflection;
using UBOAT.Game.Core.Data;
using UBOAT.Game.UI.Resources;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Harmony postfix on ResourceGUI.GetTooltipContents() appending T3PLLä38
    /// autonomous heater (4.0 V) and anode (100 V) battery readouts to the
    /// submarine Energy HUD tooltip.
    /// </summary>
    internal static class T3BatteryTooltipPatch
    {
        private static FieldInfo resourceField;
        private static bool resourceFieldLookupDone;

        internal static void ResetCache()
        {
            resourceField = null;
            resourceFieldLookupDone = false;
        }

        internal static void AppendT3BatteryInfo(ResourceGUI __instance, ref string __result)
        {
            try
            {
                if (__instance == null || string.IsNullOrEmpty(__result))
                    return;

                FieldInfo field = ResolveResourceField();
                if (field == null)
                    return;

                Resource res = field.GetValue(__instance) as Resource;
                if (res == null || !string.Equals(res.Name, "Energy", StringComparison.Ordinal))
                    return;

                string lang = GameLanguageResolver.GetCurrentLanguage();
                string section = T3PLLa38ElectricsMath.FormatBatteryTooltipSection(
                    RadioPowerBus.HeaterBattery01,
                    RadioPowerBus.AnodeBattery01,
                    RadioPowerBus.IsRadioOn,
                    lang);
                __result = T3PLLa38ElectricsMath.InsertBatteryTooltipSection(__result, section);
            }
            catch (Exception ex)
            {
                if (WarnOnce.ShouldLog("T3BatteryTooltipPatch.AppendT3BatteryInfo"))
                    Debug.LogWarning("[RadioNav][UI] Battery tooltip append failed: " + ex.Message);
            }
        }

        private static FieldInfo ResolveResourceField()
        {
            if (!resourceFieldLookupDone)
            {
                resourceField = typeof(ResourceGUI).GetField("resource", BindingFlags.Instance | BindingFlags.NonPublic);
                resourceFieldLookupDone = true;
            }
            return resourceField;
        }
    }
}
