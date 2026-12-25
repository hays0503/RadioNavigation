using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    public enum UJagdAnimPhase
    {
        Stowed = 0,
        Drawing = 1,
        Holding = 2,
        Clicking = 3,
        Stowing = 4
    }

    /// <summary>
    /// Pure timing and gear-ratio state for the Kriegsmarine U-Jagd-Stoppuhr (Junghans Cal. 29c).
    /// 1 main revolution = 60 s = 100 decimal divisions; 1:12 subdial (0..600) advances 30 deg per 60 s.
    /// Zero Unity runtime dependencies so unit tests execute offline.
    /// </summary>
    public sealed class UJagdStopwatchState
    {
        public const double SecondsPerMainRev = 60.0;
        public const double MainToSubRatio = 12.0;
        public const float ResetSnapDurationSec = 0.055f;
        public const float ClickActionDelaySec = 4.0f / 24.0f;

        private bool isRunning;
        private double elapsedSeconds;
        private double displayedSeconds;
        private bool isResetAnimating;
        private double resetFromSeconds;
        private float resetAnimTime;

        public bool IsRunning
        {
            get { return isRunning; }
        }

        public double ElapsedSeconds
        {
            get { return elapsedSeconds; }
        }

        public double DisplayedSeconds
        {
            get { return displayedSeconds; }
        }

        public bool IsResetAnimating
        {
            get { return isResetAnimating; }
        }

        public double DecimalUnits
        {
            get { return WrapPositive(displayedSeconds, SecondsPerMainRev) * (100.0 / SecondsPerMainRev); }
        }

        public double MainHandDegreesCw
        {
            get { return WrapPositive(displayedSeconds, SecondsPerMainRev) * (360.0 / SecondsPerMainRev); }
        }

        public double SubHandDegreesCw
        {
            get
            {
                double subRevSeconds = SecondsPerMainRev * MainToSubRatio;
                return WrapPositive(displayedSeconds, subRevSeconds) * (360.0 / subRevSeconds);
            }
        }

        public bool ToggleStartStop()
        {
            if (isResetAnimating)
            {
                isResetAnimating = false;
                resetAnimTime = 0f;
                displayedSeconds = elapsedSeconds;
            }
            isRunning = !isRunning;
            return isRunning;
        }

        public bool TriggerReset()
        {
            isRunning = false;
            resetFromSeconds = displayedSeconds;
            elapsedSeconds = 0.0;
            if (resetFromSeconds > 0.001)
            {
                isResetAnimating = true;
                resetAnimTime = 0f;
                return true;
            }
            isResetAnimating = false;
            resetAnimTime = 0f;
            displayedSeconds = 0.0;
            return false;
        }

        public void Step(double gameDeltaSeconds, float unscaledDeltaSeconds)
        {
            double dtGame = gameDeltaSeconds > 0.0 ? gameDeltaSeconds : 0.0;
            if (isRunning)
            {
                elapsedSeconds += dtGame;
            }

            if (isResetAnimating)
            {
                float dtReal = unscaledDeltaSeconds > 0f ? unscaledDeltaSeconds : 0f;
                resetAnimTime += dtReal;
                float t = resetAnimTime / ResetSnapDurationSec;
                if (t >= 1f)
                {
                    isResetAnimating = false;
                    resetAnimTime = 0f;
                    displayedSeconds = 0.0;
                }
                else
                {
                    float ease = 1f - (1f - t) * (1f - t);
                    displayedSeconds = resetFromSeconds * (1.0 - ease);
                }
            }
            else
            {
                displayedSeconds = elapsedSeconds;
            }
        }

        public void ForceResetImmediate()
        {
            isRunning = false;
            elapsedSeconds = 0.0;
            displayedSeconds = 0.0;
            isResetAnimating = false;
            resetFromSeconds = 0.0;
            resetAnimTime = 0f;
        }

        /// <summary>
        /// Computes normalized [0..1] ZnS dial glow intensity from boat interior lighting
        /// (0=Normal, 1=Red, 2=Blue) or exterior sun zenith distance in degrees.
        /// </summary>
        public static float ComputeNightGlowIntensity(bool isInsideBoat, double sunZenithDeg, int interiorLightSet)
        {
            if (isInsideBoat)
            {
                switch (interiorLightSet)
                {
                    case 0: return 0.0f;
                    case 1: return 0.45f;
                    case 2: return 0.80f;
                    default: return 0.95f;
                }
            }

            if (double.IsNaN(sunZenithDeg))
                return 0f;
            if (sunZenithDeg <= 86.0)
                return 0f;
            if (sunZenithDeg >= 98.0)
                return 1f;
            float u = (float)((sunZenithDeg - 86.0) / 12.0);
            return u * u * (3f - 2f * u);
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
    /// Reversible phase machine driving the four modular FPP stopwatch clips:
    /// UJagd_Draw, UJagd_Hold (loop), UJagd_CrownClick, UJagd_Stow.
    /// </summary>
    public sealed class UJagdAnimStateMachine
    {
        private readonly float drawDuration;
        private readonly float holdDuration;
        private readonly float clickDuration;
        private readonly float stowDuration;

        private UJagdAnimPhase phase;
        private double clipTime;
        private bool desiredHeld;

        public UJagdAnimPhase Phase
        {
            get { return phase; }
        }

        public double ClipTime
        {
            get { return clipTime; }
        }

        public bool IsVisible
        {
            get { return phase != UJagdAnimPhase.Stowed; }
        }

        public bool DesiredHeld
        {
            get { return desiredHeld; }
        }

        public bool CanClick
        {
            get { return desiredHeld && (phase == UJagdAnimPhase.Holding || phase == UJagdAnimPhase.Clicking); }
        }

        public UJagdAnimStateMachine(float drawDuration, float holdDuration, float clickDuration, float stowDuration)
        {
            this.drawDuration = drawDuration > 0.01f ? drawDuration : 0.958f;
            this.holdDuration = holdDuration > 0.01f ? holdDuration : 1.958f;
            this.clickDuration = clickDuration > 0.01f ? clickDuration : 0.458f;
            this.stowDuration = stowDuration > 0.01f ? stowDuration : 0.792f;
        }

        public void SetDesiredHeld(bool held)
        {
            desiredHeld = held;
        }

        public bool RequestClick()
        {
            if (!CanClick)
                return false;
            phase = UJagdAnimPhase.Clicking;
            clipTime = 0.0;
            return true;
        }

        public void Advance(float deltaTime)
        {
            double dt = deltaTime > 0f ? deltaTime : 0.0;
            switch (phase)
            {
                case UJagdAnimPhase.Stowed:
                    StepStowed();
                    break;
                case UJagdAnimPhase.Drawing:
                    StepDrawing(dt);
                    break;
                case UJagdAnimPhase.Holding:
                    StepHolding(dt);
                    break;
                case UJagdAnimPhase.Clicking:
                    StepClicking(dt);
                    break;
                case UJagdAnimPhase.Stowing:
                    StepStowing(dt);
                    break;
            }
        }

        public void ResetImmediate()
        {
            phase = UJagdAnimPhase.Stowed;
            clipTime = 0.0;
            desiredHeld = false;
        }

        private void StepStowed()
        {
            if (desiredHeld)
            {
                phase = UJagdAnimPhase.Drawing;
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
                    phase = UJagdAnimPhase.Holding;
                    clipTime = 0.0;
                }
            }
            else
            {
                clipTime -= dt;
                if (clipTime <= 0.0)
                {
                    phase = UJagdAnimPhase.Stowed;
                    clipTime = 0.0;
                }
            }
        }

        private void StepHolding(double dt)
        {
            if (!desiredHeld)
            {
                phase = UJagdAnimPhase.Stowing;
                clipTime = 0.0;
                return;
            }
            clipTime += dt;
            if (holdDuration > 0.0f)
            {
                clipTime %= holdDuration;
            }
        }

        private void StepClicking(double dt)
        {
            clipTime += dt;
            if (clipTime >= clickDuration)
            {
                phase = desiredHeld ? UJagdAnimPhase.Holding : UJagdAnimPhase.Stowing;
                clipTime = 0.0;
            }
        }

        private void StepStowing(double dt)
        {
            if (desiredHeld)
            {
                clipTime -= dt;
                if (clipTime <= 0.0)
                {
                    phase = UJagdAnimPhase.Holding;
                    clipTime = 0.0;
                }
            }
            else
            {
                clipTime += dt;
                if (clipTime >= stowDuration)
                {
                    phase = UJagdAnimPhase.Stowed;
                    clipTime = 0.0;
                }
            }
        }
    }

    public sealed class UJagdCalibrationData
    {
        public float MainAxisX;
        public float MainAxisY;
        public float MainAxisZ;
        public float SubAxisX;
        public float SubAxisY;
        public float SubAxisZ;
        public float MainAuthRotX;
        public float MainAuthRotY;
        public float MainAuthRotZ;
        public float MainAuthRotW;
        public float SubAuthRotX;
        public float SubAuthRotY;
        public float SubAuthRotZ;
        public float SubAuthRotW;
        public float ViewPitchOffsetDeg;
        public float DrawDuration;
        public float HoldDuration;
        public float ClickDuration;
        public float StowDuration;
    }

    /// <summary>
    /// Parses ujagd_calibration.json using MiniJson (Roslyn-compiled mod types
    /// are not reliably populated by Unity JsonUtility at runtime).
    /// </summary>
    internal static class UJagdCalibrationReader
    {
        internal static UJagdCalibrationData Read(string json)
        {
            var root = RequireObject(MiniJson.Parse(json));
            var mainAxis = RequireObject(Required(root, "mainHandAxis"));
            var subAxis = RequireObject(Required(root, "subHandAxis"));
            var mainRot = RequireObject(Required(root, "mainAuthoredRot"));
            var subRot = RequireObject(Required(root, "subAuthoredRot"));

            var data = new UJagdCalibrationData
            {
                MainAxisX = Number(mainAxis, "x"),
                MainAxisY = Number(mainAxis, "y"),
                MainAxisZ = Number(mainAxis, "z"),
                SubAxisX = Number(subAxis, "x"),
                SubAxisY = Number(subAxis, "y"),
                SubAxisZ = Number(subAxis, "z"),
                MainAuthRotX = Number(mainRot, "x"),
                MainAuthRotY = Number(mainRot, "y"),
                MainAuthRotZ = Number(mainRot, "z"),
                MainAuthRotW = Number(mainRot, "w"),
                SubAuthRotX = Number(subRot, "x"),
                SubAuthRotY = Number(subRot, "y"),
                SubAuthRotZ = Number(subRot, "z"),
                SubAuthRotW = Number(subRot, "w"),
                ViewPitchOffsetDeg = Number(root, "viewPitchOffsetDeg"),
                DrawDuration = Number(root, "drawDuration"),
                HoldDuration = Number(root, "holdDuration"),
                ClickDuration = Number(root, "clickDuration"),
                StowDuration = Number(root, "stowDuration")
            };

            Validate(data);
            return data;
        }

        private static void Validate(UJagdCalibrationData data)
        {
            AssertUnit3(data.MainAxisX, data.MainAxisY, data.MainAxisZ, "mainHandAxis");
            AssertUnit3(data.SubAxisX, data.SubAxisY, data.SubAxisZ, "subHandAxis");
            AssertUnit4(data.MainAuthRotX, data.MainAuthRotY, data.MainAuthRotZ, data.MainAuthRotW, "mainAuthoredRot");
            AssertUnit4(data.SubAuthRotX, data.SubAuthRotY, data.SubAuthRotZ, data.SubAuthRotW, "subAuthoredRot");
            if (data.DrawDuration <= 0f || data.HoldDuration <= 0f || data.ClickDuration <= 0f || data.StowDuration <= 0f)
                throw new FormatException("U-Jagd calibration durations must be positive.");
        }

        private static void AssertUnit3(float x, float y, float z, string field)
        {
            float lenSq = x * x + y * y + z * z;
            if (Math.Abs(lenSq - 1f) > 0.005f)
                throw new FormatException("U-Jagd calibration axis is not unit length: " + field);
        }

        private static void AssertUnit4(float x, float y, float z, float w, string field)
        {
            float lenSq = x * x + y * y + z * z + w * w;
            if (Math.Abs(lenSq - 1f) > 0.005f)
                throw new FormatException("U-Jagd calibration quaternion is not unit length: " + field);
        }

        private static Dictionary<string, object> RequireObject(object value)
        {
            var dict = value as Dictionary<string, object>;
            if (dict == null)
                throw new FormatException("U-Jagd calibration JSON object required.");
            return dict;
        }

        private static object Required(Dictionary<string, object> row, string key)
        {
            object value;
            if (!row.TryGetValue(key, out value) || value == null)
                throw new FormatException("U-Jagd calibration field missing: " + key);
            return value;
        }

        private static float Number(Dictionary<string, object> row, string key)
        {
            object raw = Required(row, key);
            if (!(raw is double))
                throw new FormatException("U-Jagd calibration number required: " + key);
            float val = Convert.ToSingle(raw, CultureInfo.InvariantCulture);
            if (float.IsNaN(val) || float.IsInfinity(val))
                throw new FormatException("U-Jagd calibration number is nonfinite: " + key);
            return val;
        }
    }
}
