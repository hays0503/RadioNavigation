using System;
using System.Globalization;

namespace UBOAT.Mods.RadioNavigation
{
    internal struct T3PowerNoiseProfile
    {
        public float Hum50HzLevel;
        public float UmformerLevel;
        public float BrushNoiseLevel;
        public float OverheatNoiseLevel;
    }

    internal enum T3BatteryServiceResult
    {
        CloseCap = 0,
        NeedPowerOff = 1,
        ServicedInPort = 2,
        ReplacedAnodeWithSpare = 3,
        NoSparePartsForAnode = 4,
        HeaterRequiresDiesels = 5,
        RechargedHeaterFromDiesels = 6,
        RepairedScreenGridWithSpare = 7,
        NoSparePartsForScreenGrid = 8
    }

    internal enum T3TubeServiceResult
    {
        AlreadyWorking = 0,
        NeedPowerOff = 1,
        NeedSpareParts = 2,
        Replaced = 3
    }

    /// <summary>
    /// Pure electrical, battery, warmup/heater audio gain, voltmeter deflection,
    /// and HUD battery tooltip helpers for the 3D T3PLLa38 receiver.
    /// Zero UnityEngine / game-assembly dependency; offline testable in C# 7.0.
    /// </summary>
    internal static class T3PLLa38ElectricsMath
    {
        internal const float HeaterNominalVolts = 4.0f;
        internal const float HeaterMinBatteryVolts = 2.6f;
        internal const float AnodeNominalVolts = 100.0f;
        internal const float AnodeMinBatteryVolts = 55.0f;
        internal const float HeaterDrainPerGameHour = 1f / 50f;
        private const float AnodeBatteryLifeHours = 140;
        internal const float AnodeDrainPerGameHour = 1f / AnodeBatteryLifeHours;
        internal const float HeaterSeaRechargePerGameHour = 1f / 8f;
        internal const float PortServiceRatePerGameHour = 2.0f;
        internal const float VoltsRedLineHigh = 4.2f;
        internal const double MaxSingleStepGameHours = 720.0;

        private const string TooltipBlockMarker = "<line-height=50%>\n<line-height=100%>";

        internal static float ComputeHeaterBatteryVolts(float heaterCharge01)
        {
            return HeaterMinBatteryVolts + Clamp01(heaterCharge01) * (HeaterNominalVolts - HeaterMinBatteryVolts);
        }

        internal static float ComputeAnodeBatteryVolts(float anodeCharge01)
        {
            return AnodeMinBatteryVolts + Clamp01(anodeCharge01) * (AnodeNominalVolts - AnodeMinBatteryVolts);
        }

        internal static float ComputeEffectiveHeaterVolts(bool powerOn, float hTrimmerDeg, float heaterCharge01)
        {
            if (!powerOn)
                return 0f;

            float batteryV = ComputeHeaterBatteryVolts(heaterCharge01);
            float rheostatScale = 0.65f + 0.50f * T3PLLa38ControlMath.ComputeHTrimmerUnit(hTrimmerDeg);
            return batteryV * rheostatScale;
        }

        internal static float ComputeTubeAudioGain(
            bool powerOn,
            float warmup01,
            float hTrimmerDeg,
            float heaterCharge01,
            float anodeCharge01)
        {
            if (!powerOn || warmup01 <= 0.05f)
                return 0f;

            float t = Clamp01((warmup01 - 0.05f) / 0.95f);
            float warmupGain = t * t * (3f - 2f * t);

            float vH = ComputeEffectiveHeaterVolts(true, hTrimmerDeg, heaterCharge01);
            float heaterGain = vH < 2.2f ? 0f : Clamp01((vH - 2.2f) / 1.4f);

            float anodeC = Clamp01(anodeCharge01);
            float anodeGain = anodeC >= 0.25f ? 1f : anodeC / 0.25f;

            return Clamp01(warmupGain * heaterGain * anodeGain);
        }

