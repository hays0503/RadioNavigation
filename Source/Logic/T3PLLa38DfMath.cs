using System;
using System.Collections.Generic;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    public enum T3HeadingSource
    {
        GyroLive = 0,
        GyroDisabled = 1,
        HullFallback = 2
    }

    /// <summary>
    /// Snapshot of all T3PLLa38 direction-finding state required to evaluate
    /// figure-eight (Peilen), cardioid (Seite), or omnidirectional (Rundempfang) gain.
    /// </summary>
    public struct T3PLLa38DfSnapshot
    {
        public bool RundEmpfangOn;
        public bool SeiteMode;
        public float ReglerPeilenDeg;
        public float ReglerSeiteDeg;
        public bool CoverAntennaOpen;
        public int BandIndex;
        public float LoopRelativeDeg;
        public float ShipCourseDeg;
        /// <summary>0 = full aerial signal (dry surface loop), 1 = no reception (stowed or submerged).</summary>
        public float LoopSubmergenceLoss01;

        public static T3PLLa38DfSnapshot DefaultOmni
        {
            get
            {
                return new T3PLLa38DfSnapshot
                {
                    RundEmpfangOn = true,
                    SeiteMode = false,
                    ReglerPeilenDeg = 0f,
                    ReglerSeiteDeg = 60f,
                    CoverAntennaOpen = false,
                    BandIndex = 1,
                    LoopRelativeDeg = 0f,
                    ShipCourseDeg = 0f,
                    LoopSubmergenceLoss01 = 0f
                };
            }
        }
    }

    /// <summary>
    /// Frequency-band atmospheric background profile for bands I–V.
    /// </summary>
    public struct T3BandNoiseProfile
    {
        public float AmbientLevel;
        public float LowPassCutoffHz;
        public float HighHissMix;
        public float CrackleProbability;
        public float CrackleAmplitude;
    }

    /// <summary>
    /// Descriptor of a scene Transform evaluated for safe exterior DF loop rotation.
    /// </summary>
    public struct ExteriorLoopCandidateInfo
    {
        public string Name;
        public bool UnderInterior;
        public bool IsRootShip;
        public bool IsDeviceRoot;
        public bool HasOwnRenderer;
        public bool HasChildCandidates;
        public bool HasDeviceDescendant;
        public bool HasChildRenderer;
    }

    /// <summary>
    /// Recessed under-desk mounting pose and clearance metrics for Funkpeil-Tochterkompass.
    /// </summary>
    public struct FunkpeilRecessedPlacement
    {
        public float LocalX;
        public float LocalY;
        public float LocalZ;
        public float Scale;
        public float TiltDeg;
        public float BezelTopY;
        public float ClearGapBelowT3M;
    }

    /// <summary>
    /// Pure radio direction-finding kinematics, figure-eight / cardioid gain patterns,
    /// control speed modifiers, and frequency-band ether profiles. C# 7.0, offline testable.
    /// </summary>
    public static class T3PLLa38DfMath
    {
        private const float DegToRad = (float)(Math.PI / 180.0);
        internal const float FunkpeilSeatOffsetAboveWoodM = 0.0028f;
        internal const float FunkpeilFallbackBelowT3MinYM = 0.140f;
        internal const float FunkpeilFallbackFrontOffsetM = 0.220f;
        internal const float FunkpeilMinScale = 0.78f;
        internal const float FunkpeilMaxScale = 0.98f;
        internal const float FunkpeilBezelMaxLocalY = 0.0089f;
        internal const float RadioDeskFrontCutMinX = 0.75f;
        internal const float RadioDeskFrontCutMaxX = 1.65f;
        internal const float RadioDeskFrontCutMinY = 0.00f;
        internal const float RadioDeskFrontCutMaxY = 0.6555f;
        internal const float RadioDeskFrontCutMinZ = 6.915f;
        internal const float RadioDeskFrontCutMaxZ = 6.960f;

        private static readonly float[] BandTrubungOffsets = { -0.06f, -0.02f, 0.03f, 0.07f, 0.11f, -0.08f };
        private static readonly float[] BandOptimalSeiteScales = { 6f, 10f, 13f, 16f, 18f, 4f };

        private static readonly T3BandNoiseProfile[] BandProfiles =
        {
            // I (70–150 kHz): deep warm VLF rumble
            new T3BandNoiseProfile { AmbientLevel = 0.022f, LowPassCutoffHz = 520f,  HighHissMix = 0.04f, CrackleProbability = 0.0008f, CrackleAmplitude = 0.14f },
            // II (150–340 kHz, Sonne / LW): soft LW ether behind beacons
            new T3BandNoiseProfile { AmbientLevel = 0.018f, LowPassCutoffHz = 780f,  HighHissMix = 0.08f, CrackleProbability = 0.0012f, CrackleAmplitude = 0.18f },
            // III (340–720 kHz): MW atmospheric static crackles
            new T3BandNoiseProfile { AmbientLevel = 0.024f, LowPassCutoffHz = 1250f, HighHissMix = 0.16f, CrackleProbability = 0.0028f, CrackleAmplitude = 0.28f },
            // IV (720–1600 kHz): drier MW / coastal hiss
            new T3BandNoiseProfile { AmbientLevel = 0.028f, LowPassCutoffHz = 2100f, HighHissMix = 0.34f, CrackleProbability = 0.0016f, CrackleAmplitude = 0.22f },
            // V (1600–3600 kHz): crisp shortwave hiss + QRN ticks
            new T3BandNoiseProfile { AmbientLevel = 0.032f, LowPassCutoffHz = 3100f, HighHissMix = 0.48f, CrackleProbability = 0.0018f, CrackleAmplitude = 0.20f },
            // Lä (15–33 kHz): the lowest rumble, atmospherics from a whole ocean away
            new T3BandNoiseProfile { AmbientLevel = 0.020f, LowPassCutoffHz = 420f,  HighHissMix = 0.03f, CrackleProbability = 0.0014f, CrackleAmplitude = 0.20f }
        };

        public static float Normalize360(float deg)
        {
            if (float.IsNaN(deg) || float.IsInfinity(deg))
                return 0f;
            float r = deg % 360f;
            return r < 0f ? r + 360f : r;
        }

        public static float Normalize180(float deg)
        {
            if (float.IsNaN(deg) || float.IsInfinity(deg))
                return 0f;
            float r = Normalize360(deg);
            return r >= 180f ? r - 360f : r;
        }

        public static float GyroIndicationToTrueHeadingDeg(float gyroIndicationDeg)
        {
            if (float.IsNaN(gyroIndicationDeg) || float.IsInfinity(gyroIndicationDeg))
                return 0f;
            // UBOAT's Gyrocompass.Indication tracks -ParentEntity.eulerAngles.y.
            return Normalize360(-gyroIndicationDeg);
        }

        public static T3HeadingSource ResolveCompassHeading(
            bool hasGyrocompass,
            bool gyroEnabled,
            float gyroIndicationDeg,
            float hullYawDeg,
            out float indicatedHeadingDeg)
        {
            if (hasGyrocompass)
            {
                indicatedHeadingDeg = GyroIndicationToTrueHeadingDeg(gyroIndicationDeg);
                return gyroEnabled ? T3HeadingSource.GyroLive : T3HeadingSource.GyroDisabled;
            }

            indicatedHeadingDeg = Normalize360(hullYawDeg);
            return T3HeadingSource.HullFallback;
        }

        public static float ComputeTrueBearingDeg(float shipCourseDeg, float loopRelativeDeg)
        {
            return Normalize360(shipCourseDeg + loopRelativeDeg);
        }

        public static float ComputeCompassRoseLocalYawDeg(float indicatedShipHeadingDeg)
        {
            // GyroRoseDisk places 0°(N) at +Z and 90°(O) clockwise at +X; rotating by -heading keeps N north.
            return Normalize360(-indicatedShipHeadingDeg);
        }

        public static float ComputeRoseScaleUnderNeedleDeg(float roseLocalYawDeg, float needleLocalYawDeg)
        {
            return Normalize360(needleLocalYawDeg - roseLocalYawDeg);
        }

        public static float ComputeAngularErrorDeg(
            float stationTrueBearingDeg,
            float shipCourseDeg,
            float loopRelativeDeg)
        {
            float loopTrue = ComputeTrueBearingDeg(shipCourseDeg, loopRelativeDeg);
            return Normalize180(stationTrueBearingDeg - loopTrue);
        }

        public static float ComputeTargetTrubung(float loopRelativeDeg, int bandIndex)
        {
            int idx = ClampInt(bandIndex, 0, BandTrubungOffsets.Length - 1);
            double twoTheta = 2.0 * Normalize360(loopRelativeDeg) * DegToRad;
            return 0.18f * (float)Math.Sin(twoTheta) + BandTrubungOffsets[idx];
        }

        public static float ComputeReglerPeilenCompensation(float reglerPeilenDeg)
        {
            float safeMax = T3PLLa38ControlMath.ReglerPeilenMaxDeg > 0f
                ? T3PLLa38ControlMath.ReglerPeilenMaxDeg
                : 60f;
            float clamped = Clamp(reglerPeilenDeg, -safeMax, safeMax);
            return (clamped / safeMax) * 0.35f;
        }

        public static float ComputeOptimalSeiteScale(int bandIndex)
        {
            int idx = ClampInt(bandIndex, 0, BandOptimalSeiteScales.Length - 1);
            return BandOptimalSeiteScales[idx];
        }

        public static float ComputeDfGain(T3PLLa38DfSnapshot state, float stationTrueBearingDeg)
        {
            float aerialGain = ComputeSnapshotAerialGainFactor(state);
            if (aerialGain <= 0f)
                return 0f;

            if (state.RundEmpfangOn || float.IsNaN(stationTrueBearingDeg) || float.IsInfinity(stationTrueBearingDeg))
                return aerialGain;

            float errorDeg = ComputeAngularErrorDeg(
                stationTrueBearingDeg,
                state.ShipCourseDeg,
                state.LoopRelativeDeg);
            double deltaRad = errorDeg * DegToRad;

            float patternGain = !state.SeiteMode
                ? ComputePeilenFigureEightGain(state, deltaRad)
                : ComputeSeiteCardioidGain(state, deltaRad);
            return Clamp01(patternGain * aerialGain);
        }

        internal static float ComputeSnapshotAerialGainFactor(T3PLLa38DfSnapshot state)
        {
            return Clamp01(1f - Clamp01(state.LoopSubmergenceLoss01));
        }

        private static float ComputePeilenFigureEightGain(T3PLLa38DfSnapshot state, double deltaRad)
        {
            float target = ComputeTargetTrubung(state.LoopRelativeDeg, state.BandIndex);
            float comp = ComputeReglerPeilenCompensation(state.ReglerPeilenDeg);
            float tRes = Math.Abs(target - comp);
            float sinTerm = (float)Math.Sin(deltaRad);
            return Clamp01((float)Math.Sqrt(sinTerm * sinTerm + tRes * tRes));
        }

        private static float ComputeSeiteCardioidGain(T3PLLa38DfSnapshot state, double deltaRad)
        {
            float scale = T3PLLa38ControlMath.ComputeReglerSeiteScale(state.ReglerSeiteDeg);
            float optimum = ComputeOptimalSeiteScale(state.BandIndex);
            double diff = (scale - optimum) / 4.2;
            float match = (float)Math.Exp(-0.5 * diff * diff);
            float hatchFactor = state.CoverAntennaOpen ? 1.0f : 0.28f;
            float k = 0.95f * match * hatchFactor;
            return Clamp01(Math.Abs(1f + k * (float)Math.Cos(deltaRad)) / (1f + k));
        }

        public static float ComputeInputSpeedMultiplier(bool ctrlHeld, bool shiftHeld)
        {
            if (ctrlHeld && !shiftHeld)
                return 0.25f;
            if (shiftHeld && !ctrlHeld)
                return 3.0f;
            return 1.0f;
        }

        internal const float LoopStowSlewDegPerSec = 180f;
        internal const float IntegratedLoopRaisedMinY = 6.644f;

        // The integrated stock Antenna clip ends at local Y = 6.649 m.
        // Hold the prefab's slot alignment until the mount clears its guide.
        internal static float ResolveIntegratedLoopAngle(bool hidden, float mountY, float handwheelDeg)
        {
            return !hidden && mountY >= IntegratedLoopRaisedMinY ? Normalize360(handwheelDeg) : 0f;
        }

        /// <summary>
        /// Smoothly aligns the exterior loop toward 0 deg when stowing/lowered and back toward
        /// the handwheel angle once raised clear of its hull slot, while tracking direct wheel input 1:1.
        /// </summary>
        internal static float StepIntegratedLoopVisualAngle(
            bool hidden,
            float mountY,
            float handwheelDeg,
            float currentVisualDeg,
            bool initialized,
            ref bool isAligning,
            float deltaTimeSec)
        {
            float target = ResolveIntegratedLoopAngle(hidden, mountY, handwheelDeg);
            if (!initialized || float.IsNaN(currentVisualDeg) || float.IsInfinity(currentVisualDeg))
            {
                isAligning = false;
                return target;
            }

            if (mountY < IntegratedLoopRaisedMinY)
            {
                isAligning = true;
                return 0f;
            }

            if (hidden)
                isAligning = true;
            else if (isAligning && Math.Abs(Normalize180(target - currentVisualDeg)) <= 0.02f)
                isAligning = false;

            if (!isAligning)
                return target;

            if (deltaTimeSec <= 0f || float.IsNaN(deltaTimeSec) || float.IsInfinity(deltaTimeSec))
                return Normalize360(currentVisualDeg);

            return StepAngleTowards(currentVisualDeg, target, LoopStowSlewDegPerSec * deltaTimeSec);
        }

        private static float StepAngleTowards(float currentDeg, float targetDeg, float maxDeltaDeg)
        {
            float delta = Normalize180(targetDeg - currentDeg);
            if (Math.Abs(delta) <= maxDeltaDeg)
                return Normalize360(targetDeg);
            return Normalize360(currentDeg + (delta >= 0f ? maxDeltaDeg : -maxDeltaDeg));
        }

        /// <summary>
        /// Aerial reception factor (0..1) from exterior loop stowed state, submarine DeckDepth (m), and band I–V.
        /// Both main loop and auxiliary Seite sensing fail cleanly to 0 when stowed or submerged past periscope depth.
        /// </summary>
        public static float ComputeLoopDepthGainFactor(bool loopStowed, float deckDepthMeters, int bandIndex)
        {
            if (loopStowed)
                return 0f;
            if (float.IsNaN(deckDepthMeters) || float.IsInfinity(deckDepthMeters))
                return 1f;
            if (deckDepthMeters <= 2.0f)
                return 1f;

            float cutoffDepthM = ResolveBandCutoffDepthM(bandIndex);
            if (deckDepthMeters >= cutoffDepthM)
                return 0f;

            const float awashEndDepthM = 3.6f;
            const float awashEndGain = 0.18f;
            if (deckDepthMeters <= awashEndDepthM)
            {
                float t = (deckDepthMeters - 2.0f) / (awashEndDepthM - 2.0f);
                return Clamp01(1f - (1f - awashEndGain) * t * t);
            }

            float tailT = (deckDepthMeters - awashEndDepthM) / (cutoffDepthM - awashEndDepthM);
            return Clamp01(awashEndGain * (1f - tailT));
        }

        private static float ResolveBandCutoffDepthM(int bandIndex)
        {
            switch (bandIndex)
            {
                case DialConfig.LaengstwelleIndex: return 14f; // VLF (Lä) fades out just below periscope depth
                case 0: return 8.5f; // the lowest LW band still reaches below the casing
                case 1: return 7.0f; // LW Sonne (II) drops sharply near periscope depth
                default: return 5.5f; // MW/SW (III–V) attenuates rapidly once submerged
            }
        }

        public static float ComputeLoopStepDeg(float deltaNorm, bool isWheel)
        {
            return isWheel ? deltaNorm * (400f / 9f) : deltaNorm * 160f;
        }

        public static string FormatLoopReadout(float loopRelativeDeg, float shipCourseDeg, string language)
        {
            return FormatLoopReadout(loopRelativeDeg, shipCourseDeg, language, true);
        }

        public static string FormatLoopReadout(
            float loopRelativeDeg,
            float shipCourseDeg,
            string language,
            bool gyroOperational)
        {
            return FormatLoopReadout(
                loopRelativeDeg,
                shipCourseDeg,
                language,
                gyroOperational ? T3HeadingSource.GyroLive : T3HeadingSource.GyroDisabled);
        }

        public static string FormatLoopReadout(
            float loopRelativeDeg,
            float shipCourseDeg,
            string language,
            T3HeadingSource headingSource)
        {
            float rel = Normalize360(loopRelativeDeg);
            float hdg = Normalize360(shipCourseDeg);
            float trueBrg = ComputeTrueBearingDeg(hdg, rel);

            string relText = FormatAngleDeg(rel);
            string hdgText = FormatAngleDeg(hdg);
            string trueText = FormatAngleDeg(trueBrg);

            bool isRu = string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
            string suffix = FormatHeadingSourceSuffix(headingSource, isRu);
            if (isRu)
            {
                return "Пеленгатор — КУ: " + relText
                    + " | Курс: " + hdgText
                    + " | ИП: " + trueText + suffix;
            }
            return "DF Loop — Rel: " + relText
                + " | Hdg: " + hdgText
                + " | True: " + trueText + suffix;
        }

        private static string FormatHeadingSourceSuffix(T3HeadingSource headingSource, bool russian)
        {
            if (headingSource == T3HeadingSource.GyroDisabled)
                return russian ? " (гиро выкл.)" : " (gyro off)";
            if (headingSource == T3HeadingSource.HullFallback)
                return russian ? " (курс корпуса)" : " (hull hdg)";
            return string.Empty;
        }

        public static T3BandNoiseProfile ComputeBandNoiseProfile(int bandIndex)
        {
            int idx = ClampInt(bandIndex, 0, BandProfiles.Length - 1);
            return BandProfiles[idx];
        }

        public static bool IsSafeExteriorLoopTarget(
            string objectName,
            bool underInterior,
            bool isRootShip,
            bool isDeviceRoot,
            bool hasOwnRenderer,
            bool hasChildCandidates)
        {
            return IsSafeExteriorLoopTarget(
                objectName, underInterior, isRootShip,
                isDeviceRoot, hasOwnRenderer, hasChildCandidates, false);
        }

        public static bool IsSafeExteriorLoopTarget(
            string objectName,
            bool underInterior,
            bool isRootShip,
            bool isDeviceRoot,
            bool hasOwnRenderer,
            bool hasChildCandidates,
            bool hasDeviceDescendant)
        {
            return IsSafeExteriorLoopTarget(
                objectName, underInterior, isRootShip,
                isDeviceRoot, hasOwnRenderer, hasChildCandidates,
                hasDeviceDescendant, hasChildCandidates);
        }

        public static bool IsSafeExteriorLoopTarget(
            string objectName,
            bool underInterior,
            bool isRootShip,
            bool isDeviceRoot,
            bool hasOwnRenderer,
            bool hasChildCandidates,
            bool hasDeviceDescendant,
            bool hasChildRenderer)
        {
            int score = ComputeExteriorAntennaCandidateScore(objectName, underInterior, isRootShip);
            if (score < 0 || hasDeviceDescendant)
                return false;
            if (isDeviceRoot)
                return hasOwnRenderer && !hasChildCandidates && score >= 120;
            bool hasVisibleGeometry = hasOwnRenderer || (hasChildCandidates && hasChildRenderer);
            if (!hasVisibleGeometry)
                return false;
            bool hasRotKeyword = HasExteriorRotationKeyword(objectName);
            if (hasChildCandidates && !hasRotKeyword)
                return false;
            return score >= 90 || (score >= 20 && hasRotKeyword);
        }

        public static int SelectBestExteriorLoopCandidateIndex(
            IList<ExteriorLoopCandidateInfo> candidates,
            int minScoreExclusive)
        {
            if (candidates == null || candidates.Count == 0)
                return -1;

            int bestIndex = -1;
            int bestScore = minScoreExclusive;
            for (int i = 0; i < candidates.Count; i++)
            {
                ExteriorLoopCandidateInfo c = candidates[i];
                if (!IsSafeExteriorLoopTarget(
                    c.Name, c.UnderInterior, c.IsRootShip,
                    c.IsDeviceRoot, c.HasOwnRenderer, c.HasChildCandidates,
                    c.HasDeviceDescendant, c.HasChildRenderer))
                    continue;

                int score = ComputeExteriorAntennaCandidateScore(c.Name, c.UnderInterior, c.IsRootShip);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        private static bool HasExteriorRotationKeyword(string objectName)
        {
            return ContainsAnyOrdinalIgnoreCase(objectName, "rotat", "rotor", "pivot", "ring");
        }

        public static int ComputeExteriorAntennaCandidateScore(string objectName, bool underInterior, bool isRootShip)
        {
            if (string.IsNullOrEmpty(objectName) || underInterior || isRootShip)
                return -1000;
            if (ContainsAnyOrdinalIgnoreCase(
                objectName,
                "cable", "wire", "rigging", "rope", "mast", "periscope", "snorkel",
                "mount", "base", "bracket", "stand", "socket", "pedestal", "housing",
                "holder", "support", "clamp", "hull", "tower", "conning", "deck",
                "bridge", "hatch", "door", "collider", "trigger", "static",
                "cover", "cap", "lid", "plate", "panel", "box", "case",
                "guard", "shield", "flange", "bolt", "screw", "nut",
                "latch", "hinge", "label", "decal", "glass", "lens", "lamp", "light"))
                return -200;

            int score = 0;
            if (ContainsAnyOrdinalIgnoreCase(objectName, "peil", "rahmen", "loop"))
                score += 120;
            if (ContainsAnyOrdinalIgnoreCase(objectName, "direction", "finder", "df"))
                score += 90;
            if (ContainsAnyOrdinalIgnoreCase(objectName, "antenna", "aerial"))
                score += 30;
            if (ContainsAnyOrdinalIgnoreCase(objectName, "rotat", "rotor", "pivot", "ring"))
                score += 20;
            return score;
        }

        /// <summary>
        /// Filters out pedestal, wall-shaft, and oversized collar flange groups
        /// when the compass is seated flush in the desk cutout with its under-desk handwheel.
        /// </summary>
        public static bool IsFunkpeilGroupVisibleInRecessedMount(string groupName, bool showMountingFlange = false)
        {
            if (string.IsNullOrEmpty(groupName))
                return false;
            return !string.Equals(groupName, "Bracket", StringComparison.Ordinal)
                && !string.Equals(groupName, "RearGearbox", StringComparison.Ordinal)
                && !string.Equals(groupName, "ShaftRod", StringComparison.Ordinal)
                && !string.Equals(groupName, "WallFlange", StringComparison.Ordinal)
                && (showMountingFlange || !string.Equals(groupName, "Flange", StringComparison.Ordinal));
        }

        /// <summary>
        /// Identifies the vertical wooden front blanking panel triangles under the radio desk
        /// (Radio Room local coords) so under-desk compass bowl and handwheel remain visible.
        /// </summary>
        public static bool IsRadioDeskFrontBlankingTriangle(
            float p0x,
            float p0y,
            float p0z,
            float p1x,
            float p1y,
            float p1z,
            float p2x,
            float p2y,
            float p2z)
        {
            float minX = Math.Min(p0x, Math.Min(p1x, p2x));
            float maxX = Math.Max(p0x, Math.Max(p1x, p2x));
            float minY = Math.Min(p0y, Math.Min(p1y, p2y));
            float maxY = Math.Max(p0y, Math.Max(p1y, p2y));
            float minZ = Math.Min(p0z, Math.Min(p1z, p2z));
            float maxZ = Math.Max(p0z, Math.Max(p1z, p2z));

            return minX >= RadioDeskFrontCutMinX && maxX <= RadioDeskFrontCutMaxX
                && minY < 0.25f && maxY <= 0.660f
                && minZ >= 6.90f && maxZ <= RadioDeskFrontCutMaxZ;
        }

        /// <summary>
        /// Computes horizontal flush mounting coordinates inside the desk repeater bay
        /// so the dial sits cleanly above the bay wood floor with wide clearance below T3PLLa38.
        /// </summary>
        public static FunkpeilRecessedPlacement ComputeFunkpeilRecessedPlacement(
            bool hasRepeater,
            float repeaterX,
            float repeaterY,
            float repeaterZ,
            float t3MountX,
            float t3MinY,
            float t3MountZ,
            float t3MountScale,
            float wallDirZ)
        {
            float scale = Clamp(t3MountScale * 1.07f, FunkpeilMinScale, FunkpeilMaxScale);
            float baseX = hasRepeater ? repeaterX : t3MountX;
            float deskSurfaceY = hasRepeater ? repeaterY : (t3MinY - FunkpeilFallbackBelowT3MinYM);
            float baseZ = hasRepeater ? repeaterZ : (t3MountZ - wallDirZ * FunkpeilFallbackFrontOffsetM);

            float localY = deskSurfaceY + FunkpeilSeatOffsetAboveWoodM;
            float bezelTopY = localY + FunkpeilBezelMaxLocalY * scale;

            return new FunkpeilRecessedPlacement
            {
                LocalX = baseX,
                LocalY = localY,
                LocalZ = baseZ,
                Scale = scale,
                TiltDeg = 0f,
                BezelTopY = bezelTopY,
                ClearGapBelowT3M = t3MinY - bezelTopY
            };
        }

        private static bool ContainsAnyOrdinalIgnoreCase(string text, params string[] needles)
        {
            for (int i = 0; i < needles.Length; i++)
            {
                if (text.IndexOf(needles[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static string FormatAngleDeg(float deg)
        {
            return deg.ToString("000.0", CultureInfo.InvariantCulture) + "°";
        }

        internal static float Clamp01(float value)
        {
            if (float.IsNaN(value) || value <= 0f)
                return 0f;
            return value >= 1f || float.IsInfinity(value) ? 1f : value;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value) || value < min)
                return min;
            return value > max ? max : value;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min)
                return min;
            return value > max ? max : value;
        }
    }
}
