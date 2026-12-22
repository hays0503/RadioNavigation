using System;
using System.Globalization;
using System.Reflection;
using System.Text;
using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using UBOAT.Game.Core.Data;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Environment;
using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    public sealed partial class SextantController
    {
        // ---- input polling lives in SextantInputPoller (extracted);
        // key polling callbacks and host services stay here.

        /// <summary>Hold/press vector telemetry on plain (non-Ctrl) input.</summary>
        private void LogArcInputVector(float dt, bool pressed)
        {
            if (!SextantVectorLog.Enabled)
                return;
            bool holdDue = vectorLog.OnArcInput(dt);
            if (pressed)
                vectorLog.OnArcPressed();
            if (pressed || holdDue)
                LogVectorState(pressed ? "press" : "hold");
        }

        // Rotate telemetry lives in SextantVectorLog.OnViewRotate (Update
        // calls it directly).

        private void ResetArc()
        {
            arcAngle = 0.0;
            // R also re-centres the keyboard aim trim (the same "back to the
            // start" action; 2026-11-04).
            SextantPipPose.ResetYawTrim();
            Debug.Log(LogPrefix + " ARC reset to 0");
        }

        // D°M.m′ formatting lives in SextantDmFormat; the worksheet card
        // building lives in SextantWorksheet (both extracted).


        // D°M.m′ formatting lives in SextantDmFormat (extracted).

        private void ZoomIn()
        {
            if (zoom.ZoomIn())
            {
                LogZoom();
                UpdateZoomLabel();
            }
        }

        private void ZoomOut()
        {
            if (zoom.ZoomOut())
            {
                LogZoom();
                UpdateZoomLabel();
            }
        }

        private void LogZoom()
        {
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "{0} ZOOM div={1:F1} fov={2:F1}",
                LogPrefix, zoom.FovDivisor,
                viewCamera != null ? viewCamera.fieldOfView / zoom.FovDivisor : 0f));
        }

        /// <summary>Key 4: swing the Sternspreizglas lens in or out. The state
        /// IS the PlayerPrefs gate the PIP factory reads every frame, so no
        /// duplicate field is kept here.</summary>
        internal void ToggleLens()
        {
            bool on = SternspreizLensEffect.Enabled;
            PlayerPrefs.SetInt(SternspreizLensEffect.PrefsKey, on ? 0 : 1);
            PlayerPrefs.Save();
            UpdateFilterLabel();
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "{0} LENS {1} lengthDeg={2:F2}", LogPrefix, on ? "off" : "on",
                SternspreizLensEffect.LengthDeg));
        }

        private void SetFilters(int count, bool leftSide)
        {
            if (!applyingHeldShadeCounts) heldModel.SetBankCount(count, leftSide);
            if (leftSide)
                leftFilterCount = count;
            else
                rightFilterCount = count;
            UpdateFilterLabel();
            UpdateFilterDim();
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "{0} FILTERSIDE side={1} count={2} left={3} right={4} dimA=(L={5:F2},R={6:F2})",
                LogPrefix, leftSide ? "L" : "R", count, leftFilterCount, rightFilterCount,
                filterDimLeftImage != null ? filterDimLeftImage.color.a : -1f,
                filterDimRightImage != null ? filterDimRightImage.color.a : -1f));

            // Filters dim their views; they never change the physical Sun's
            // source or angular diameter while the sextant is open.
            SunDiscRenderer.Active = IsOpen;

            // Shade filters preserve the eye's dark adaptation (P4).
            StarsMesh.Shielded = leftFilterCount + rightFilterCount > 0;

            bloomCut.Update(IsOpen, leftFilterCount, rightFilterCount);
            bloomCut.LogAppliedOnce(pipFactory.LeftCamera, pipFactory.RightCamera, viewCamera, leftFilterCount, rightFilterCount);
        }

        private void UpdateFilterDim()
        {
            glare.ApplyDim(filterDimLeftImage, filterDimRightImage,
                leftFilterCount, rightFilterCount, SextantGlareCoordinator.GlareEnabled);
        }

        // Per-frame pose lives in SextantPipPose (extracted, P5.4 slice
        // 4b); the manual-render telemetry closure stays here. dt feeds the
        // binocular-like stabilization low-pass (2026-11-04).
        private void UpdatePipPose()
        {
            UpdateCelestialSources();
            SextantPipPose.Update(pipFactory, arcAngle, zoom.FovDivisor,
                ref viewCamera, manualRenderDelegate, Time.unscaledDeltaTime);
        }

        private void UpdateCelestialSources()
        {
            Renderer nativeSun, nativeMoon;
            if (!gameSun.TryGetNativeDiscs(out nativeSun, out nativeMoon))
                return;
            SextantCelestialRenderScopePatch.Register(pipFactory.LeftCamera, nativeSun, nativeMoon,
                SunDiscRenderer.MeasuringRenderer, MoonDiscRenderer.MeasuringRenderer);
            SextantCelestialRenderScopePatch.Register(pipFactory.RightCamera, nativeSun, nativeMoon,
                SunDiscRenderer.MeasuringRenderer, MoonDiscRenderer.MeasuringRenderer);
        }

        // ---- glare application lives in SextantGlareCoordinator
        // (extracted); the sun fetches stay here as adapters.

        /// <summary>
        /// Eye-pupil shadow ("lune dans le scope"): fed with the angular rate of
        /// the view, which is what the author asked for (2026-10-02) — with the
        /// cursor locked the camera cannot turn, the ocular cannot turn with it,
        /// and there can be no shadow. The rate is measured on the aim before the
        /// washout stabilization (SextantPipPose), so it needs no input plumbing
        /// here at all: the mouse axes are deliberately NOT read, because they
        /// keep reporting while the camera is blocked.
        /// </summary>
        private void UpdateEyeShadow(float dt)
        {
            SextantAimRateSample rate = SextantPipPose.AimRate;
            lune.Tick(dt, IsOpen, rate.Yaw, rate.Pitch);
        }

        private void UpdateGlare(float dt)
        {
            Vector3 sunDir = Vector3.zero;
            float sunAlt = 0f;
            float sunAz = 0f;
            bool ownOk = pipFactory.RightCamera != null
                && TryGetOwnSun(out sunDir, out sunAlt, out sunAz);
            Vector3 gameDir = Vector3.zero;
            float gameAlt = 0f;
            bool gameOk = false;
            if (ownOk)
                gameOk = TryGetGameSun(out gameDir, out gameAlt);

            GlareFrame frame = new GlareFrame();
            frame.RightCamera = pipFactory.RightCamera;
            frame.OwnOk = ownOk;
            frame.OwnDir = sunDir;
            frame.OwnAlt = sunAlt;
            frame.OwnAz = sunAz;
            frame.GameOk = gameOk;
            frame.GameDir = gameDir;
            frame.TableOk = solarOptics.Ready;
            frame.TableDir = solarOptics.Direction;
            frame.TableAlt = solarOptics.Ready
                ? (float)(Math.Asin(Math.Max(-1f, Math.Min(1f, solarOptics.Direction.y))) * 180 / Math.PI)
                : 0;
            frame.RightFilterCount = rightFilterCount;
            frame.GlareImage = glareImage;
            frame.FilterDimLeft = filterDimLeftImage;
            frame.FilterDimRight = filterDimRightImage;
            frame.PainText = painText;
            frame.SunDriftLog = sunDriftLogDelegate;
            frame.PainStarIdReset = painStarIdResetDelegate;
            glare.Update(dt, frame);
        }

        private void UpdateTableSun()
        {
            float lat, lon;
            bool positionOk = positionProvider.TryGetPosition(out lat, out lon);
            bool outside = gameMainCamera != null && !gameMainCamera.IsInsideBoat;
            solarOptics.Refresh(viewCamera, positionOk && outside,
                GameTimeResolver.GetUtcNow(), lat, lon);
            SunDiscRenderer.SunDirection = solarOptics.Direction;
            SunDiscRenderer.ConfiguredTableDiameterDeg = solarOptics.Ready ? solarOptics.DiameterDeg : 0;
        }

        internal bool TryGetMeasuringSun(out Vector3 direction, out float altitude)
        {
            direction = solarOptics.Direction;
            altitude = solarOptics.Ready
                ? (float)(Math.Asin(Math.Max(-1f, Math.Min(1f, direction.y))) * 180 / Math.PI)
                : 0;
            return solarOptics.Ready;
        }

        /// <summary>
        /// Aiming crosshair (P7 follow-up, author 2026-11-04): thin black by
        /// day, greenish luminous paint at night; the four arms are split by
        /// the gap whose radius equals the identification cone (fixed 1.0°, so
        /// the gap grows with the zoom) and stay short (compact at ×6). Every
        /// write is guarded (called every frame while open).
        /// </summary>
        private void UpdateSightLines()
        {
            if (overlayResult == null)
                return;

            Color color = SextantSightLineColor.For(SkyVisibilityResolver.GetVisibility());
            float fov = viewCamera != null ? viewCamera.fieldOfView : 0f;
            double pipFov = fov / zoom.FovDivisor;
            double cone = SightabilityGate.EffectiveConeDeg();
            float gap = SextantConeBox.RadiusUnits(cone, pipFov, overlayResult.OcularSizeUnits);
            SextantOcularBuilder.ApplyCrossGap(overlayResult, gap,
                SextantConeBox.ArmLengthUnits(gap, overlayResult.OcularSizeUnits), color);
        }

        private void UpdateOpticsMotes()
        {
            if (overlayResult == null || overlayResult.OpticsMotes == null || overlayResult.PipRect == null)
                return;
            bool grimeOn = PlayerPrefs.GetInt("RadioNav.OpticsGrime", 1) != 0;
            if (overlayResult.OpticsGrimeImage != null
                && overlayResult.OpticsGrimeImage.gameObject.activeSelf != grimeOn)
                overlayResult.OpticsGrimeImage.gameObject.SetActive(grimeOn);
            bool motesOn = PlayerPrefs.GetInt("RadioNav.OpticsMotes", 1) != 0;
            float seconds = Time.unscaledTime;
            for (int i = 0; i < overlayResult.OpticsMotes.Length; i++)
            {
                Image mote = overlayResult.OpticsMotes[i];
                if (mote == null) continue;
                if (mote.gameObject.activeSelf != motesOn)
                    mote.gameObject.SetActive(motesOn);
                if (!motesOn) continue;
                float x, y;
                SextantOpticsProfile.MotePosition(i, seconds, out x, out y);
                float half = overlayResult.OcularSizeUnits * 0.5f;
                mote.rectTransform.anchoredPosition = new Vector2(x * half, y * half);
            }
        }

        private void UpdateBodiesReadout(float dt)
        {
            float eyeHeightM = solarOptics.EyeHeightReady ? (float)solarOptics.EyeHeightM : float.NaN;
            // Outside the boat AND not on the map: the same gate the star sky
            // uses, so the map camera cannot leak into the readout.
            bool canSight = SkyVisibilityResolver.IsPlayerOutside();
            // Vertical room for the uncapped star list: from the block's top
            // down to the game's bottom UI at the live UI scale (the readout
            // shrinks its font to fit — 2026-11-04).
            float bodiesRoom = SextantOverlayLayout.BodiesTextAvailableUnits(
                Screen.height, UiScale());
            float bodiesWidth = SextantOverlayLayout.BodiesTextWidthUnits(
                Screen.width, UiScale(), OcularSizeUnits());
            bodiesReadout.UpdateBodies(dt, eyeHeightM,
                worksheet.Observation1AzDeg, worksheet.Observation1Name,
                SextantPipPose.Forward(pipFactory, viewCamera, gameMainCamera, arcAngle),
                canSight, bodiesRoom, bodiesWidth, CaptureSunDiscSighting(CelestialBody.Sun()));
        }

        /// <summary>
        /// Own sun direction via the SunEphemeris domain (extracted);
        /// adapts the position provider and game clock to explicit inputs.
        /// Needs a valid sandbox position (lat/lon), like star identification.
        /// </summary>
        internal bool TryGetOwnSun(out Vector3 dirWorld, out float altDeg, out float azDeg)
        {
            dirWorld = Vector3.zero;
            altDeg = 0f;
            azDeg = 0f;

            float lat, lon;
            if (!positionProvider.TryGetPosition(out lat, out lon))
                return false;

            SunEphemeris.SunFix fix = SunEphemeris.Compute(lat, lon, GameTimeResolver.GetUtcNow());
            if (!fix.Ok)
                return false;

            dirWorld = new Vector3((float)fix.DirX, (float)fix.DirY, (float)fix.DirZ);
            altDeg = fix.AltDeg;
            azDeg = fix.AzDeg;
            return true;
        }

        /// <summary>
        /// V1 Moon parity telemetry: own Meeus moon alt/az fed to the
        /// PlayerPrefs-gated MOONDIAG log so the game/mod moon coincidence
        /// can be judged from Player.log.
        /// </summary>
        private void UpdateMoonParity(float dt)
        {
            float ownAlt, ownAz;
            bool ownOk = TryGetOwnMoon(out ownAlt, out ownAz);
            gameSun.LogMoonParity(dt, ownOk, ownAlt, ownAz);
        }

        /// <summary>Own Meeus moon alt/az at the sandbox position.</summary>
        internal bool TryGetOwnMoon(out float altDeg, out float azDeg)
        {
            altDeg = 0f;
            azDeg = 0f;
            float lat, lon;
            if (!positionProvider.TryGetPosition(out lat, out lon))
                return false;

            DateTime utc = GameTimeResolver.GetUtcNow();
            // The Moon shares the game sky time shift (ADR-033 v2.4): compare
            // (and render) the same calibrated moon the fix uses.
            double jd = CelestialEphemeris.JdFor(CelestialBody.Moon(), utc);
            double lstDeg = AstroMath.LstDeg(jd, lon);
            if (!AstroMath.MoonTopocentricRaDec(jd, lat, lstDeg, out double raRad, out double decRad))
                return false;
            AstroMath.RaDecToEnu(raRad, decRad, lstDeg, lat,
                out double altRad, out double azRad, out _, out _, out _);
            altDeg = (float)(altRad * Mathf.Rad2Deg);
            azDeg = (float)(azRad * Mathf.Rad2Deg);
            return true;
        }

        /// <summary>
        /// SUNDRIFT telemetry and game-sun reflection live in
        /// SextantGameSun (extracted); these wrappers keep the call sites.
        /// </summary>
        private void LogSunDrift(float dt)
        {
            Vector3 ownDir;
            float ownAlt, ownAz;
            bool ownOk = TryGetOwnSun(out ownDir, out ownAlt, out ownAz);
            gameSun.LogDrift(dt, ownOk, ownDir, ownAlt, ownAz);
        }

        private bool TryGetGameSun(out Vector3 dir, out float alt)
        {
            return gameSun.TryGetSun(out dir, out alt);
        }

        // ---- star / sun identification lives in SextantStarId (extracted) ----

        private void UpdateStarId(float dt)
        {
            Vector3 ownDir;
            float ownAlt;
            bool ownOk = TryGetMeasuringSun(out ownDir, out ownAlt);
            Vector3 daylightDir;
            float daylightAlt, daylightAz;
            TryGetOwnSun(out daylightDir, out daylightAlt, out daylightAz);
            float lat, lon;
            bool posOk = positionProvider.TryGetPosition(out lat, out lon);
            // Hull gate (R5): inside the boat the hull blocks the sky, so no
            // body may be identified there — the ocular shows the interior.
            MainCamera main = MainCamera.Instance;
            bool canSight = main == null || !main.IsInsideBoat;
            starId.Update(dt, glare.IsPained, canSight, SextantPipPose.Forward(pipFactory, viewCamera, gameMainCamera, arcAngle),
                ownOk, ownDir, ownAlt, false, Vector3.zero, 0f, posOk, lat, lon,
                nameText, arcAngle, daylightAlt);
            UpdateDebugAimText();
        }

        /// <summary>
        /// Debug aim readout (RadioNav.DebugAim, 2026-09-22): renders the
        /// line-of-sight offsets into a dedicated text under the aiming window
        /// and shows/hides it with the gate. Write-on-change only.
        /// </summary>
        private void UpdateDebugAimText()
        {
            if (debugAimText == null)
                return;

            bool enabled = RadioNavDiagnostics.IsEnabledCached(
                RadioNavDiagnostics.AimDebugKey, false);
            if (debugAimText.gameObject.activeSelf != enabled)
                debugAimText.gameObject.SetActive(enabled);
            if (!enabled)
                return;

            string text = AimOffsetFormat.Format(starId.AimTotalArcMin,
                starId.AimVerticalArcMin, starId.AimHorizontalArcMin);
            if (debugAimText.text != text)
                debugAimText.text = text;
        }


        // ---- readout -----------------------------------------------------------

        private void UpdateReadout(bool force)
        {
            if (angleText == null)
                return;
            string text;
            if (readout.TryUpdateArc(arcAngle, force, out text))
                angleText.text = text;
        }

        /// <summary>Readout label of the current zoom ("x6"…"x1") above the
        /// altitude (author 2026-11-04). Called on open and on every zoom step;
        /// the write is guarded so the 1 Hz refresh never touches it.</summary>
        private void UpdateZoomLabel()
        {
            if (zoomText == null)
                return;
            string label = zoom.Label;
            if (zoomText.text != label)
                zoomText.text = label;
        }

        private void UpdateFilterLabel()
        {
            if (filterText == null)
                return;
            filterText.text = SextantReadout.FormatFiltersAndLens(leftFilterCount,
                rightFilterCount, SternspreizLensEffect.Enabled, SternspreizLensEffect.LengthDeg,
                GameLanguageResolver.GetCurrentLanguage());
        }

        // ---- overlay construction (§13.3) lives in SextantOverlay (extracted) ----

        private void EnsureOverlay()
        {
            if (canvasRoot != null)
                return;

            var ui = SextantOverlay.Build(pipFactory.LeftRt, pipFactory.RightRt,
                resourceManager, this, UiScale());
            overlayResult = ui;
            appliedUiScale = UiScale();
            appliedScreenWidth = Screen.width;
            appliedScreenHeight = Screen.height;
            canvasRoot = ui.CanvasRoot;
            leftViewImage = ui.LeftViewImage;
            rightViewImage = ui.RightViewImage;
            lune.Bind(ui.OpaqueViewMaterial);
            filterDimLeftImage = ui.FilterDimLeftImage;
            filterDimRightImage = ui.FilterDimRightImage;
            glareImage = ui.GlareImage;
            angleText = ui.AngleText;
            zoomText = ui.ZoomText;
            nameText = ui.NameText;
            debugAimText = ui.DebugAimText;
            painText = ui.PainText;
            filterText = ui.FilterText;
            ringTexture = ui.RingTexture;
            circleMaskTexture = ui.CircleMaskTexture;
            eyecupTexture = ui.EyecupTexture;
            opticsGrimeTexture = ui.OpticsGrimeTexture;
            opticsMoteTexture = ui.OpticsMoteTexture;
            ownedSprites = ui.OwnedSprites;
            // NOTE: ui.OpaqueViewMaterial intentionally not cached here — the
            // ocular images already hold it (SextantOcularBuilder assigns
            // Left/RightViewImage.material), so no extra reference is needed
            // to keep Unity from unloading it.
            bodiesReadout.BindLabels(ui.BodiesAltText);
            worksheet.BindCard(ui.FixCardText, ui.FixCardAvailableUnits,
                ui.FixCardBaseFontSize);
            helpPanel = SextantHelpPanel.Build(canvasRoot);
        }

        // Procedural sprites live in SextantSprites; SRP render-pass
        // cloning lives in SextantRenderPasses (both extracted).
    }
}