        internal static T3PowerNoiseProfile ComputePowerNoise(
            bool powerOn,
            float warmup01,
            float hTrimmerDeg,
            float heaterCharge01,
            bool groundConnected,
            bool inPortDocked,
            bool dieselsRunning,
            int bandIndex)
        {
            var profile = new T3PowerNoiseProfile();
            if (!powerOn || warmup01 <= 0.05f)
                return profile;

            float groundMult = groundConnected ? 1f : 4f;
            float vH = ComputeEffectiveHeaterVolts(true, hTrimmerDeg, heaterCharge01);
            profile.OverheatNoiseLevel = vH > VoltsRedLineHigh
                ? Clamp01((vH - VoltsRedLineHigh) / 0.4f) * 0.012f
                : 0f;

            if (inPortDocked)
            {
                profile.Hum50HzLevel = 0.022f * groundMult;
                profile.BrushNoiseLevel = 0.004f * groundMult;
                return profile;
            }

            // At sea there is ZERO 50 Hz shore mains; only DC diesel/umformer/brush interference and filament overheat.
            profile.Hum50HzLevel = 0f;
            if (dieselsRunning)
            {
                float bandFactor = bandIndex <= 2 || bandIndex == DialConfig.LaengstwelleIndex ? 1.0f : 0.45f;
                profile.UmformerLevel = 0.012f * bandFactor * groundMult;
                profile.BrushNoiseLevel = 0.007f * bandFactor * groundMult;
            }
            else if (!groundConnected)
            {
                profile.BrushNoiseLevel = 0.015f;
            }
            return profile;
        }

        internal static float ComputeElapsedGameHours(DateTime previousUtc, DateTime currentUtc, bool hasPrevious)
        {
            if (!hasPrevious)
                return 0f;

            double rawHours = (currentUtc - previousUtc).TotalHours;
            if (double.IsNaN(rawHours) || double.IsInfinity(rawHours) || rawHours <= 0.0 || rawHours > MaxSingleStepGameHours)
                return 0f;

            return (float)rawHours;
        }

        internal static bool IsDieselGeneratorRunning(
            bool hasDieselEngine,
            bool isActiveEngine,
            bool engineEnabled,
            int gearIndex,
            bool loadBatteryStationary)
        {
            if (!hasDieselEngine || !engineEnabled || !isActiveEngine)
                return false;
            return loadBatteryStationary || gearIndex != 0;
        }

        internal static void ResolveDockAndDieselFlags(
            bool hasShip,
            bool shipDocked,
            bool hasDiesel,
            bool dieselIsActive,
            bool dieselEnabled,
            int dieselGearIndex,
            bool loadBatteryStationary,
            out bool inPortDocked,
            out bool dieselsRunning)
        {
            if (!hasShip)
            {
                inPortDocked = false;
                dieselsRunning = false;
                return;
            }

            inPortDocked = shipDocked;
            dieselsRunning = IsDieselGeneratorRunning(
                hasDiesel,
                dieselIsActive,
                dieselEnabled,
                dieselGearIndex,
                loadBatteryStationary);
        }

        internal static T3BatteryServiceResult EvaluateCapBatteryAction(
            bool powerOn,
            bool inPortDocked,
            float heaterBattery01,
            float anodeBattery01,
            bool hasSparePart)
        {
            return EvaluateCapBatteryAction(
                powerOn, inPortDocked, heaterBattery01, anodeBattery01, hasSparePart, false, 1f);
        }

        internal static T3BatteryServiceResult EvaluateCapBatteryAction(
            bool powerOn,
            bool inPortDocked,
            float heaterBattery01,
            float anodeBattery01,
            bool hasSparePart,
            bool dieselsRunning)
        {
            return EvaluateCapBatteryAction(
                powerOn, inPortDocked, heaterBattery01, anodeBattery01, hasSparePart, dieselsRunning, 1f);
        }

