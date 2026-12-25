using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Debug oscilloscope overlay for the T3PLLa38 radio station.
    /// Hidden by default; toggle with Ctrl+Shift+F8 or PlayerPrefs `RadioNav.Oscilloscope=1`.
    ///
    /// Renders live audio tapped lock-free from SonneController.OnAudioFilterRead
    /// (plus T3BroadcastAudioBridge output on the main thread) onto a dark-navy
    /// +20 / 0 / -20 dBm coordinate grid with rising-edge zero-crossing trigger,
    /// adjustable timebase, vertical gain, source selector, and hold mode.
    /// </summary>
    public sealed class RadioOscilloscopeOverlay : MonoBehaviour
    {
        private const int PlotWidth = RadioOscilloscopeRenderer.DefaultWidth;
        private const int PlotHeight = RadioOscilloscopeRenderer.DefaultHeight;
        private const float WindowWidth = 640f;
        private const float WindowHeight = 332f;
        private const float HeaderHeight = 28f;
        private const float FooterHeight = 28f;
        private const float AxisLabelWidth = 72f;
        private const float RedrawIntervalSec = 1f / 30f;

        private static readonly float[] TimebaseMsPerDiv =
        {
            0.5f, 1.0f, 2.0f, 5.0f, 10.0f, 20.0f, 50.0f
        };

        private static readonly float[] GainSteps = { 1f, 2f, 4f, 8f, 16f };

        private static readonly Color FrameColor = new Color(0.035f, 0.086f, 0.145f, 0.96f);
        private static readonly Color BorderColor = new Color(0.14f, 0.28f, 0.42f, 0.95f);
        private static readonly Color BarColor = new Color(0.028f, 0.070f, 0.118f, 0.98f);
        private static readonly Color ButtonColor = new Color(0.075f, 0.165f, 0.255f, 1f);
        private static readonly Color LabelColor = new Color(0.55f, 0.67f, 0.78f, 1f);
        private static readonly Color HeaderTextColor = new Color(0.76f, 0.88f, 0.97f, 1f);
        private static readonly Color MetricsTextColor = new Color(0.45f, 0.78f, 0.96f, 1f);

        private SonneController owner;
        private RadioOscilloscopeBuffer tapBuffer;
        private RadioOscilloscopeRenderer scopeRenderer;
        private Texture2D scopeTexture;
        private float[] scratchDsp;
        private float[] scratchBroadcast;
        private float[] scratchMix;
        private float[] frozenSamples;
        private int frozenCount;

        private GameObject canvasRoot;
        private Canvas overlayCanvas;
        private RectTransform windowRect;
        private RawImage plotImage;
        private Text headerLeftText;
        private Text headerRightText;
        private Text timebaseButtonText;
        private Text triggerButtonText;
        private Text sourceButtonText;
        private Text gainButtonText;
        private Font cachedFont;

        private bool isOpen;
        private bool lastPrefsState;
        private int timebaseIndex = 2; // 2 ms/div -> 20 ms across screen (8-16 cycles at 400-800 Hz)
        private int gainIndex; // x1 (full scale +-1.0 = +-20 dBm)
        private OscilloscopeTriggerMode triggerMode = OscilloscopeTriggerMode.Auto;
        private OscilloscopeSourceMode sourceMode = OscilloscopeSourceMode.Mix;
        private float redrawTimer;

        public static RadioOscilloscopeOverlay CreateFor(SonneController controller, RadioOscilloscopeBuffer buffer)
        {
            if (controller == null || buffer == null)
                return null;
            GameObject host = new GameObject("RadioNav_Oscilloscope");
            host.transform.SetParent(controller.transform, false);
            RadioOscilloscopeOverlay overlay = host.AddComponent<RadioOscilloscopeOverlay>();
            overlay.Initialize(controller, buffer);
            return overlay;
        }

        public bool IsOpen
        {
            get { return isOpen; }
        }

        private void Initialize(SonneController controller, RadioOscilloscopeBuffer buffer)
        {
            owner = controller;
            tapBuffer = buffer;
            lastPrefsState = RadioNavDiagnostics.IsEnabledCached(RadioNavDiagnostics.OscilloscopeKey, false);
            if (lastPrefsState)
                SetOpen(true);
        }

        internal void Update()
        {
            if (owner == null || tapBuffer == null)
                return;

            PollPreferenceEdge();
            PollHotkeys();

            if (!isOpen)
                return;

            redrawTimer += Time.unscaledDeltaTime;
            if (redrawTimer < RedrawIntervalSec)
                return;
            redrawTimer = 0f;

            RefreshScopeFrame();
        }

        internal void OnDestroy()
        {
            if (tapBuffer != null)
                tapBuffer.Active = false;
            if (scopeTexture != null)
                Destroy(scopeTexture);
            if (canvasRoot != null)
                Destroy(canvasRoot);
        }

        public void SetOpen(bool open)
        {
            if (isOpen == open)
                return;

            isOpen = open;
            if (tapBuffer != null)
                tapBuffer.Active = open;

            if (open)
            {
                EnsureUiBuilt();
                if (canvasRoot.IsNotNull())
                    canvasRoot.SetActive(true);
                redrawTimer = RedrawIntervalSec;
                RefreshButtonLabels();
            }
            else if (canvasRoot.IsNotNull())
            {
                canvasRoot.SetActive(false);
            }
        }

        private void PollPreferenceEdge()
        {
            bool prefNow = RadioNavDiagnostics.IsEnabledCached(RadioNavDiagnostics.OscilloscopeKey, false);
            if (prefNow == lastPrefsState)
                return;
            lastPrefsState = prefNow;
            SetOpen(prefNow);
        }

        private void PollHotkeys()
        {
            // Developer tool: Ctrl+Shift so it never collides with gameplay Shift+F8 (Enigma training).
            bool diagnostics = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));
            if (diagnostics && Input.GetKeyDown(KeyCode.F8))
            {
                if (isOpen || RadioNavDiagnostics.IsDebugToolsEnabled())
                    SetOpen(!isOpen);
                return;
            }

            if (!isOpen)
                return;

            PollOpenScopeHotkeys(diagnostics);
        }

        private void PollOpenScopeHotkeys(bool diagnostics)
        {
            if (diagnostics && Input.GetKeyDown(KeyCode.F9))
                CycleTriggerMode();
            else if (diagnostics && Input.GetKeyDown(KeyCode.F10))
                CycleSourceMode();
            else if (Input.GetKeyDown(KeyCode.LeftBracket) || Input.GetKeyDown(KeyCode.KeypadMinus))
                StepTimebase(-1);
            else if (Input.GetKeyDown(KeyCode.RightBracket) || Input.GetKeyDown(KeyCode.KeypadPlus))
                StepTimebase(1);
        }

        private void EnsureUiBuilt()
        {
            if (canvasRoot != null)
                return;

            scopeRenderer = new RadioOscilloscopeRenderer(PlotWidth, PlotHeight);
            scopeTexture = new Texture2D(PlotWidth, PlotHeight, TextureFormat.RGBA32, false);
            scopeTexture.name = "RadioNavOscilloscopeTex";
            scopeTexture.hideFlags = HideFlags.DontSave;
            scopeTexture.filterMode = FilterMode.Bilinear;
            scopeTexture.wrapMode = TextureWrapMode.Clamp;

            scratchDsp = new float[RadioOscilloscopeBuffer.Capacity];
            scratchBroadcast = new float[4096];
            scratchMix = new float[RadioOscilloscopeBuffer.Capacity];
            frozenSamples = new float[RadioOscilloscopeBuffer.Capacity];

            BuildCanvasHierarchy();
        }

        private void BuildCanvasHierarchy()
        {
            // Keep canvas at scene root (not nested under SonneController's UI panel)
            // so ScreenSpaceOverlay anchors and CanvasScaler map directly to screen space.
            canvasRoot = new GameObject("RadioNav_OscilloscopeCanvas");
            Canvas canvas = canvasRoot.AddComponent<Canvas>();
            overlayCanvas = canvas;
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1800;

            CanvasScaler scaler = canvasRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasRoot.AddComponent<GraphicRaycaster>();

            GameObject borderGo = CreatePanel(canvasRoot.transform, "ScopeBorder", BorderColor);
            windowRect = borderGo.GetComponent<RectTransform>();
            windowRect.anchorMin = new Vector2(1f, 1f);
            windowRect.anchorMax = new Vector2(1f, 1f);
            windowRect.pivot = new Vector2(1f, 1f);
            windowRect.sizeDelta = new Vector2(WindowWidth, WindowHeight);
            windowRect.anchoredPosition = new Vector2(-24f, -84f);

            GameObject bodyGo = CreatePanel(borderGo.transform, "ScopeBody", FrameColor);
            StretchWithPadding(bodyGo.GetComponent<RectTransform>(), 1f, 1f, 1f, 1f);

            BuildHeaderBar(bodyGo.transform);
            BuildPlotSection(bodyGo.transform);
            BuildFooterBar(bodyGo.transform);
        }

        private void BuildHeaderBar(Transform parent)
        {
            GameObject headerGo = CreatePanel(parent, "HeaderBar", BarColor);
            RectTransform rt = headerGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, HeaderHeight);
            rt.anchoredPosition = Vector2.zero;

            ScopeDragHandle drag = headerGo.AddComponent<ScopeDragHandle>();
            drag.Target = windowRect;
            drag.RootCanvas = overlayCanvas;

            headerLeftText = CreateText(headerGo.transform, "HeaderLeft", "T3PLLä38 OSCILLOSCOPE", 12, HeaderTextColor, TextAnchor.MiddleLeft);
            StretchWithPadding(headerLeftText.rectTransform, 10f, 220f, 0f, 0f);

            headerRightText = CreateText(headerGo.transform, "HeaderRight", "Pk -60.0 dBm", 12, MetricsTextColor, TextAnchor.MiddleRight);
            StretchWithPadding(headerRightText.rectTransform, 260f, 10f, 0f, 0f);
        }

        private void BuildPlotSection(Transform parent)
        {
            GameObject plotRow = new GameObject("PlotSection", typeof(RectTransform));
            plotRow.transform.SetParent(parent, false);
            RectTransform rowRt = plotRow.GetComponent<RectTransform>();
            StretchWithPadding(rowRt, 6f, 8f, FooterHeight + 6f, HeaderHeight + 6f);

            // Left dBm scale labels aligned exactly to the grid's +20, 0, -20 lines
            GameObject axisCol = new GameObject("AxisLabels", typeof(RectTransform));
            axisCol.transform.SetParent(plotRow.transform, false);
            RectTransform axisRt = axisCol.GetComponent<RectTransform>();
            axisRt.anchorMin = new Vector2(0f, 0f);
            axisRt.anchorMax = new Vector2(0f, 1f);
            axisRt.pivot = new Vector2(0f, 0.5f);
            axisRt.sizeDelta = new Vector2(AxisLabelWidth, 0f);
            axisRt.anchoredPosition = Vector2.zero;

            CreateAlignedAxisLabel(axisCol.transform, "LabelPlus20", "+20 dBm", RadioOscilloscopeRenderer.ValueToNormalizedY(1f));
            CreateAlignedAxisLabel(axisCol.transform, "LabelZero", "0 dBm", RadioOscilloscopeRenderer.ValueToNormalizedY(0f));
            CreateAlignedAxisLabel(axisCol.transform, "LabelMinus20", "-20 dBm", RadioOscilloscopeRenderer.ValueToNormalizedY(-1f));

            // Waveform RawImage canvas
            GameObject imageGo = new GameObject("PlotImage", typeof(RectTransform), typeof(RawImage));
            imageGo.transform.SetParent(plotRow.transform, false);
            RectTransform imgRt = imageGo.GetComponent<RectTransform>();
            StretchWithPadding(imgRt, AxisLabelWidth + 4f, 0f, 0f, 0f);

            plotImage = imageGo.GetComponent<RawImage>();
            plotImage.texture = scopeTexture;
            plotImage.raycastTarget = false;
        }

        private void BuildFooterBar(Transform parent)
        {
            GameObject footerGo = CreatePanel(parent, "FooterBar", BarColor);
            RectTransform rt = footerGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(0f, FooterHeight);
            rt.anchoredPosition = Vector2.zero;

            HorizontalLayoutGroup hlg = footerGo.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(8, 8, 3, 3);
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = false;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            sourceButtonText = CreateMiniButton(footerGo.transform, "BtnSource", "SRC: MIX", 86f, CycleSourceMode);
            triggerButtonText = CreateMiniButton(footerGo.transform, "BtnTrig", "TRIG: AUTO", 92f, CycleTriggerMode);
            CreateMiniButton(footerGo.transform, "BtnTbMinus", "-", 24f, delegate { StepTimebase(-1); });
            timebaseButtonText = CreateMiniButton(footerGo.transform, "BtnTbVal", "2 ms/div", 78f, delegate { StepTimebase(1); });
            CreateMiniButton(footerGo.transform, "BtnTbPlus", "+", 24f, delegate { StepTimebase(1); });
            gainButtonText = CreateMiniButton(footerGo.transform, "BtnGain", "GAIN ×1", 74f, CycleGain);

            Text hint = CreateText(footerGo.transform, "HotkeyHint", "Ctrl+Shift+F8/F9/F10 · [/]", 11, LabelColor, TextAnchor.MiddleRight);
            hint.rectTransform.sizeDelta = new Vector2(180f, 20f);

            CreateMiniButton(footerGo.transform, "BtnClose", "×", 24f, delegate { SetOpen(false); });
        }

        private void RefreshScopeFrame()
        {
            int sampleRate = AudioSynthesisEngine.DeviceSampleRate;
            float msPerDiv = TimebaseMsPerDiv[timebaseIndex];
            float totalSec = (msPerDiv * RadioOscilloscopeRenderer.VerticalDivisions) * 0.001f;
            int windowSamples = Math.Max(64, Math.Min(RadioOscilloscopeBuffer.Capacity / 2, (int)Math.Round(sampleRate * totalSec)));

            float[] displayBuffer;
            int startIndex;
            int count;
            bool triggerLocked;

            if (triggerMode == OscilloscopeTriggerMode.Hold && frozenCount > 1)
            {
                displayBuffer = frozenSamples;
                startIndex = 0;
                count = frozenCount;
                triggerLocked = true;
            }
            else
            {
                AcquireSamples(windowSamples, out displayBuffer, out startIndex, out count, out triggerLocked);
                if (count > 0 && count <= frozenSamples.Length)
                {
                    Array.Copy(displayBuffer, startIndex, frozenSamples, 0, count);
                    frozenCount = count;
                }
            }

            float gain = GainSteps[gainIndex];
            scopeRenderer.RenderWaveform(displayBuffer, startIndex, count, gain);
            scopeTexture.LoadRawTextureData(scopeRenderer.FrameBuffer);
            scopeTexture.Apply(false, false);

            OscilloscopeMetrics metrics = RadioOscilloscopeBuffer.Measure(displayBuffer, startIndex, count, triggerLocked);
            UpdateTelemetryText(metrics);
        }

        private void AcquireSamples(
            int windowSamples,
            out float[] buffer,
            out int startIndex,
            out int count,
            out bool triggerLocked)
        {
            if (sourceMode == OscilloscopeSourceMode.CalibrationWave)
            {
                int calCount = Math.Min(PlotWidth, scratchMix.Length);
                RadioOscilloscopeBuffer.FillCalibrationWave(scratchMix, calCount);
                buffer = scratchMix;
                startIndex = 0;
                count = calCount;
                triggerLocked = true;
                return;
            }

            int captureCount = Math.Min(RadioOscilloscopeBuffer.Capacity, windowSamples * 2);
            int copied = CopySourceSamples(captureCount, out buffer);

            startIndex = copied > windowSamples ? copied - windowSamples : 0;
            count = Math.Min(copied, windowSamples);
            triggerLocked = false;

            if (triggerMode == OscilloscopeTriggerMode.Auto && copied >= windowSamples)
            {
                int trig = RadioOscilloscopeBuffer.FindRisingTrigger(buffer, copied, windowSamples);
                if (trig >= 0)
                {
                    startIndex = trig;
                    triggerLocked = true;
                }
            }
        }

        private int CopySourceSamples(int captureCount, out float[] buffer)
        {
            if (sourceMode == OscilloscopeSourceMode.DspOnly)
            {
                buffer = scratchDsp;
                return tapBuffer.CopyRecent(scratchDsp, captureCount);
            }

            T3BroadcastAudioBridge bridge = owner.BroadcastBridge;
            bool hasBroadcast = bridge.IsNotNull() && bridge.TryCopyOutputData(scratchBroadcast);

            if (sourceMode == OscilloscopeSourceMode.BroadcastOnly)
            {
                if (!hasBroadcast)
                {
                    Array.Clear(scratchBroadcast, 0, scratchBroadcast.Length);
                }
                buffer = scratchBroadcast;
                return Math.Min(captureCount, scratchBroadcast.Length);
            }

            // Mix mode: combine DSP ring buffer tail with live broadcast output tail
            int copied = tapBuffer.CopyRecent(scratchDsp, captureCount);
            Array.Copy(scratchDsp, 0, scratchMix, 0, copied);
            if (hasBroadcast && copied > 0)
            {
                int bLen = scratchBroadcast.Length;
                int overlap = Math.Min(copied, bLen);
                int mixOffset = copied - overlap;
                int bOffset = bLen - overlap;
                for (int i = 0; i < overlap; i++)
                    scratchMix[mixOffset + i] += scratchBroadcast[bOffset + i];
            }

            buffer = scratchMix;
            return copied;
        }

        private void UpdateTelemetryText(OscilloscopeMetrics metrics)
        {
            if (headerLeftText == null || headerRightText == null)
                return;

            string stationText = ResolveStationSummary();
            string powerText = RadioPowerBus.IsRadioOn ? "EIN" : "AUS";
            headerLeftText.text = string.Format(
                CultureInfo.InvariantCulture,
                "T3PLLä38 · {0} · Z{1} · {2} · {3}",
                DialConfig.FormatFrequency(owner.CurrentFrequencyKHz, owner.CurrentZoneIndex),
                owner.CurrentZoneIndex + 1,
                stationText,
                powerText);

            string trigBadge = FormatTriggerBadge(triggerMode, metrics.TriggerLocked);
            headerRightText.text = string.Format(
                CultureInfo.InvariantCulture,
                "Pk {0:+0.0;-0.0;0.0} dBm · RMS {1:+0.0;-0.0;0.0} · {2}",
                metrics.PeakDbm,
                metrics.RmsDbm,
                trigBadge);
        }

        private string ResolveStationSummary()
        {
            string quiet = GameText.Pick(GameLanguageResolver.GetCurrentLanguage(), "Эфир", "Äther", "Static");
            StationManager mgr = owner.StationManager;
            if (mgr == null)
                return quiet;
            int dom = mgr.DominantStationIndex;
            if (dom < 0 || dom >= BeaconData.Stations.Length)
                return quiet;
            StationState st = mgr.Stations[dom];
            if (st.Gain < 0.01f)
                return quiet;
            BeaconStation beacon = BeaconData.Stations[dom];
            return string.Format(CultureInfo.InvariantCulture, "{0} ({1:F0}%)", beacon.Name, st.Gain * 100f);
        }

        private void CycleTriggerMode()
        {
            int next = ((int)triggerMode + 1) % 3;
            triggerMode = (OscilloscopeTriggerMode)next;
            RefreshButtonLabels();
        }

        private void CycleSourceMode()
        {
            int next = ((int)sourceMode + 1) % 4;
            sourceMode = (OscilloscopeSourceMode)next;
            RefreshButtonLabels();
        }

        private void StepTimebase(int delta)
        {
            int next = timebaseIndex + delta;
            if (next < 0) next = 0;
            if (next >= TimebaseMsPerDiv.Length) next = TimebaseMsPerDiv.Length - 1;
            timebaseIndex = next;
            RefreshButtonLabels();
        }

        private void CycleGain()
        {
            gainIndex = (gainIndex + 1) % GainSteps.Length;
            RefreshButtonLabels();
        }

        private void RefreshButtonLabels()
        {
            if (timebaseButtonText != null)
            {
                float ms = TimebaseMsPerDiv[timebaseIndex];
                timebaseButtonText.text = ms < 1f
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} ms/div", ms)
                    : string.Format(CultureInfo.InvariantCulture, "{0:0} ms/div", ms);
            }

            if (triggerButtonText != null)
                triggerButtonText.text = "TRIG: " + FormatTriggerModeLabel(triggerMode);

            if (sourceButtonText != null)
                sourceButtonText.text = "SRC: " + FormatSourceModeLabel(sourceMode);

            if (gainButtonText != null)
            {
                gainButtonText.text = string.Format(CultureInfo.InvariantCulture, "GAIN ×{0:0}", GainSteps[gainIndex]);
            }
        }

        private void CreateAlignedAxisLabel(Transform parent, string name, string caption, float normalizedY)
        {
            Text txt = CreateText(parent, name, caption, 13, LabelColor, TextAnchor.MiddleRight);
            RectTransform rt = txt.rectTransform;
            rt.anchorMin = new Vector2(0f, normalizedY);
            rt.anchorMax = new Vector2(1f, normalizedY);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(0f, 20f);
            rt.anchoredPosition = Vector2.zero;
        }

        private Text CreateMiniButton(Transform parent, string name, string caption, float widthPx, Action onClick)
        {
            GameObject go = CreatePanel(parent, name, ButtonColor);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(widthPx, 20f);

            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = go.GetComponent<Image>();
            btn.onClick.AddListener(delegate { onClick(); });

            Text txt = CreateText(go.transform, "Label", caption, 11, HeaderTextColor, TextAnchor.MiddleCenter);
            StretchWithPadding(txt.rectTransform, 2f, 2f, 0f, 0f);
            return txt;
        }

        private static GameObject CreatePanel(Transform parent, string name, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.color = color;
            return go;
        }

        private Text CreateText(Transform parent, string name, string caption, int fontSize, Color color, TextAnchor align)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            Text txt = go.GetComponent<Text>();
            txt.font = ResolveFont();
            txt.fontSize = fontSize;
            txt.color = color;
            txt.alignment = align;
            txt.text = caption;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.raycastTarget = false;
            return txt;
        }

        private Font ResolveFont()
        {
            if (cachedFont.IsNotNull())
                return cachedFont;
            cachedFont = Font.CreateDynamicFontFromOSFont("Consolas", 13);
            if (cachedFont.IsNull())
                cachedFont = Font.CreateDynamicFontFromOSFont("Arial", 13);
            if (cachedFont.IsNull())
                cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return cachedFont;
        }

        private static string FormatTriggerBadge(OscilloscopeTriggerMode mode, bool locked)
        {
            if (mode == OscilloscopeTriggerMode.Hold)
                return "HOLD";
            return locked ? "LOCK" : "FREE";
        }

        private static string FormatTriggerModeLabel(OscilloscopeTriggerMode mode)
        {
            switch (mode)
            {
                case OscilloscopeTriggerMode.Auto: return "AUTO";
                case OscilloscopeTriggerMode.FreeRun: return "FREE";
                default: return "HOLD";
            }
        }

        private static string FormatSourceModeLabel(OscilloscopeSourceMode mode)
        {
            switch (mode)
            {
                case OscilloscopeSourceMode.Mix: return "MIX";
                case OscilloscopeSourceMode.DspOnly: return "DSP";
                case OscilloscopeSourceMode.BroadcastOnly: return "BCAST";
                default: return "TEST";
            }
        }

        private static void StretchWithPadding(RectTransform rt, float left, float right, float bottom, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private sealed class ScopeDragHandle : MonoBehaviour, IDragHandler
        {
            public RectTransform Target;
            public Canvas RootCanvas;

            public void OnDrag(PointerEventData eventData)
            {
                if (Target.IsNull())
                    return;
                float scale = 1f;
                if (RootCanvas.IsNotNull() && RootCanvas.scaleFactor > 0.01f)
                    scale = RootCanvas.scaleFactor;
                Target.anchoredPosition += eventData.delta / scale;
            }
        }
    }
}
