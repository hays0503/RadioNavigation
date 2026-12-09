using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    internal enum DeskBookState
    {
        RestingClosed = 0,
        MovingToReader = 1,
        ClosedInHand = 2,
        OpeningCover = 3,
        OpenReading = 4,
        ClosingCover = 5,
        ReturningToDesk = 6,
        PlacingOpenOnDesk = 7,
        RestingOpenOnDesk = 8,
        PickingUpOpen = 9,
        ClosingCoverOnDesk = 10
    }

    internal struct BookTocEntry
    {
        public string ChapterId;
        public string Label;
        public int TargetSpread;
        public float UMin;
        public float VMin;
        public float UMax;
        public float VMax;

        internal bool ContainsUv(float u, float v)
        {
            return u >= UMin && u <= UMax && v >= VMin && v <= VMax;
        }
    }

    internal sealed class BookMetadata
    {
        public string BookId;
        public string Language;
        public string Title;
        public int PageCount;
        public int SpreadCount;
        public int TocPageIndex;
        public readonly List<BookTocEntry> TocEntries = new List<BookTocEntry>();

        internal int FindTocEntryAtUv(int pageIndex, float u, float v)
        {
            if (pageIndex != TocPageIndex)
                return -1;
            for (int i = 0; i < TocEntries.Count; i++)
            {
                if (TocEntries[i].ContainsUv(u, v))
                    return i;
            }
            return -1;
        }
    }

    /// <summary>
    /// Self-contained parser for compiled Books/&lt;id&gt;/compiled/&lt;lang&gt;/meta.json
    /// supporting objects, arrays, strings, and numbers without external JSON deps.
    /// </summary>
    internal static class BookMetadataParser
    {
        internal static BookMetadata Parse(string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;

            int pos = 0;
            if (!(ParseValue(json, ref pos) is Dictionary<string, object> root))
                return null;

            BookMetadata meta = new BookMetadata
            {
                BookId = ReadString(root, "bookId"),
                Language = ReadString(root, "language"),
                Title = ReadString(root, "title"),
                PageCount = ReadInt(root, "pageCount", 2),
                SpreadCount = ReadInt(root, "spreadCount", 1),
                TocPageIndex = ReadInt(root, "tocPageIndex", -1)
            };

            List<object> entries = root.ContainsKey("tocEntries") ? root["tocEntries"] as List<object> : null;
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if (!(entries[i] is Dictionary<string, object> item))
                        continue;
                    meta.TocEntries.Add(new BookTocEntry
                    {
                        ChapterId = ReadString(item, "chapterId"),
                        Label = ReadString(item, "label"),
                        TargetSpread = ReadInt(item, "targetSpread", 0),
                        UMin = ReadFloat(item, "uMin"),
                        VMin = ReadFloat(item, "vMin"),
                        UMax = ReadFloat(item, "uMax"),
                        VMax = ReadFloat(item, "vMax")
                    });
                }
            }
            return meta;
        }

        private static object ParseValue(string s, ref int pos)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length)
                return null;
            char ch = s[pos];
            if (ch == '{') return ParseObject(s, ref pos);
            if (ch == '[') return ParseArray(s, ref pos);
            if (ch == '"') return ParseString(s, ref pos);
            return ParseNumber(s, ref pos);
        }

        private static Dictionary<string, object> ParseObject(string s, ref int pos)
        {
            Dictionary<string, object> dict = new Dictionary<string, object>(StringComparer.Ordinal);
            pos++;
            SkipWs(s, ref pos);
            if (pos < s.Length && s[pos] == '}')
            {
                pos++;
                return dict;
            }
            while (pos < s.Length)
            {
                SkipWs(s, ref pos);
                string key = ParseString(s, ref pos);
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == ':')
                    pos++;
                dict[key] = ParseValue(s, ref pos);
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == ',')
                {
                    pos++;
                    continue;
                }
                if (pos < s.Length && s[pos] == '}')
                    pos++;
                break;
            }
            return dict;
        }

        private static List<object> ParseArray(string s, ref int pos)
        {
            List<object> list = new List<object>();
            pos++;
            SkipWs(s, ref pos);
            if (pos < s.Length && s[pos] == ']')
            {
                pos++;
                return list;
            }
            while (pos < s.Length)
            {
                list.Add(ParseValue(s, ref pos));
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == ',')
                {
                    pos++;
                    continue;
                }
                if (pos < s.Length && s[pos] == ']')
                    pos++;
                break;
            }
            return list;
        }

        private static string ParseString(string s, ref int pos)
        {
            if (pos >= s.Length || s[pos] != '"')
                return string.Empty;
            pos++;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            while (pos < s.Length)
            {
                char c = s[pos++];
                if (c == '"')
                    return sb.ToString();
                if (c == '\\' && pos < s.Length)
                    sb.Append(ParseEscape(s, ref pos));
                else
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static char ParseEscape(string s, ref int pos)
        {
            char esc = s[pos++];
            if (esc == 'n') return '\n';
            if (esc == 'r') return '\r';
            if (esc == 't') return '\t';
            if (esc == 'u' && pos + 4 <= s.Length)
            {
                string hex = s.Substring(pos, 4);
                pos += 4;
                int code;
                if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                    return (char)code;
            }
            return esc;
        }

        private static double ParseNumber(string s, ref int pos)
        {
            int start = pos;
            while (pos < s.Length && IsNumberChar(s[pos]))
                pos++;
            double val;
            string token = s.Substring(start, pos - start);
            return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out val) ? val : 0.0;
        }

        private static bool IsNumberChar(char c)
        {
            return (c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E';
        }

        private static void SkipWs(string s, ref int pos)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos]))
                pos++;
        }

        private static string ReadString(Dictionary<string, object> dict, string key)
        {
            object val;
            return dict.TryGetValue(key, out val) && val != null ? Convert.ToString(val, CultureInfo.InvariantCulture) : string.Empty;
        }

        private static int ReadInt(Dictionary<string, object> dict, string key, int fallback)
        {
            object val;
            if (!dict.TryGetValue(key, out val) || val == null)
                return fallback;
            return Convert.ToInt32(val, CultureInfo.InvariantCulture);
        }

        private static float ReadFloat(Dictionary<string, object> dict, string key)
        {
            object val;
            if (!dict.TryGetValue(key, out val) || val == null)
                return 0f;
            return Convert.ToSingle(val, CultureInfo.InvariantCulture);
        }
    }

    internal struct BookStepResult
    {
        public bool StartedCoverOpen;
        public bool StartedCoverClose;
        public bool StartedPageFlip;
        public bool CompletedPageFlip;
        public bool VisualPagesChanged;
    }

    /// <summary>
    /// Pure state machine for interactive 3D desk books:
    /// RestingClosed -&gt; MovingToReader -&gt; ClosedInHand -&gt; OpeningCover -&gt; OpenReading
    /// with forward/backward page turns, fast multi-flip chapter jumps from TOC, and Esc close.
    /// </summary>
    internal sealed class BookNavigationState
    {
        internal const float MoveDurationSec = 0.42f;
        internal const float CoverDurationSec = 0.45f;
        internal const float NormalFlipDurationSec = 0.42f;
        internal const float FastFlipDurationSec = 0.16f;
        internal const int MaxStaggeredChapterFlips = 3;

        private readonly int spreadCount;
        private DeskBookState state = DeskBookState.RestingClosed;
        private float poseLerp01;
        private float coverOpen01;
        private int currentSpread;
        private int flipOriginSpread;
        private int flipDestSpread;
        private int pendingGoalSpread;
        private int remainingChapterFlips;
        private bool isFlipping;
        private bool flipForward;
        private float flipProgress01;
        private float activeFlipDuration = NormalFlipDurationSec;
        private bool openAfterMovingToReader;

        internal BookNavigationState(int totalSpreads)
        {
            spreadCount = Math.Max(1, totalSpreads);
            pendingGoalSpread = 0;
        }

        internal DeskBookState State { get { return state; } }
        internal float PoseLerp01 { get { return poseLerp01; } }
        internal float CoverOpen01 { get { return coverOpen01; } }
        internal int CurrentSpread { get { return currentSpread; } }
        internal int SpreadCount { get { return spreadCount; } }
        internal bool IsFlipping { get { return isFlipping; } }
        internal bool FlipForward { get { return flipForward; } }
        internal float FlipProgress01 { get { return flipProgress01; } }
        internal bool IsActiveForReader
        {
            get
            {
                return state != DeskBookState.RestingClosed
                    && state != DeskBookState.RestingOpenOnDesk
                    && state != DeskBookState.ClosingCoverOnDesk;
            }
        }

        internal bool IsOpenInteractive
        {
            get { return state == DeskBookState.OpenReading || state == DeskBookState.RestingOpenOnDesk; }
        }

        internal bool IsLyingOpenOnDesk
        {
            get { return state == DeskBookState.RestingOpenOnDesk; }
        }

        internal int LeftStaticPageIndex
        {
            get
            {
                if (!isFlipping)
                    return currentSpread * 2;
                return flipForward ? flipOriginSpread * 2 : flipDestSpread * 2;
            }
        }

        internal int RightStaticPageIndex
        {
            get
            {
                if (!isFlipping)
                    return currentSpread * 2 + 1;
                return flipForward ? flipDestSpread * 2 + 1 : flipOriginSpread * 2 + 1;
            }
        }

        internal int TurningFrontPageIndex
        {
            get
            {
                return flipForward ? flipOriginSpread * 2 + 1 : flipDestSpread * 2 + 1;
            }
        }

        internal int TurningBackPageIndex
        {
            get
            {
                return flipForward ? flipDestSpread * 2 : flipOriginSpread * 2;
            }
        }

        internal float TurningCurlT
        {
            get
            {
                float eased = SmoothStep(flipProgress01);
                return flipForward ? eased : (1f - eased);
            }
        }

        internal static string ResolveLanguageCode(string gameLanguage)
        {
            if (string.Equals(gameLanguage, "Russian", StringComparison.OrdinalIgnoreCase))
                return "ru";
            if (string.Equals(gameLanguage, "German", StringComparison.OrdinalIgnoreCase))
                return "de";
            return "en";
        }

        internal static void ComputeStackRatios(int spread, int totalSpreads, out float leftRatio, out float rightRatio)
        {
            int maxIdx = Math.Max(1, totalSpreads - 1);
            float t = Clamp01((float)spread / maxIdx);
            leftRatio = 0.08f + 0.84f * t;
            rightRatio = 0.92f - 0.84f * t;
        }

        internal bool ClickRestingBook()
        {
            if (state != DeskBookState.RestingClosed)
                return false;
            openAfterMovingToReader = false;
            state = DeskBookState.MovingToReader;
            return true;
        }

        internal bool PickUpAndOpen()
        {
            if (state != DeskBookState.RestingClosed)
                return false;
            openAfterMovingToReader = true;
            // Reopens at the spread the reader left (bookmark), not the title page.
            pendingGoalSpread = currentSpread;
            isFlipping = false;
            state = DeskBookState.MovingToReader;
            return true;
        }

        internal bool ClickClosedInHand()
        {
            if (state != DeskBookState.ClosedInHand)
                return false;
            state = DeskBookState.OpeningCover;
            pendingGoalSpread = currentSpread;
            isFlipping = false;
            return true;
        }

        internal bool PlaceOpenOnDesk()
        {
            if (state != DeskBookState.OpenReading)
                return false;
            isFlipping = false;
            remainingChapterFlips = 0;
            state = DeskBookState.PlacingOpenOnDesk;
            return true;
        }

        internal bool PickUpOpenFromDesk()
        {
            if (state != DeskBookState.RestingOpenOnDesk)
                return false;
            isFlipping = false;
            remainingChapterFlips = 0;
            state = DeskBookState.PickingUpOpen;
            return true;
        }

        internal bool CloseOnDesk()
        {
            if (state == DeskBookState.ClosingCoverOnDesk)
                return true;
            if (state != DeskBookState.RestingOpenOnDesk)
                return false;
            isFlipping = false;
            remainingChapterFlips = 0;
            state = DeskBookState.ClosingCoverOnDesk;
            return true;
        }

        internal bool ClickLeftPage(int tocTargetSpread)
        {
            if (!IsOpenInteractive)
                return false;
            if (tocTargetSpread >= 0)
                return JumpToSpread(tocTargetSpread);
            if (isFlipping)
                return false;
            if (currentSpread <= 0)
                return RequestClose();
            int dest = currentSpread - 1;
            pendingGoalSpread = dest;
            remainingChapterFlips = 0;
            return StartSingleFlip(dest, NormalFlipDurationSec);
        }

        internal bool ClickRightPage(int tocTargetSpread)
        {
            if (!IsOpenInteractive)
                return false;
            if (tocTargetSpread >= 0)
                return JumpToSpread(tocTargetSpread);
            if (isFlipping)
                return false;
            if (currentSpread >= spreadCount - 1)
                return false;
            int dest = currentSpread + 1;
            pendingGoalSpread = dest;
            remainingChapterFlips = 0;
            return StartSingleFlip(dest, NormalFlipDurationSec);
        }

        internal bool JumpToSpread(int targetSpread)
        {
            if (!IsOpenInteractive)
                return false;
            int clamped = ClampSpread(targetSpread);
            if (clamped == currentSpread && !isFlipping)
                return false;

            pendingGoalSpread = clamped;
            if (isFlipping)
                return true;

            int delta = Math.Abs(clamped - currentSpread);
            if (delta <= 1)
            {
                remainingChapterFlips = 0;
                return StartSingleFlip(clamped, NormalFlipDurationSec);
            }

            remainingChapterFlips = Math.Min(MaxStaggeredChapterFlips, delta) - 1;
            int stepDest = ComputeIntermediateSpread(currentSpread, clamped, remainingChapterFlips);
            return StartSingleFlip(stepDest, FastFlipDurationSec);
        }

        internal bool RequestClose()
        {
            openAfterMovingToReader = false;
            if (state == DeskBookState.RestingClosed || state == DeskBookState.ReturningToDesk)
                return false;
            if (state == DeskBookState.RestingOpenOnDesk || state == DeskBookState.ClosingCoverOnDesk)
                return CloseOnDesk();
            isFlipping = false;
            remainingChapterFlips = 0;
            if (state == DeskBookState.OpenReading
                || state == DeskBookState.OpeningCover
                || state == DeskBookState.PlacingOpenOnDesk
                || state == DeskBookState.PickingUpOpen)
            {
                state = DeskBookState.ClosingCover;
                return true;
            }
            if (state == DeskBookState.ClosingCover)
                return true;
            state = DeskBookState.ReturningToDesk;
            return true;
        }

        internal void ForceResetToDesk()
        {
            state = DeskBookState.RestingClosed;
            poseLerp01 = 0f;
            coverOpen01 = 0f;
            pendingGoalSpread = currentSpread;
            remainingChapterFlips = 0;
            isFlipping = false;
            flipProgress01 = 0f;
            openAfterMovingToReader = false;
        }

        /// <summary>Snaps a closed volume straight to lying open on its desk spot at the remembered spread.</summary>
        internal bool ForceOpenOnDesk()
        {
            if (state != DeskBookState.RestingClosed)
                return false;
            state = DeskBookState.RestingOpenOnDesk;
            poseLerp01 = 0f;
            coverOpen01 = 1f;
            pendingGoalSpread = currentSpread;
            remainingChapterFlips = 0;
            isFlipping = false;
            flipProgress01 = 0f;
            openAfterMovingToReader = false;
            return true;
        }

        internal BookStepResult Step(float dt)
        {
            BookStepResult res = new BookStepResult();
            if (dt <= 0f)
                return res;

            if (StepPoseTransition(dt))
                return res;
            if (StepCoverTransition(dt, ref res))
                return res;
            if (IsOpenInteractive && isFlipping)
                StepFlip(dt, ref res);

            return res;
        }

        private bool StepPoseTransition(float dt)
        {
            if (state == DeskBookState.MovingToReader)
            {
                DeskBookState next = openAfterMovingToReader ? DeskBookState.OpeningCover : DeskBookState.ClosedInHand;
                StepMove(dt, true, next);
                if (state == DeskBookState.OpeningCover)
                    openAfterMovingToReader = false;
                return true;
            }
            if (state == DeskBookState.ReturningToDesk)
            {
                StepMove(dt, false, DeskBookState.RestingClosed);
                return true;
            }
            if (state == DeskBookState.PlacingOpenOnDesk)
            {
                StepMove(dt, false, DeskBookState.RestingOpenOnDesk);
                return true;
            }
            if (state == DeskBookState.PickingUpOpen)
            {
                StepMove(dt, true, DeskBookState.OpenReading);
                return true;
            }
            return false;
        }

        private bool StepCoverTransition(float dt, ref BookStepResult res)
        {
            if (state == DeskBookState.OpeningCover)
            {
                StepCover(dt, true, DeskBookState.OpenReading, ref res);
                return true;
            }
            if (state == DeskBookState.ClosingCover)
            {
                StepCover(dt, false, DeskBookState.ReturningToDesk, ref res);
                return true;
            }
            if (state == DeskBookState.ClosingCoverOnDesk)
            {
                StepCover(dt, false, DeskBookState.RestingClosed, ref res);
                return true;
            }
            return false;
        }

        private void StepMove(float dt, bool toReader, DeskBookState doneState)
        {
            float delta = dt / MoveDurationSec;
            poseLerp01 = Clamp01(poseLerp01 + (toReader ? delta : -delta));
            if ((toReader && poseLerp01 >= 1f) || (!toReader && poseLerp01 <= 0f))
                state = doneState;
        }

        private void StepCover(float dt, bool opening, DeskBookState doneState, ref BookStepResult res)
        {
            float delta = dt / CoverDurationSec;
            bool wasZero = coverOpen01 <= 0f;
            bool wasOne = coverOpen01 >= 1f;
            coverOpen01 = Clamp01(coverOpen01 + (opening ? delta : -delta));
            if (opening && wasZero)
                res.StartedCoverOpen = true;
            if (!opening && wasOne)
                res.StartedCoverClose = true;

            if (opening && coverOpen01 >= 1f)
            {
                state = doneState;
                res.VisualPagesChanged = true;
            }
            else if (!opening && coverOpen01 <= 0f)
            {
                state = doneState;
            }
        }

        private void StepFlip(float dt, ref BookStepResult res)
        {
            flipProgress01 += dt / Math.Max(0.05f, activeFlipDuration);
            if (flipProgress01 < 1f)
                return;

            currentSpread = flipDestSpread;
            isFlipping = false;
            flipProgress01 = 0f;
            res.CompletedPageFlip = true;
            res.VisualPagesChanged = true;

            if (currentSpread != pendingGoalSpread)
            {
                if (remainingChapterFlips > 0)
                    remainingChapterFlips--;
                int nextDest = ComputeIntermediateSpread(currentSpread, pendingGoalSpread, remainingChapterFlips);
                StartSingleFlip(nextDest, FastFlipDurationSec);
                res.StartedPageFlip = true;
            }
        }

        private bool StartSingleFlip(int destSpread, float durationSec)
        {
            int clamped = ClampSpread(destSpread);
            if (clamped == currentSpread)
                return false;
            flipOriginSpread = currentSpread;
            flipDestSpread = clamped;
            flipForward = clamped > currentSpread;
            flipProgress01 = 0f;
            activeFlipDuration = durationSec;
            isFlipping = true;
            return true;
        }

        private int ComputeIntermediateSpread(int from, int goal, int flipsAfterThis)
        {
            if (flipsAfterThis <= 0)
                return goal;
            int step = (goal - from) / (flipsAfterThis + 1);
            if (step == 0)
                step = goal > from ? 1 : -1;
            return ClampSpread(from + step);
        }

        private int ClampSpread(int spread)
        {
            if (spread < 0) return 0;
            if (spread >= spreadCount) return spreadCount - 1;
            return spread;
        }

        internal static float SmoothStep(float t)
        {
            float c = Clamp01(t);
            return c * c * (3f - 2f * c);
        }

        internal static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }
    }

    /// <summary>
    /// Pure Skyrim-style page-curl kinematics: computes 3D local vertex positions
    /// for a book leaf sweeping from right (+X, t=0) to left (-X, t=1) with natural
    /// diagonal corner peel and open-book spine arch. Zero Unity dependencies.
    /// </summary>
    internal static class BookPageCurlMath
    {
        internal const float OpenBookArchHeightM = 0.0085f;
        internal const float OpenMinEdgeHeightM = 0.0028f;
        internal const float OpenMaxEdgeHeightM = 0.0092f;
        internal const float OpenPagePullInM = 0.0105f;
        internal const float CoverOpenAngleDeg = 180f;
        internal const float CornerLagU = 0.16f;
        internal const float CornerLagV = 0.12f;

        internal static void ComputeOpenEdgeHeights(
            int spread,
            int totalSpreads,
            float coverOpen01,
            out float leftEdgeHeightM,
            out float rightEdgeHeightM)
        {
            float leftRatio, rightRatio;
            BookNavigationState.ComputeStackRatios(spread, totalSpreads, out leftRatio, out rightRatio);
            float open = BookNavigationState.Clamp01(coverOpen01);
            float span = OpenMaxEdgeHeightM - OpenMinEdgeHeightM;
            leftEdgeHeightM = (OpenMinEdgeHeightM + span * leftRatio) * open;
            rightEdgeHeightM = OpenMinEdgeHeightM + span * (1f - open + rightRatio * open);
        }

        internal static float ComputeEffectiveOpenPageWidth(float pageWidth, float archScale)
        {
            return pageWidth - OpenPagePullInM * BookNavigationState.Clamp01(archScale);
        }

        internal static void EvaluateStaticPagePoint(
            float pageWidth,
            float pageHeight,
            bool isLeftPage,
            float u,
            float v,
            out float x,
            out float y,
            out float z)
        {
            EvaluateStaticPagePoint(pageWidth, pageHeight, isLeftPage, u, v, 0f, 1f, out x, out y, out z);
        }

        internal static void EvaluateStaticPagePoint(
            float pageWidth,
            float pageHeight,
            bool isLeftPage,
            float u,
            float v,
            float sideEdgeHeight,
            float archScale,
            out float x,
            out float y,
            out float z)
        {
            // u in [0..1] left->right on the printed page; distance from spine is distU in [0..1].
            // Both left and right pages meet at y = 0 at distU = 0 (shared bound spine valley, zero cliff).
            // Curved open pages foreshorten horizontally by OpenPagePullInM so fanned lower pages show cleanly.
            float distU = isLeftPage ? (1f - u) : u;
            float sign = isLeftPage ? -1f : 1f;
            float effW = ComputeEffectiveOpenPageWidth(pageWidth, archScale);
            float inv = 1f - distU;
            float spineRise = 1f - inv * inv * inv;
            float arch = OpenBookArchHeightM * archScale * (float)Math.Sin(Math.PI * Math.Pow(distU, 0.72));
            x = sign * distU * effW;
            y = sideEdgeHeight * spineRise + arch;
            z = (v - 0.5f) * pageHeight;
        }

        internal static void EvaluateTurningPagePoint(
            float pageWidth,
            float pageHeight,
            float uFromSpine,
            float vBottomToTop,
            float curlT,
            out float x,
            out float y,
            out float z)
        {
            EvaluateTurningPagePoint(pageWidth, pageHeight, uFromSpine, vBottomToTop, curlT, 0f, 0f, out x, out y, out z);
        }

        internal static void EvaluateTurningPagePoint(
            float pageWidth,
            float pageHeight,
            float uFromSpine,
            float vBottomToTop,
            float curlT,
            float rightEdgeHeight,
            float leftEdgeHeight,
            out float x,
            out float y,
            out float z)
        {
            float t = BookNavigationState.Clamp01(curlT);
            // Outer edge (u=1) and bottom corner (v=0) trail the spine & top corner slightly (Skyrim peel).
            float lag = CornerLagU * uFromSpine + CornerLagV * (1f - vBottomToTop);
            float scale = 1f + CornerLagU + CornerLagV;
            float localT = BookNavigationState.Clamp01(t * scale - lag);
            float eased = BookNavigationState.SmoothStep(localT);

            // Base swing angle: 0 rad = flat right (+X), PI rad = flat left (-X)
            double angle = eased * Math.PI;
            double liftFactor = Math.Sin(angle);

            // Subtle flexible S-bend along u while mid-air
            double bendRad = 0.28 * liftFactor * Math.Sin(Math.PI * uFromSpine);
            double effAngle = angle - bendRad * (1.0 - 0.5 * uFromSpine);
            double r = uFromSpine * ComputeEffectiveOpenPageWidth(pageWidth, 1f);

            // Blend seamlessly into open-book spine valley + arch at both rest endpoints (t=0 and t=1)
            double inv = 1.0 - uFromSpine;
            double spineRise = 1.0 - inv * inv * inv;
            double targetEdgeH = rightEdgeHeight + (leftEdgeHeight - rightEdgeHeight) * eased;
            double restProfile = (targetEdgeH * spineRise + OpenBookArchHeightM * Math.Sin(Math.PI * Math.Pow(uFromSpine, 0.72))) * (1.0 - liftFactor);
            double dynamicLift = 0.012 * liftFactor * Math.Sin(Math.PI * uFromSpine);

            x = (float)(r * Math.Cos(effAngle));
            y = (float)(r * Math.Sin(effAngle) + restProfile + dynamicLift);
            // Slight organic diagonal Z-skew at mid-turn
            z = (vBottomToTop - 0.5f) * pageHeight + (float)(0.0045 * liftFactor * uFromSpine * (0.5 - vBottomToTop));
        }
    }

    /// <summary>
    /// Pure camera-plane hand-panning math for holding and repositioning the 3D manual with RMB drag.
    /// </summary>
    internal static class BookHandPanMath
    {
        internal const float MaxPanRightM = 0.175f;
        internal const float MaxPanUpM = 0.125f;
        internal const float DragThresholdPx = 6f;

        internal static void StepPan(
            ref float panRightM,
            ref float panUpM,
            float deltaPxX,
            float deltaPxY,
            float readingDistanceM,
            float screenHeightPx,
            float cameraFovDeg)
        {
            if (float.IsNaN(deltaPxX) || float.IsInfinity(deltaPxX)
                || float.IsNaN(deltaPxY) || float.IsInfinity(deltaPxY)
                || float.IsNaN(readingDistanceM) || float.IsInfinity(readingDistanceM)
                || readingDistanceM <= 0.01f)
            {
                return;
            }

            float clampedFov = Clamp(cameraFovDeg, 15f, 110f);
            float fovRad = clampedFov * ((float)Math.PI / 180f);
            float visibleHeightM = 2f * readingDistanceM * (float)Math.Tan(fovRad * 0.5f);
            float metersPerPx = visibleHeightM / Math.Max(1f, screenHeightPx);

            panRightM = Clamp(panRightM + deltaPxX * metersPerPx, -MaxPanRightM, MaxPanRightM);
            panUpM = Clamp(panUpM + deltaPxY * metersPerPx, -MaxPanUpM, MaxPanUpM);
        }

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }

    /// <summary>
    /// Distinguishes a short RMB click (close book) from RMB hold-and-drag (move book in hands).
    /// </summary>
    internal sealed class BookRmbDragTracker
    {
        private bool isHeld;
        private bool isDragging;
        private float accumulatedPx;
        private float lastX;
        private float lastY;

        internal bool IsHeld { get { return isHeld; } }
        internal bool IsDragging { get { return isDragging; } }

        internal void Begin(float mouseX, float mouseY)
        {
            isHeld = true;
            isDragging = false;
            accumulatedPx = 0f;
            lastX = mouseX;
            lastY = mouseY;
        }

        internal bool Move(float mouseX, float mouseY, out float dx, out float dy)
        {
            dx = 0f;
            dy = 0f;
            if (!isHeld)
                return false;

            float stepX = mouseX - lastX;
            float stepY = mouseY - lastY;
            lastX = mouseX;
            lastY = mouseY;
            if (stepX == 0f && stepY == 0f)
                return isDragging;

            accumulatedPx += (float)Math.Sqrt(stepX * stepX + stepY * stepY);
            if (!isDragging && accumulatedPx >= BookHandPanMath.DragThresholdPx)
                isDragging = true;

            if (!isDragging)
                return false;

            dx = stepX;
            dy = stepY;
            return true;
        }

        internal bool End(out bool wasQuickClick)
        {
            wasQuickClick = isHeld && !isDragging;
            bool ended = isHeld;
            Reset();
            return ended;
        }

        internal void Reset()
        {
            isHeld = false;
            isDragging = false;
            accumulatedPx = 0f;
        }
    }

    internal static class BookActionBarLabels
    {
        internal const float DeskHoverLingerSec = 0.25f;

        internal static bool StepHoverVisibility(
            bool onDesk,
            bool pointerOverBookOrBar,
            float dt,
            ref float lingerTimer)
        {
            if (!onDesk)
            {
                lingerTimer = 0f;
                return true;
            }
            if (pointerOverBookOrBar)
            {
                lingerTimer = DeskHoverLingerSec;
                return true;
            }
            if (lingerTimer > 0f)
            {
                lingerTimer = Math.Max(0f, lingerTimer - Math.Max(0f, dt));
                return lingerTimer > 0f;
            }
            return false;
        }

        internal static void Resolve(string langCode, bool onDesk, out string primary, out string secondary)
        {
            if (langCode == "ru")
            {
                primary = onDesk ? "В руки" : "На стол";
                secondary = onDesk ? "Закрыть" : null;
                return;
            }
            if (langCode == "de")
            {
                primary = onDesk ? "Aufnehmen" : "Offen ablegen";
                secondary = onDesk ? "Schließen" : null;
                return;
            }
            primary = onDesk ? "Pick up" : "Lay on desk";
            secondary = onDesk ? "Close" : null;
        }

        /// <summary>
        /// Computes on-screen bar placement. When the book lies open on the desk,
        /// returns false as soon as its spine anchor leaves the viewport instead of clamping to screen edges.
        /// </summary>
        internal static bool TryComputeBarScreenPosition(
            float anchorX,
            float anchorY,
            float barWidth,
            float screenWidth,
            float screenHeight,
            bool onDesk,
            out float outX,
            out float outY)
        {
            outX = 0f;
            outY = 0f;
            if (screenWidth <= 1f || screenHeight <= 1f)
                return false;

            if (onDesk)
            {
                const float marginX = 24f;
                const float marginY = 12f;
                if (anchorX < marginX || anchorX > screenWidth - marginX
                    || anchorY < marginY || anchorY > screenHeight - marginY)
                {
                    return false;
                }
            }

            float halfW = barWidth * 0.5f + 12f;
            float maxX = Math.Max(halfW, screenWidth - halfW);
            float maxY = Math.Max(28f, screenHeight - 46f);
            outX = Clamp(anchorX, halfW, maxX);
            outY = Clamp(anchorY, 28f, maxY);
            return true;
        }

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