        internal static T3BatteryServiceResult EvaluateCapBatteryAction(
            bool powerOn,
            bool inPortDocked,
            float heaterBattery01,
            float anodeBattery01,
            bool hasSparePart,
            bool dieselsRunning,
            float screenGridHealth01)
        {
            if (heaterBattery01 >= 0.98f && anodeBattery01 >= 0.98f && screenGridHealth01 >= 0.90f)
                return T3BatteryServiceResult.CloseCap;
            if (powerOn)
                return T3BatteryServiceResult.NeedPowerOff;
            if (inPortDocked)
                return T3BatteryServiceResult.ServicedInPort;

            // Free diesel recharge of the heater accumulator always wins over spending a spare part:
            // the dry anode is the only truly finite resource, so never burn a spare while H can recharge itself.
            if (heaterBattery01 < 0.98f && dieselsRunning)
                return T3BatteryServiceResult.RechargedHeaterFromDiesels;
            if (screenGridHealth01 < 0.90f)
            {
                return hasSparePart
                    ? T3BatteryServiceResult.RepairedScreenGridWithSpare
                    : T3BatteryServiceResult.NoSparePartsForScreenGrid;
            }
            if (anodeBattery01 < 0.98f)
            {
                return hasSparePart
                    ? T3BatteryServiceResult.ReplacedAnodeWithSpare
                    : T3BatteryServiceResult.NoSparePartsForAnode;
            }
            return T3BatteryServiceResult.HeaterRequiresDiesels;
        }

        internal static string FormatBatteryServiceFeedback(T3BatteryServiceResult result, string language)
        {
            switch (result)
            {
                case T3BatteryServiceResult.NeedPowerOff:
                    return T3PLLa38ControlMath.PickText(language, "Выключите приёмник (AUS)", "Empfänger ausschalten (AUS)", "Turn receiver off (AUS)");
                case T3BatteryServiceResult.ServicedInPort:
                    return T3PLLa38ControlMath.PickText(language, "Батареи H/A обслужены в порту", "Batterien H/A im Hafen gewartet", "H/A batteries serviced in port");
                case T3BatteryServiceResult.ReplacedAnodeWithSpare:
                    return T3PLLa38ControlMath.PickText(language, "Анод A заменён (-1 запчасть)", "Anodenbatterie A ersetzt (-1 Ersatzteil)", "Anode A replaced (-1 Spare Part)");
                case T3BatteryServiceResult.NoSparePartsForAnode:
                    return T3PLLa38ControlMath.PickText(language, "Нет запчастей для анода A", "Keine Ersatzteile für Anodenbatterie A", "No Spare Parts for anode A");
                case T3BatteryServiceResult.RepairedScreenGridWithSpare:
                    return T3PLLa38ControlMath.PickText(language, "Сетка S обслужена (−1 запчасть)", "Schirmgitter S gewartet (-1 Ersatzteil)", "Screen-grid S serviced (-1 Spare Part)");
                case T3BatteryServiceResult.NoSparePartsForScreenGrid:
                    return T3PLLa38ControlMath.PickText(language, "Нет запчастей для ремонта сетки S", "Keine Ersatzteile für Schirmgitter S", "No Spare Parts for screen-grid S");
                case T3BatteryServiceResult.HeaterRequiresDiesels:
                    return T3PLLa38ControlMath.PickText(language, "Накал H заряжается от дизелей (AUS)", "Heizbatterie H lädt über die Diesel (AUS)", "Heater H recharges via diesels (AUS)");
                case T3BatteryServiceResult.RechargedHeaterFromDiesels:
                    return T3PLLa38ControlMath.PickText(language, "Накал H заряжен от дизелей", "Heizbatterie H über die Diesel geladen", "Heater H charged via diesels");
                default:
                    return string.Empty;
            }
        }

