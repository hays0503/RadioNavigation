using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UBOAT.Mods.RadioNavigation
{
    internal enum NotepadAnimKind
    {
        Idle = 0,
        FlipForward = 1,
        FlipBackward = 2,
        TearOut = 3
    }

    internal enum NotepadHandMode
    {
        OnDesk = 0,
        RaisingToHands = 1,
        InHands = 2,
        ReturningToDesk = 3
    }

    internal enum NotepadStopReason
    {
        None = 0,
        UserRequested = 1,
        FrequencyChanged = 2,
        BandChanged = 3,
        PowerOff = 4,
        PageTorn = 5,
        PageFlipped = 6,
        PadFull = 7
    }

    /// <summary>
    /// Single sheet inside the radio room Morse notepad: holds session header,
    /// ruled lines of recorded Morse symbols, dot/dash counters, and cursor position.
    /// Pure C# 7.0, zero UnityEngine dependencies.
    /// </summary>
    internal sealed class NotepadPage
    {
        internal const int MaxColsPerLine = 26;
        internal const int MaxLinesPerPage = 14;
        internal const int MaxHeaderLength = 38;
        internal const int MaxDecodedLength = 34;

        private readonly List<string> lines = new List<string>(MaxLinesPerPage);

        internal NotepadPage(int id)
        {
            Id = id;
        }

        internal int Id { get; private set; }
        internal string HeaderLine { get; private set; }
        internal string DecodedHint { get; private set; }
        internal int DotCount { get; private set; }
        internal int DashCount { get; private set; }
        internal int LongDashCount { get; private set; }
        internal IReadOnlyList<string> Lines { get { return lines; } }

        internal bool IsEmpty
        {
            get { return string.IsNullOrEmpty(HeaderLine) && lines.Count == 0; }
        }

        internal bool HasRecordedContent
        {
            get { return lines.Count > 0; }
        }

        internal bool IsFull
        {
            get
            {
                return lines.Count >= MaxLinesPerPage
                    && lines[lines.Count - 1].Length >= MaxColsPerLine;
            }
        }

        internal int CursorLineIndex
        {
            get { return lines.Count > 0 ? lines.Count - 1 : 0; }
        }

        internal int CursorColumnIndex
        {
            get { return lines.Count > 0 ? lines[lines.Count - 1].Length : 0; }
        }

        internal void StampHeader(string header)
        {
            string clean = NormalizeText(header, MaxHeaderLength);
            if (string.IsNullOrEmpty(HeaderLine) || !HasRecordedContent)
            {
                HeaderLine = clean;
                DecodedHint = null;
                return;
            }

            if (string.IsNullOrEmpty(clean))
                return;

            if (lines.Count > 0 && lines.Count < MaxLinesPerPage && lines[lines.Count - 1].Length > 0)
                lines.Add(string.Empty);
        }

        internal void SetDecodedHint(string hint)
        {
            string clean = NormalizeText(hint, MaxDecodedLength);
            if (!string.IsNullOrEmpty(clean))
                DecodedHint = clean;
        }

        internal static string NormalizeText(string text, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            string trimmed = text.Trim().Replace('\r', ' ').Replace('\n', ' ');
            if (trimmed.Length > maxLen)
                return trimmed.Substring(0, maxLen);
            return trimmed;
        }

        internal bool TryAppendSymbol(char symbol)
        {
            if (symbol == '\n')
                return TryStartNewLine();

            if (symbol == ' ' && IsCursorAtLineStart())
                return true;

            if (lines.Count == 0)
                lines.Add(string.Empty);

            string last = lines[lines.Count - 1];
            if (last.Length >= MaxColsPerLine)
            {
                if (lines.Count >= MaxLinesPerPage)
                    return false;
                if (symbol == ' ')
                {
                    lines.Add(string.Empty);
                    return true;
                }
                lines.Add(symbol.ToString());
            }
            else
            {
                lines[lines.Count - 1] = last + symbol;
            }

            CountSymbol(symbol);
            return true;
        }

        internal NotepadPage CloneSnapshot()
        {
            NotepadPage copy = new NotepadPage(Id);
            copy.HeaderLine = HeaderLine;
            copy.DecodedHint = DecodedHint;
            copy.DotCount = DotCount;
            copy.DashCount = DashCount;
            copy.LongDashCount = LongDashCount;
            for (int i = 0; i < lines.Count; i++)
                copy.lines.Add(lines[i]);
            return copy;
        }

        private bool IsCursorAtLineStart()
        {
            return lines.Count == 0 || lines[lines.Count - 1].Length == 0;
        }

        private bool TryStartNewLine()
        {
            if (lines.Count == 0)
                return true;
            if (lines[lines.Count - 1].Length == 0)
                return true;
            if (lines.Count >= MaxLinesPerPage)
                return false;
            lines.Add(string.Empty);
            return true;
        }

        private void CountSymbol(char symbol)
        {
            if (symbol == '.')
                DotCount++;
            else if (symbol == '-')
                DashCount++;
            else if (symbol == '=')
                LongDashCount++;
        }
    }

    /// <summary>
    /// Pure C# state machine for the interactive 3D radio Morse notepad:
    /// manages pages, live recording with auto-stop on frequency/band/power change,
    /// forward/backward sheet flips, and animated tear-out deletion.
    /// </summary>
    internal sealed class MorseNotepadState
    {
        internal const int MaxPages = 24;
        internal const float FrequencyChangeToleranceKHz = 0.0005f;
        internal const float DialChangeToleranceDeg = 0.0001f;
        internal const float FlipDurationSec = 0.42f;
        internal const float TearDurationSec = 0.62f;

        private readonly List<NotepadPage> pages = new List<NotepadPage>();
        private int nextPageId = 1;
        private int pendingTargetIndex = -1;
        private string activeSessionHeader = string.Empty;
        private bool hasRecordingDialDeg;
        private float recordingDialDeg;

        internal MorseNotepadState()
        {
            pages.Add(new NotepadPage(nextPageId++));
        }

        internal int PageCount { get { return pages.Count; } }
        internal int CurrentPageIndex { get; private set; }
        internal NotepadPage CurrentPage { get { return pages[CurrentPageIndex]; } }
        internal NotepadPage AnimSheetPage { get; private set; }
        internal int AnimSheetPageOneBased { get; private set; }
        internal int AnimSheetTotalPages { get; private set; }
        internal NotepadAnimKind AnimKind { get; private set; }
        internal float AnimProgress01 { get; private set; }
        internal bool IsAnimating { get { return AnimKind != NotepadAnimKind.Idle; } }
        internal bool IsRecording { get; private set; }
        internal float RecordingFreqKHz { get; private set; }
        internal int RecordingBandIndex { get; private set; }
        internal NotepadStopReason LastStopReason { get; private set; }
        internal int ContentVersion { get; private set; }

        internal bool CanFlipForward
        {
            get { return !IsAnimating && (CurrentPageIndex < pages.Count - 1 || pages.Count < MaxPages); }
        }

        internal bool CanFlipBackward
        {
            get { return !IsAnimating && CurrentPageIndex > 0; }
        }

        internal bool CanTearCurrent
        {
            get { return !IsAnimating; }
        }

        internal bool StartRecording(float freqKHz, int bandIndex, string sessionHeader)
        {
            return StartRecording(freqKHz, bandIndex, sessionHeader, float.NaN);
        }

        internal bool StartRecording(float freqKHz, int bandIndex, string sessionHeader, float dialDeg)
        {
            if (IsAnimating || float.IsNaN(freqKHz) || float.IsInfinity(freqKHz))
            {
                LastStopReason = NotepadStopReason.None;
                return false;
            }

            string normalizedHeader = NotepadPage.NormalizeText(sessionHeader, NotepadPage.MaxHeaderLength);
            bool headerChanged = CurrentPage.HasRecordedContent
                && !string.IsNullOrEmpty(normalizedHeader)
                && !string.Equals(CurrentPage.HeaderLine, normalizedHeader, StringComparison.Ordinal);

            if (CurrentPage.IsFull || headerChanged)
            {
                if (!AdvanceToFreshBlankPageForRecording(normalizedHeader))
                {
                    LastStopReason = NotepadStopReason.PadFull;
                    return false;
                }
            }

            IsRecording = true;
            RecordingFreqKHz = freqKHz;
            RecordingBandIndex = bandIndex;
            hasRecordingDialDeg = !float.IsNaN(dialDeg) && !float.IsInfinity(dialDeg);
            recordingDialDeg = hasRecordingDialDeg ? dialDeg : 0f;
            LastStopReason = NotepadStopReason.None;
            activeSessionHeader = normalizedHeader;
            CurrentPage.StampHeader(activeSessionHeader);
            ContentVersion++;
            return true;
        }

        internal bool StopRecording(NotepadStopReason reason)
        {
            if (!IsRecording)
                return false;

            IsRecording = false;
            hasRecordingDialDeg = false;
            LastStopReason = reason;
            ContentVersion++;
            return true;
        }

        internal NotepadStopReason CheckRadioAutoStop(bool powerOn, float freqKHz, int bandIndex)
        {
            return CheckRadioAutoStop(powerOn, freqKHz, bandIndex, float.NaN);
        }

        internal NotepadStopReason CheckRadioAutoStop(bool powerOn, float freqKHz, int bandIndex, float dialDeg)
        {
            if (!IsRecording)
                return NotepadStopReason.None;

            if (!powerOn)
            {
                StopRecording(NotepadStopReason.PowerOff);
                return NotepadStopReason.PowerOff;
            }

            if (bandIndex != RecordingBandIndex)
            {
                StopRecording(NotepadStopReason.BandChanged);
                return NotepadStopReason.BandChanged;
            }

            bool freqMoved = float.IsNaN(freqKHz) || float.IsInfinity(freqKHz)
                || Math.Abs(freqKHz - RecordingFreqKHz) > FrequencyChangeToleranceKHz;
            bool dialMoved = hasRecordingDialDeg
                && !float.IsNaN(dialDeg) && !float.IsInfinity(dialDeg)
                && Math.Abs(dialDeg - recordingDialDeg) > DialChangeToleranceDeg;
            if (freqMoved || dialMoved)
            {
                StopRecording(NotepadStopReason.FrequencyChanged);
                return NotepadStopReason.FrequencyChanged;
            }

            return NotepadStopReason.None;
        }

        internal bool AppendMorseSymbol(char symbol)
        {
            if (!IsRecording)
                return false;

            if (CurrentPage.TryAppendSymbol(symbol))
            {
                ContentVersion++;
                return true;
            }

            if (!AdvanceToFreshBlankPageForRecording(activeSessionHeader))
            {
                StopRecording(NotepadStopReason.PadFull);
                return false;
            }

            bool written = CurrentPage.TryAppendSymbol(symbol);
            if (written)
                ContentVersion++;
            return written;
        }

        internal void UpdateDecodedHint(string decoded)
        {
            if (!IsRecording || string.IsNullOrEmpty(decoded))
                return;
            if (string.Equals(CurrentPage.DecodedHint, decoded, StringComparison.Ordinal))
                return;
            string clean = NotepadPage.NormalizeText(decoded, NotepadPage.MaxDecodedLength);
            if (string.IsNullOrEmpty(clean) || string.Equals(CurrentPage.DecodedHint, clean, StringComparison.Ordinal))
                return;
            CurrentPage.SetDecodedHint(clean);
            ContentVersion++;
        }

        internal bool RequestFlipForward()
        {
            if (!CanFlipForward)
                return false;

            if (IsRecording)
                StopRecording(NotepadStopReason.PageFlipped);

            AnimSheetPage = CurrentPage.CloneSnapshot();
            AnimSheetPageOneBased = CurrentPageIndex + 1;
            AnimSheetTotalPages = pages.Count;
            if (CurrentPageIndex < pages.Count - 1)
            {
                CurrentPageIndex++;
            }
            else
            {
                pages.Add(new NotepadPage(nextPageId++));
                CurrentPageIndex = pages.Count - 1;
            }

            pendingTargetIndex = CurrentPageIndex;
            AnimKind = NotepadAnimKind.FlipForward;
            AnimProgress01 = 0f;
            ContentVersion++;
            return true;
        }

        internal bool RequestFlipBackward()
        {
            if (!CanFlipBackward)
                return false;

            if (IsRecording)
                StopRecording(NotepadStopReason.PageFlipped);

            int prevIndex = CurrentPageIndex - 1;
            AnimSheetPage = pages[prevIndex].CloneSnapshot();
            AnimSheetPageOneBased = prevIndex + 1;
            AnimSheetTotalPages = pages.Count;
            pendingTargetIndex = prevIndex;
            AnimKind = NotepadAnimKind.FlipBackward;
            AnimProgress01 = 0f;
            ContentVersion++;
            return true;
        }

        internal bool RequestTearCurrentPage()
        {
            if (!CanTearCurrent)
                return false;

            if (IsRecording)
                StopRecording(NotepadStopReason.PageTorn);

            AnimSheetPage = CurrentPage.CloneSnapshot();
            AnimSheetPageOneBased = CurrentPageIndex + 1;
            AnimSheetTotalPages = pages.Count;
            if (pages.Count <= 1)
            {
                pages[0] = new NotepadPage(nextPageId++);
                CurrentPageIndex = 0;
            }
            else
            {
                pages.RemoveAt(CurrentPageIndex);
                if (CurrentPageIndex >= pages.Count)
                    CurrentPageIndex = pages.Count - 1;
            }

            pendingTargetIndex = CurrentPageIndex;
            AnimKind = NotepadAnimKind.TearOut;
            AnimProgress01 = 0f;
            ContentVersion++;
            return true;
        }

        internal bool StepAnimation(float dt)
        {
            if (!IsAnimating || dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
                return false;

            float duration = AnimKind == NotepadAnimKind.TearOut ? TearDurationSec : FlipDurationSec;
            AnimProgress01 += dt / duration;
            if (AnimProgress01 < 1f)
                return false;

            CompleteAnimation();
            return true;
        }

        private void CompleteAnimation()
        {
            if (AnimKind == NotepadAnimKind.FlipBackward && pendingTargetIndex >= 0 && pendingTargetIndex < pages.Count)
                CurrentPageIndex = pendingTargetIndex;

            AnimKind = NotepadAnimKind.Idle;
            AnimProgress01 = 0f;
            AnimSheetPage = null;
            AnimSheetPageOneBased = 0;
            AnimSheetTotalPages = 0;
            pendingTargetIndex = -1;
            ContentVersion++;
        }

        private bool AdvanceToFreshBlankPageForRecording(string header)
        {
            bool reuseNextBlank = CurrentPageIndex + 1 < pages.Count
                && !pages[CurrentPageIndex + 1].HasRecordedContent;
            if (!reuseNextBlank && pages.Count >= MaxPages)
                return false;

            AnimSheetPage = CurrentPage.CloneSnapshot();
            AnimSheetPageOneBased = CurrentPageIndex + 1;
            AnimSheetTotalPages = pages.Count;
            if (reuseNextBlank)
            {
                CurrentPageIndex++;
                pages[CurrentPageIndex].StampHeader(header);
            }
            else
            {
                NotepadPage fresh = new NotepadPage(nextPageId++);
                fresh.StampHeader(header);
                pages.Insert(CurrentPageIndex + 1, fresh);
                CurrentPageIndex++;
            }

            pendingTargetIndex = CurrentPageIndex;
            AnimKind = NotepadAnimKind.FlipForward;
            AnimProgress01 = 0f;
            ContentVersion++;
            return true;
        }
    }

    /// <summary>
    /// Tracks real-time A1 CW beacon unit patterns (<see cref="CwBeaconAudioMath"/>)
    /// against the audio clock and emits synchronized '.', '-', '=', ' ', '/' tokens
    /// plus decoded ASCII text on the main thread with zero audio-thread overhead.
    /// </summary>
    internal sealed class CwPatternSymbolTracker
    {
        private static readonly Dictionary<string, char> ReverseMorse = BuildReverseMorse();

        private byte[] trackedPattern;
        private long lastAbsoluteUnit = -1L;
        private bool awaitingInitialSilence;
        private int onRunUnits;
        private int offRunUnits;
        private bool sawAnyTone;
        private readonly StringBuilder currentLetter = new StringBuilder(8);
        private readonly StringBuilder decodedLine = new StringBuilder(48);
        private string cachedDecodedLine = string.Empty;
        private int decodedVersion;

        internal string DecodedLine { get { return cachedDecodedLine; } }
        internal int DecodedVersion { get { return decodedVersion; } }

        internal void Reset()
        {
            trackedPattern = null;
            lastAbsoluteUnit = -1L;
            awaitingInitialSilence = false;
            onRunUnits = 0;
            offRunUnits = 0;
            sawAnyTone = false;
            currentLetter.Clear();
            decodedLine.Clear();
            if (cachedDecodedLine.Length > 0)
            {
                cachedDecodedLine = string.Empty;
                decodedVersion++;
            }
        }

        internal void Step(byte[] units, double elapsedTimeSec, float dotDurationSec, List<char> outputSymbols)
        {
            if (!IsValidStepInput(units, elapsedTimeSec, dotDurationSec, outputSymbols))
                return;

            int len = units.Length;
            long absUnit = (long)Math.Floor(elapsedTimeSec / dotDurationSec);
            if (!ReferenceEquals(trackedPattern, units) || lastAbsoluteUnit < 0L || absUnit < lastAbsoluteUnit)
            {
                AcquireSync(units, absUnit);
                return;
            }

            long delta = absUnit - lastAbsoluteUnit;
            if (delta <= 0L)
                return;

            long maxStep = (long)len * 2L;
            if (delta > maxStep)
            {
                AcquireSync(units, absUnit);
                return;
            }

            for (long step = 1L; step <= delta; step++)
            {
                int u = (int)((lastAbsoluteUnit + step) % len);
                ProcessUnit(units[u] != 0, outputSymbols);
            }

            lastAbsoluteUnit = absUnit;
        }

        private void AcquireSync(byte[] units, long absUnit)
        {
            Reset();
            trackedPattern = units;
            lastAbsoluteUnit = absUnit;
            awaitingInitialSilence = units[(int)(absUnit % units.Length)] != 0;
        }

        private static bool IsValidStepInput(byte[] units, double elapsedTimeSec, float dotDurationSec, List<char> outputSymbols)
        {
            if (units == null || units.Length == 0 || dotDurationSec <= 0f || outputSymbols == null)
                return false;
            return !double.IsNaN(elapsedTimeSec) && !double.IsInfinity(elapsedTimeSec) && elapsedTimeSec >= 0.0;
        }

        private void ProcessUnit(bool keyOn, List<char> output)
        {
            if (awaitingInitialSilence)
            {
                if (!keyOn)
                    awaitingInitialSilence = false;
                return;
            }

            if (keyOn)
            {
                FlushSilenceIfPending(output);
                onRunUnits++;
                return;
            }

            FlushToneIfPending(output);
            if (sawAnyTone)
                offRunUnits++;
        }

        private void FlushToneIfPending(List<char> output)
        {
            if (onRunUnits <= 0)
                return;

            sawAnyTone = true;
            if (onRunUnits >= 7)
            {
                FlushCurrentLetter();
                output.Add('=');
            }
            else if (onRunUnits >= 2)
            {
                output.Add('-');
                currentLetter.Append('-');
            }
            else
            {
                output.Add('.');
                currentLetter.Append('.');
            }

            onRunUnits = 0;
        }

        private void FlushSilenceIfPending(List<char> output)
        {
            if (offRunUnits <= 0)
                return;

            if (offRunUnits >= 6)
            {
                FlushCurrentLetter();
                AppendDecodedSpace();
                output.Add('/');
                output.Add(' ');
            }
            else if (offRunUnits >= 2)
            {
                FlushCurrentLetter();
                output.Add(' ');
            }

            offRunUnits = 0;
        }

        private void FlushCurrentLetter()
        {
            if (currentLetter.Length == 0)
                return;

            char decoded;
            if (ReverseMorse.TryGetValue(currentLetter.ToString(), out decoded))
            {
                if (decodedLine.Length >= 30)
                    decodedLine.Remove(0, decodedLine.Length - 22);
                decodedLine.Append(decoded);
                cachedDecodedLine = decodedLine.ToString().Trim();
                decodedVersion++;
            }
            currentLetter.Clear();
        }

        private void AppendDecodedSpace()
        {
            if (decodedLine.Length > 0 && decodedLine[decodedLine.Length - 1] != ' ')
                decodedLine.Append(' ');
        }

        private static Dictionary<string, char> BuildReverseMorse()
        {
            Dictionary<string, char> map = new Dictionary<string, char>(40, StringComparer.Ordinal);
            for (char c = 'A'; c <= 'Z'; c++)
            {
                string m = MorseAlphabet.GetMorse(c);
                if (!string.IsNullOrEmpty(m))
                    map[m] = c;
            }
            for (char d = '0'; d <= '9'; d++)
            {
                string m = MorseAlphabet.GetMorse(d);
                if (!string.IsNullOrEmpty(m))
                    map[m] = d;
            }
            return map;
        }
    }

    /// <summary>
    /// Dedicated notepad-local Elektra-Sonne callsign decoder fed strictly by
    /// audible elements that passed the notepad's own mute/chair gate, so
    /// callsigns received during silence never leak from the shared decoder.
    /// </summary>
    internal sealed class NotepadSonneCallsignTracker
    {
        private readonly StringBuilder callsignMorse = new StringBuilder(16);
        private int trackedStationIndex = -1;
        private string cachedCallsign = string.Empty;
        private int decodedVersion;

        internal string DecodedCallsign { get { return cachedCallsign; } }
        internal int DecodedVersion { get { return decodedVersion; } }
        internal int TrackedStationIndex { get { return trackedStationIndex; } }

        internal void Reset()
        {
            callsignMorse.Clear();
            trackedStationIndex = -1;
            if (cachedCallsign.Length > 0)
            {
                cachedCallsign = string.Empty;
                decodedVersion++;
            }
        }

        internal void ClearPendingMorse()
        {
            callsignMorse.Clear();
        }

        internal void ClearPendingForStation(int stationIndex)
        {
            if (stationIndex == trackedStationIndex)
                callsignMorse.Clear();
        }

        internal void EnforceDominanceAndAudibility(bool isEffectivelyAudible, int currentDominantStationIndex)
        {
            if (trackedStationIndex < 0)
                return;
            if (!isEffectivelyAudible || currentDominantStationIndex != trackedStationIndex)
                callsignMorse.Clear();
        }

        internal void OnAudibleElement(int stationIndex, NavigationElementType elemType, bool isCallsign, string expectedCallsign)
        {
            if (stationIndex != trackedStationIndex)
            {
                callsignMorse.Clear();
                trackedStationIndex = stationIndex;
            }

            if (isCallsign)
            {
                if (elemType == NavigationElementType.Dot)
                    callsignMorse.Append('.');
                else if (elemType == NavigationElementType.Dash)
                    callsignMorse.Append('-');
            }
            else if (callsignMorse.Length > 0)
            {
                TryDecodeBuffer(expectedCallsign);
            }
        }

        internal void OnAudibleSequenceFinished(int stationIndex, string expectedCallsign)
        {
            if (stationIndex != trackedStationIndex)
            {
                callsignMorse.Clear();
                trackedStationIndex = stationIndex;
                return;
            }

            if (callsignMorse.Length > 0)
                TryDecodeBuffer(expectedCallsign);
        }

        private void TryDecodeBuffer(string expectedCallsign)
        {
            if (string.IsNullOrEmpty(expectedCallsign))
            {
                callsignMorse.Clear();
                return;
            }

            int expectedLen = MorseDecoder.ExpectedLength(expectedCallsign);
            if (callsignMorse.Length == expectedLen && expectedLen > 0)
            {
                string decoded = MorseDecoder.Decode(expectedCallsign, callsignMorse);
                if (!string.IsNullOrEmpty(decoded))
                {
                    cachedCallsign = decoded;
                    decodedVersion++;
                }
            }

            callsignMorse.Clear();
        }
    }

    /// <summary>
    /// Pure geometry math for top-bound notepad page flip and perforated tear-out deformation.
    /// Coordinate frame: X right (-W/2..+W/2), Y up (above pad surface), Z toward top binding (-H/2..+H/2).
    /// </summary>
    internal static class NotepadSheetMath
    {
        internal static void EvaluateFlipPoint(
            float u,
            float v,
            float progress01,
            bool forward,
            float sheetW,
            float sheetH,
            out float x,
            out float y,
            out float z)
        {
            float t = Clamp01(progress01);
            float s = SmoothStep(t);
            float fold = forward ? s : (1f - s);

            // Hinge along top edge (v = 1, z = +sheetH * 0.5f).
            float distFromHinge = (1f - Clamp01(v)) * sheetH;
            float angle = fold * 3.00f; // 0..~172 deg over the top binding strip
            float sinPi = (float)Math.Sin(fold * Math.PI);
            float curlLag = sinPi * (1f - Clamp01(v)) * (1f - Clamp01(v)) * 0.022f;

            x = (Clamp01(u) - 0.5f) * sheetW;
            z = sheetH * 0.5f - distFromHinge * (float)Math.Cos(angle);
            y = distFromHinge * (float)Math.Sin(angle) + curlLag + 0.0008f;
        }

        internal static void EvaluateTearPoint(
            float u,
            float v,
            float progress01,
            float sheetW,
            float sheetH,
            out float x,
            out float y,
            out float z)
        {
            float t = Clamp01(progress01);
            float cu = Clamp01(u);
            float cv = Clamp01(v);

            float baseX = (cu - 0.5f) * sheetW;
            float baseZ = (cv - 0.5f) * sheetH;

            // Phase 1 (0..0.38): progressive rip from top-left across top perforation to top-right.
            float ripWave = Clamp01((t - cu * 0.24f) / 0.22f);
            float ripLift = SmoothStep(ripWave) * (0.012f + cv * 0.024f);

            // Phase 2 (0.30..1.0): sheet lifts, curls diagonally, tilts, and drifts off to the right-front.
            float fly = SmoothStep(Clamp01((t - 0.28f) / 0.72f));
            float twistAngle = fly * 0.55f;
            float cosA = (float)Math.Cos(twistAngle);
            float sinA = (float)Math.Sin(twistAngle);
            float rotX = baseX * cosA - baseZ * sinA;
            float rotZ = baseX * sinA + baseZ * cosA;

            float diagCurl = fly * (cu - 0.5f) * (cv - 0.5f) * 0.055f;
            float shrink = 1f - fly * 0.35f;

            x = rotX * shrink + fly * 0.14f;
            z = rotZ * shrink - fly * 0.09f;
            y = 0.0012f + ripLift + fly * 0.075f - fly * fly * 0.045f + diagCurl;
        }

        private static float Clamp01(float value)
        {
            if (value <= 0f)
                return 0f;
            if (value >= 1f)
                return 1f;
            return value;
        }

        private static float SmoothStep(float t)
        {
            return t * t * (3f - 2f * t);
        }
    }

    /// <summary>
    /// Pure C# pose state machine for lifting the 3D Morse notepad from the desk
    /// into the operator's hands for close-up reading and returning it smoothly.
    /// </summary>
    internal sealed class NotepadHandPoseState
    {
        internal const float TransitionDurationSec = 0.28f;

        internal NotepadHandMode Mode { get; private set; }
        internal float PoseLerp01 { get; private set; }

        internal bool IsReadingOrTransitioning
        {
            get { return Mode != NotepadHandMode.OnDesk; }
        }

        internal bool IsFocusedInHands
        {
            get { return Mode == NotepadHandMode.RaisingToHands || Mode == NotepadHandMode.InHands; }
        }

        internal bool RequestPickUp()
        {
            if (Mode == NotepadHandMode.RaisingToHands || Mode == NotepadHandMode.InHands)
                return false;
            Mode = NotepadHandMode.RaisingToHands;
            return true;
        }

        internal bool RequestPutDown()
        {
            if (Mode == NotepadHandMode.OnDesk || Mode == NotepadHandMode.ReturningToDesk)
                return false;
            Mode = NotepadHandMode.ReturningToDesk;
            return true;
        }

        internal void ForceResetToDesk()
        {
            Mode = NotepadHandMode.OnDesk;
            PoseLerp01 = 0f;
        }

        internal void Step(float dt)
        {
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
                return;

            float delta = dt / TransitionDurationSec;
            if (Mode == NotepadHandMode.RaisingToHands)
            {
                PoseLerp01 += delta;
                if (PoseLerp01 >= 1f)
                {
                    PoseLerp01 = 1f;
                    Mode = NotepadHandMode.InHands;
                }
            }
            else if (Mode == NotepadHandMode.ReturningToDesk)
            {
                PoseLerp01 -= delta;
                if (PoseLerp01 <= 0f)
                {
                    PoseLerp01 = 0f;
                    Mode = NotepadHandMode.OnDesk;
                }
            }
        }

        internal static float SmoothStep01(float t)
        {
            if (t <= 0f)
                return 0f;
            if (t >= 1f)
                return 1f;
            return t * t * (3f - 2f * t);
        }
    }

    /// <summary>
    /// Localized RU/DE/EN printed labels rendered directly onto the notepad paper sheet.
    /// Pure C#, zero Unity dependencies.
    /// </summary>
    internal static class NotepadSheetStrings
    {
        internal static string NormalizeLanguageCode(string langCode)
        {
            if (string.IsNullOrEmpty(langCode))
                return "en";
            if (IsRussianCode(langCode))
                return "ru";
            if (IsGermanCode(langCode))
                return "de";
            return "en";
        }

        private static bool IsRussianCode(string langCode)
        {
            return string.Equals(langCode, "Russian", StringComparison.OrdinalIgnoreCase)
                || string.Equals(langCode, "ru", StringComparison.OrdinalIgnoreCase)
                || langCode.StartsWith("ru-", StringComparison.OrdinalIgnoreCase)
                || langCode.StartsWith("ru_", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsGermanCode(string langCode)
        {
            return string.Equals(langCode, "German", StringComparison.OrdinalIgnoreCase)
                || string.Equals(langCode, "de", StringComparison.OrdinalIgnoreCase)
                || langCode.StartsWith("de-", StringComparison.OrdinalIgnoreCase)
                || langCode.StartsWith("de_", StringComparison.OrdinalIgnoreCase);
        }

        internal static string FrequencyUnit(string langCode)
        {
            return NormalizeLanguageCode(langCode) == "ru" ? "КГЦ" : "KHZ";
        }

        internal static void ResolveSheetLabels(
            string langCode,
            int pageOneBased,
            int totalPages,
            int dotCount,
            int dashCount,
            int longDashCount,
            out string title,
            out string sheetTag,
            out string recTag,
            out string countsLine,
            out string decodedPrefix,
            out string listeningLine)
        {
            string norm = NormalizeLanguageCode(langCode);
            string frac = pageOneBased.ToString(CultureInfo.InvariantCulture)
                + "/" + totalPages.ToString(CultureInfo.InvariantCulture);
            string dStr = dotCount.ToString(CultureInfo.InvariantCulture);
            string sStr = dashCount.ToString(CultureInfo.InvariantCulture);
            string lStr = longDashCount.ToString(CultureInfo.InvariantCulture);

            if (norm == "ru")
            {
                title = "РАДИОБЛОКНОТ";
                sheetTag = "ЛИСТ " + frac;
                recTag = "ЗАП";
                countsLine = "ТОЧ:" + dStr + "  ТИРЕ:" + sStr + (longDashCount > 0 ? "  ПЛ:" + lStr : string.Empty);
                decodedPrefix = "ТЕКСТ: ";
                listeningLine = "ПРИЁМ МОРЗЕ / SONNE...";
                return;
            }

            if (norm == "de")
            {
                title = "FUNK-NOTIZBLOCK";
                sheetTag = "BLATT " + frac;
                recTag = "AUFN";
                countsLine = "PKT:" + dStr + "  STR:" + sStr + (longDashCount > 0 ? "  PEIL:" + lStr : string.Empty);
                decodedPrefix = "TEXT: ";
                listeningLine = "EMPFANG CW / SONNE...";
                return;
            }

            title = "RADIO NOTEPAD";
            sheetTag = "SHEET " + frac;
            recTag = "REC";
            countsLine = "DOT:" + dStr + "  DASH:" + sStr + (longDashCount > 0 ? "  DF:" + lStr : string.Empty);
            decodedPrefix = "TXT: ";
            listeningLine = "LISTENING CW / SONNE...";
        }
    }

    /// <summary>
    /// Localized RU/EN/DE labels, hover visibility linger, and screen positioning
    /// for the 5-button Morse notepad action bar.
    /// </summary>
    internal static class NotepadActionBarLabels
    {
        internal const float HoverLingerSec = 0.32f;

        internal static void ResolveButtons(
            string langCode,
            bool isRecording,
            out string recordLabel,
            out string prevLabel,
            out string nextLabel,
            out string tearLabel)
        {
            string unusedHand;
            ResolveButtons(langCode, isRecording, false, out recordLabel, out prevLabel, out nextLabel, out tearLabel, out unusedHand);
        }

        internal static void ResolveButtons(
            string langCode,
            bool isRecording,
            bool inHands,
            out string recordLabel,
            out string prevLabel,
            out string nextLabel,
            out string tearLabel,
            out string handLabel)
        {
            string norm = NotepadSheetStrings.NormalizeLanguageCode(langCode);
            if (norm == "ru")
            {
                recordLabel = isRecording ? "■ Остановить запись" : "● Запись Морзе";
                prevLabel = "← Назад";
                nextLabel = "Вперёд →";
                tearLabel = "✕ Вырвать";
                handLabel = inHands ? "↓ На стол" : "↑ В руки";
                return;
            }

            if (norm == "de")
            {
                recordLabel = isRecording ? "■ Aufnahme stoppen" : "● Morse aufzeichnen";
                prevLabel = "← Zurück";
                nextLabel = "Vor →";
                tearLabel = "✕ Abreißen";
                handLabel = inHands ? "↓ Ablegen" : "↑ Nehmen";
                return;
            }

            recordLabel = isRecording ? "■ Stop Recording" : "● Record Morse";
            prevLabel = "← Prev";
            nextLabel = "Next →";
            tearLabel = "✕ Tear Out";
            handLabel = inHands ? "↓ Put Down" : "↑ Pick Up";
        }

        internal static string FormatHoverTooltip(string langCode, int pageOneBased, int totalPages, bool isRecording)
        {
            return FormatHoverTooltip(langCode, pageOneBased, totalPages, isRecording, false);
        }

        internal static string FormatHoverTooltip(string langCode, int pageOneBased, int totalPages, bool isRecording, bool inHands)
        {
            string norm = NotepadSheetStrings.NormalizeLanguageCode(langCode);
            string pageFrac = pageOneBased.ToString(CultureInfo.InvariantCulture)
                + "/" + totalPages.ToString(CultureInfo.InvariantCulture);

            if (norm == "ru")
            {
                string prefix = "Блокнот Морзе (лист " + pageFrac + ")"
                    + (isRecording ? " · ЗАПИСЬ" : string.Empty);
                return inHands
                    ? prefix + " · [ПКМ-удерж.: двигать · Колесо: масштаб · ПКМ/Esc: на стол]"
                    : prefix + " · [ЛКМ: взять в руки]";
            }

            if (norm == "de")
            {
                string prefix = "Funk-Notizblock (Blatt " + pageFrac + ")"
                    + (isRecording ? " · AUFNAHME" : string.Empty);
                return inHands
                    ? prefix + " · [RMB halten: verschieben · Rad: Zoom · RMB/Esc: ablegen]"
                    : prefix + " · [LMB: aufnehmen]";
            }

            string enPrefix = "Morse Notepad (sheet " + pageFrac + ")"
                + (isRecording ? " · RECORDING" : string.Empty);
            return inHands
                ? enPrefix + " · [Hold RMB: pan · Wheel: zoom · RMB/Esc: put down]"
                : enPrefix + " · [LMB: pick up]";
        }

        internal static string FormatButtonTooltip(string langCode, int buttonIndex, bool isRecording)
        {
            return FormatButtonTooltip(langCode, buttonIndex, isRecording, false);
        }

        internal static string FormatButtonTooltip(string langCode, int buttonIndex, bool isRecording, bool inHands)
        {
            string norm = NotepadSheetStrings.NormalizeLanguageCode(langCode);
            if (norm == "ru")
                return FormatRuButtonTooltip(buttonIndex, isRecording, inHands);
            if (norm == "de")
                return FormatDeButtonTooltip(buttonIndex, isRecording, inHands);
            return FormatEnButtonTooltip(buttonIndex, isRecording, inHands);
        }

        internal static string FormatStopFeedback(string langCode, NotepadStopReason reason)
        {
            string norm = NotepadSheetStrings.NormalizeLanguageCode(langCode);
            if (norm == "ru")
                return FormatRuStopFeedback(reason);
            if (norm == "de")
                return FormatDeStopFeedback(reason);
            return FormatEnStopFeedback(reason);
        }

        internal static bool StepHoverVisibility(bool pointerOverNotepadOrBar, float dt, ref float lingerTimer)
        {
            return StepHoverVisibility(false, pointerOverNotepadOrBar, dt, ref lingerTimer);
        }

        internal static bool StepHoverVisibility(bool inHands, bool pointerOverNotepadOrBar, float dt, ref float lingerTimer)
        {
            if (inHands)
            {
                lingerTimer = HoverLingerSec;
                return true;
            }

            if (pointerOverNotepadOrBar)
            {
                lingerTimer = HoverLingerSec;
                return true;
            }

            if (lingerTimer > 0f)
            {
                float step = dt > 0f && !float.IsNaN(dt) && !float.IsInfinity(dt) ? dt : 0f;
                lingerTimer -= step;
                if (lingerTimer > 0f)
                    return true;
                lingerTimer = 0f;
            }

            return false;
        }

        internal static bool TryComputeBarScreenPosition(
            float anchorX,
            float anchorY,
            float barWidth,
            float barHeight,
            float screenWidth,
            float screenHeight,
            out float barX,
            out float barY)
        {
            barX = 0f;
            barY = 0f;
            if (screenWidth <= 1f || screenHeight <= 1f)
                return false;
            if (anchorX < -80f || anchorX > screenWidth + 80f || anchorY < -80f || anchorY > screenHeight + 80f)
                return false;

            float halfW = barWidth * 0.5f + 12f;
            float halfH = barHeight * 0.5f + 12f;
            barX = ClampRange(anchorX, halfW, Math.Max(halfW, screenWidth - halfW));
            barY = ClampRange(anchorY, halfH, Math.Max(halfH, screenHeight - halfH));
            return true;
        }

        private static string FormatRuButtonTooltip(int buttonIndex, bool isRecording, bool inHands)
        {
            switch (buttonIndex)
            {
                case 0:
                    return isRecording
                        ? "Остановить запись радиоэфира Морзе"
                        : "Начать запись радиоэфира Морзе на текущий лист";
                case 1:
                    return "Перевернуть лист назад";
                case 2:
                    return "Перевернуть лист вперёд";
                case 3:
                    return "Вырвать текущий лист (удалить)";
                default:
                    return inHands
                        ? "Положить блокнот обратно на стол [ЛКМ / Esc]"
                        : "Взять блокнот в руки для чтения [ЛКМ]";
            }
        }

        private static string FormatDeButtonTooltip(int buttonIndex, bool isRecording, bool inHands)
        {
            switch (buttonIndex)
            {
                case 0:
                    return isRecording
                        ? "Morse-Aufzeichnung stoppen"
                        : "Morse-Aufzeichnung auf dieses Blatt starten";
                case 1:
                    return "Blatt zurückblättern";
                case 2:
                    return "Blatt vorblättern";
                case 3:
                    return "Aktuelles Blatt abreißen (löschen)";
                default:
                    return inHands
                        ? "Notizblock auf den Tisch legen [LMB / Esc]"
                        : "Notizblock zum Lesen aufnehmen [LMB]";
            }
        }

        private static string FormatEnButtonTooltip(int buttonIndex, bool isRecording, bool inHands)
        {
            switch (buttonIndex)
            {
                case 0:
                    return isRecording
                        ? "Stop recording live Morse transmission"
                        : "Start recording live Morse onto this sheet";
                case 1:
                    return "Flip sheet backward";
                case 2:
                    return "Flip sheet forward";
                case 3:
                    return "Tear out current sheet (delete)";
                default:
                    return inHands
                        ? "Put notepad back on the desk [LMB / Esc]"
                        : "Pick up notepad to read close-up [LMB]";
            }
        }

        private static string FormatRuStopFeedback(NotepadStopReason reason)
        {
            switch (reason)
            {
                case NotepadStopReason.PowerOff:
                    return "Запись Морзе остановлена: приёмник выключен";
                case NotepadStopReason.BandChanged:
                    return "Запись Морзе остановлена: сменён диапазон";
                case NotepadStopReason.FrequencyChanged:
                    return "Запись Морзе остановлена: изменена частота";
                case NotepadStopReason.PadFull:
                    return "Блокнот полон (24/24) — вырвите лист для новой записи";
                default:
                    return "Запись Морзе остановлена";
            }
        }

        private static string FormatDeStopFeedback(NotepadStopReason reason)
        {
            switch (reason)
            {
                case NotepadStopReason.PowerOff:
                    return "Morse-Aufzeichnung gestoppt: Empfänger aus";
                case NotepadStopReason.BandChanged:
                    return "Morse-Aufzeichnung gestoppt: Bereich gewechselt";
                case NotepadStopReason.FrequencyChanged:
                    return "Morse-Aufzeichnung gestoppt: Frequenz geändert";
                case NotepadStopReason.PadFull:
                    return "Notizblock voll (24/24) — Blatt für neue Aufnahme abreißen";
                default:
                    return "Morse-Aufzeichnung gestoppt";
            }
        }

        private static string FormatEnStopFeedback(NotepadStopReason reason)
        {
            switch (reason)
            {
                case NotepadStopReason.PowerOff:
                    return "Morse recording stopped: receiver turned off";
                case NotepadStopReason.BandChanged:
                    return "Morse recording stopped: band changed";
                case NotepadStopReason.FrequencyChanged:
                    return "Morse recording stopped: frequency changed";
                case NotepadStopReason.PadFull:
                    return "Notepad full (24/24) — tear out a sheet to start recording";
                default:
                    return "Morse recording stopped";
            }
        }

        private static float ClampRange(float value, float min, float max)
        {
            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }
    }
}
