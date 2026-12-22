using System;

namespace UBOAT.Mods.RadioNavigation
{
    internal enum T3ControlKind
    {
        None = 0,
        PowerSwitch = 1,
        BandSelector = 2,
        DialCursor = 3,
        TuningCrank = 4,
        Volume = 5,
        Feedback = 6,
        ReglerPeilen = 7,
        ReglerSeite = 8,
        SeitePeilen = 9,
        RundEmpfang = 10,
        HTrimmer = 11,
        BattRohrenSwitch = 12,
        LidFront = 13,
        DoorTubes = 14,
        CapBattery = 15,
        CoverTopAntenna = 16,
        GroundPost = 17,
        LoopAzimuth = 18,
        TubeI = 19,
        TubeII = 20,
        TubeIII = 21,
        TubeIV = 22,
        TubeV = 23,
        TubeVI = 24
    }

    internal enum T3TubeCondition
    {
        Working = 0,
        BurnedOut = 1,
        Broken = 2
    }

    internal struct T3StubCutoutBoxes
    {
        public float MinX, MinY, MinZ;
        public float MaxX, MaxY, MaxZ;
        public float WireMinX, WireMinY, WireMinZ;
        public float WireMaxX, WireMaxY, WireMaxZ;
        public float SpeakerColCenterY, SpeakerColSizeY;
        public float OrigCenterX, OrigCenterY, OrigCenterZ;
        public float MountX, MountY, MountZ, MountScale;
        public bool HasDeskPosition;
        public float DeskX, DeskY, DeskZ, DeskCompassScale;

        internal void SetDeskPosition(float x, float y, float z, float compassScale)
        {
            HasDeskPosition = true;
            DeskX = x;
            DeskY = y;
            DeskZ = z;
            DeskCompassScale = compassScale;
        }
    }

    internal struct T3LightingState
    {
        public float PowerFactor;
        public float FilamentWarmth;
        public float DialEmission;
        public float VoltmeterEmission;
        public float FilamentEmission;
        public float PointLightIntensity;
        public float TubeLightIntensity;
        public float DialColorR, DialColorG, DialColorB;
        public float VoltmeterColorR, VoltmeterColorG, VoltmeterColorB;
        public float PointLightColorR, PointLightColorG, PointLightColorB;
    }

    /// <summary>
    /// Pure kinematics, cutout bounds, lighting envelope, and localization helpers
    /// for the 3D T3PLLa38 direction finder receiver. C# 7.0, offline testable.
    /// </summary>
    internal static class T3PLLa38ControlMath
    {
        internal const float CabinetWidthM = 0.4482f;
        internal const float CabinetHeightM = 0.5040f;
        internal const float CabinetDepthM = 0.2100f;

        internal const float DialHalfSpanDeg = 85f;
        // The pointer stands over the printed scale, so the two turn by the same angle.
        internal const float CursorPanelHalfSpanDeg = DialHalfSpanDeg;
        // Until December 2026 the scale ran 90 degrees against 85 of the pointer. Saves keep that
        // unit, so an older game still opens on the frequency it was left on.
        internal const float SavedDialRatio = 85f / 90f;
        internal const float TuningCrankGearRatio = 7f;
        internal const float PowerSwitchAngleDeg = 42f;
        internal const float RundSwitchAngleDeg = 44f;
        internal const float CrankHandleOpenDeg = -90f;
        internal const float CrankHandleClosedDeg = 0f;
        internal const float CrankHandleIdleFoldDelaySec = 1.6f;
        internal const float CrankHandleSpeedDegPerSec = 360f;
        internal const float VolumeMaxDeg = 95f;
        internal const float FeedbackMaxDeg = 90f;
        internal const float HTrimmerMinDeg = -135f;
        internal const float HTrimmerMaxDeg = 55f;
        internal const float ReglerPeilenMaxDeg = 60f;
        internal const float ReglerSeiteMaxDeg = 265f;

        // Blender rotation_euler[1] band detents -> Unity localRotation.y = -BlenderY
        internal static readonly float[] BandAnglesBlenderDeg = { 69.0f, 28.5f, 0.0f, -35.5f, -70.0f, 105.0f };
        internal static readonly string[] BandRoman = { "I", "II", "III", "IV", "V", "Lä (15–33 kHz, Grad)" };