        internal static string FormatOutageStatusSuffix(
            bool equipmentOutage,
            bool flooded,
            bool fireOrEvac,
            bool radioDamaged,
            string language)
        {
            if (!equipmentOutage)
                return string.Empty;

            if (flooded)
                return T3PLLa38ControlMath.PickText(language, " [ЗАТОПЛЕНИЕ]", " [ÜBERFLUTET]", " [FLOODED]");
            if (fireOrEvac)
                return T3PLLa38ControlMath.PickText(language, " [ПОЖАР/ЭВАКУАЦИЯ]", " [FEUER/RÄUMUNG]", " [FIRE/EVAC]");
            if (radioDamaged)
                return T3PLLa38ControlMath.PickText(language, " [РАДИОРУБКА ПОВРЕЖДЕНА]", " [FUNKRAUM BESCHÄDIGT]", " [RADIO DAMAGED]");
            return T3PLLa38ControlMath.PickText(language, " [АВАРИЙНОЕ ОТКЛ.]", " [AUSFALL]", " [OUTAGE]");
        }

        internal static void StepBatteries(
            float gameHoursDelta,
            bool powerOn,
            bool inPortDocked,
            bool dieselsRunning,
            ref float heaterCharge01,
            ref float anodeCharge01)
        {
            heaterCharge01 = Clamp01(heaterCharge01);
            anodeCharge01 = Clamp01(anodeCharge01);

            if (gameHoursDelta <= 0f || float.IsNaN(gameHoursDelta) || float.IsInfinity(gameHoursDelta))
                return;

            if (inPortDocked && !powerOn)
            {
                float add = PortServiceRatePerGameHour * gameHoursDelta;
                heaterCharge01 = Clamp01(heaterCharge01 + add);
                anodeCharge01 = Clamp01(anodeCharge01 + add);
                return;
            }

            if (powerOn)
            {
                heaterCharge01 = Clamp01(heaterCharge01 - HeaterDrainPerGameHour * gameHoursDelta);
                anodeCharge01 = Clamp01(anodeCharge01 - AnodeDrainPerGameHour * gameHoursDelta);
            }
            else if (dieselsRunning)
            {
                heaterCharge01 = Clamp01(heaterCharge01 + HeaterSeaRechargePerGameHour * gameHoursDelta);
            }
        }

        internal static float ComputeVoltmeterNeedleBlenderDeg(
            bool powerOn,
            int battTestIndex,
            float hTrimmerDeg,
            float warmup01,
            float heaterCharge01,
            float anodeCharge01,
            float screenGridHealth01,
            float tubeHealth01)
        {
            const float restDeg = -50.5f;
            const float spanDeg = 101f;
            if (!powerOn)
                return restDeg;

            int idx = T3PLLa38ControlMath.ClampInt(
                battTestIndex, 0, T3PLLa38ControlMath.BattTestAnglesBlenderDeg.Length - 1);
            float vH = ComputeEffectiveHeaterVolts(true, hTrimmerDeg, heaterCharge01);
            float vA = ComputeAnodeBatteryVolts(anodeCharge01);

            float frac;
            if (idx == 0)
            {
                frac = Clamp01(vH / 6.0f);
            }
            else if (idx == 1)
            {
                float vS = vA * 0.52f * Clamp01(screenGridHealth01);
                frac = Clamp01(vS / 100f);
            }
            else if (idx == 2)
            {
                frac = Clamp01(vA / 100f);
            }
            else
            {
                float warm = Clamp01(warmup01);
                float heaterF = Clamp01(vH / VoltsRedLineHigh);
                float anodeF = Clamp01(vA / AnodeNominalVolts);
                float spread = 1f - (idx - 3) * 0.018f;
                frac = Clamp01(warm * Clamp01(tubeHealth01) * (0.18f + 0.54f * heaterF * anodeF) * spread);
            }

            return T3PLLa38ControlMath.Clamp(restDeg + frac * spanDeg, -50.5f, 50.5f);
        }

