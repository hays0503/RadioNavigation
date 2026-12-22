using System.Collections.Generic;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class MorseNotepadTests
    {
        [Fact]
        public void StartAndRecordMorse_CountsSymbolsAndMovesCursor()
        {
            var pad = new MorseNotepadState();
            Assert.False(pad.IsRecording);
            Assert.Equal(1, pad.PageCount);

            Assert.True(pad.StartRecording(319.0f, 1, "12:00Z 319.0KHZ STAVANGER (LEK)"));
            Assert.True(pad.IsRecording);
            Assert.Equal("12:00Z 319.0KHZ STAVANGER (LEK)", pad.CurrentPage.HeaderLine);

            Assert.True(pad.AppendMorseSymbol('.'));
            Assert.True(pad.AppendMorseSymbol('-'));
            Assert.True(pad.AppendMorseSymbol('.'));
            Assert.True(pad.AppendMorseSymbol('='));

            Assert.Equal(2, pad.CurrentPage.DotCount);
            Assert.Equal(1, pad.CurrentPage.DashCount);
            Assert.Equal(1, pad.CurrentPage.LongDashCount);
            Assert.Equal(0, pad.CurrentPage.CursorLineIndex);
            Assert.Equal(4, pad.CurrentPage.CursorColumnIndex);

            Assert.True(pad.StopRecording(NotepadStopReason.UserRequested));
            Assert.False(pad.IsRecording);
            Assert.False(pad.AppendMorseSymbol('.'));
        }

        [Fact]
        public void AutoStop_TriggersOnPowerOffFrequencyOrBandChange()
        {
            var pad = new MorseNotepadState();
            Assert.True(pad.StartRecording(266.0f, 1, "BUSHMILLS", 120.0f));

            // Identical tuning & dial keeps recording active
            Assert.Equal(NotepadStopReason.None, pad.CheckRadioAutoStop(true, 266.0f, 1, 120.0f));
            Assert.True(pad.IsRecording);

            // Fine crank adjustment (1px Ctrl-drag at 2160p: 0.004583 deg / 0.002693 kHz) stops recording
            Assert.Equal(NotepadStopReason.FrequencyChanged, pad.CheckRadioAutoStop(true, 266.002693f, 1, 120.004583f));
            Assert.False(pad.IsRecording);

            // Fine frequency shift alone (> 0.0005 kHz) stops recording even without dial degrees
            Assert.True(pad.StartRecording(266.0f, 1, "BUSHMILLS"));
            Assert.Equal(NotepadStopReason.FrequencyChanged, pad.CheckRadioAutoStop(true, 266.002693f, 1));
            Assert.False(pad.IsRecording);

            // Fine dial movement (> 0.0001 deg) stops recording even if displayed frequency barely shifts
            Assert.True(pad.StartRecording(266.0f, 1, "BUSHMILLS", 120.0f));
            Assert.Equal(NotepadStopReason.FrequencyChanged, pad.CheckRadioAutoStop(true, 266.0f, 1, 120.004583f));
            Assert.False(pad.IsRecording);

            // Blank sheet with 0 recorded symbols updates header in-place without wasting a sheet
            Assert.True(pad.StartRecording(138.8f, 0, "NAUEN", 45.0f));
            Assert.Equal(1, pad.PageCount);
            Assert.Equal("NAUEN", pad.CurrentPage.HeaderLine);
            Assert.Equal(NotepadStopReason.BandChanged, pad.CheckRadioAutoStop(true, 138.8f, 1, 45.0f));
            Assert.False(pad.IsRecording);

            // Power off stops recording
            Assert.True(pad.StartRecording(138.8f, 0, "NAUEN", 45.0f));
            Assert.Equal(NotepadStopReason.PowerOff, pad.CheckRadioAutoStop(false, 138.8f, 0, 45.0f));
            Assert.False(pad.IsRecording);
        }

        [Fact]
        public void FlipForwardAndBackward_PreservesPagesAndAnimates()
        {
            var pad = new MorseNotepadState();
            pad.StartRecording(319.0f, 1, "PAGE ONE");
            pad.AppendMorseSymbol('.');
            pad.AppendMorseSymbol('-');

            Assert.True(pad.RequestFlipForward());
            Assert.False(pad.IsRecording);
            Assert.Equal(NotepadStopReason.PageFlipped, pad.LastStopReason);
            Assert.Equal(NotepadAnimKind.FlipForward, pad.AnimKind);
            Assert.Equal(2, pad.PageCount);
            Assert.Equal(1, pad.CurrentPageIndex);
            Assert.NotNull(pad.AnimSheetPage);
            Assert.Equal("PAGE ONE", pad.AnimSheetPage.HeaderLine);

            // Complete forward flip
            Assert.False(pad.StepAnimation(0.20f));
            Assert.True(pad.StepAnimation(0.30f));
            Assert.False(pad.IsAnimating);
            Assert.Null(pad.AnimSheetPage);

            // Flip back to page 0
            Assert.True(pad.CanFlipBackward);
            Assert.True(pad.RequestFlipBackward());
            Assert.Equal(NotepadAnimKind.FlipBackward, pad.AnimKind);
            Assert.True(pad.StepAnimation(0.50f));
            Assert.Equal(0, pad.CurrentPageIndex);
            Assert.Equal("PAGE ONE", pad.CurrentPage.HeaderLine);
            Assert.False(pad.CanFlipBackward);
        }

        [Fact]
        public void TearCurrentPage_RemovesMiddleAndReplacesLastSingleSheet()
        {
            var pad = new MorseNotepadState();
            pad.StartRecording(319.0f, 1, "P1");
            pad.AppendMorseSymbol('.');
            pad.RequestFlipForward();
            pad.StepAnimation(1f);

            pad.StartRecording(257.0f, 1, "P2");
            pad.AppendMorseSymbol('-');
            pad.RequestFlipForward();
            pad.StepAnimation(1f);

            pad.StartRecording(138.8f, 0, "P3");
            pad.AppendMorseSymbol('=');

            // Go back to middle sheet (P2) and tear it out
            pad.RequestFlipBackward();
            pad.StepAnimation(1f);
            Assert.Equal("P2", pad.CurrentPage.HeaderLine);

            Assert.True(pad.RequestTearCurrentPage());
            Assert.Equal(NotepadAnimKind.TearOut, pad.AnimKind);
            Assert.Equal("P2", pad.AnimSheetPage.HeaderLine);
            Assert.Equal(2, pad.PageCount);
            Assert.Equal("P3", pad.CurrentPage.HeaderLine);
            Assert.True(pad.StepAnimation(0.70f));
            Assert.False(pad.IsAnimating);

            // Tear P3 -> falls back to P1
            Assert.True(pad.RequestTearCurrentPage());
            pad.StepAnimation(0.70f);
            Assert.Equal(1, pad.PageCount);
            Assert.Equal("P1", pad.CurrentPage.HeaderLine);

            // Tear the only remaining page -> replaced with clean blank page
            Assert.True(pad.RequestTearCurrentPage());
            Assert.Equal("P1", pad.AnimSheetPage.HeaderLine);
            pad.StepAnimation(0.70f);
            Assert.Equal(1, pad.PageCount);
            Assert.True(pad.CurrentPage.IsEmpty);
        }

        [Fact]
        public void RecordingAutoAdvancesToNewSheet_WhenPageFills()
        {
            var pad = new MorseNotepadState();
            pad.StartRecording(319.0f, 1, "STAVANGER");

            int total = NotepadPage.MaxColsPerLine * NotepadPage.MaxLinesPerPage + 5;
            for (int i = 0; i < total; i++)
                Assert.True(pad.AppendMorseSymbol(i % 2 == 0 ? '.' : '-'));

            Assert.True(pad.IsRecording);
            Assert.Equal(2, pad.PageCount);
            Assert.Equal(1, pad.CurrentPageIndex);
            Assert.Equal(5, pad.CurrentPage.DotCount + pad.CurrentPage.DashCount);
        }

        [Fact]
        public void CwPatternSymbolTracker_DecodesNauenBeaconSynchronously()
        {
            byte[] units = CwBeaconAudioMath.BuildUnitPattern(CwBeaconAudioMath.BuildMessage("DFW"));
            var tracker = new CwPatternSymbolTracker();
            var symbols = new List<char>();
            float dotSec = CwBeaconAudioMath.DefaultDotDurationSec;

            // Step through two full cycles in small 20 ms ticks
            double totalSec = units.Length * (double)dotSec * 1.4;
            for (double t = 0.0; t <= totalSec; t += 0.02)
                tracker.Step(units, t, dotSec, symbols);

            Assert.Contains('.', symbols);
            Assert.Contains('-', symbols);
            Assert.Contains('=', symbols);
            Assert.Contains("DFW", tracker.DecodedLine);
        }

        [Fact]
        public void CwPatternSymbolTracker_HandlesFullCycleJumpWrapAndDropoutReset()
        {
            byte[] units = CwBeaconAudioMath.BuildUnitPattern(CwBeaconAudioMath.BuildMessage("DFW"));
            float dotSec = CwBeaconAudioMath.DefaultDotDurationSec;
            double cycleSec = units.Length * (double)dotSec;

            // 1. Exact 1-cycle jump must emit symbols instead of computing delta == 0
            var tracker = new CwPatternSymbolTracker();
            var symbols = new List<char>();
            tracker.Step(units, 0.0, dotSec, symbols);
            tracker.Step(units, cycleSec, dotSec, symbols);
            Assert.NotEmpty(symbols);

            // 2. Monotonic clock crossing 3600s emits zero spurious wrap symbols
            var wrapTracker = new CwPatternSymbolTracker();
            var wrapSymbols = new List<char>();
            wrapTracker.Step(units, 3599.99, dotSec, wrapSymbols);
            wrapTracker.Step(units, 3600.01, dotSec, wrapSymbols);
            Assert.True(wrapSymbols.Count <= 1);

            // 3. Reset during reception dropout & mid-dash recovery never emits a false dot
            byte[] dashThenDot = new byte[] { 1, 1, 1, 0, 1, 0, 0, 0 };
            var dropTracker = new CwPatternSymbolTracker();
            var dropSymbols = new List<char>();
            dropTracker.Step(dashThenDot, 0.0, dotSec, dropSymbols);
            dropTracker.Step(dashThenDot, dotSec * 1.1, dotSec, dropSymbols);
            dropTracker.Reset();
            dropSymbols.Clear();

            // Resume in unit 1 (middle of the 3-unit dash), advance through unit 2 into silence (unit 3)
            dropTracker.Step(dashThenDot, dotSec * 1.5, dotSec, dropSymbols);
            dropTracker.Step(dashThenDot, dotSec * 2.5, dotSec, dropSymbols);
            dropTracker.Step(dashThenDot, dotSec * 3.5, dotSec, dropSymbols);
            Assert.Empty(dropSymbols);

            // Next complete dot (unit 4 -> silence unit 5) is captured cleanly
            dropTracker.Step(dashThenDot, dotSec * 4.5, dotSec, dropSymbols);
            dropTracker.Step(dashThenDot, dotSec * 5.5, dotSec, dropSymbols);
            Assert.Equal(new[] { '.' }, dropSymbols);
        }

        [Fact]
        public void StartRecording_AtMaxPagesLimitRefusesNewHeaderWithoutMislabeledAppend()
        {
            var pad = new MorseNotepadState();
            for (int p = 0; p < MorseNotepadState.MaxPages - 1; p++)
            {
                Assert.True(pad.RequestFlipForward());
                Assert.True(pad.StepAnimation(1.0f));
            }
            Assert.Equal(MorseNotepadState.MaxPages, pad.PageCount);

            Assert.True(pad.StartRecording(319.0f, 1, "12:00Z 319.0KHZ STAVANGER", 10f));
            Assert.True(pad.AppendMorseSymbol('.'));
            Assert.True(pad.StopRecording(NotepadStopReason.FrequencyChanged));

            // At 24/24 pages on the final sheet, restarting on a different frequency must fail with PadFull
            Assert.False(pad.StartRecording(257.0f, 1, "12:01Z 257.0KHZ PLONEIS", 55f));
            Assert.False(pad.IsRecording);
            Assert.Equal(NotepadStopReason.PadFull, pad.LastStopReason);
            Assert.False(pad.AppendMorseSymbol('-'));
            Assert.Equal("12:00Z 319.0KHZ STAVANGER", pad.CurrentPage.HeaderLine);
            Assert.Equal(1, pad.CurrentPage.DotCount);
            Assert.Equal(0, pad.CurrentPage.DashCount);

            // Invalid frequency failure must not misreport PadFull
            Assert.False(pad.StartRecording(float.NaN, 1, "BAD", 0f));
            Assert.Equal(NotepadStopReason.None, pad.LastStopReason);
        }

        [Fact]
        public void AdvanceToFreshBlankPage_AtMaxPagesReusesAdjacentBlankSheet()
        {
            var pad = new MorseNotepadState();
            for (int p = 0; p < MorseNotepadState.MaxPages - 1; p++)
            {
                Assert.True(pad.RequestFlipForward());
                Assert.True(pad.StepAnimation(1.0f));
            }
            Assert.Equal(MorseNotepadState.MaxPages, pad.PageCount);

            // Flip back to sheet 23 while sheet 24 is blank
            Assert.True(pad.RequestFlipBackward());
            Assert.True(pad.StepAnimation(1.0f));
            Assert.Equal(MorseNotepadState.MaxPages - 2, pad.CurrentPageIndex);

            Assert.True(pad.StartRecording(319.0f, 1, "12:00Z 319.0KHZ STAVANGER", 10f));
            Assert.True(pad.AppendMorseSymbol('.'));
            Assert.True(pad.StopRecording(NotepadStopReason.FrequencyChanged));

            // New frequency reuses adjacent blank sheet 24 instead of failing with PadFull
            Assert.True(pad.StartRecording(257.0f, 1, "12:01Z 257.0KHZ PLONEIS", 55f));
            Assert.Equal(MorseNotepadState.MaxPages, pad.PageCount);
            Assert.Equal(MorseNotepadState.MaxPages - 1, pad.CurrentPageIndex);
            Assert.Equal("12:01Z 257.0KHZ PLONEIS", pad.CurrentPage.HeaderLine);
            Assert.Equal(MorseNotepadState.MaxPages - 1, pad.AnimSheetPageOneBased);
            Assert.Equal(MorseNotepadState.MaxPages, pad.AnimSheetTotalPages);
        }

        [Fact]
        public void CwPatternSymbolTracker_DecodedLineIsCachedWithZeroVersionChurnAcrossUnchangedTicks()
        {
            byte[] units = CwBeaconAudioMath.BuildUnitPattern(CwBeaconAudioMath.BuildMessage("DFW"));
            var tracker = new CwPatternSymbolTracker();
            var symbols = new List<char>();
            float dotSec = CwBeaconAudioMath.DefaultDotDurationSec;

            // Advance until at least one letter is decoded
            double t = 0.0;
            for (; t < 3.0 && string.IsNullOrEmpty(tracker.DecodedLine); t += 0.02)
                tracker.Step(units, t, dotSec, symbols);

            Assert.False(string.IsNullOrEmpty(tracker.DecodedLine));
            string cachedRef = tracker.DecodedLine;
            int version = tracker.DecodedVersion;

            // Repeated unchanged reads return the exact same string reference and version
            for (int i = 0; i < 60; i++)
            {
                Assert.Same(cachedRef, tracker.DecodedLine);
                Assert.Equal(version, tracker.DecodedVersion);
            }
        }

        [Fact]
        public void NotepadSonneCallsignTracker_IgnoresUnheardMutedCallsignAndDecodesAudibleOne()
        {
            var tracker = new NotepadSonneCallsignTracker();

            // Simulated muted callsign ("LEK"): ClearPendingMorse runs instead of OnAudibleElement
            tracker.ClearPendingMorse();
            // Player unmutes during navigation phase -> no callsign may appear
            tracker.OnAudibleElement(0, NavigationElementType.Dot, false, "LEK");
            Assert.Equal(string.Empty, tracker.DecodedCallsign);

            // Partial callsign interrupted by mute clears pending buffer and never splices
            tracker.OnAudibleElement(0, NavigationElementType.Dot, true, "LEK");
            tracker.ClearPendingMorse();
            tracker.OnAudibleElement(0, NavigationElementType.Dash, true, "LEK");
            tracker.OnAudibleElement(0, NavigationElementType.Dot, false, "LEK");
            Assert.Equal(string.Empty, tracker.DecodedCallsign);

            // Full audible callsign "LEK" (.-.. / . / -.-) decodes cleanly once navigation begins
            string expectedMorse = ".-... -.-".Replace(" ", string.Empty);
            for (int i = 0; i < expectedMorse.Length; i++)
            {
                tracker.OnAudibleElement(
                    0,
                    expectedMorse[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash,
                    true,
                    "LEK");
            }
            tracker.OnAudibleElement(0, NavigationElementType.Dot, false, "LEK");
            Assert.Equal("LEK", tracker.DecodedCallsign);
        }

        [Fact]
        public void NotepadSonneCallsignTracker_DominanceLossPreventsSpliceAndRepeatPopulatesRolloverSheet()
        {
            var tracker = new NotepadSonneCallsignTracker();
            string lek = ".-...-.-";

            // Station 0 sends 'L' (.-..) audibly as dominant, then loses dominance before sending "EK"
            for (int i = 0; i < 4; i++)
                tracker.OnAudibleElement(0, lek[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash, true, "LEK");
            // Unrelated background station 1 losing dominance must not clear station 0
            tracker.ClearPendingForStation(1);
            // Station 0 losing dominance clears its pending 'L' prefix
            tracker.ClearPendingForStation(0);
            for (int i = 4; i < lek.Length; i++)
                tracker.OnAudibleElement(0, lek[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash, true, "LEK");
            tracker.OnAudibleElement(0, NavigationElementType.Dot, false, "LEK");
            Assert.Equal(string.Empty, tracker.DecodedCallsign);

            // First full audible LEK populates sheet 1
            var pad = new MorseNotepadState();
            Assert.True(pad.StartRecording(319.0f, 1, "STAVANGER", 10f));
            for (int i = 0; i < lek.Length; i++)
                tracker.OnAudibleElement(0, lek[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash, true, "LEK");
            tracker.OnAudibleElement(0, NavigationElementType.Dot, false, "LEK");
            int v1 = tracker.DecodedVersion;
            pad.UpdateDecodedHint(tracker.DecodedCallsign);
            Assert.Equal("LEK", pad.CurrentPage.DecodedHint);

            // Fill sheet 1 to trigger automatic rollover to continuation sheet 2
            int fillCount = NotepadPage.MaxColsPerLine * NotepadPage.MaxLinesPerPage + 1;
            for (int i = 0; i < fillCount; i++)
                Assert.True(pad.AppendMorseSymbol('.'));
            Assert.Equal(1, pad.CurrentPageIndex);
            Assert.Null(pad.CurrentPage.DecodedHint);

            // Repeated complete audible LEK bumps version so continuation sheet 2 receives the hint
            for (int i = 0; i < lek.Length; i++)
                tracker.OnAudibleElement(0, lek[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash, true, "LEK");
            tracker.OnAudibleElement(0, NavigationElementType.Dot, false, "LEK");
            Assert.True(tracker.DecodedVersion > v1);
            pad.UpdateDecodedHint(tracker.DecodedCallsign);
            Assert.Equal("LEK", pad.CurrentPage.DecodedHint);
        }

        [Fact]
        public void FillingMaxSheetDuringRecording_StopsWithPadFullReason()
        {
            var pad = new MorseNotepadState();
            for (int p = 0; p < MorseNotepadState.MaxPages - 1; p++)
            {
                Assert.True(pad.RequestFlipForward());
                Assert.True(pad.StepAnimation(1.0f));
            }
            Assert.True(pad.StartRecording(319.0f, 1, "STAVANGER", 10f));

            int capacity = NotepadPage.MaxColsPerLine * NotepadPage.MaxLinesPerPage;
            for (int i = 0; i < capacity; i++)
                Assert.True(pad.AppendMorseSymbol('.'));

            // Next symbol exceeds capacity at 24/24 -> stops cleanly with PadFull reason once
            Assert.False(pad.AppendMorseSymbol('-'));
            Assert.False(pad.IsRecording);
            Assert.Equal(NotepadStopReason.PadFull, pad.LastStopReason);
            Assert.False(pad.AppendMorseSymbol('.'));
        }

        [Fact]
        public void NotepadSonneCallsignTracker_EnforceDominanceAndAudibilityGuardsAllTransitions()
        {
            var tracker = new NotepadSonneCallsignTracker();
            string lek = ".-...-.-";

            // No-op when no station is tracked yet
            tracker.EnforceDominanceAndAudibility(false, -1);
            Assert.Equal(string.Empty, tracker.DecodedCallsign);

            // Audible + same dominant station preserves partial callsign across frames
            for (int i = 0; i < 4; i++)
                tracker.OnAudibleElement(2, lek[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash, true, "LEK");
            tracker.EnforceDominanceAndAudibility(true, 2);
            for (int i = 4; i < lek.Length; i++)
                tracker.OnAudibleElement(2, lek[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash, true, "LEK");
            tracker.OnAudibleElement(2, NavigationElementType.Dot, false, "LEK");
            Assert.Equal("LEK", tracker.DecodedCallsign);
            int decodedVer = tracker.DecodedVersion;

            // Dropping audibility clears pending prefix even without a non-dominant callback
            for (int i = 0; i < 4; i++)
                tracker.OnAudibleElement(2, lek[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash, true, "LEK");
            tracker.EnforceDominanceAndAudibility(false, 2);
            for (int i = 4; i < lek.Length; i++)
                tracker.OnAudibleElement(2, lek[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash, true, "LEK");
            tracker.OnAudibleElement(2, NavigationElementType.Dot, false, "LEK");
            Assert.Equal(decodedVer, tracker.DecodedVersion);

            // Losing dominance (-1 or another station) clears pending prefix even without a callback
            for (int i = 0; i < 4; i++)
                tracker.OnAudibleElement(2, lek[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash, true, "LEK");
            tracker.EnforceDominanceAndAudibility(true, -1);
            for (int i = 4; i < lek.Length; i++)
                tracker.OnAudibleElement(2, lek[i] == '.' ? NavigationElementType.Dot : NavigationElementType.Dash, true, "LEK");
            tracker.OnAudibleElement(2, NavigationElementType.Dot, false, "LEK");
            Assert.Equal(decodedVer, tracker.DecodedVersion);
        }

        [Fact]
        public void StartRecording_DifferentHeaderAdvancesToFreshSheetAndPreservesSnapshotNumbers()
        {
            var pad = new MorseNotepadState();
            Assert.True(pad.StartRecording(319.0f, 1, "12:00Z 319.0KHZ STAVANGER", 10f));
            Assert.True(pad.AppendMorseSymbol('.'));
            Assert.True(pad.StopRecording(NotepadStopReason.FrequencyChanged));

            // Restarting on a new frequency advances cleanly to a fresh sheet instead of mislabeling sheet 1
            Assert.True(pad.StartRecording(257.0f, 1, "12:01Z 257.0KHZ PLONEIS", 55f));
            Assert.Equal(2, pad.PageCount);
            Assert.Equal(1, pad.CurrentPageIndex);
            Assert.Equal("12:01Z 257.0KHZ PLONEIS", pad.CurrentPage.HeaderLine);
            Assert.Equal(NotepadAnimKind.FlipForward, pad.AnimKind);
            Assert.NotNull(pad.AnimSheetPage);
            Assert.Equal("12:00Z 319.0KHZ STAVANGER", pad.AnimSheetPage.HeaderLine);
            Assert.Equal(1, pad.AnimSheetPageOneBased);
            Assert.Equal(1, pad.AnimSheetTotalPages);
            Assert.True(pad.StepAnimation(1.0f));

            // Forward/backward flip and tear snapshots stamp pre-mutation page numbers
            Assert.True(pad.RequestFlipBackward());
            Assert.Equal(1, pad.AnimSheetPageOneBased);
            Assert.Equal(2, pad.AnimSheetTotalPages);
            Assert.True(pad.StepAnimation(1.0f));

            Assert.True(pad.RequestFlipForward());
            Assert.Equal(1, pad.AnimSheetPageOneBased);
            Assert.Equal(2, pad.AnimSheetTotalPages);
            Assert.True(pad.StepAnimation(1.0f));

            Assert.True(pad.RequestFlipForward());
            Assert.True(pad.StepAnimation(1.0f));
            Assert.Equal(3, pad.PageCount);

            Assert.True(pad.RequestFlipBackward());
            Assert.True(pad.StepAnimation(1.0f));
            Assert.Equal(1, pad.CurrentPageIndex);

            Assert.True(pad.RequestTearCurrentPage());
            Assert.Equal(2, pad.AnimSheetPageOneBased);
            Assert.Equal(3, pad.AnimSheetTotalPages);
        }

        [Fact]
        public void UpdateDecodedHint_TrailingWhitespaceDoesNotDirtyContentVersionEveryFrame()
        {
            var pad = new MorseNotepadState();
            Assert.True(pad.StartRecording(138.8f, 0, "NAUEN", 20f));
            int baselineVersion = pad.ContentVersion;

            for (int i = 0; i < 60; i++)
                pad.UpdateDecodedHint("VVV ");

            Assert.Equal("VVV", pad.CurrentPage.DecodedHint);
            Assert.Equal(baselineVersion + 1, pad.ContentVersion);
        }

        [Fact]
        public void AudioSynthesisEngine_CurrentCwCycleTimeSec_AdvancesMonotonically()
        {
            var engine = new AudioSynthesisEngine(42);
            var station = new StationState
            {
                IsNavalCwBeacon = true,
                Gain = 1f,
                CwPatternUnits = CwBeaconAudioMath.BuildUnitPattern(CwBeaconAudioMath.BuildMessage("DFW"))
            };
            var stations = new[] { station };
            var keyers = new[] { new MorseKeyer() };
            var carriers = new[] { new CarrierGenerator(AudioSynthesisEngine.SampleRate) };
            float[] buf = new float[2048 * 2];

            double t0 = engine.CurrentCwCycleTimeSec;
            engine.ProcessAudio(buf, 2, stations, keyers, carriers, true, 0, 1);
            double t1 = engine.CurrentCwCycleTimeSec;
            engine.ProcessAudio(buf, 2, stations, keyers, carriers, true, 0, 1);
            double t2 = engine.CurrentCwCycleTimeSec;

            Assert.Equal(0.0, t0);
            Assert.True(t1 > t0);
            Assert.True(t2 > t1);
        }

        [Fact]
        public void NotepadSheetMath_FlipHingesAtTopEdgeAndTearLiftsCleanly()
        {
            float w = 0.140f;
            float h = 0.195f;
            float x, y, z;

            // Top edge (v = 1) stays pinned to hinge throughout flip
            NotepadSheetMath.EvaluateFlipPoint(0.5f, 1f, 0.5f, true, w, h, out x, out y, out z);
            Assert.InRange(z, h * 0.5f - 0.001f, h * 0.5f + 0.001f);
            Assert.InRange(y, 0f, 0.003f);

            // Bottom edge (v = 0) rises cleanly at mid-flip
            NotepadSheetMath.EvaluateFlipPoint(0.5f, 0f, 0.5f, true, w, h, out x, out y, out z);
            Assert.True(y > 0.15f);

            // Tear drifts right-front and stays finite
            NotepadSheetMath.EvaluateTearPoint(0.2f, 0.8f, 0.7f, w, h, out x, out y, out z);
            Assert.False(float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z));
            Assert.True(y > 0.01f);
        }

        [Fact]
        public void ActionBarLabels_LocalizedAndHoverLingerWorks()
        {
            string rec, prev, next, tear;
            NotepadActionBarLabels.ResolveButtons("ru", false, out rec, out prev, out next, out tear);
            Assert.Contains("Запись", rec);
            Assert.Contains("Вырвать", tear);

            NotepadActionBarLabels.ResolveButtons("ru", true, out rec, out prev, out next, out tear);
            Assert.Contains("Остановить", rec);

            NotepadActionBarLabels.ResolveButtons("de", false, out rec, out prev, out next, out tear);
            Assert.Contains("Morse", rec);

            // While an Enigma radiogram is written by hand the page buttons work on its draft.
            foreach (string lang in new[] { "ru", "de", "en" })
            {
                NotepadActionBarLabels.ResolveDraftButtons(lang, out prev, out next, out tear);
                Assert.StartsWith("←", prev);
                Assert.EndsWith("→", next);
                Assert.StartsWith("✕", tear);
                Assert.NotEqual(NotepadActionBarLabels.FormatDraftTooltip(lang, 1), NotepadActionBarLabels.FormatDraftTooltip(lang, 2));
                Assert.NotEqual(NotepadActionBarLabels.FormatDraftTooltip(lang, 3), NotepadActionBarLabels.FormatButtonTooltip(lang, 3, false));
            }

            float linger = 0f;
            Assert.True(NotepadActionBarLabels.StepHoverVisibility(true, 0.016f, ref linger));
            Assert.True(NotepadActionBarLabels.StepHoverVisibility(false, 0.10f, ref linger));
            Assert.False(NotepadActionBarLabels.StepHoverVisibility(false, 0.40f, ref linger));

            float bx, by;
            Assert.False(NotepadActionBarLabels.TryComputeBarScreenPosition(-200f, 300f, 240f, 60f, 1920f, 1080f, out bx, out by));
            Assert.True(NotepadActionBarLabels.TryComputeBarScreenPosition(960f, 540f, 240f, 60f, 1920f, 1080f, out bx, out by));

            // 5th hand button + always-visible bar while held in hands
            string hand;
            NotepadActionBarLabels.ResolveButtons("ru", false, false, out rec, out prev, out next, out tear, out hand);
            Assert.Contains("В руки", hand);
            NotepadActionBarLabels.ResolveButtons("ru", true, true, out rec, out prev, out next, out tear, out hand);
            Assert.Contains("На стол", hand);
            Assert.Contains("взять в руки", NotepadActionBarLabels.FormatHoverTooltip("ru", 1, 2, false, false));
            Assert.Contains("на стол", NotepadActionBarLabels.FormatHoverTooltip("ru", 1, 2, true, true));

            float inHandsLinger = 0f;
            Assert.True(NotepadActionBarLabels.StepHoverVisibility(true, false, 1.0f, ref inHandsLinger));
        }

        [Fact]
        public void NotepadHandPoseState_PickUpPutDownAndForceResetTransitionCleanly()
        {
            var pose = new NotepadHandPoseState();
            Assert.Equal(NotepadHandMode.OnDesk, pose.Mode);
            Assert.False(pose.IsReadingOrTransitioning);
            Assert.False(pose.IsFocusedInHands);

            Assert.True(pose.RequestPickUp());
            Assert.False(pose.RequestPickUp());
            Assert.Equal(NotepadHandMode.RaisingToHands, pose.Mode);
            Assert.True(pose.IsReadingOrTransitioning);
            Assert.True(pose.IsFocusedInHands);

            pose.Step(NotepadHandPoseState.TransitionDurationSec * 0.5f);
            Assert.InRange(pose.PoseLerp01, 0.45f, 0.55f);
            pose.Step(NotepadHandPoseState.TransitionDurationSec);
            Assert.Equal(NotepadHandMode.InHands, pose.Mode);
            Assert.Equal(1f, pose.PoseLerp01);

            Assert.True(pose.RequestPutDown());
            Assert.Equal(NotepadHandMode.ReturningToDesk, pose.Mode);
            Assert.True(pose.IsReadingOrTransitioning);
            Assert.False(pose.IsFocusedInHands);

            // Re-picking up mid-return cleanly reverses back to hands
            pose.Step(NotepadHandPoseState.TransitionDurationSec * 0.4f);
            Assert.True(pose.RequestPickUp());
            Assert.Equal(NotepadHandMode.RaisingToHands, pose.Mode);
            pose.Step(NotepadHandPoseState.TransitionDurationSec);
            Assert.Equal(NotepadHandMode.InHands, pose.Mode);

            pose.ForceResetToDesk();
            Assert.Equal(NotepadHandMode.OnDesk, pose.Mode);
            Assert.Equal(0f, pose.PoseLerp01);
            Assert.False(pose.IsReadingOrTransitioning);
        }

        [Fact]
        public void NotepadSheetStrings_LocalizesRussianGermanAndEnglish()
        {
            string title, sheetTag, recTag, counts, decodedPrefix, listening;

            NotepadSheetStrings.ResolveSheetLabels("ru", 1, 3, 12, 8, 2,
                out title, out sheetTag, out recTag, out counts, out decodedPrefix, out listening);
            Assert.Equal("РАДИОБЛОКНОТ", title);
            Assert.Equal("ЛИСТ 1/3", sheetTag);
            Assert.Equal("ЗАП", recTag);
            Assert.Equal("ТОЧ:12  ТИРЕ:8  ПЛ:2", counts);
            Assert.Equal("ТЕКСТ: ", decodedPrefix);
            Assert.Contains("ПРИЁМ", listening);
            Assert.Equal("КГЦ", NotepadSheetStrings.FrequencyUnit("ru"));

            NotepadSheetStrings.ResolveSheetLabels("de", 2, 4, 5, 7, 0,
                out title, out sheetTag, out recTag, out counts, out decodedPrefix, out listening);
            Assert.Equal("FUNK-NOTIZBLOCK", title);
            Assert.Equal("BLATT 2/4", sheetTag);
            Assert.Equal("AUFN", recTag);
            Assert.Equal("PKT:5  STR:7", counts);
            Assert.Equal("KHZ", NotepadSheetStrings.FrequencyUnit("de"));

            NotepadSheetStrings.ResolveSheetLabels("en", 1, 1, 3, 4, 1,
                out title, out sheetTag, out recTag, out counts, out decodedPrefix, out listening);
            Assert.Equal("RADIO NOTEPAD", title);
            Assert.Equal("SHEET 1/1", sheetTag);
            Assert.Equal("REC", recTag);
            Assert.Equal("DOT:3  DASH:4  DF:1", counts);
            Assert.Equal("TXT: ", decodedPrefix);

            // UBOAT ILocale.Language returns full names ("Russian", "German"), not ISO codes
            NotepadSheetStrings.ResolveSheetLabels("Russian", 1, 2, 4, 6, 0,
                out title, out sheetTag, out recTag, out counts, out decodedPrefix, out listening);
            Assert.Equal("РАДИОБЛОКНОТ", title);
            Assert.Equal("ЛИСТ 1/2", sheetTag);
            Assert.Equal("КГЦ", NotepadSheetStrings.FrequencyUnit("Russian"));

            string recBtn, prevBtn, nextBtn, tearBtn, handBtn;
            NotepadActionBarLabels.ResolveButtons("Russian", false, false, out recBtn, out prevBtn, out nextBtn, out tearBtn, out handBtn);
            Assert.Contains("Запись", recBtn);
            Assert.Contains("В руки", handBtn);
            Assert.Contains("Блокнот Морзе", NotepadActionBarLabels.FormatHoverTooltip("Russian", 1, 1, false, false));
            Assert.Contains("Блокнот полон", NotepadActionBarLabels.FormatStopFeedback("Russian", NotepadStopReason.PadFull));

            NotepadSheetStrings.ResolveSheetLabels("German", 1, 1, 1, 2, 0,
                out title, out sheetTag, out recTag, out counts, out decodedPrefix, out listening);
            Assert.Equal("FUNK-NOTIZBLOCK", title);
            NotepadActionBarLabels.ResolveButtons("German", false, false, out recBtn, out prevBtn, out nextBtn, out tearBtn, out handBtn);
            Assert.Contains("Nehmen", handBtn);
        }
    }
}