        // Batterie / Rohren test selector positions (Blender Y deg)
        internal static readonly float[] BattTestAnglesBlenderDeg = { 0.0f, 12.5f, 25.0f, 39.5f, 49.3f, 64.0f, 75.0f, 89.0f, 103.0f };
        internal static readonly string[] BattTestNames = { "H (4V)", "S (50V)", "A (95V)", "R I", "R II", "R III", "R IV", "R V", "R VI" };

        internal static T3StubCutoutBoxes ComputeSlotGeometry(
            float colCenterX,
            float colCenterY,
            float colCenterZ,
            float colSizeX,
            float colSizeY,
            float colSizeZ)
        {
            float halfX = colSizeX * 0.5f;
            float halfY = colSizeY * 0.5f;
            float halfZ = colSizeZ * 0.5f;

            float colMinY = colCenterY - halfY;
            float colMaxY = colCenterY + halfY;
            float colMinZ = colCenterZ - halfZ;
            float colMaxZ = colCenterZ + halfZ;

            // Lower ~58.5% of RR.BoxCollider[3] covers the vanilla T3 PLLa 38 box;
            // upper portion holds the intercom/speaker unit and stays untouched.
            float splitY = colMinY + colSizeY * 0.585f;
            float speakerCenterY = 0.5f * (splitY + colMaxY);
            float speakerSizeY = Math.Max(0.10f, colMaxY - splitY);

            // Fit 3D T3PLLa38 cabinet cleanly inside the stub width & height budget.
            float scaleByWidth = (colSizeX - 0.004f) / CabinetWidthM;
            float scale = Clamp(scaleByWidth, 0.65f, 0.92f);
            float halfDepthScaled = 0.5f * CabinetDepthM * scale;

            return new T3StubCutoutBoxes
            {
                MinX = colCenterX - halfX - 0.025f,
                MaxX = colCenterX + halfX + 0.020f,
                MinY = colMinY - 0.015f,
                MaxY = splitY,
                MinZ = colMinZ - 0.060f,
                MaxZ = colMaxZ + 0.080f,

                WireMinX = colCenterX - halfX - 0.035f,
                WireMaxX = colCenterX + halfX + 0.065f,
                WireMinY = colMinY - 0.110f,
                WireMaxY = colMinY - 0.002f,
                WireMinZ = colMinZ - 0.055f,
                WireMaxZ = colCenterZ + 0.055f,

                SpeakerColCenterY = speakerCenterY,
                SpeakerColSizeY = speakerSizeY,

                OrigCenterX = colCenterX,
                OrigCenterY = colCenterY,
                OrigCenterZ = colCenterZ,

                MountX = colCenterX,
                MountY = colMinY + 0.020f,
                MountZ = colMinZ + halfDepthScaled + 0.006f,
                MountScale = scale
            };
        }

        internal static float ComputePowerSwitchBlenderDeg(bool powerOn)
        {
            return powerOn ? PowerSwitchAngleDeg : -PowerSwitchAngleDeg;
        }

        internal const float SeitePeilenSeiteDeg = -45f;
        internal const float SeitePeilenPeilenDeg = -118f;

        internal static float ComputeRundSwitchBlenderDeg(bool rundEmpfangOn)
        {
            // Panel plate prints "Rund-Empfang" on the left (-44 deg) and "Peilen" on the right (+44 deg).
            return rundEmpfangOn ? -RundSwitchAngleDeg : RundSwitchAngleDeg;
        }

        internal static float ComputeSeitePeilenBlenderDeg(bool seiteMode)
        {
            // Colored sectors live on the left semicircle: Red/Seite up-left (-45 deg), Yellow/Peilen down-left (-118 deg).
            return seiteMode ? SeitePeilenSeiteDeg : SeitePeilenPeilenDeg;
        }

        internal static float ComputeTopAntennaCoverBlenderDeg(float openDeg)
        {
            // Rear-hinged lid extends toward the front panel (-Y): negative X rotation lifts it upward.
            return -openDeg;
        }

        internal static float DialDegToCursorPanelAngle(float dialBlenderDeg)
        {
            float clamped = Clamp(dialBlenderDeg, -DialHalfSpanDeg, DialHalfSpanDeg);
            return clamped * (CursorPanelHalfSpanDeg / DialHalfSpanDeg);
        }