        internal static string FormatBatteryTooltipSection(
            float heaterCharge01,
            float anodeCharge01,
            bool powerOn,
            string language)
        {
            float vH = ComputeHeaterBatteryVolts(heaterCharge01);
            float vA = ComputeAnodeBatteryVolts(anodeCharge01);

            string heaterStr = vH.ToString("F1", CultureInfo.InvariantCulture);
            string anodeStr = Math.Round(vA).ToString("F0", CultureInfo.InvariantCulture);
            string volt = T3PLLa38ControlMath.PickText(language, " В", " V", " V");
            string active = powerOn
                ? T3PLLa38ControlMath.PickText(language, " (вкл.)", " (EIN)", " (ON)")
                : string.Empty;

            return T3PLLa38ControlMath.PickText(language, "T3PLLä38 (Накал): ", "T3PLLä38 (Heizung): ", "T3PLLä38 (Heater): ")
                + heaterStr + volt + " / 4.0" + volt + active
                + FormatDischargeRate(heaterCharge01, powerOn, HeaterDrainPerGameHour, language)
                + T3PLLa38ControlMath.PickText(language, "\nT3PLLä38 (Анод): ", "\nT3PLLä38 (Anode): ", "\nT3PLLä38 (Anode): ")
                + anodeStr + volt + " / 100" + volt
                + FormatDischargeRate(anodeCharge01, powerOn, AnodeDrainPerGameHour, language);
        }

        private static string FormatDischargeRate(float charge, bool powerOn, float rate, string language)
        {
            float percentPerHour = powerOn && charge > 0f ? -100f * rate : 0f;
            CultureInfo culture = CultureInfo.GetCultureInfo(
                T3PLLa38ControlMath.PickText(language, "ru-RU", "de-DE", string.Empty));
            return T3PLLa38ControlMath.PickText(language, "\nРазряд: ", "\nEntladung: ", "\nDischarge: ")
                + percentPerHour.ToString("0.##", culture)
                + T3PLLa38ControlMath.PickText(language, "% / игр. ч", "% / Spielstd.", "% / game h");
        }

        internal static string InsertBatteryTooltipSection(string originalTooltip, string section)
        {
            if (string.IsNullOrEmpty(section))
                return originalTooltip;
            if (string.IsNullOrEmpty(originalTooltip))
                return section;

            int markerIdx = originalTooltip.IndexOf(TooltipBlockMarker, StringComparison.Ordinal);
            if (markerIdx >= 0)
            {
                string before = originalTooltip.Substring(0, markerIdx);
                string after = originalTooltip.Substring(markerIdx);
                string prefix = before.EndsWith("\n", StringComparison.Ordinal) ? string.Empty : "\n";
                return before + prefix + section + "\n" + after;
            }

            string sep = originalTooltip.EndsWith("\n", StringComparison.Ordinal) ? string.Empty : "\n";
            return originalTooltip + sep + section;
        }

        internal static float ComputeTubeGroupLightFactor(int tubeConditions, int startIndex, int count)
        {
            if (count <= 0)
                return 0f;
            int working = 0;
            for (int i = 0; i < count; i++)
            {
                int slot = startIndex + i;
                if (slot >= 0 && slot < 6
                    && T3PLLa38ControlMath.GetTubeCondition(tubeConditions, slot) == T3TubeCondition.Working)
                {
                    working++;
                }
            }
            return (float)working / count;
        }

        internal static int CountFaultyTubes(int tubeConditions)
        {
            int faulty = 0;
            for (int i = 0; i < 6; i++)
            {
                if (T3PLLa38ControlMath.GetTubeCondition(tubeConditions, i) != T3TubeCondition.Working)
                    faulty++;
            }
            return faulty;
        }

        internal static float ComputeTubeArrayGainFactor(int tubeConditions)
        {
            int faulty = CountFaultyTubes(tubeConditions);
            if (faulty == 0)
                return 1f;
            if (faulty == 1)
                return 0.42f;
            if (faulty == 2)
                return 0.15f;
            return 0f;
        }

