using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UBOAT.Mods.RadioNavigation
{
    internal enum NotepadHandMode
    {
        OnDesk = 0,
        RaisingToHands = 1,
        InHands = 2,
        ReturningToDesk = 3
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

}
