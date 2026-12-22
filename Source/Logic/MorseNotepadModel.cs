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
        internal string TelegramCopy { get; set; }
        internal string TelegramMark { get; set; }
        internal bool TelegramGrouped { get; set; }
        internal int DotCount { get; private set; }
        internal int DashCount { get; private set; }
        internal int LongDashCount { get; private set; }
        internal IReadOnlyList<string> Lines { get { return lines; } }

        internal bool IsEmpty
        {
            get { return string.IsNullOrEmpty(HeaderLine) && lines.Count == 0 && TelegramCopy == null; }
        }

        internal bool HasRecordedContent
        {
            get { return lines.Count > 0 || TelegramCopy != null; }
        }

        internal bool IsFull
        {
            get
            {
                return lines.Count >= MaxLinesPerPage
                    && lines[lines.Count - 1].Length >= MaxColsPerLine;
            }
        }

        // A loose working sheet has its own cursor and may contain skipped rows.
        // It is never added to the stored pages or used for beacon recording.
        private int? draftRow, draftColumn;

        internal int CursorLineIndex => draftRow ?? (lines.Count > 0 ? lines.Count - 1 : 0);
        internal int CursorColumnIndex => draftColumn ?? (lines.Count > 0 ? lines[lines.Count - 1].Length : 0);

        internal static NotepadPage Draft(string date, Func<int, string> writtenGroup, int group, int total, int pen)
        {
            if (writtenGroup == null || group < 0 || group >= total || pen < 0 || pen > MaxColsPerLine)
                return null;
            int start = group - group % MaxLinesPerPage;
            var page = new NotepadPage(-1) { draftRow = group - start, draftColumn = pen };
            page.StampHeader(date + " QTC");
            for (int i = start; i < total && page.lines.Count < MaxLinesPerPage; i++)
            {
                string row = writtenGroup(i);
                if (row == null || row.Length > MaxColsPerLine) return null;
                foreach (char c in row)
                {
                    if (c != '.' && c != '-' && c != ' ') return null;
                    page.CountSymbol(c);
                }
                page.lines.Add(row);
            }
            return page;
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
            copy.TelegramCopy = TelegramCopy;
            copy.TelegramMark = TelegramMark;
            copy.TelegramGrouped = TelegramGrouped;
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

        internal int BeginTelegram(string header)
        {
            if (IsRecording || IsAnimating) return 0;
            if (!CurrentPage.IsEmpty && !AdvanceToFreshBlankPageForRecording(header)) return 0;
            CurrentPage.StampHeader(header);
            CurrentPage.TelegramCopy = "";
            ContentVersion++;
            return CurrentPage.Id;
        }

        internal bool WriteTelegram(int pageId, string copy, string mark)
        {
            if (IsAnimating || IsRecording || CurrentPage.Id != pageId || CurrentPage.TelegramCopy == null) return false;
            if (CurrentPage.TelegramCopy == copy && CurrentPage.TelegramMark == mark) return true;
            CurrentPage.TelegramCopy = copy;
            CurrentPage.TelegramMark = mark;
            ContentVersion++;
            return true;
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

            BeginSession(freqKHz, bandIndex, dialDeg);
            activeSessionHeader = normalizedHeader;
            CurrentPage.StampHeader(activeSessionHeader);
            return true;
        }

        // REC listens without reserving or stamping a page. A verified handwritten
        // copy is filed later, even if the operator has to keep it on the cipher form.
        internal bool ListenForManualCopy(float freqKHz, int bandIndex, float dialDeg)
        {
            if (IsRecording || IsAnimating || float.IsNaN(freqKHz) || float.IsInfinity(freqKHz)) return false;
            BeginSession(freqKHz, bandIndex, dialDeg);
            return true;
        }

        private void BeginSession(float freqKHz, int bandIndex, float dialDeg)
        {
            IsRecording = true;
            RecordingFreqKHz = freqKHz;
            RecordingBandIndex = bandIndex;
            hasRecordingDialDeg = !float.IsNaN(dialDeg) && !float.IsInfinity(dialDeg);
            recordingDialDeg = hasRecordingDialDeg ? dialDeg : 0f;
            LastStopReason = NotepadStopReason.None;
            ContentVersion++;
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

        // Preserve every Morse page. A finite Enigma reception gets numbered
        // letter-copy leaves only after the recorder has finished.
        internal bool AppendEnigmaCopyLeaves(string decoded)
        {
            if(IsRecording || string.IsNullOrWhiteSpace(decoded))return false;
            string[] groups=decoded.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            foreach(string group in groups)
            {
                if(group.Length>4)return false;
                foreach(char c in group)if(c<'A'||c>'Z')return false;
            }
            const int size=30;
            int count=(groups.Length+size-1)/size;
            if(pages.Count+count>MaxPages)return false;
            for(int p=0;p<count;p++)
            {
                var page=new NotepadPage(nextPageId++);
                page.StampHeader("MORSE > FUNKGRUPPEN "+(p+1)+"/"+count);
                int offset=p*size;
                page.TelegramGrouped=true;
                page.TelegramCopy=string.Join(" ",groups,offset,Math.Min(size,groups.Length-offset));
                pages.Insert(CurrentPageIndex+p+1,page);
            }
            ContentVersion++;
            return true;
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
}