        internal static float ComputeEffectiveTubeAudioGain(
            bool powerOn,
            float warmup01,
            float hTrimmerDeg,
            float heaterCharge01,
            float anodeCharge01,
            float screenGridHealth01,
            int tubeConditions,
            bool equipmentOutage)
        {
            if (equipmentOutage)
                return 0f;
            float baseGain = ComputeTubeAudioGain(powerOn, warmup01, hTrimmerDeg, heaterCharge01, anodeCharge01);
            float tubeFactor = ComputeTubeArrayGainFactor(tubeConditions);
            float screenFactor = Clamp01(screenGridHealth01);
            return Clamp01(baseGain * tubeFactor * screenFactor);
        }

        internal static void ComputeFaultNoiseLevels(
            bool powerOn,
            float warmup01,
            float screenGridHealth01,
            int tubeConditions,
            bool equipmentOutage,
            out float extraBrush,
            out float extraOverheat)
        {
            extraBrush = 0f;
            extraOverheat = 0f;
            if (!powerOn || equipmentOutage || warmup01 <= 0.05f)
                return;

            float sg = Clamp01(screenGridHealth01);
            if (sg < 0.95f)
                extraBrush += (0.95f - sg) * 0.045f;
            if (sg < 0.50f)
                extraOverheat += (0.50f - sg) * 0.030f;

            int faulty = CountFaultyTubes(tubeConditions);
            if (faulty > 0 && faulty < 6)
                extraBrush += Math.Min(3, faulty) * 0.008f;
        }

        internal static T3TubeServiceResult EvaluateTubeServiceAction(
            bool powerOn,
            T3TubeCondition condition,
            bool inPortDocked,
            bool hasReplacementPart)
        {
            if (condition == T3TubeCondition.Working)
                return T3TubeServiceResult.AlreadyWorking;
            if (powerOn)
                return T3TubeServiceResult.NeedPowerOff;
            if (!inPortDocked && !hasReplacementPart)
                return T3TubeServiceResult.NeedSpareParts;
            return T3TubeServiceResult.Replaced;
        }

        internal static string FormatTubeTooltipHint(
            T3TubeCondition condition,
            bool powerOn,
            bool showFeedback,
            T3TubeServiceResult feedback,
            string language)
        {
            if (showFeedback)
            {
                if (feedback == T3TubeServiceResult.NeedPowerOff)
                    return T3PLLa38ControlMath.PickText(language, " [выкл. питание AUS]", " [zum Wechseln AUS schalten]", " [turn AUS to replace]");
                if (feedback == T3TubeServiceResult.NeedSpareParts)
                    return T3PLLa38ControlMath.PickText(language, " [нет запчастей]", " [keine Ersatzteile]", " [no spare parts]");
                if (feedback == T3TubeServiceResult.Replaced)
                    return T3PLLa38ControlMath.PickText(language, " [заменена]", " [gewechselt]", " [replaced]");
            }

            if (condition == T3TubeCondition.Working)
                return string.Empty;
            if (powerOn)
                return T3PLLa38ControlMath.PickText(language, " [AUS + клик]", " [AUS + Klick]", " [AUS + click]");
            return T3PLLa38ControlMath.PickText(language, " [клик — заменить]", " [Klick: wechseln]", " [click to replace]");
        }

        internal static int PickShockTargetSlot(int tubeConditions, int preferredSlot)
        {
            int start = ((preferredSlot % 6) + 6) % 6;
            for (int offset = 0; offset < 6; offset++)
            {
                int slot = (start + offset) % 6;
                if (T3PLLa38ControlMath.GetTubeCondition(tubeConditions, slot) == T3TubeCondition.Working)
                    return slot;
            }
            return -1;
        }

