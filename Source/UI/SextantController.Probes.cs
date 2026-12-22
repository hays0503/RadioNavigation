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
        // ---- MCP probe surface (SextantProbe, external agents) -------------

        internal SextantWorksheet WorksheetForProbe
        {
            get { return worksheet; }
        }

        internal string SternspreizPhase0SnapshotForProbe()
        {
            return pipFactory != null
                ? pipFactory.SternspreizPhase0Snapshot()
                : "null";
        }

        /// <summary>One main-thread read, no I/O key, calibration, camera or
        /// preference writes. GMT and position are read ONCE for both models.
        /// Live source state may predate the last LateUpdate/render: this is
        /// not a same-presented-frame pixel receipt or historical Ho.</summary>
        internal string SolarAuditSnapshotForProbe()
        {
            DateTime utc = GameTimeResolver.GetUtcNow();
            float lat, lon;
            bool positionOk = TryGetPositionForProbe(out lat, out lon);
            double delta = SunEphemerisCalibration.DeltaMinutes;
            double index = IndexErrorCorrection.Load();
            StringBuilder sb = new StringBuilder(2048);
            sb.Append("{\"ok\":true,\"schema\":1,\"frame\":").Append(Time.frameCount);
            sb.Append(",\"utc\":\"").Append(utc.ToString("O", CultureInfo.InvariantCulture)).Append('"');
            sb.Append(",\"campaignUtc\":").Append(utc.Year >= 1939 && utc.Year <= 1945 ? "true" : "false");
            sb.Append(",\"rawHsDeg\":").Append(SolarSightAudit.Number(arcAngle));
            sb.Append(",\"indexCorrectionArcMin\":").Append(SolarSightAudit.Number(index));
            sb.Append(",\"indexCorrectedHDeg\":").Append(SolarSightAudit.Number(arcAngle + index / 60.0));
            sb.Append(",\"worksheetInputDeg\":").Append(SolarSightAudit.Number(
                SextantArc.Quantize(SunDiscSighting.ApplyMeasuredChain(arcAngle, index))));
            sb.Append(",\"worksheetInputConvention\":\"legacy-index-only; SH5 consumes rawHsDeg\"");
            sb.Append(",\"calibrationMinutes\":").Append(SolarSightAudit.Number(delta));
            sb.Append(",\"limbAssumption\":\"LowerLimb\",\"observedLimb\":null");
            sb.Append(",\"horizonModel\":\"unverified\",\"eyeHeightAboveSeaM\":null");
            sb.Append(",\"position\":");
            if (positionOk)
            {
                sb.Append("{\"latDeg\":").Append(SolarSightAudit.Number(lat));
                sb.Append(",\"lonDeg\":").Append(SolarSightAudit.Number(lon)).Append('}');
                sb.Append(",\"uncalibrated\":");
                SolarSightAudit.AppendModel(sb, SolarSightAudit.Compute(utc, lat, lon, 0.0));
                sb.Append(",\"calibrated\":");
                SolarSightAudit.AppendModel(sb, SolarSightAudit.Compute(utc, lat, lon, delta));
            }
            else
                sb.Append("null,\"uncalibrated\":null,\"calibrated\":null");
            AppendSolarSourceAudit(sb);
            return sb.Append('}').ToString();
        }

        private void AppendSolarSourceAudit(StringBuilder sb)
        {
            Vector3 nativeDir;
            float nativeAlt;
            bool nativeOk = TryGetGameSun(out nativeDir, out nativeAlt);
            sb.Append(",\"nativeSun\":");
            if (nativeOk)
                SolarSightAudit.AppendDirection(sb, nativeDir.x, nativeDir.y, nativeDir.z);
            else
                sb.Append("null");
            sb.Append(",\"nativeAltitudeFieldDeg\":").Append(nativeOk ? SolarSightAudit.Number(nativeAlt) : "null");
            sb.Append(",\"measuringSun\":{\"active\":").Append(SunDiscRenderer.Active ? "true" : "false");
            sb.Append(",\"ready\":").Append(SunDiscRenderer.MeasuringDiscReady ? "true" : "false");
            sb.Append(",\"configuredDiameterDeg\":").Append(SolarSightAudit.Number(SunDiscRenderer.AngularDiameterDeg));
            sb.Append(",\"configuredDirection\":");
            Vector3 dir = SunDiscRenderer.SunDirection;
            SolarSightAudit.AppendDirection(sb, dir.x, dir.y, dir.z);
            sb.Append(",\"scopeHooksAvailable\":").Append(SextantCelestialRenderScopePatch.IsAvailable ? "true" : "false");
            sb.Append(",\"leftScopeRecent\":").Append(SextantCelestialRenderScopePatch.IsRegistered(pipFactory.LeftCamera) ? "true" : "false");
            sb.Append(",\"rightScopeRecent\":").Append(SextantCelestialRenderScopePatch.IsRegistered(pipFactory.RightCamera) ? "true" : "false");
            sb.Append(",\"evidence\":\"configuration-not-pixels\"}");
            sb.Append(",\"glareEnabled\":").Append(SextantGlareCoordinator.GlareEnabled ? "true" : "false");
            sb.Append(",\"pained\":").Append(glare.IsPained ? "true" : "false");
            sb.Append(",\"cameraMode\":\"").Append(RadioNavProbeJson.Escape(CurrentModeName())).Append('"');
            string insideBoat = "null";
            if (gameMainCamera != null)
                insideBoat = gameMainCamera.IsInsideBoat ? "true" : "false";
            sb.Append(",\"insideBoat\":").Append(insideBoat);
            sb.Append(",\"viewCamera\":");
            AppendSolarCameraAudit(sb, viewCamera);
            sb.Append(",\"leftCamera\":");
            AppendSolarCameraAudit(sb, pipFactory.LeftCamera);
            sb.Append(",\"rightCamera\":");
            AppendSolarCameraAudit(sb, pipFactory.RightCamera);
        }

        private static void AppendSolarCameraAudit(StringBuilder sb, Camera camera)
        {
            if (camera == null)
            {
                sb.Append("null");
                return;
            }
            sb.Append("{\"id\":").Append(camera.GetInstanceID());
            sb.Append(",\"standaloneEnabled\":").Append(camera.enabled ? "true" : "false");
            sb.Append(",\"cullingMask\":").Append(camera.cullingMask);
            sb.Append(",\"fovDeg\":").Append(SolarSightAudit.Number(camera.fieldOfView));
            sb.Append(",\"worldY\":").Append(SolarSightAudit.Number(camera.transform.position.y));
            sb.Append(",\"targetHeightPx\":").Append(camera.targetTexture != null ? camera.targetTexture.height : 0);
            sb.Append(",\"forward\":");
            Vector3 dir = camera.transform.forward;
            SolarSightAudit.AppendDirection(sb, dir.x, dir.y, dir.z);
            sb.Append('}');
        }

        internal SextantStarId StarIdForProbe
        {
            get { return starId; }
        }

        internal int LeftFilterCount
        {
            get { return leftFilterCount; }
        }

        internal int RightFilterCount
        {
            get { return rightFilterCount; }
        }

        /// <summary>
        /// Snapshots the physical measuring Sun configured at the key press.
        /// Readiness is a source/configuration contract, not GPU/pixel acceptance.
        /// Missing source isolation does not invent a nominal native diameter.
        ///
        /// Deliberately a snapshot rather than a live query the worksheet
        /// re-reads later — see SunDiscSighting.
        /// </summary>
        internal SunDiscSighting CaptureSunDiscSighting(CelestialBody body)
        {
            if (body.IsNone)
                return SunDiscSighting.None;
            if (body.Kind != CelestialBodyKind.Sun)
                return solarOptics.PointSighting(IsOpen && Time.frameCount - solarOptics.HorizonFrame <= 1);
            bool ready = IsOpen && Time.frameCount - solarOptics.ConfiguredFrame <= 1
                && SunDiscRenderer.MeasuringDiscReady
                && SextantCelestialRenderScopePatch.IsRegistered(pipFactory.RightCamera);
            return solarOptics.Sighting(ready);
        }

        internal double ArcAngle
        {
            get { return arcAngle; }
        }

        /// <summary>Opens the device for the probe; false when CanOpen() is
        /// false (outside the live view) or the open did not stick.</summary>
        internal bool TryOpenForProbe()
        {
            if (IsOpen)
                return true;
            TryOpen();
            return IsOpen;
        }

        /// <summary>Calibration-free render session. An already ordinary-open
        /// device is rejected: its previous Solve cannot be undone or certified
        /// as never having happened. Close first, then use this explicit entry.</summary>
        internal bool TryOpenForRenderProbe()
        {
            if (IsOpen)
                return renderOnlyProbe;
            if (!PrepareOpen())
                return false;
            renderOnlyProbe = true; // gate writes BEFORE making the overlay live
            sightOnlyProbe = false;
            FinishOpen();
            return IsOpen && renderOnlyProbe;
        }

        /// <summary>Explicit calibration-preserving real-sight entry. A retained
        /// series is never cleared or adopted, and an already open device cannot
        /// change modes. I and course sampling work; O/C and a fourth I do not.</summary>
        internal bool TryOpenForSightsProbe()
        {
            if (IsOpen)
                return sightOnlyProbe;
            if (worksheet.SeriesActive || !PrepareOpen())
                return false;
            renderOnlyProbe = false;
            sightOnlyProbe = true; // restrict actions BEFORE the first live frame
            FinishOpen();
            return IsOpen && sightOnlyProbe;
        }

        internal bool RenderOnlyForProbe
        {
            get { return renderOnlyProbe; }
        }

        internal bool SightOnlyForProbe
        {
            get { return sightOnlyProbe; }
        }

        internal void CloseForProbe()
        {
            Close();
        }

        internal void SetArcForProbe(double deg)
        {
            arcAngle = deg;
            UpdateReadout(true);
        }

        internal void SetFiltersForProbe(int left, int right)
        {
            leftFilterCount = left;
            rightFilterCount = right;
            UpdateFilterLabel();
            UpdateFilterDim();
            SunDiscRenderer.Active = IsOpen;
            bloomCut.Update(IsOpen, leftFilterCount, rightFilterCount);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "{0} FILTERSIDE side=PROBE left={1} right={2}",
                LogPrefix, leftFilterCount, rightFilterCount));
        }

        internal bool TryGetPositionForProbe(out float lat, out float lon)
        {
            return positionProvider.TryGetPosition(out lat, out lon);
        }

        internal void ResetMoonDiagTimerForProbe()
        {
            gameSun.ResetMoonDiagTimer();
        }

        /// <summary>Test-only: toggles the mirrored SSMS/SSMSGlobalFog image
        /// effects on both PIP cameras. Components are matched by type NAME, so
        /// the mod keeps no compile-time dependency on the SSMS assembly. Live
        /// bisection aid for the ocular glow / black-square artifacts
        /// (SSEXTANT_PLAN §16.13). Returns the number of components touched.</summary>
        internal int SetSsmsEnabledForProbe(bool enabled)
        {
            int count = 0;
            Camera[] cameras = { pipFactory.LeftCamera, pipFactory.RightCamera };
            for (int i = 0; i < cameras.Length; i++)
            {
                if (cameras[i] == null)
                    continue;
                MonoBehaviour[] behaviours = cameras[i].GetComponents<MonoBehaviour>();
                for (int j = 0; j < behaviours.Length; j++)
                {
                    MonoBehaviour behaviour = behaviours[j];
                    if (behaviour == null)
                        continue;
                    string typeName = behaviour.GetType().Name;
                    if (typeName != "SSMS" && typeName != "SSMSGlobalFog")
                        continue;
                    behaviour.enabled = enabled;
                    count++;
                }
            }
            Debug.Log(LogPrefix + " SSMS probe " + (enabled ? "on" : "off")
                + " components=" + count);
            return count;
        }

        /// <summary>Test-only: dumps the SRP pass lists (CullingMask /
        /// Enabled / ScreenSpaceReflections per pass) of the main, interior
        /// and both PIP cameras as JSON. The Interior Camera carries 2 custom
        /// passes vs the PIP's main-cloned 1 (or default structure) — this
        /// shows what the writer-level pass difference actually is
        /// (residual-light track). Read-only; nested pass type resolved by
        /// name so no compile-time dependency beyond AdditionalCameraData.</summary>
        internal string PassDumpForProbe()
        {
            StringBuilder sb = new StringBuilder(512);
            sb.Append("{\"ok\":true,\"cameras\":{");
            DumpPasses(sb, "Main Camera");
            sb.Append(',');
            DumpPasses(sb, "Interior Camera");
            Camera[] pips = { pipFactory.LeftCamera, pipFactory.RightCamera };
            for (int i = 0; i < pips.Length; i++)
            {
                if (pips[i] == null)
                    continue;
                sb.Append(",\"pip");
                sb.Append(i);
                sb.Append("\":");
                AppendPassList(sb, pips[i].GetComponent<UBOAT.Game.Scene.Rendering.AdditionalCameraData>());
            }
            sb.Append("}}");
            return sb.ToString();
        }

        private static void DumpPasses(StringBuilder sb, string cameraName)
        {
            sb.Append('\"');
            sb.Append(cameraName);
            sb.Append("\":");
            GameObject go = GameObject.Find(cameraName);
            UBOAT.Game.Scene.Rendering.AdditionalCameraData data = null;
            if (go != null)
                data = go.GetComponent<UBOAT.Game.Scene.Rendering.AdditionalCameraData>();
            AppendPassList(sb, data);
        }

        private static void AppendPassList(StringBuilder sb, UBOAT.Game.Scene.Rendering.AdditionalCameraData data)
        {
            if (data == null)
            {
                sb.Append("null");
                return;
            }
            sb.Append('[');
            try
            {
                MemberInfo passesMember = TypeMemberCache.GetInstanceMember(
                    data.GetType(), "Passes");
                PropertyInfo passesProp = passesMember as PropertyInfo;
                Array passes = passesProp != null ? passesProp.GetValue(data, null) as Array : null;
                if (passes == null)
                {
                    sb.Append(']');
                    return;
                }
                for (int i = 0; i < passes.Length; i++)
                {
                    if (i > 0)
                        sb.Append(',');
                    object pass = passes.GetValue(i);
                    if (pass == null)
                    {
                        sb.Append("null");
                        continue;
                    }
                    Type passType = pass.GetType();
                    sb.Append("{\"mask\":");
                    sb.Append(ReadPassInt(pass, passType, "CullingMask"));
                    sb.Append(",\"enabled\":");
                    sb.Append(ReadPassBool(pass, passType, "Enabled") ? "true" : "false");
                    sb.Append(",\"ssr\":");
                    sb.Append(ReadPassBool(pass, passType, "ScreenSpaceReflections") ? "true" : "false");
                    sb.Append('}');
                }
                sb.Append(']');
            }
            catch (Exception e)
            {
                sb.Append("],\"error\":\"");
                sb.Append(e.GetType().Name);
                sb.Append("\"}");
            }
        }

        private static string ReadPassInt(object pass, Type passType, string name)
        {
            try
            {
                MemberInfo member = TypeMemberCache.GetInstanceMember(passType, name);
                if (!(member is PropertyInfo property))
                    return "null";
                object value = property.GetValue(pass, null);
                if (value is int)
                    return ((int)value).ToString(CultureInfo.InvariantCulture);
                return "null";
            }
            catch
            {
                return "null";
            }
        }

        private static bool ReadPassBool(object pass, Type passType, string name)
        {
            try
            {
                MemberInfo member = TypeMemberCache.GetInstanceMember(passType, name);
                if (!(member is PropertyInfo property))
                    return false;
                object value = property.GetValue(pass, null);
                if (value is bool)
                    return (bool)value;
                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Test-only: toggles components by type NAME on a named
        /// camera ("Main Camera", "Interior Camera", PIP cameras...).
        /// Name-based, so the mod keeps no compile-time dependency on
        /// external assemblies the MCP bridge cannot resolve (SSMS,
        /// CP_SSSSS_Main, Standard Assets AO/SSR, TOD). Bisection aid for
        /// the residual tint (SEXTANT_PLAN step 6): which main/interior-path
        /// effect carries the eyes' warmth. Returns -1 when the camera is
        /// not found, else the number of components touched.</summary>
        internal int SetComponentEnabledForProbe(string cameraName, string typeName, bool enabled)
        {
            if (string.IsNullOrEmpty(cameraName) || string.IsNullOrEmpty(typeName))
                return -1;
            GameObject target = GameObject.Find(cameraName);
            if (target == null)
                return -1;
            int count = 0;
            MonoBehaviour[] behaviours = target.GetComponents<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour == null)
                    continue;
                Type type = behaviour.GetType();
                if (type.Name != typeName && type.FullName != typeName)
                    continue;
                behaviour.enabled = enabled;
                count++;
            }
            Debug.Log(LogPrefix + " COMPONENT probe camera='" + cameraName
                + "' type='" + typeName + "' " + (enabled ? "on" : "off")
                + " components=" + count);
            return count;
        }

        /// <summary>Test-only numeric readback of both PIP render targets
        /// (channel means 0-255): distinguishes a camera-side tint (the RT
        /// itself is already blue) from a display-side one (RT neutral, the
        /// screen blue). Uses the calibrated path (§16.18): Blit into an 8x8
        /// RT, then ReadPixels exactly 8x8 (a direct large-region ReadPixels
        /// returns black on this Unity build).</summary>
        internal string RtMeanForProbe()
        {
            int lr, lg, lb, rr, rg, rb;
            bool leftOk = TryReadRtMean(pipFactory.LeftRt, out lr, out lg, out lb);
            bool rightOk = TryReadRtMean(pipFactory.RightRt, out rr, out rg, out rb);
            if (!leftOk && !rightOk)
                return "{\"ok\":false,\"error\":\"no-rt\"}";
            return "{\"ok\":true,\"left\":[" + lr + "," + lg + "," + lb
                + "],\"right\":[" + rr + "," + rg + "," + rb + "]}";
        }

        private static bool TryReadRtMean(RenderTexture source, out int r, out int g, out int b)
        {
            r = 0;
            g = 0;
            b = 0;
            if (source == null)
                return false;
            RenderTexture temp = null;
            Texture2D tex = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                temp = RenderTexture.GetTemporary(8, 8, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(source, temp);
                RenderTexture.active = temp;
                tex = new Texture2D(8, 8, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, 8, 8), 0, 0, false);
                Color32[] pixels = tex.GetPixels32();
                if (pixels == null || pixels.Length == 0)
                    return false;
                long sr = 0;
                long sg = 0;
                long sb = 0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    sr += pixels[i].r;
                    sg += pixels[i].g;
                    sb += pixels[i].b;
                }
                r = (int)(sr / pixels.Length);
                g = (int)(sg / pixels.Length);
                b = (int)(sb / pixels.Length);
                return true;
            }
            catch (Exception e)
            {
                if (WarnOnce.ShouldLog("SextantController.RtMeanRead"))
                    Debug.LogWarning(LogPrefix + " RT mean readback failed: " + e.Message);
                return false;
            }
            finally
            {
                RenderTexture.active = previous;
                if (temp != null)
                    RenderTexture.ReleaseTemporary(temp);
                if (tex != null)
                    UnityEngine.Object.Destroy(tex);
            }
        }
    }
}
