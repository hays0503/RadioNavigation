using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    public enum KMWatchAnimPhase
    {
        Stowed = 0,
        Drawing = 1,
        Holding = 2,
        Stowing = 3
    }

    /// <summary>
    /// Pure PUW 500 wristwatch kinematics (18,000 vph = 5 Hz / 0.2 s / 1.2 deg small-seconds step).
    /// Zero Unity runtime dependencies so unit tests run offline.
    /// </summary>
    public static class KMWristwatchClockMath
    {
        public const int BalanceBeatsPerSecond = 5;
        public const double SecondsPerBeat = 0.2;
        public const double DegreesPerSecondTick = 1.2;

        public static void ComputeHandAnglesCw(
            DateTime time,
            out double hourDegCw,
            out double minuteDegCw,
            out double secondDegCw)
        {
            double totalSec = time.TimeOfDay.TotalSeconds;
            ComputeHandAnglesFromDaySeconds(totalSec, out hourDegCw, out minuteDegCw, out secondDegCw);
        }

        public static void ComputeHandAnglesFromDaySeconds(
            double totalSecondsOfDay,
            out double hourDegCw,
            out double minuteDegCw,
            out double secondDegCw)
        {
            double daySec = WrapPositive(totalSecondsOfDay, 86400.0);
            double minuteSec = daySec % 60.0;
            // Quantize small seconds to authentic 5 Hz (0.2 s = 1.2 deg) PUW 500 escapement steps.
            double steppedSec = Math.Floor(minuteSec * BalanceBeatsPerSecond + 1e-9) * SecondsPerBeat;
            secondDegCw = WrapPositive(steppedSec * 6.0, 360.0);

            double minutes = (daySec % 3600.0) / 60.0;
            minuteDegCw = WrapPositive(minutes * 6.0, 360.0);

            double hours12 = (daySec % 43200.0) / 3600.0;
            hourDegCw = WrapPositive(hours12 * 30.0, 360.0);
        }

        private static double WrapPositive(double value, double modulus)
        {
            double rem = value % modulus;
            if (rem < 0.0)
                rem += modulus;
            return rem;
        }
    }

    /// <summary>
    /// Reversible phase machine driving KM_Watch_Draw, KM_Watch_Hold (loop), and KM_Watch_Stow.
    /// </summary>
    public sealed class KMWatchAnimStateMachine
    {
        private readonly float drawDuration;
        private readonly float holdDuration;
        private readonly float stowDuration;

        private KMWatchAnimPhase phase;
        private double clipTime;
        private bool desiredHeld;

        public KMWatchAnimPhase Phase
        {
            get { return phase; }
        }

        public double ClipTime
        {
            get { return clipTime; }
        }

        public bool IsVisible
        {
            get { return phase != KMWatchAnimPhase.Stowed; }
        }

        public bool DesiredHeld
        {
            get { return desiredHeld; }
        }

        public KMWatchAnimStateMachine(float drawDuration, float holdDuration, float stowDuration)
        {
            this.drawDuration = drawDuration > 0.01f ? drawDuration : 1.458f;
            this.holdDuration = holdDuration > 0.01f ? holdDuration : 1.958f;
            this.stowDuration = stowDuration > 0.01f ? stowDuration : 1.042f;
        }

        public void SetDesiredHeld(bool held)
        {
            desiredHeld = held;
        }

        public void Advance(float deltaTime)
        {
            double dt = deltaTime > 0f ? deltaTime : 0.0;
            switch (phase)
            {
                case KMWatchAnimPhase.Stowed:
                    StepStowed();
                    break;
                case KMWatchAnimPhase.Drawing:
                    StepDrawing(dt);
                    break;
                case KMWatchAnimPhase.Holding:
                    StepHolding(dt);
                    break;
                case KMWatchAnimPhase.Stowing:
                    StepStowing(dt);
                    break;
            }
        }

        public void ResetImmediate()
        {
            phase = KMWatchAnimPhase.Stowed;
            clipTime = 0.0;
            desiredHeld = false;
        }

        private void StepStowed()
        {
            if (desiredHeld)
            {
                phase = KMWatchAnimPhase.Drawing;
                clipTime = 0.0;
            }
        }

        private void StepDrawing(double dt)
        {
            if (desiredHeld)
            {
                clipTime += dt;
                if (clipTime >= drawDuration)
                {
                    phase = KMWatchAnimPhase.Holding;
                    clipTime = 0.0;
                }
            }
            else
            {
                clipTime -= dt;
                if (clipTime <= 0.0)
                {
                    phase = KMWatchAnimPhase.Stowed;
                    clipTime = 0.0;
                }
            }
        }

        private void StepHolding(double dt)
        {
            if (!desiredHeld)
            {
                phase = KMWatchAnimPhase.Stowing;
                clipTime = 0.0;
                return;
            }
            clipTime += dt;
            if (holdDuration > 0f)
                clipTime %= holdDuration;
        }

        private void StepStowing(double dt)
        {
            if (desiredHeld)
            {
                clipTime -= dt;
                if (clipTime <= 0.0)
                {
                    phase = KMWatchAnimPhase.Holding;
                    clipTime = 0.0;
                }
            }
            else
            {
                clipTime += dt;
                if (clipTime >= stowDuration)
                {
                    phase = KMWatchAnimPhase.Stowed;
                    clipTime = 0.0;
                }
            }
        }
    }

    /// <summary>
    /// Tracks walking cadence and triggers automatic wristwatch lowering on the 2nd-3rd step
    /// once the arm has finished raising into Holding.
    /// </summary>
    public sealed class KMWatchWalkAutoStow
    {
        public const float WalkStepsPerSecond = 1.85f;
        public const float RunStepsPerSecond = 2.75f;
        public const float StowTriggerSteps = 2.25f;
        private const float IdleDecayStepsPerSecond = 2.5f;
        private const float MaxStepDt = 0.1f;

        private float accumulatedSteps;

        public float AccumulatedSteps
        {
            get { return accumulatedSteps; }
        }

        public void Reset()
        {
            accumulatedSteps = 0f;
        }

        public bool Step(float dt, bool walking, bool running, bool armReady)
        {
            if (!armReady)
                return false;
            float stepDt = SanitizeDt(dt);
            if (stepDt <= 0f)
                return false;
            if (!walking)
            {
                accumulatedSteps = Math.Max(0f, accumulatedSteps - IdleDecayStepsPerSecond * stepDt);
                return false;
            }
            float rate = running ? RunStepsPerSecond : WalkStepsPerSecond;
            accumulatedSteps += rate * stepDt;
            if (accumulatedSteps >= StowTriggerSteps)
            {
                accumulatedSteps = 0f;
                return true;
            }
            return false;
        }

        private static float SanitizeDt(float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f)
                return 0f;
            return dt > MaxStepDt ? MaxStepDt : dt;
        }
    }

    /// <summary>
    /// Smooth blend weight driving skeletal KM_Watch_Inspect wrist close-up while RMB is held.
    /// </summary>
    public sealed class KMWatchInspectZoom
    {
        private const float BlendRate = 7.5f;
        private const float MaxStepDt = 0.1f;
        public const float MaxTickVolume = 0.12f;

        private float blend;

        public float Blend
        {
            get { return blend; }
        }

        public float BobAttenuation
        {
            get { return 1f - 0.7f * blend; }
        }

        /// <summary>The escapement is audible only with the wrist close to the face: silent at arm's length.</summary>
        public float TickVolume
        {
            get { return MaxTickVolume * blend * blend; }
        }

        public void Reset()
        {
            blend = 0f;
        }

        public void Step(float dt, bool wantZoom)
        {
            float stepDt = SanitizeDt(dt);
            if (stepDt <= 0f)
                return;
            float target = wantZoom ? 1f : 0f;
            float factor = 1f - (float)Math.Exp(-BlendRate * stepDt);
            blend += (target - blend) * factor;
            if (Math.Abs(target - blend) <= 0.001f)
                blend = target;
        }

        private static float SanitizeDt(float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f)
                return 0f;
            return dt > MaxStepDt ? MaxStepDt : dt;
        }
    }

    public sealed class KMWatchCalibrationData
    {
        public float HourAxisX;
        public float HourAxisY;
        public float HourAxisZ;
        public float MinuteAxisX;
        public float MinuteAxisY;
        public float MinuteAxisZ;
        public float SecondAxisX;
        public float SecondAxisY;
        public float SecondAxisZ;
        public float HourAuthRotX;
        public float HourAuthRotY;
        public float HourAuthRotZ;
        public float HourAuthRotW;
        public float MinuteAuthRotX;
        public float MinuteAuthRotY;
        public float MinuteAuthRotZ;
        public float MinuteAuthRotW;
        public float SecondAuthRotX;
        public float SecondAuthRotY;
        public float SecondAuthRotZ;
        public float SecondAuthRotW;
        public float ViewPitchOffsetDeg;
        public float DrawDuration;
        public float HoldDuration;
        public float StowDuration;
    }

    /// <summary>
    /// Parses km_watch_calibration.json using MiniJson (Roslyn mod types are not reliably
    /// populated by Unity JsonUtility at runtime).
    /// </summary>
    internal static class KMWatchCalibrationReader
    {
        internal static KMWatchCalibrationData Read(string json)
        {
            var root = RequireObject(MiniJson.Parse(json));
            var hAxis = RequireObject(Required(root, "hourHandAxis"));
            var mAxis = RequireObject(Required(root, "minuteHandAxis"));
            var sAxis = RequireObject(Required(root, "secondHandAxis"));
            var hRot = RequireObject(Required(root, "hourAuthoredRot"));
            var mRot = RequireObject(Required(root, "minuteAuthoredRot"));
            var sRot = RequireObject(Required(root, "secondAuthoredRot"));

            var data = new KMWatchCalibrationData
            {
                HourAxisX = Number(hAxis, "x"),
                HourAxisY = Number(hAxis, "y"),
                HourAxisZ = Number(hAxis, "z"),
                MinuteAxisX = Number(mAxis, "x"),
                MinuteAxisY = Number(mAxis, "y"),
                MinuteAxisZ = Number(mAxis, "z"),
                SecondAxisX = Number(sAxis, "x"),
                SecondAxisY = Number(sAxis, "y"),
                SecondAxisZ = Number(sAxis, "z"),
                HourAuthRotX = Number(hRot, "x"),
                HourAuthRotY = Number(hRot, "y"),
                HourAuthRotZ = Number(hRot, "z"),
                HourAuthRotW = Number(hRot, "w"),
                MinuteAuthRotX = Number(mRot, "x"),
                MinuteAuthRotY = Number(mRot, "y"),
                MinuteAuthRotZ = Number(mRot, "z"),
                MinuteAuthRotW = Number(mRot, "w"),
                SecondAuthRotX = Number(sRot, "x"),
                SecondAuthRotY = Number(sRot, "y"),
                SecondAuthRotZ = Number(sRot, "z"),
                SecondAuthRotW = Number(sRot, "w"),
                ViewPitchOffsetDeg = Number(root, "viewPitchOffsetDeg"),
                DrawDuration = Number(root, "drawDuration"),
                HoldDuration = Number(root, "holdDuration"),
                StowDuration = Number(root, "stowDuration")
            };

            Validate(data);
            return data;
        }

        private static void Validate(KMWatchCalibrationData data)
        {
            AssertUnit3(data.HourAxisX, data.HourAxisY, data.HourAxisZ, "hourHandAxis");
            AssertUnit3(data.MinuteAxisX, data.MinuteAxisY, data.MinuteAxisZ, "minuteHandAxis");
            AssertUnit3(data.SecondAxisX, data.SecondAxisY, data.SecondAxisZ, "secondHandAxis");
            AssertUnit4(data.HourAuthRotX, data.HourAuthRotY, data.HourAuthRotZ, data.HourAuthRotW, "hourAuthoredRot");
            AssertUnit4(data.MinuteAuthRotX, data.MinuteAuthRotY, data.MinuteAuthRotZ, data.MinuteAuthRotW, "minuteAuthoredRot");
            AssertUnit4(data.SecondAuthRotX, data.SecondAuthRotY, data.SecondAuthRotZ, data.SecondAuthRotW, "secondAuthoredRot");
            if (data.DrawDuration <= 0f || data.HoldDuration <= 0f || data.StowDuration <= 0f)
                throw new FormatException("KMWatch calibration durations must be positive.");
        }

        private static void AssertUnit3(float x, float y, float z, string field)
        {
            float lenSq = x * x + y * y + z * z;
            if (Math.Abs(lenSq - 1f) > 0.005f)
                throw new FormatException("KMWatch calibration axis is not unit length: " + field);
        }

        private static void AssertUnit4(float x, float y, float z, float w, string field)
        {
            float lenSq = x * x + y * y + z * z + w * w;
            if (Math.Abs(lenSq - 1f) > 0.005f)
                throw new FormatException("KMWatch calibration quaternion is not unit length: " + field);
        }

        private static Dictionary<string, object> RequireObject(object value)
        {
            var dict = value as Dictionary<string, object>;
            if (dict == null)
                throw new FormatException("KMWatch calibration JSON object required.");
            return dict;
        }

        private static object Required(Dictionary<string, object> row, string key)
        {
            object value;
            if (!row.TryGetValue(key, out value) || value == null)
                throw new FormatException("KMWatch calibration field missing: " + key);
            return value;
        }

        private static float Number(Dictionary<string, object> row, string key)
        {
            object raw = Required(row, key);
            if (!(raw is double))
                throw new FormatException("KMWatch calibration number required: " + key);
            float val = Convert.ToSingle(raw, CultureInfo.InvariantCulture);
            if (float.IsNaN(val) || float.IsInfinity(val))
                throw new FormatException("KMWatch calibration number is nonfinite: " + key);
            return val;
        }
    }

    /// <summary>
    /// How much direct light the ochre dial takes. Strong light bleaches it to pale yellow and washes out the
    /// printing, so the tint falls as the light grows. Ambient light is never dimmed: a shaded dial stays readable.
    /// </summary>
    public static class KMWatchDialTint
    {
        public const float WhiteLamps = 0.75f;
        public const float SunLimit = 0.4f;
        public const float SunFloor = 0.1f;

        public static float Compute(bool insideBoat, int interiorLightSet, float directSun)
        {
            if (insideBoat)
                return interiorLightSet == 0 ? WhiteLamps : 1f;
            if (float.IsNaN(directSun) || directSun <= SunLimit)
                return 1f;
            return Math.Max(SunFloor, SunLimit / directSun);
        }
    }
}
