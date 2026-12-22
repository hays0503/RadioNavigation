using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Fixes the game's native sky clock (see <see cref="TodSiderealCorrection"/>).
    /// Prefix + finalizer on TOD_Sky.UpdateCelestials and TOD_Sky.GetSunAltitudeAt:
    /// for the duration of TOD's own computation only, World.Longitude is shifted
    /// by (M − v); the finalizer always restores the exact original value, so the
    /// game, the weather (which rewrites World.Longitude from the boat position)
    /// and every other reader keep seeing the true longitude.
    ///
    /// Effect: native Sun, native Moon, native star dome, LocalSiderealTime and
    /// TOD SunriseTime/SunsetTime (AI, spawner, forecasts) follow real UT.
    /// Unaffected: the sextant Sun (Nautisches Jahrbuch DE421 table), the mod's
    /// own stars/Moon/planets (AstroMath on real UT). With this patch active the
    /// SUNDRIFT Δt is pinned to 0 (<see cref="Active"/>), because there is no
    /// longer a native clock error to absorb. Fails safe: target missing → the
    /// legacy SUNDRIFT calibration keeps working as before.
    /// </summary>
    internal static class TodSiderealPatch
    {
        private const string LogPrefix = "[RadioNav][Sky]";
        private const string SkyTypeName = "TOD_Sky";
        private const string SkyAssembly = "com.uboat.dependencies";

        private static bool patchAttempted;
        private static FieldInfo worldField, cycleField;
        private static FieldInfo longitudeField, utcField;
        private static FieldInfo yearField, monthField, dayField, hourField;

        /// <summary>True once both TOD methods are patched.</summary>
        internal static bool Active { get; private set; }

        internal static bool Apply(Harmony harmony)
        {
            if (patchAttempted)
                return Active;
            patchAttempted = true;
            try
            {
                Type sky = GameTypeCache.Resolve(SkyTypeName, SkyAssembly);
                if (sky == null || !ResolveFields(sky))
                {
                    Debug.LogWarning(LogPrefix + " sidereal fix unavailable: TOD_Sky fields not found");
                    return false;
                }
                const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                MethodInfo celestials = sky.GetMethod("UpdateCelestials", any, null, Type.EmptyTypes, null);
                MethodInfo altitudeAt = sky.GetMethod("GetSunAltitudeAt", any, null, new[] { typeof(float) }, null);
                MethodInfo prefix = typeof(TodSiderealPatch).GetMethod("BeforeCelestials", BindingFlags.Public | BindingFlags.Static);
                MethodInfo altPrefix = typeof(TodSiderealPatch).GetMethod("BeforeAltitudeAt", BindingFlags.Public | BindingFlags.Static);
                MethodInfo finalizer = typeof(TodSiderealPatch).GetMethod("RestoreLongitude", BindingFlags.Public | BindingFlags.Static);
                if (celestials == null || altitudeAt == null || prefix == null || altPrefix == null || finalizer == null)
                {
                    Debug.LogWarning(LogPrefix + " sidereal fix unavailable: TOD_Sky.UpdateCelestials/GetSunAltitudeAt not found");
                    return false;
                }
                harmony.Patch(celestials, prefix: new HarmonyMethod(prefix), finalizer: new HarmonyMethod(finalizer));
                harmony.Patch(altitudeAt, prefix: new HarmonyMethod(altPrefix), finalizer: new HarmonyMethod(finalizer));
                Active = true;
                Debug.Log(LogPrefix + " sidereal fix patched TOD_Sky.UpdateCelestials + GetSunAltitudeAt (GMST from mean Sun)");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning(LogPrefix + " sidereal fix patch failed: " + e.Message);
                return false;
            }
        }

        private static bool ResolveFields(Type sky)
        {
            worldField = sky.GetField("World");
            cycleField = sky.GetField("Cycle");
            if (worldField == null || cycleField == null)
                return false;
            longitudeField = worldField.FieldType.GetField("Longitude");
            utcField = worldField.FieldType.GetField("UTC");
            yearField = cycleField.FieldType.GetField("Year");
            monthField = cycleField.FieldType.GetField("Month");
            dayField = cycleField.FieldType.GetField("Day");
            hourField = cycleField.FieldType.GetField("Hour");
            return longitudeField != null && utcField != null && yearField != null
                && monthField != null && dayField != null && hourField != null
                && longitudeField.FieldType == typeof(float);
        }

        /// <summary>Harmony prefix on UpdateCelestials: TOD evaluates UT = Cycle.Hour − World.UTC.</summary>
        public static void BeforeCelestials(object __instance, ref float __state)
        {
            __state = float.NaN;
            object world, cycle;
            if (!TryParts(__instance, out world, out cycle))
                return;
            double hourUt = (float)hourField.GetValue(cycle) - (float)utcField.GetValue(world);
            Shift(world, cycle, hourUt, ref __state);
        }

        /// <summary>Harmony prefix on GetSunAltitudeAt(hour): TOD treats hour as UT there.</summary>
        public static void BeforeAltitudeAt(object __instance, float hour, ref float __state)
        {
            __state = float.NaN;
            object world, cycle;
            if (!TryParts(__instance, out world, out cycle))
                return;
            Shift(world, cycle, hour, ref __state);
        }

        /// <summary>Harmony finalizer: always restores the original longitude.</summary>
        public static Exception RestoreLongitude(object __instance, float __state, Exception __exception)
        {
            if (!float.IsNaN(__state) && __instance != null)
            {
                object world = worldField.GetValue(__instance);
                if (world != null)
                    longitudeField.SetValue(world, __state);
            }
            return __exception;
        }

        private static bool TryParts(object sky, out object world, out object cycle)
        {
            world = sky != null ? worldField.GetValue(sky) : null;
            cycle = sky != null ? cycleField.GetValue(sky) : null;
            return world != null && cycle != null;
        }

        private static void Shift(object world, object cycle, double hourUt, ref float original)
        {
            float longitude = (float)longitudeField.GetValue(world);
            double correction = TodSiderealCorrection.LongitudeCorrectionDeg(
                (int)yearField.GetValue(cycle), (int)monthField.GetValue(cycle),
                (int)dayField.GetValue(cycle), hourUt);
            if (double.IsNaN(correction) || double.IsInfinity(correction))
                return;
            original = longitude;
            longitudeField.SetValue(world, (float)(longitude + correction));
        }
    }
}