        internal static float CursorPanelAngleToDialDeg(float cursorPanelAngle)
        {
            if (float.IsNaN(cursorPanelAngle) || float.IsInfinity(cursorPanelAngle))
                return 0f;
            float clamped = Clamp(cursorPanelAngle, -CursorPanelHalfSpanDeg, CursorPanelHalfSpanDeg);
            return clamped * (DialHalfSpanDeg / CursorPanelHalfSpanDeg);
        }

        // Where the plate really prints 10, 20 ... 170 Grad: its inner circle is not quite even.
        private static readonly float[] PrintedGradDeg =
        {
            9.0f, 18.2f, 27.5f, 37.0f, 47.0f, 57.2f, 67.8f, 78.7f, 89.7f,
            100.9f, 111.8f, 122.5f, 132.8f, 142.8f, 152.3f, 161.7f, 170.8f
        };

        /// <summary>The number the pointer covers on the printed 0-180 Grad circle.</summary>
        internal static float PointerGrad(float scaleAngle)
        {
            int next = 1;
            while (next < PrintedGradDeg.Length - 1 && scaleAngle > PrintedGradDeg[next]) next++;
            float from = PrintedGradDeg[next - 1];
            return 10f * (next + (scaleAngle - from) / (PrintedGradDeg[next] - from));
        }

        internal static float BandIndexToBlenderAngle(int bandIndex)
        {
            int idx = ClampInt(bandIndex, 0, BandAnglesBlenderDeg.Length - 1);
            return BandAnglesBlenderDeg[idx];
        }

        internal static float BandIndexToSliderLocalZ(int bandIndex)
        {
            float bandRad = BandIndexToBlenderAngle(bandIndex) * (float)(Math.PI / 180.0);
            return Clamp(0.1135f - 0.0175f * bandRad, 0.0925f, 0.1345f);
        }

        internal static float SpinnerAngleToSymmetricDeg(float spinnerAngle, float maxAbsDeg)
        {
            float unit = SpinnerScale.ToUnit(spinnerAngle);
            return (unit * 2f - 1f) * maxAbsDeg;
        }

        internal static float SymmetricDegToSpinnerAngle(float deg, float maxAbsDeg)
        {
            if (maxAbsDeg <= 0f)
                return 0f;
            float unit = Clamp((deg / maxAbsDeg + 1f) * 0.5f, 0f, 1f);
            return unit * SpinnerScale.MaxAngle;
        }

        internal static float ComputeHTrimmerUnit(float hTrimmerDeg)
        {
            float span = HTrimmerMaxDeg - HTrimmerMinDeg;
            return Clamp((hTrimmerDeg - HTrimmerMinDeg) / span, 0f, 1f);
        }

        internal static float ComputeHeaterVolts(bool powerOn, float hTrimmerDeg)
        {
            if (!powerOn)
                return 0f;
            // Authentic range: ~2.6V..4.6V around 4.0V nominal red mark
            float unit = ComputeHTrimmerUnit(hTrimmerDeg);
            return 2.6f + unit * 2.0f;
        }

        internal static float ComputeVoltmeterNeedleBlenderDeg(bool powerOn, int battTestIndex, float hTrimmerDeg)
        {
            return T3PLLa38ElectricsMath.ComputeVoltmeterNeedleBlenderDeg(
                powerOn, battTestIndex, hTrimmerDeg, 1f, 1f, 1f, 1f, 1f);
        }

        internal static void StepCrankHandle(
            float dtSec,
            bool isSeated,
            bool hasCrankMotion,
            ref float idleTimerSec,
            ref float currentBlenderDeg)
        {
            float dt = dtSec > 0f ? dtSec : 0f;
            if (!isSeated)
                idleTimerSec = 0f;
            else if (hasCrankMotion)
                idleTimerSec = CrankHandleIdleFoldDelaySec;
            else if (idleTimerSec > 0f)
                idleTimerSec = Math.Max(0f, idleTimerSec - dt);

            float target = isSeated && idleTimerSec > 0f ? CrankHandleOpenDeg : CrankHandleClosedDeg;
            currentBlenderDeg = MoveTowards(currentBlenderDeg, target, CrankHandleSpeedDegPerSec * dt);
        }

