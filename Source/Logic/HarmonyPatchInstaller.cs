using HarmonyLib;
using System;
using System.Reflection;
using UBOAT.Game.UI.Resources;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Applies the mod's Harmony patches with pre-flight target checks
    /// (extracted from Main.cs P5.5). Game assemblies are obfuscated, so every
    /// target is resolved by string name and validated before patching.
    ///
    /// Two tiers:
    ///  - the core targets (<see cref="ResolveTargets"/>) are all-or-nothing: a
    ///    failure there calls UnpatchAll(harmony.Id). This runs first in
    ///    ModBootstrapper, before any other installer has patched under the same
    ///    id, so it removes only the core targets; calling Apply later would
    ///    also remove every other RadioNavigation patch.
    ///  - the feature patches applied after them are independent and non-fatal:
    ///    each one checks its own targets and only disables its own feature on
    ///    failure. They are deliberately not rolled back with the core tier, so
    ///    a broken tooltip hook does not switch off the sky, radio or currents.
    /// </summary>
    public static class HarmonyPatchInstaller
    {
        private const string LogPrefix = "[RadioNav]";

        public static void Apply(Harmony harmony)
        {
            var targets = ResolveTargets();

            string missing;
            string missingPatches;
            PreflightCheck(targets, out missing, out missingPatches);

            if (missing.IsNotNull())
            {
                Debug.LogError(LogPrefix + " Pre-flight failed \u2014 target methods not found: " + missing.TrimEnd(',', ' '));
            }
            else if (missingPatches.IsNotNull())
            {
                Debug.LogError(LogPrefix + " Pre-flight failed \u2014 patch methods not found: " + missingPatches.TrimEnd(',', ' '));
            }
            else
            {
                ApplyPatches(harmony, targets);
            }

            // Separate target assembly (com.dws.pipeline.Runtime): keeps the
            // PIP render pass at one GBuffer writer (§16.21). Non-fatal - a
            // miss only leaves the old shared-_GBufferZ behaviour.
            PipCloneCameraPatch.Apply(harmony);

            // Separate target assembly (com.uboat.rendering): inside the boat
            // the ocular image comes from a per-half interior clone whose pose
            // the engine rewrites from the game's Interior Camera every
            // LateUpdate; the postfix puts the PIP camera's rotation back
            // (author report 2026-09-30, ~50 deg yaw desync). Non-fatal.
            InteriorClonePosePatch.Apply(harmony);

            // Phase-0-only per-PIP scope: temporarily disables only the
            // disposable Sternspreiz source renderer around its DeepPipeline
            // camera render, with a finalizer restoring it on every exit.
            SternspreizPipRenderScopePatch.Apply(harmony);
            SextantCelestialRenderScopePatch.Apply(harmony);

            // Separate target assembly (com.uboat.dependencies): hides the
            // game's decorative star sphere while the mod's catalog sky is the
            // visible one. Non-fatal, and fail-safe (only zeroes the global
            // once StarsMesh confirms it draws with the bundled shader).
            GameStarLayerSuppressor.Apply(harmony);

            // Resizes TOD_Sky Sun/Moon meshes on Main Camera to physical ~0.5 deg
            // angular sizes and suppresses duplicate native MoonRenderer while
            // MoonDiscRenderer is visibly drawing. Non-fatal and reversible.
            GameCelestialSizePatch.Apply(harmony);

            // Corrects TOD_Sky's sidereal clock (GMST built from the true instead
            // of the mean Sun, ±1.9 deg through the year) by shifting the longitude
            // TOD sees during its own computation only. Native Sun/Moon/stars and
            // sunrise/sunset then follow real UT; pins SUNDRIFT dt to 0. Non-fatal.
            TodSiderealPatch.Apply(harmony);

            // Scoped strictly to DF external controller instances: isolates
            // GameUI.ModeChanged throws when closing Full HUD during
            // GenericCameraController.StopController so native cleanup completes. Non-fatal.
            RadioDFStopControllerPatch.Apply(harmony);
            ExteriorLoopVisual.ApplyStowPatch(harmony);

            // Hides the white square the interaction wheel draws for a delegate without a
            // portrait (null RawImage texture). Non-fatal.
            InteractionWheelPortraitPatch.Apply(harmony);

            // Suppresses vanilla 2D chronometer toggle while Shift is held so
            // Shift + Open Chronometer Tool exclusively toggles U-Jagd-Stoppuhr. Non-fatal.
            UJagdChronometerShortcutPatch.Apply(harmony);
        }

        private static PatchTarget[] ResolveTargets()
        {
            var anyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            var getTooltip = typeof(ResourceGUI).GetMethod(
                "GetTooltipContents", BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
            var appendT3Battery = typeof(T3BatteryTooltipPatch).GetMethod("AppendT3BatteryInfo", anyStatic);

            return new[]
            {
                new PatchTarget(getTooltip, null, appendT3Battery.IsNotNull() ? new HarmonyMethod(appendT3Battery) : null, "ResourceGUI.GetTooltipContents"),
            };
        }

        private static void PreflightCheck(PatchTarget[] targets, out string missing, out string missingPatches)
        {
            missing = null;
            missingPatches = null;
            foreach (var t in targets)
            {
                if (t.Method.IsNull())
                    missing = (missing ?? "") + t.Name + ", ";
                if (t.Prefix.IsNotNull() && t.Prefix.method.IsNull())
                    missingPatches = (missingPatches ?? "") + t.Name + " (prefix), ";
                if (t.Postfix.IsNotNull() && t.Postfix.method.IsNull())
                    missingPatches = (missingPatches ?? "") + t.Name + " (postfix), ";
            }
        }

        private static void ApplyPatches(Harmony harmony, PatchTarget[] targets)
        {
            int applied = 0;
            foreach (var t in targets)
            {
                try
                {
                    harmony.Patch(t.Method, prefix: t.Prefix, postfix: t.Postfix);
                    Debug.Log(LogPrefix + " Patched " + t.Name);
                    applied++;
                }
                catch (Exception ex)
                {
                    Debug.LogError(LogPrefix + " Patch failed for " + t.Name + ": " + ex.Message);
                    harmony.UnpatchAll(harmony.Id); // F121: bare UnpatchAll() would roll back other mods' patches too
                    Debug.Log(LogPrefix + " RadioNavigation patches rolled back due to partial failure");
                    break;
                }
            }
            Debug.Log(LogPrefix + " Patches applied: " + applied + "/" + targets.Length);
        }

        private sealed class PatchTarget
        {
            public MethodInfo Method { get; }
            public HarmonyMethod Prefix { get; }
            public HarmonyMethod Postfix { get; }
            public string Name { get; }

            public PatchTarget(MethodInfo method, HarmonyMethod prefix, HarmonyMethod postfix, string name)
            {
                Method = method;
                Prefix = prefix;
                Postfix = postfix;
                Name = name;
            }
        }
    }
}
