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
}