        internal static bool AdvanceDialWithMotion(float currentDialDeg, float deltaDeg, out float nextDialDeg)
        {
            float safeCurrent = float.IsNaN(currentDialDeg) || float.IsInfinity(currentDialDeg)
                ? 0f
                : Clamp(currentDialDeg, -DialHalfSpanDeg, DialHalfSpanDeg);
            if (float.IsNaN(deltaDeg) || float.IsInfinity(deltaDeg))
            {
                nextDialDeg = safeCurrent;
                return false;
            }

            nextDialDeg = Clamp(safeCurrent + deltaDeg, -DialHalfSpanDeg, DialHalfSpanDeg);
            return Math.Abs(nextDialDeg - safeCurrent) > 0.0001f;
        }

        internal static bool IsControlColliderEnabled(
            bool collidersActive,
            bool lidAttached,
            bool lidOpen,
            bool isLidFrontCollider,
            T3ControlKind kind)
        {
            if (!collidersActive)
                return false;
            if (lidAttached && !lidOpen)
                return isLidFrontCollider || kind == T3ControlKind.LoopAzimuth;
            if (!lidAttached && isLidFrontCollider)
                return false;
            return true;
        }

        internal static int GetTubeIndex(T3ControlKind kind)
        {
            int index = kind - T3ControlKind.TubeI;
            return index >= 0 && index < 6 ? index : -1;
        }

        internal static T3TubeCondition GetTubeCondition(int conditions, int index)
        {
            return (T3TubeCondition)((conditions >> (index * 2)) & 3);
        }

        internal static int SetTubeCondition(int conditions, int index, T3TubeCondition value)
        {
            if (index < 0 || index >= 6)
                return conditions;
            int shift = index * 2;
            int mask = ~(3 << shift);
            return (conditions & mask) | (((int)value & 3) << shift);
        }

        internal static string FormatTubeCondition(int index, T3TubeCondition condition, string language)
        {
            string name = PickText(language, "Лампа ", "Röhre ", "Tube ") + BattTestNames[index + 3].Substring(2);
            switch (condition)
            {
                case T3TubeCondition.BurnedOut: return name + PickText(language, ": перегорела", ": durchgebrannt", ": burned out");
                case T3TubeCondition.Broken: return name + PickText(language, ": разбита", ": zerbrochen", ": broken");
                default: return name + PickText(language, ": исправна", ": in Ordnung", ": working");
            }
        }

        internal static float ComputeTubeDoorLightFactor(float doorCurrentDeg)
        {
            return Clamp(doorCurrentDeg / 35f, 0f, 1f);
        }

        internal static float ComputeFrontLidLightFactor(bool lidAttached, float lidCurrentDeg)
        {
            return lidAttached ? Clamp(lidCurrentDeg / 35f, 0f, 1f) : 1f;
        }

        internal static T3LightingState ComputeLighting(bool powerOn, float warmup01, float hTrimmerDeg)
        {
            return ComputeLighting(powerOn, warmup01, hTrimmerDeg, 0f, 0f);
        }

        internal static T3LightingState ComputeLighting(
            bool powerOn,
            float warmup01,
            float hTrimmerDeg,
            float redLight01,
            float blueLight01)
        {
            float p = powerOn ? Clamp(warmup01, 0f, 1f) : 0f;
            float h = 0.28f + 0.72f * ComputeHTrimmerUnit(hTrimmerDeg);
            float red = Clamp(redLight01, 0f, 1f);
            float blue = Clamp(blueLight01, 0f, 1f);
            float nightDim = Clamp(red + 0.55f * blue, 0f, 1f);
            float warmShift = Clamp(red + 0.25f * blue, 0f, 1f);

            float dialScale = 1f - 0.62f * nightDim;
            float voltScale = 1f - 0.48f * nightDim;
            float pointScale = 1f - 0.68f * nightDim;
            float tubeScale = 1f - 0.20f * nightDim;

            return new T3LightingState
            {
                PowerFactor = p,
                FilamentWarmth = p * h,
                DialEmission = 0.55f * p * h * dialScale,
                VoltmeterEmission = 0.95f * p * h * voltScale,
                FilamentEmission = 3.2f * p * h,
                PointLightIntensity = 0.42f * p * h * pointScale,
                TubeLightIntensity = 1.45f * p * h * tubeScale,
                DialColorR = 1.00f,
                DialColorG = Lerp(0.85f, 0.46f, warmShift),
                DialColorB = Lerp(0.55f, 0.22f, warmShift),
                VoltmeterColorR = 1.00f,
                VoltmeterColorG = Lerp(0.78f, 0.46f, warmShift),
                VoltmeterColorB = Lerp(0.42f, 0.20f, warmShift),
                PointLightColorR = 1.00f,
                PointLightColorG = Lerp(0.72f, 0.40f, warmShift),
                PointLightColorB = Lerp(0.34f, 0.16f, warmShift)
            };
        }

