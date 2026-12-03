using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Resizes UBOAT's main-sky TOD_Sky Sun and Moon meshes to a calibrated visual
    /// angular size (~1.05 deg Sun, ~1.04 deg crater-textured Moon) while keeping
    /// sextant measurements strictly physical (~0.52-0.54 deg Sun and ~0.48-0.58 deg
    /// Moon rendered on PIP-only layer 7 via SunDiscRenderer/MoonDiscRenderer).
    ///
    /// Hooked as prefix + postfix on TOD_Sky.LateUpdate (com.uboat.dependencies):
    ///  - Prefix updates Sun.MeshSize and Moon.MeshSize before UpdateCelestials()
    ///    computes SunTransform/MoonTransform localScale and horizon visibility.
    ///    Does not touch lighting, ephemerides, reflections, or HDRPLensFlare.
    ///  - Postfix captures runtime scale and mesh-extent telemetry.
    ///  - Runtime toggle via PlayerPrefs `RadioNav.TrueCelestialScale` (default 1)
    ///    restores the exact stock TOD_Sky MeshSize values on disable or reload.
    /// </summary>
    internal static class GameCelestialSizePatch
    {
        private const string LogPrefix = "[RadioNav][Sky]";
        private const string SkyTypeName = "TOD_Sky";
        private const string SkyAssembly = "com.uboat.dependencies";
        private const string SkyMethodName = "LateUpdate";

        private static bool patchAttempted;
        private static bool patched;

        private static object trackedSky;
        private static float stockSunMeshSize = float.NaN;
        private static float stockMoonMeshSize = float.NaN;
        private static float stockMoonHaloSize = float.NaN;
        private static float appliedSunMeshSize = float.NaN;
        private static float appliedMoonMeshSize = float.NaN;
        private static float lastSunScale = float.NaN;
        private static float lastMoonScale = float.NaN;
        private static float lastSunMeshBounds = float.NaN;
        private static float lastMoonMeshBounds = float.NaN;
        private static bool appliedToTrackedSky;

        internal static bool PreferenceOn
        {
            get { return PlayerPrefs.GetInt(CelestialSizePolicy.PrefsKey, 1) == 1; }
        }

        internal static bool Patched
        {
            get { return patched; }
        }

        internal static bool Apply(Harmony harmony)
        {
            if (patchAttempted)
                return patched;
            patchAttempted = true;

            Type sky = GameTypeCache.Resolve(SkyTypeName, SkyAssembly);
            if (sky == null)
            {
                Debug.LogWarning(LogPrefix + " celestial-size patch unavailable: TOD_Sky not found");
                return false;
            }

            MethodInfo target = sky.GetMethod(SkyMethodName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, Type.EmptyTypes, null);
            MethodInfo prefix = typeof(GameCelestialSizePatch).GetMethod(
                "BeforeSkyLateUpdate", BindingFlags.Public | BindingFlags.Static);
            MethodInfo postfix = typeof(GameCelestialSizePatch).GetMethod(
                "AfterSkyLateUpdate", BindingFlags.Public | BindingFlags.Static);
            if (target == null || prefix == null || postfix == null)
            {
                Debug.LogWarning(LogPrefix + " celestial-size patch unavailable: "
                    + SkyTypeName + "." + SkyMethodName + " not found");
                return false;
            }

            try
            {
                harmony.Patch(target,
                    prefix: new HarmonyMethod(prefix),
                    postfix: new HarmonyMethod(postfix));
                patched = true;
                Debug.Log(LogPrefix + " celestial-size patch installed on "
                    + SkyTypeName + "." + SkyMethodName + " (preference "
                    + CelestialSizePolicy.PrefsKey + ", default on)");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning(LogPrefix + " celestial-size patch failed: " + e.Message);
                return false;
            }
        }

        public static void BeforeSkyLateUpdate(object __instance)
        {
            if (__instance == null)
                return;

            try
            {
                object sunParams = ReadMember(__instance, "Sun");
                object moonParams = ReadMember(__instance, "Moon");
                if (sunParams == null || moonParams == null)
                    return;

                EnsureStockCaptured(__instance, sunParams, moonParams);

                if (!CelestialSizePolicy.ShouldApplyScale(PreferenceOn))
                {
                    RestoreStockSizes(sunParams, moonParams);
                    return;
                }

                DateTime utc = GameTimeResolver.GetUtcNow();
                double sunDiam = SunDiscScale.AngularDiameterDeg(SunEphemerisCalibration.JdTt(utc));
                double moonJd = CelestialEphemeris.JdFor(CelestialBody.Moon(), utc);
                double moonAltRad = ReadMoonAltitudeRad(__instance);
                double moonDiam = MoonDiscScale.AngularDiameterDeg(moonJd, moonAltRad);

                float targetSun = CelestialSizePolicy.ResolveSunMeshSize(sunDiam, lastSunMeshBounds);
                float targetMoon = CelestialSizePolicy.ResolveMoonMeshSize(moonDiam, lastMoonMeshBounds);

                WriteFloat(sunParams, "MeshSize", targetSun);
                WriteFloat(moonParams, "MeshSize", targetMoon);
                appliedSunMeshSize = targetSun;
                appliedMoonMeshSize = targetMoon;
                appliedToTrackedSky = true;
            }
            catch (Exception e)
            {
                if (WarnOnce.ShouldLog("GameCelestialSizePatch.BeforeSkyLateUpdate"))
                    Debug.LogWarning(LogPrefix + " celestial-size prefix failed: " + e.Message);
            }
        }

        public static void AfterSkyLateUpdate(object __instance)
        {
            if (__instance == null)
                return;

            try
            {
                object components = ReadMember(__instance, "Components");
                if (components == null)
                    return;

                CaptureRuntimeMetrics(components);
            }
            catch (Exception e)
            {
                if (WarnOnce.ShouldLog("GameCelestialSizePatch.AfterSkyLateUpdate"))
                    Debug.LogWarning(LogPrefix + " celestial-size postfix failed: " + e.Message);
            }
        }

        internal static void ResetForReload()
        {
            try
            {
                if (trackedSky != null && appliedToTrackedSky)
                {
                    object sunParams = ReadMember(trackedSky, "Sun");
                    object moonParams = ReadMember(trackedSky, "Moon");
                    RestoreStockSizes(sunParams, moonParams);
                }
            }
            catch (Exception e)
            {
                if (WarnOnce.ShouldLog("GameCelestialSizePatch.ResetForReload"))
                    Debug.LogWarning(LogPrefix + " celestial-size restore on reload failed: " + e.Message);
            }

            patchAttempted = false;
            patched = false;
            trackedSky = null;
            stockSunMeshSize = float.NaN;
            stockMoonMeshSize = float.NaN;
            stockMoonHaloSize = float.NaN;
            appliedSunMeshSize = float.NaN;
            appliedMoonMeshSize = float.NaN;
            lastSunScale = float.NaN;
            lastMoonScale = float.NaN;
            lastSunMeshBounds = float.NaN;
            lastMoonMeshBounds = float.NaN;
            appliedToTrackedSky = false;
        }

        internal static string SnapshotJson()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{{\"patched\":{0},\"preference\":{1},\"applied\":{2},"
                + "\"stockSunDeg\":{3},\"stockMoonDeg\":{4},\"stockMoonHalo\":{5},"
                + "\"appliedSunDeg\":{6},\"appliedMoonDeg\":{7},"
                + "\"sunScale\":{8},\"moonScale\":{9},\"sunMeshExtent\":{10},\"moonMeshExtent\":{11}}}",
                patched ? "true" : "false",
                PreferenceOn ? "true" : "false",
                appliedToTrackedSky ? "true" : "false",
                FormatJsonFloat(stockSunMeshSize),
                FormatJsonFloat(stockMoonMeshSize),
                FormatJsonFloat(stockMoonHaloSize),
                FormatJsonFloat(appliedSunMeshSize),
                FormatJsonFloat(appliedMoonMeshSize),
                FormatJsonFloat(lastSunScale),
                FormatJsonFloat(lastMoonScale),
                FormatJsonFloat(lastSunMeshBounds),
                FormatJsonFloat(lastMoonMeshBounds));
        }

        private static void EnsureStockCaptured(object sky, object sunParams, object moonParams)
        {
            if (ReferenceEquals(trackedSky, sky))
                return;

            trackedSky = sky;
            appliedToTrackedSky = false;
            stockSunMeshSize = ReadFloat(sunParams, "MeshSize", float.NaN);
            stockMoonMeshSize = ReadFloat(moonParams, "MeshSize", float.NaN);
            stockMoonHaloSize = ReadFloat(moonParams, "HaloSize", float.NaN);

            object components = ReadMember(sky, "Components");
            if (components != null)
                CaptureRuntimeMetrics(components);

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "{0} TOD_Sky stock celestial sizes captured: sunMeshSize={1:F3} moonMeshSize={2:F3} moonHaloSize={3:F3}",
                LogPrefix, stockSunMeshSize, stockMoonMeshSize, stockMoonHaloSize));
        }

        private static void RestoreStockSizes(object sunParams, object moonParams)
        {
            if (!appliedToTrackedSky)
                return;
            if (sunParams != null && !float.IsNaN(stockSunMeshSize))
                WriteFloat(sunParams, "MeshSize", stockSunMeshSize);
            if (moonParams != null && !float.IsNaN(stockMoonMeshSize))
                WriteFloat(moonParams, "MeshSize", stockMoonMeshSize);
            appliedSunMeshSize = stockSunMeshSize;
            appliedMoonMeshSize = stockMoonMeshSize;
            appliedToTrackedSky = false;
        }

        private static void CaptureRuntimeMetrics(object components)
        {
            Transform sunTf = ReadMember(components, "SunTransform") as Transform;
            if (sunTf != null)
                lastSunScale = sunTf.localScale.x;
            Transform moonTf = ReadMember(components, "MoonTransform") as Transform;
            if (moonTf != null)
                lastMoonScale = moonTf.localScale.x;

            if (float.IsNaN(lastSunMeshBounds))
                lastSunMeshBounds = ReadMeshMaxExtent(components, "SunMeshFilter");
            if (float.IsNaN(lastMoonMeshBounds))
                lastMoonMeshBounds = ReadMeshMaxExtent(components, "MoonMeshFilter");
        }

        private static float ReadMeshMaxExtent(object components, string filterMember)
        {
            MeshFilter filter = ReadMember(components, filterMember) as MeshFilter;
            if (filter == null || filter.sharedMesh == null)
                return float.NaN;
            Vector3 ext = filter.sharedMesh.bounds.extents;
            return Math.Max(ext.x, Math.Max(ext.y, ext.z));
        }

        private static double ReadMoonAltitudeRad(object sky)
        {
            float altDeg = ReadFloat(sky, "MoonAltitude", 0f);
            if (float.IsNaN(altDeg) || float.IsInfinity(altDeg))
                return 0.0;
            return altDeg * (Math.PI / 180.0);
        }

        private static object ReadMember(object target, string name)
        {
            if (target == null)
                return null;
            MemberInfo member = TypeMemberCache.GetInstanceMember(target.GetType(), name);
            FieldInfo field = member as FieldInfo;
            if (field != null)
                return field.GetValue(target);
            PropertyInfo prop = member as PropertyInfo;
            if (prop != null)
                return prop.GetValue(target, null);
            return null;
        }

        private static float ReadFloat(object target, string name, float fallback)
        {
            object val = ReadMember(target, name);
            return val != null ? Convert.ToSingle(val, CultureInfo.InvariantCulture) : fallback;
        }

        private static void WriteFloat(object target, string name, float value)
        {
            if (target == null)
                return;
            MemberInfo member = TypeMemberCache.GetInstanceMember(target.GetType(), name);
            FieldInfo field = member as FieldInfo;
            if (field != null)
            {
                field.SetValue(target, value);
                return;
            }
            PropertyInfo prop = member as PropertyInfo;
            if (prop?.CanWrite == true)
                prop.SetValue(target, value, null);
        }

        private static string FormatJsonFloat(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return "null";
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