        internal static void EvaluateShockDamage(
            float damageSeverity,
            int currentTubeConditions,
            bool currentGroundConnected,
            int preferredSlot,
            out int nextTubeConditions,
            out bool nextGroundConnected)
        {
            nextTubeConditions = currentTubeConditions;
            nextGroundConnected = currentGroundConnected;
            if (float.IsNaN(damageSeverity) || damageSeverity < 0.12f)
                return;

            nextGroundConnected = false;
            if (damageSeverity < 0.25f)
                return;

            int slot = PickShockTargetSlot(currentTubeConditions, preferredSlot);
            if (slot < 0)
                return;

            T3TubeCondition nextCond = damageSeverity >= 0.50f
                ? T3TubeCondition.Broken
                : T3TubeCondition.BurnedOut;
            nextTubeConditions = T3PLLa38ControlMath.SetTubeCondition(currentTubeConditions, slot, nextCond);
        }

        internal static void StepScreenGridHumidity(
            float dtHours,
            bool wetOrFlooded,
            bool fireOrEvac,
            bool powerOn,
            bool inPortDocked,
            ref float screenGridHealth01)
        {
            if (float.IsNaN(dtHours) || dtHours <= 0f)
                return;

            float h = Clamp01(screenGridHealth01);
            if (wetOrFlooded)
                h -= 0.55f * dtHours;
            if (fireOrEvac)
                h -= 0.85f * dtHours;

            if (!wetOrFlooded && !fireOrEvac)
            {
                if (inPortDocked)
                    h += 0.80f * dtHours;
                else if (powerOn)
                    h += 0.12f * dtHours;
            }

            if (h < 0.05f)
                h = 0.05f;
            else if (h > 1f)
                h = 1f;
            screenGridHealth01 = h;
        }

        internal static bool StepTubeThermalWear(
            float dtHours,
            bool powerOn,
            float hTrimmerDeg,
            float heaterBattery01,
            ref float overheatAccumHours,
            ref int tubeConditions,
            int candidateSlot)
        {
            if (float.IsNaN(dtHours) || dtHours <= 0f)
                return false;

            float vH = powerOn ? ComputeEffectiveHeaterVolts(true, hTrimmerDeg, heaterBattery01) : 0f;
            if (vH <= 4.35f)
            {
                overheatAccumHours = Math.Max(0f, overheatAccumHours - 0.5f * dtHours);
                return false;
            }

            float excess = Math.Min(1.5f, (vH - 4.35f) / 0.25f);
            overheatAccumHours += dtHours * (1f + excess);
            if (overheatAccumHours < 0.18f)
                return false;

            overheatAccumHours = 0f;
            int slot = PickShockTargetSlot(tubeConditions, candidateSlot);
            if (slot < 0)
                return false;

            tubeConditions = T3PLLa38ControlMath.SetTubeCondition(tubeConditions, slot, T3TubeCondition.BurnedOut);
            return true;
        }

        internal static bool TryApplyStartupSurgeBurnout(
            bool turningOn,
            float warmup01,
            float hTrimmerDeg,
            float heaterBattery01,
            int candidateSlot,
            ref int tubeConditions)
        {
            if (!turningOn || float.IsNaN(warmup01) || warmup01 >= 0.35f)
                return false;

            float vH = ComputeEffectiveHeaterVolts(true, hTrimmerDeg, heaterBattery01);
            if (float.IsNaN(vH) || vH < 4.48f)
                return false;

            int slot = PickShockTargetSlot(tubeConditions, candidateSlot);
            if (slot < 0)
                return false;

            tubeConditions = T3PLLa38ControlMath.SetTubeCondition(tubeConditions, slot, T3TubeCondition.BurnedOut);
            return true;
        }

        internal static float Clamp01(float value)
        {
            if (float.IsNaN(value) || value < 0f)
                return 0f;
            if (float.IsInfinity(value) || value > 1f)
                return 1f;
            return value;
        }
    }
}