        private static readonly System.Collections.Generic.Dictionary<string, T3ControlKind> ControlNodeMap =
            new System.Collections.Generic.Dictionary<string, T3ControlKind>
        {
            { "Ctrl_Power_Aus_Ein", T3ControlKind.PowerSwitch },
            { "Ctrl_Band_Selector", T3ControlKind.BandSelector },
            { "Ctrl_Dial_Cursor", T3ControlKind.DialCursor },
            { "Ctrl_Tuning_Crank", T3ControlKind.TuningCrank },
            { "Ctrl_Crank_Handle", T3ControlKind.TuningCrank },
            { "Ctrl_Lautstaerke", T3ControlKind.Volume },
            { "Ctrl_Rueckkopplung", T3ControlKind.Feedback },
            { "Ctrl_Regler_Peilen", T3ControlKind.ReglerPeilen },
            { "Ctrl_Regler_Seite", T3ControlKind.ReglerSeite },
            { "Ctrl_Seite_Peilen", T3ControlKind.SeitePeilen },
            { "Ctrl_Rund_Empfang", T3ControlKind.RundEmpfang },
            { "Ctrl_H_Trimmer", T3ControlKind.HTrimmer },
            { "Ctrl_Batterie_Rohren", T3ControlKind.BattRohrenSwitch },
            { "Lid_Front", T3ControlKind.LidFront },
            { "Handle_Side_Left", T3ControlKind.LidFront },
            { "Door_Tubes", T3ControlKind.DoorTubes },
            { "Cap_Battery", T3ControlKind.CapBattery },
            { "Cover_Top_Antenna", T3ControlKind.CoverTopAntenna },
            { "Post_Erde_Base", T3ControlKind.GroundPost },
            { "Post_Erde_Collar", T3ControlKind.GroundPost },
            { "Post_Erde_Nut", T3ControlKind.GroundPost },
            { "T3_Post_Erde_Interactive", T3ControlKind.GroundPost },
            { "RadioNav_Funkpeil_WheelCollider", T3ControlKind.LoopAzimuth }
        };

        private static readonly System.Collections.Generic.Dictionary<T3ControlKind, string> RussianLabels =
            new System.Collections.Generic.Dictionary<T3ControlKind, string>
        {
            { T3ControlKind.PowerSwitch, "Питание (Aus / Ein)" },
            { T3ControlKind.BandSelector, "Диапазон (I–V, Lä)" },
            { T3ControlKind.DialCursor, "Шкала настройки" },
            { T3ControlKind.TuningCrank, "Точная настройка (1:7)" },
            { T3ControlKind.Volume, "Громкость (Lautstärke)" },
            { T3ControlKind.Feedback, "Обратная связь (Rückkopplung)" },
            { T3ControlKind.ReglerPeilen, "Регулятор пеленга (Peilen)" },
            { T3ControlKind.ReglerSeite, "Регулятор стороны (Seite)" },
            { T3ControlKind.SeitePeilen, "Сторона / Пеленг" },
            { T3ControlKind.RundEmpfang, "Круговой приём / Пеленг" },
            { T3ControlKind.HTrimmer, "Накал ламп (H)" },
            { T3ControlKind.BattRohrenSwitch, "Контроль ламп / питания" },
            { T3ControlKind.LidFront, "Передняя крышка" },
            { T3ControlKind.DoorTubes, "Дверца лампового отсека" },
            { T3ControlKind.CapBattery, "Заглушка батареи" },
            { T3ControlKind.CoverTopAntenna, "Крышка антенного ввода" },
            { T3ControlKind.GroundPost, "Заземление (Erde)" },
            { T3ControlKind.LoopAzimuth, "Пеленгатор" },
            { T3ControlKind.TubeI, "Лампа I" },
            { T3ControlKind.TubeII, "Лампа II" },
            { T3ControlKind.TubeIII, "Лампа III" },
            { T3ControlKind.TubeIV, "Лампа IV" },
            { T3ControlKind.TubeV, "Лампа V" },
            { T3ControlKind.TubeVI, "Лампа VI" }
        };

