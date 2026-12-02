using System;
using System.Reflection;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Read-write test probe for external agents (MCP bridge): 3D T3PLLa38
    /// tuning state, decoded text and per-station diagnostics as JSON, plus
    /// cursor angle / band / power setters. Pull model, main thread.
    /// </summary>
    public static class RadioNavProbe
    {
        public static string Snapshot()
        {
            try
            {
                T3PLLa38Rig rig = T3PLLa38Rig.Instance;
                SonneController controller = SonneController.Instance;
                if (rig == null && controller == null)
                    return BuildUnloadedSnapshot();

                float cursorAngle = rig != null ? rig.CurrentCursorPanelAngle : 0f;
                float lastFreq = ResolveFrequency(controller, rig);
                int lastZone = ResolveZone(controller, rig);

                if (controller == null || controller.StationManager == null)
                    return BuildNoManagerSnapshot(cursorAngle, lastFreq, lastZone);

                return BuildActiveSnapshot(rig, controller, cursorAngle, lastFreq, lastZone);
            }
            catch (Exception ex)
            {
                return "{\"loaded\":false,\"error\":\"" + RadioNavProbeJson.Escape(ex.GetType().Name) + "\"}";
            }
        }

        private static string BuildUnloadedSnapshot()
        {
            int rigs = 0;
            try { rigs = Resources.FindObjectsOfTypeAll<T3PLLa38Rig>().Length; }
            catch (Exception ex)
            {
                if (WarnOnce.ShouldLog("RadioNavProbe.HandlerComponentScan"))
                    Debug.LogWarning("[RadioNav][Probe] rig component scan failed: " + ex.GetType().Name);
            }
            int copies = 0;
            string selfName = typeof(RadioNavProbe).Assembly.GetName().Name;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(a.GetName().Name, selfName, StringComparison.OrdinalIgnoreCase))
                    copies++;
            }
            return "{\"loaded\":false,\"handlerComponents\":" + rigs + ",\"asmCopies\":" + copies + "}";
        }

        private static float ResolveFrequency(SonneController controller, T3PLLa38Rig rig)
        {
            if (controller != null)
                return controller.CurrentFrequencyKHz;
            return rig != null ? rig.CurrentFrequencyKHz : -1f;
        }

        private static int ResolveZone(SonneController controller, T3PLLa38Rig rig)
        {
            if (controller != null)
                return controller.CurrentZoneIndex;
            return rig != null ? rig.BandIndex : -1;
        }

        private static string BuildNoManagerSnapshot(float cursorAngle, float lastFreq, int lastZone)
        {
            return RadioNavProbeJson.Build(
                false, cursorAngle,
                lastFreq, lastZone,
                false, 0f, 0f, -1, null, null,
                RadioPowerBus.IsRadioOn, 0, -1, false,
                false, -1, MorseKeyer.CallsignFlaggedElements,
                SignalDecoder.CallsignSeenTotal, SignalDecoder.CallsignSeenProcessed,
                SignalDecoder.ClearCount, SignalDecoder.FirstClearStack,
                SignalTranscript.DecodeAttempts, SignalTranscript.DecodeSuccess,
                SignalTranscript.LastBufferLen, SignalTranscript.LastExpectedLen);
        }

        private static string BuildActiveSnapshot(
            T3PLLa38Rig rig,
            SonneController controller,
            float cursorAngle,
            float lastFreq,
            int lastZone)
        {
            StationManager manager = controller.StationManager;
            bool hasPos = manager.HasPosition;
            StationDiagnostics[] diags = CollectDiagnostics(manager);
            int csElemCount;
            bool keyerActive;
            bool keyerHasSequence;
            int keyerElementIndex;
            ReadDominantKeyerState(
                manager,
                out csElemCount,
                out keyerActive,
                out keyerHasSequence,
                out keyerElementIndex);
            bool powerOn = false;
            if (rig != null)
                powerOn = rig.PowerOn;

            return RadioNavProbeJson.Build(
                powerOn, cursorAngle,
                lastFreq, lastZone,
                hasPos, hasPos ? manager.PlayerLatitude : 0f,
                hasPos ? manager.PlayerLongitude : 0f,
                manager.DominantStationIndex, diags,
                controller.GetDecodedText(),
                RadioPowerBus.IsRadioOn,
                controller.DecoderCallsignChars(),
                csElemCount, keyerActive, keyerHasSequence, keyerElementIndex,
                MorseKeyer.CallsignFlaggedElements,
                SignalDecoder.CallsignSeenTotal, SignalDecoder.CallsignSeenProcessed,
                SignalDecoder.ClearCount, SignalDecoder.FirstClearStack,
                SignalTranscript.DecodeAttempts, SignalTranscript.DecodeSuccess,
                SignalTranscript.LastBufferLen, SignalTranscript.LastExpectedLen);
        }

        private static void ReadDominantKeyerState(
            StationManager manager,
            out int csElemCount,
            out bool keyerActive,
            out bool keyerHasSequence,
            out int keyerElementIndex)
        {
            csElemCount = -1;
            keyerActive = false;
            keyerHasSequence = false;
            keyerElementIndex = -1;
            if (manager.DominantStationIndex < 0 || manager.DominantStationIndex >= manager.StationCount)
                return;

            csElemCount = manager.Schedulers[manager.DominantStationIndex].CallsignElementCount;
            MorseKeyer dominantKeyer = manager.Keyers[manager.DominantStationIndex];
            keyerActive = dominantKeyer.IsActive;
            keyerHasSequence = dominantKeyer.HasSequence;
            keyerElementIndex = dominantKeyer.ElementIndex;
        }

        public static string SetAngle(float angleDeg)
        {
            try
            {
                if (float.IsNaN(angleDeg) || float.IsInfinity(angleDeg))
                    return "{\"ok\":false,\"error\":\"bad-angle\"}";
                T3PLLa38Rig rig = T3PLLa38Rig.Instance;
                if (rig == null)
                    return "{\"ok\":false,\"error\":\"no-rig\"}";
                rig.SetCursorPanelAngleForProbe(angleDeg);
                return "{\"ok\":true,\"angleDeg\":" + RadioNavProbeJson.Float(angleDeg) + "}";
            }
            catch (Exception ex)
            {
                return "{\"ok\":false,\"error\":\"" + RadioNavProbeJson.Escape(ex.GetType().Name) + "\"}";
            }
        }

        public static string SetZone(int zoneIndex)
        {
            try
            {
                T3PLLa38Rig rig = T3PLLa38Rig.Instance;
                if (rig == null)
                    return "{\"ok\":false,\"error\":\"no-rig\"}";
                rig.SetBandForProbe(zoneIndex);
                return "{\"ok\":true,\"zone\":" + zoneIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";
            }
            catch (Exception ex)
            {
                return "{\"ok\":false,\"error\":\"" + RadioNavProbeJson.Escape(ex.GetType().Name) + "\"}";
            }
        }

        public static string SetRadio(bool on)
        {
            try
            {
                T3PLLa38Rig rig = T3PLLa38Rig.Instance;
                if (rig == null)
                    return "{\"ok\":false,\"error\":\"no-rig\"}";
                rig.SetPowerForProbe(on);
                return "{\"ok\":true,\"radio\":" + (on ? "true" : "false") + "}";
            }
            catch (Exception ex)
            {
                return "{\"ok\":false,\"error\":\"" + RadioNavProbeJson.Escape(ex.GetType().Name) + "\"}";
            }
        }

        public static string SetVisible(bool visible)
        {
            return "{\"ok\":false,\"requested\":" + (visible ? "true" : "false") + ",\"error\":\"2d-panel-removed\"}";
        }

        private static StationDiagnostics[] CollectDiagnostics(StationManager manager)
        {
            int count = manager.StationCount;
            StationDiagnostics[] diags = new StationDiagnostics[count];
            for (int i = 0; i < count; i++)
            {
                try
                {
                    diags[i] = manager.GetStationDiagnostics(i);
                }
                catch (Exception)
                {
                    diags[i] = default(StationDiagnostics);
                }
            }
            return diags;
        }
    }
}