        private static readonly System.Collections.Generic.Dictionary<T3ControlKind, string> GermanLabels =
            new System.Collections.Generic.Dictionary<T3ControlKind, string>
        {
            { T3ControlKind.PowerSwitch, "Stromversorgung (Aus / Ein)" },
            { T3ControlKind.BandSelector, "Bereich (I–V, Lä)" },
            { T3ControlKind.DialCursor, "Abstimmskala" },
            { T3ControlKind.TuningCrank, "Feinabstimmung (1:7)" },
            { T3ControlKind.Volume, "Lautstärke" },
            { T3ControlKind.Feedback, "Rückkopplung" },
            { T3ControlKind.ReglerPeilen, "Regler Peilen" },
            { T3ControlKind.ReglerSeite, "Regler Seite" },
            { T3ControlKind.SeitePeilen, "Seite / Peilen" },
            { T3ControlKind.RundEmpfang, "Rundempfang / Peilen" },
            { T3ControlKind.HTrimmer, "Röhrenheizung (H)" },
            { T3ControlKind.BattRohrenSwitch, "Batterie- / Röhrenprüfung" },
            { T3ControlKind.LidFront, "Frontdeckel" },
            { T3ControlKind.DoorTubes, "Röhrenklappe" },
            { T3ControlKind.CapBattery, "Batteriedeckel" },
            { T3ControlKind.CoverTopAntenna, "Obere Antennenklappe" },
            { T3ControlKind.GroundPost, "Erdungsklemme" },
            { T3ControlKind.LoopAzimuth, "Peilrahmen" },
            { T3ControlKind.TubeI, "Röhre I" },
            { T3ControlKind.TubeII, "Röhre II" },
            { T3ControlKind.TubeIII, "Röhre III" },
            { T3ControlKind.TubeIV, "Röhre IV" },
            { T3ControlKind.TubeV, "Röhre V" },
            { T3ControlKind.TubeVI, "Röhre VI" }
        };

        private static readonly System.Collections.Generic.Dictionary<T3ControlKind, string> EnglishLabels =
            new System.Collections.Generic.Dictionary<T3ControlKind, string>
        {
            { T3ControlKind.PowerSwitch, "Power (Aus / Ein)" },
            { T3ControlKind.BandSelector, "Band Selector (I–V, Lä)" },
            { T3ControlKind.DialCursor, "Tuning Dial" },
            { T3ControlKind.TuningCrank, "Fine Tuning Crank (1:7)" },
            { T3ControlKind.Volume, "Volume (Lautstärke)" },
            { T3ControlKind.Feedback, "Feedback (Rückkopplung)" },
            { T3ControlKind.ReglerPeilen, "DF Bearing Trim (Peilen)" },
            { T3ControlKind.ReglerSeite, "Sense Balance (Seite)" },
            { T3ControlKind.SeitePeilen, "Seite / Peilen" },
            { T3ControlKind.RundEmpfang, "Rundempfang / Peilen" },
            { T3ControlKind.HTrimmer, "Heater Rheostat (H)" },
            { T3ControlKind.BattRohrenSwitch, "Battery / Tubes Test" },
            { T3ControlKind.LidFront, "Front Cover" },
            { T3ControlKind.DoorTubes, "Tube Bay Door" },
            { T3ControlKind.CapBattery, "Battery Cap" },
            { T3ControlKind.CoverTopAntenna, "Antenna Hatch" },
            { T3ControlKind.GroundPost, "Ground (Erde)" },
            { T3ControlKind.LoopAzimuth, "DF Loop" },
            { T3ControlKind.TubeI, "Tube I" },
            { T3ControlKind.TubeII, "Tube II" },
            { T3ControlKind.TubeIII, "Tube III" },
            { T3ControlKind.TubeIV, "Tube IV" },
            { T3ControlKind.TubeV, "Tube V" },
            { T3ControlKind.TubeVI, "Tube VI" }
        };

        internal static T3ControlKind ClassifyControlNode(string nodeName)
        {
            if (string.IsNullOrEmpty(nodeName))
                return T3ControlKind.None;
            T3ControlKind kind;
            return ControlNodeMap.TryGetValue(nodeName, out kind) ? kind : T3ControlKind.None;
        }

        internal static bool IsContinuousControl(T3ControlKind kind)
        {
            return kind == T3ControlKind.DialCursor
                || kind == T3ControlKind.TuningCrank
                || kind == T3ControlKind.Volume
                || kind == T3ControlKind.Feedback
                || kind == T3ControlKind.ReglerPeilen
                || kind == T3ControlKind.ReglerSeite
                || kind == T3ControlKind.HTrimmer
                || kind == T3ControlKind.LoopAzimuth;
        }

        internal static void PadControlColliderSize(
            T3ControlKind kind,
            float rawX, float rawY, float rawZ,
            out float outX, out float outY, out float outZ)
        {
            if (kind == T3ControlKind.None)
            {
                outX = rawX;
                outY = rawY;
                outZ = rawZ;
                return;
            }

            float minX = 0.026f;
            float minY = 0.020f;
            float minZ = 0.026f;
            if (kind == T3ControlKind.PowerSwitch || kind == T3ControlKind.RundEmpfang)
            {
                minX = 0.030f;
                minY = 0.024f;
                minZ = 0.028f;
            }
            else if (kind == T3ControlKind.DialCursor)
            {
                minX = 0.056f;
                minY = 0.018f;
                minZ = 0.056f;
            }
            else if (kind == T3ControlKind.LidFront || kind == T3ControlKind.DoorTubes || kind == T3ControlKind.CapBattery || kind == T3ControlKind.CoverTopAntenna || kind == T3ControlKind.GroundPost)
            {
                minX = 0.030f;
                minY = 0.024f;
                minZ = 0.030f;
            }

            outX = Math.Max(rawX, minX);
            outY = Math.Max(rawY, minY);
            outZ = Math.Max(rawZ, minZ);
        }

        internal static string GetControlLabel(T3ControlKind kind, string language)
        {
            var map = IsRussian(language) ? RussianLabels : IsGerman(language) ? GermanLabels : EnglishLabels;
            string label;
            return map.TryGetValue(kind, out label) ? label : string.Empty;
        }

        internal static string FormatOpenState(bool isOpen, string language)
        {
            return isOpen
                ? PickText(language, "Открыта", "Offen", "Open")
                : PickText(language, "Закрыта", "Geschlossen", "Closed");
        }

        internal static string FormatFrontLidState(bool attached, bool isOpen, string language)
        {
            if (!attached)
                return PickText(language, "Снята", "Abgenommen", "Stowed");
            return FormatOpenState(isOpen, language);
        }

        internal static string FormatGroundState(bool connected, string language)
        {
            return connected
                ? PickText(language, "Подключено", "Verbunden", "Connected")
                : PickText(language, "Ослабло — подтянуть", "Locker — festziehen", "Loose — tighten");
        }

        internal static string FormatSeitePeilenState(bool seiteMode, bool coverAntennaOpen, string language)
        {
            if (!seiteMode)
                return "Peilen";
            if (coverAntennaOpen)
                return "Seite";
            return PickText(
                language,
                "Seite (откройте крышку антенны сверху!)",
                "Seite (obere Antennenklappe öffnen!)",
                "Seite (open top antenna hatch!)");
        }

        internal static int ComputeReglerSeiteScale(float reglerSeiteDeg)
        {
            float unit = Clamp(reglerSeiteDeg / ReglerSeiteMaxDeg, 0f, 1f);
            return ClampInt((int)Math.Round(1f + unit * 19f), 1, 20);
        }

        private static bool IsRussian(string language)
        {
            return string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsGerman(string language)
        {
            return string.Equals(language, "German", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Receiver text in the game language; every other language reads English.</summary>
        internal static string PickText(string language, string russian, string german, string english)
        {
            return IsRussian(language) ? russian : IsGerman(language) ? german : english;
        }

        internal static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        internal static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * Clamp(t, 0f, 1f);
        }

        private static float MoveTowards(float current, float target, float maxDelta)
        {
            if (Math.Abs(target - current) <= maxDelta)
                return target;
            return current + Math.Sign(target - current) * maxDelta;
        }
    }
}
