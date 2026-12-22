using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public sealed class T3PLLa38ElectricsTests
    {
        [Fact]
        public void ComputeTubeAudioGain_RespectsPowerWarmupHeaterAndAnode()
        {
            Assert.Equal(0f, T3PLLa38ElectricsMath.ComputeTubeAudioGain(false, 1f, 20f, 1f, 1f), 3);
            Assert.Equal(0f, T3PLLa38ElectricsMath.ComputeTubeAudioGain(true, 0.03f, 20f, 1f, 1f), 3);

            // Below ~2.2V effective heater volts, emission cuts off.
            Assert.Equal(0f, T3PLLa38ElectricsMath.ComputeTubeAudioGain(
                true, 1f, T3PLLa38ControlMath.HTrimmerMinDeg, 0f, 1f), 3);

            // Nominal 4.0 V with full battery & warm tubes gives full gain (1.0).
            float nominal = T3PLLa38ElectricsMath.ComputeTubeAudioGain(true, 1f, 25f, 1f, 1f);
            Assert.Equal(1.0f, nominal, 3);

            // Mid-warmup sits strictly between 0 and 1.
            float warming = T3PLLa38ElectricsMath.ComputeTubeAudioGain(true, 0.5f, 25f, 1f, 1f);
            Assert.True(warming > 0.1f && warming < 0.9f);

            // Depleted anode below 25% scales output down proportionally.
            float lowAnode = T3PLLa38ElectricsMath.ComputeTubeAudioGain(true, 1f, 25f, 1f, 0.10f);
            Assert.True(lowAnode > 0.35f && lowAnode < 0.45f);
        }

        [Fact]
        public void ComputePowerNoise_EnforcesSeaZero50HzPortMainsAndErdeMultiplier()
        {
            // Quiet battery patrol at sea + connected Erde -> zero power ripple.
            T3PowerNoiseProfile seaSilent = T3PLLa38ElectricsMath.ComputePowerNoise(
                true, 1f, 10f, 1f, true, false, false, 1);
            Assert.Equal(0f, seaSilent.Hum50HzLevel, 4);
            Assert.Equal(0f, seaSilent.UmformerLevel, 4);
            Assert.Equal(0f, seaSilent.BrushNoiseLevel, 4);

            // Diesels running at sea -> umformer + brush interference, still ZERO 50 Hz mains!
            T3PowerNoiseProfile seaDiesel = T3PLLa38ElectricsMath.ComputePowerNoise(
                true, 1f, 10f, 1f, true, false, true, 1);
            Assert.Equal(0f, seaDiesel.Hum50HzLevel, 4);
            Assert.True(seaDiesel.UmformerLevel > 0.005f);
            Assert.True(seaDiesel.BrushNoiseLevel > 0.003f);

            // Docked in port -> 50/100 Hz shore mains hum present.
            T3PowerNoiseProfile inPort = T3PLLa38ElectricsMath.ComputePowerNoise(
                true, 1f, 10f, 1f, true, true, false, 1);
            Assert.True(inPort.Hum50HzLevel > 0.01f);
            Assert.Equal(0f, inPort.UmformerLevel, 4);

            // Loose Erde multiplies interference by 4x.
            T3PowerNoiseProfile inPortLooseErde = T3PLLa38ElectricsMath.ComputePowerNoise(
                true, 1f, 10f, 1f, false, true, false, 1);
            Assert.True(inPortLooseErde.Hum50HzLevel > inPort.Hum50HzLevel * 3.5f);

            // Filament overheat at sea must emit OverheatNoiseLevel, NEVER 50 Hz shore mains!
            T3PowerNoiseProfile seaOverheat = T3PLLa38ElectricsMath.ComputePowerNoise(
                true, 1f, T3PLLa38ControlMath.HTrimmerMaxDeg, 1f, true, false, false, 1);
            Assert.Equal(0f, seaOverheat.Hum50HzLevel, 4);
            Assert.True(seaOverheat.OverheatNoiseLevel > 0.005f);
        }

        [Fact]
        public void StepBatteries_DrainsWhileOnRechargesAtSeaWhenOffWithDieselsAndServicesInPort()
        {
            float h = 0.8f;
            float a = 0.8f;
            T3PLLa38ElectricsMath.StepBatteries(10f, true, false, false, ref h, ref a);
            Assert.True(h < 0.8f && a < 0.8f);
            Assert.Equal(0.6f, h, 3); // 10 / 50 = 0.2 drain

            // Sea recharge for heater accumulator when AUS & diesels running (anode dry battery stays unchanged)
            float aBefore = a;
            T3PLLa38ElectricsMath.StepBatteries(1f, false, false, true, ref h, ref a);
            Assert.True(h > 0.6f);
            Assert.Equal(aBefore, a, 5);

            // In port, both H and A are serviced to full
            T3PLLa38ElectricsMath.StepBatteries(1f, false, true, false, ref h, ref a);
            Assert.Equal(1f, h, 4);
            Assert.Equal(1f, a, 4);
        }

        [Fact]
        public void Voltmeter_MapsHSAAndTubeEmissionRanges()
        {
            float sDeg = T3PLLa38ElectricsMath.ComputeVoltmeterNeedleBlenderDeg(
                true, 1, 20f, 1f, 1f, 1f, 1f, 1f);
            float aDeg = T3PLLa38ElectricsMath.ComputeVoltmeterNeedleBlenderDeg(
                true, 2, 20f, 1f, 1f, 1f, 1f, 1f);
            Assert.True(sDeg > -5f && sDeg < 10f); // ~52% -> green ~50V center
            Assert.True(aDeg > 40f && aDeg <= 50.5f); // 100% -> blue ~100V right

            // Failed tube drops reading to left rest (-50.5 deg)
            float deadTube = T3PLLa38ElectricsMath.ComputeVoltmeterNeedleBlenderDeg(
                true, 4, 20f, 1f, 1f, 1f, 1f, 0f);
            Assert.Equal(-50.5f, deadTube, 2);
        }

        [Fact]
        public void BatteryTooltipFormatting_FormatsRuEnAndInsertsBeforeDepletionMarker()
        {
            string ru = T3PLLa38ElectricsMath.FormatBatteryTooltipSection(0.5f, 0.5f, true, "Russian");
            Assert.Contains("T3PLLä38 (Накал): 3.3 В / 4.0 В (вкл.)", ru);
            Assert.Contains("T3PLLä38 (Анод): 78 В / 100 В", ru);
            Assert.Contains("Разряд: -2% / игр. ч", ru);
            Assert.Contains("Разряд: -0,71% / игр. ч", ru);

            string en = T3PLLa38ElectricsMath.FormatBatteryTooltipSection(1f, 1f, false, "English");
            Assert.Contains("T3PLLä38 (Heater): 4.0 V / 4.0 V", en);
            Assert.DoesNotContain("(ON)", en);
            Assert.Contains("T3PLLä38 (Anode): 100 V / 100 V", en);
            Assert.Contains("Discharge: 0% / game h", en);

            string native = "Заряд батарей: 61 %\nГирокомпас: -1/мин<line-height=50%>\n<line-height=100%>До минимального значения:\n1 сут.";
            string merged = T3PLLa38ElectricsMath.InsertBatteryTooltipSection(native, ru);
            int idxGyro = merged.IndexOf("Гирокомпас");
            int idxT3 = merged.IndexOf("T3PLLä38");
            int idxDepl = merged.IndexOf("До минимального значения:");
            Assert.True(idxGyro >= 0 && idxT3 > idxGyro && idxDepl > idxT3);

            string appended = T3PLLa38ElectricsMath.InsertBatteryTooltipSection("Заряд батарей: 100 %", en);
            Assert.EndsWith("Discharge: 0% / game h", appended);
        }

        [Fact]
        public void GroundPost_ClassifiesAndFormatsState()
        {
            Assert.Equal(T3ControlKind.GroundPost, T3PLLa38ControlMath.ClassifyControlNode("Post_Erde_Nut"));
            Assert.Equal(T3ControlKind.GroundPost, T3PLLa38ControlMath.ClassifyControlNode("T3_Post_Erde_Interactive"));
            Assert.Equal("Подключено", T3PLLa38ControlMath.FormatGroundState(true, "Russian"));
            Assert.Contains("Ослабло", T3PLLa38ControlMath.FormatGroundState(false, "Russian"));
            Assert.Equal("Connected", T3PLLa38ControlMath.FormatGroundState(true, "English"));
            Assert.Equal("Verbunden", T3PLLa38ControlMath.FormatGroundState(true, "German"));
            Assert.Contains("Loose", T3PLLa38ControlMath.FormatGroundState(false, "English"));
        }

        [Fact]
        public void SeitePeilen_WarnsWhenTopAntennaHatchClosed()
        {
            Assert.Equal("Peilen", T3PLLa38ControlMath.FormatSeitePeilenState(false, false, "Russian"));
            Assert.Equal("Peilen", T3PLLa38ControlMath.FormatSeitePeilenState(false, true, "English"));
            Assert.Equal("Seite", T3PLLa38ControlMath.FormatSeitePeilenState(true, true, "Russian"));
            Assert.Equal("Seite", T3PLLa38ControlMath.FormatSeitePeilenState(true, true, "English"));
            Assert.Contains("крышку антенны", T3PLLa38ControlMath.FormatSeitePeilenState(true, false, "Russian"));
            Assert.Contains("top antenna hatch", T3PLLa38ControlMath.FormatSeitePeilenState(true, false, "English"));
        }

        [Fact]
        public void ComputeElapsedGameHours_HandlesMultiHourLiveSkipsAndGuardsInvalidJumps()
        {
            DateTime t0 = new DateTime(1942, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            Assert.Equal(0f, T3PLLa38ElectricsMath.ComputeElapsedGameHours(t0, t0.AddHours(24), false), 4);
            Assert.Equal(24f, T3PLLa38ElectricsMath.ComputeElapsedGameHours(t0, t0.AddHours(24), true), 4);
            Assert.Equal(48f, T3PLLa38ElectricsMath.ComputeElapsedGameHours(t0, t0.AddHours(48), true), 4);
            Assert.Equal(0f, T3PLLa38ElectricsMath.ComputeElapsedGameHours(t0, t0.AddHours(-5), true), 4);
            Assert.Equal(0f, T3PLLa38ElectricsMath.ComputeElapsedGameHours(t0, t0.AddDays(40), true), 4);

            // 24h powered-on skip drains H (48%) & A (17.1%); in port while EIN must NOT refill A; AUS refills both.
            float h = 1f;
            float a = 1f;
            float skip24 = T3PLLa38ElectricsMath.ComputeElapsedGameHours(t0, t0.AddHours(24), true);
            T3PLLa38ElectricsMath.StepBatteries(skip24, true, false, false, ref h, ref a);
            Assert.True(h < 0.55f && a < 0.85f);

            float hOnInPort = h;
            float aOnInPort = a;
            T3PLLa38ElectricsMath.StepBatteries(skip24, true, true, false, ref hOnInPort, ref aOnInPort);
            Assert.True(hOnInPort < h && aOnInPort < a);

            T3PLLa38ElectricsMath.StepBatteries(skip24, false, true, false, ref h, ref a);
            Assert.Equal(1f, h, 4);
            Assert.Equal(1f, a, 4);
        }

        [Fact]
        public void IsDieselGeneratorRunning_RecognizesStationaryBatteryCharging()
        {
            Assert.True(T3PLLa38ElectricsMath.IsDieselGeneratorRunning(true, true, true, 0, true));
            Assert.True(T3PLLa38ElectricsMath.IsDieselGeneratorRunning(true, true, true, 2, false));
            Assert.False(T3PLLa38ElectricsMath.IsDieselGeneratorRunning(true, true, true, 0, false));
            Assert.False(T3PLLa38ElectricsMath.IsDieselGeneratorRunning(true, true, false, 0, true));
            Assert.False(T3PLLa38ElectricsMath.IsDieselGeneratorRunning(true, false, true, 0, true));

            bool docked = true;
            bool dieselRunning = true;
            T3PLLa38ElectricsMath.ResolveDockAndDieselFlags(false, true, true, true, true, 2, true, out docked, out dieselRunning);
            Assert.False(docked);
            Assert.False(dieselRunning);

            T3PLLa38ElectricsMath.ResolveDockAndDieselFlags(true, true, true, true, true, 0, true, out docked, out dieselRunning);
            Assert.True(docked);
            Assert.True(dieselRunning);
        }

        [Fact]
        public void CapBatteryService_EnforcesPowerOffSparePartsAndFeedback()
        {
            Assert.Equal(T3BatteryServiceResult.CloseCap,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 0.99f, 0.99f, false));
            Assert.Equal(T3BatteryServiceResult.NeedPowerOff,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(true, true, 0.5f, 0.5f, true));
            Assert.Equal(T3BatteryServiceResult.ServicedInPort,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, true, 0.5f, 0.5f, false));
            Assert.Equal(T3BatteryServiceResult.ReplacedAnodeWithSpare,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 0.5f, 0.5f, true));
            Assert.Equal(T3BatteryServiceResult.NoSparePartsForAnode,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 0.5f, false, true));
            Assert.Equal(T3BatteryServiceResult.RechargedHeaterFromDiesels,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 0.5f, 0.5f, false, true));
            Assert.Equal(T3BatteryServiceResult.NoSparePartsForAnode,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 0.5f, 0.5f, false));
            Assert.Equal(T3BatteryServiceResult.HeaterRequiresDiesels,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 0.5f, 1f, true, false));
            Assert.Equal(T3BatteryServiceResult.RechargedHeaterFromDiesels,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 0.5f, 1f, false, true));

            // D10: free diesel heater recharge must win over spending a spare on the (dry) anode.
            Assert.Equal(T3BatteryServiceResult.RechargedHeaterFromDiesels,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 0.5f, 0.97f, true, true));
            Assert.Equal(T3BatteryServiceResult.ReplacedAnodeWithSpare,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 0.5f, true, true));

            // Screen-grid S: healthy grid closes the cap; a damaged grid spends its own spare part.
            Assert.Equal(T3BatteryServiceResult.CloseCap,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 0.99f, 0.99f, false, false, 1f));
            Assert.Equal(T3BatteryServiceResult.CloseCap,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 1f, false, false, 0.93f));
            Assert.Equal(T3BatteryServiceResult.RepairedScreenGridWithSpare,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 1f, true, false, 0.50f));
            Assert.Equal(T3BatteryServiceResult.NoSparePartsForScreenGrid,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 1f, false, false, 0.50f));
            Assert.Equal(T3BatteryServiceResult.RechargedHeaterFromDiesels,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 0.5f, 1f, true, true, 0.20f));
            Assert.Equal(T3BatteryServiceResult.NeedPowerOff,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(true, false, 1f, 1f, true, false, 0.20f));
            Assert.Equal(T3BatteryServiceResult.ServicedInPort,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, true, 1f, 1f, false, false, 0.20f));

            Assert.Contains("AUS", T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(T3BatteryServiceResult.NeedPowerOff, "Russian"));
            Assert.Contains("Spare Part", T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(T3BatteryServiceResult.ReplacedAnodeWithSpare, "English"));
            Assert.Contains("дизел", T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(T3BatteryServiceResult.RechargedHeaterFromDiesels, "Russian"));
            Assert.Contains("diesel", T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(T3BatteryServiceResult.RechargedHeaterFromDiesels, "English"));

            Assert.Contains("Сетка S", T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(
                T3BatteryServiceResult.RepairedScreenGridWithSpare, "Russian"));
            Assert.Contains("Screen-grid S serviced", T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(
                T3BatteryServiceResult.RepairedScreenGridWithSpare, "English"));
            Assert.Contains("Нет запчастей для ремонта сетки S", T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(
                T3BatteryServiceResult.NoSparePartsForScreenGrid, "Russian"));
            Assert.Contains("No Spare Parts for screen-grid S", T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(
                T3BatteryServiceResult.NoSparePartsForScreenGrid, "English"));
        }

        [Fact]
        public void CapBatteryService_D10HeaterDieselRechargeWinsOverAnodeSpare()
        {
            // D10 regression: free diesel heater recharge must never be skipped in favour of
            // spending a spare part, even when the dry anode is also below its threshold.
            Assert.Equal(T3BatteryServiceResult.RechargedHeaterFromDiesels,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 0.5f, 0.97f, true, true, 1f));

            // Heater full + anode low + spare -> the anode is what gets replaced.
            Assert.Equal(T3BatteryServiceResult.ReplacedAnodeWithSpare,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 0.5f, true, true, 1f));

            // Heater full + anode low + no spare -> nothing else to do.
            Assert.Equal(T3BatteryServiceResult.NoSparePartsForAnode,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 0.5f, false, true, 1f));
        }

        [Fact]
        public void CapBatteryService_ScreenGridServiceUsesSpareOnlyWhenDeteriorated()
        {
            Assert.Equal(T3BatteryServiceResult.RepairedScreenGridWithSpare,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 1f, true, false, 0.80f));
            Assert.Equal(T3BatteryServiceResult.NoSparePartsForScreenGrid,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 1f, false, false, 0.80f));

            // A slightly worn S grid is serviceable while it stays above the 95% close threshold.
            Assert.Equal(T3BatteryServiceResult.CloseCap,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 1f, false, false, 0.96f));

            // Above the 90% repair threshold with full batteries, no service is needed -> close cap.
            Assert.Equal(T3BatteryServiceResult.CloseCap,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 1f, false, false, 0.93f));

            // A healthy-enough S grid does not mask a depleted anode.
            Assert.Equal(T3BatteryServiceResult.ReplacedAnodeWithSpare,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(false, false, 1f, 0.50f, true, false, 0.92f));

            // An unhealthy S grid still requires AUS before any service.
            Assert.Equal(T3BatteryServiceResult.NeedPowerOff,
                T3PLLa38ElectricsMath.EvaluateCapBatteryAction(true, false, 1f, 1f, true, false, 0.20f));
        }

        [Fact]
        public void FormatOutageStatusSuffix_ReportsLocalizedOutageCauseOrNothing()
        {
            // Healthy equipment -> no suffix at all, in both languages.
            Assert.Equal(string.Empty, T3PLLa38ElectricsMath.FormatOutageStatusSuffix(false, true, true, true, "Russian"));
            Assert.Equal(string.Empty, T3PLLa38ElectricsMath.FormatOutageStatusSuffix(false, false, false, false, "English"));

            Assert.Equal(" [ЗАТОПЛЕНИЕ]", T3PLLa38ElectricsMath.FormatOutageStatusSuffix(true, true, false, false, "Russian"));
            Assert.Equal(" [FLOODED]", T3PLLa38ElectricsMath.FormatOutageStatusSuffix(true, true, false, false, "English"));

            Assert.Equal(" [ПОЖАР/ЭВАКУАЦИЯ]", T3PLLa38ElectricsMath.FormatOutageStatusSuffix(true, false, true, false, "Russian"));
            Assert.Equal(" [FIRE/EVAC]", T3PLLa38ElectricsMath.FormatOutageStatusSuffix(true, false, true, false, "English"));

            Assert.Equal(" [РАДИОРУБКА ПОВРЕЖДЕНА]", T3PLLa38ElectricsMath.FormatOutageStatusSuffix(true, false, false, true, "Russian"));
            Assert.Equal(" [RADIO DAMAGED]", T3PLLa38ElectricsMath.FormatOutageStatusSuffix(true, false, false, true, "English"));

            // Flooding outranks fire, damage and the generic fallback.
            Assert.Equal(" [FLOODED]", T3PLLa38ElectricsMath.FormatOutageStatusSuffix(true, true, true, true, "English"));

            Assert.Equal(" [АВАРИЙНОЕ ОТКЛ.]", T3PLLa38ElectricsMath.FormatOutageStatusSuffix(true, false, false, false, "Russian"));
            Assert.Equal(" [OUTAGE]", T3PLLa38ElectricsMath.FormatOutageStatusSuffix(true, false, false, false, "English"));
        }

        [Fact]
        public void TubeArrayGainAndLight_DegradePerFaultySlotAndReflectSides()
        {
            Assert.Equal(1f, T3PLLa38ElectricsMath.ComputeTubeArrayGainFactor(0), 4);
            Assert.Equal(1f, T3PLLa38ElectricsMath.ComputeTubeGroupLightFactor(0, 0, 3), 4);
            Assert.Equal(1f, T3PLLa38ElectricsMath.ComputeTubeGroupLightFactor(0, 3, 3), 4);

            int oneBurned = T3PLLa38ControlMath.SetTubeCondition(0, 1, T3TubeCondition.BurnedOut);
            Assert.Equal(1, T3PLLa38ElectricsMath.CountFaultyTubes(oneBurned));
            Assert.Equal(0.42f, T3PLLa38ElectricsMath.ComputeTubeArrayGainFactor(oneBurned), 4);
            Assert.Equal(2f / 3f, T3PLLa38ElectricsMath.ComputeTubeGroupLightFactor(oneBurned, 0, 3), 4);
            Assert.Equal(1f, T3PLLa38ElectricsMath.ComputeTubeGroupLightFactor(oneBurned, 3, 3), 4);

            int twoFaulty = T3PLLa38ControlMath.SetTubeCondition(oneBurned, 4, T3TubeCondition.Broken);
            Assert.Equal(0.15f, T3PLLa38ElectricsMath.ComputeTubeArrayGainFactor(twoFaulty), 4);

            int threeFaulty = T3PLLa38ControlMath.SetTubeCondition(twoFaulty, 5, T3TubeCondition.Broken);
            Assert.Equal(0f, T3PLLa38ElectricsMath.ComputeTubeArrayGainFactor(threeFaulty), 4);
        }

        [Fact]
        public void ScreenGridHumidityAndOutage_DegradeAudioGainAndAddNoise()
        {
            float healthyGain = T3PLLa38ElectricsMath.ComputeEffectiveTubeAudioGain(
                true, 1f, 0f, 1f, 1f, 1f, 0, false);
            float dampGain = T3PLLa38ElectricsMath.ComputeEffectiveTubeAudioGain(
                true, 1f, 0f, 1f, 1f, 0.35f, 0, false);
            float outageGain = T3PLLa38ElectricsMath.ComputeEffectiveTubeAudioGain(
                true, 1f, 0f, 1f, 1f, 1f, 0, true);

            Assert.Equal(1f, healthyGain, 4);
            Assert.Equal(0.35f, dampGain, 4);
            Assert.Equal(0f, outageGain, 4);

            T3PLLa38ElectricsMath.ComputeFaultNoiseLevels(true, 1f, 0.30f, 0, false, out float brush, out float overheat);
            Assert.True(brush > 0.02f);
            Assert.True(overheat > 0.004f);

            float s = 0.9f;
            T3PLLa38ElectricsMath.StepScreenGridHumidity(1f, true, false, false, false, ref s);
            Assert.Equal(0.35f, s, 4);

            T3PLLa38ElectricsMath.StepScreenGridHumidity(1f, false, false, false, true, ref s);
            Assert.Equal(1f, s, 4);
        }

        [Fact]
        public void ShockDamageAndThermalOverheat_BreakTubesAndLoosenGround()
        {
            int nextTubes;
            bool nextGround;
            T3PLLa38ElectricsMath.EvaluateShockDamage(0.18f, 0, true, 2, out nextTubes, out nextGround);
            Assert.False(nextGround);
            Assert.Equal(0, nextTubes);

            T3PLLa38ElectricsMath.EvaluateShockDamage(0.35f, 0, true, 2, out nextTubes, out nextGround);
            Assert.Equal(T3TubeCondition.BurnedOut, T3PLLa38ControlMath.GetTubeCondition(nextTubes, 2));

            // Next heavy shock picks the next working slot instead of overwriting slot 2.
            int brokenTubes;
            T3PLLa38ElectricsMath.EvaluateShockDamage(0.60f, nextTubes, false, 2, out brokenTubes, out nextGround);
            Assert.Equal(T3TubeCondition.Broken, T3PLLa38ControlMath.GetTubeCondition(brokenTubes, 3));

            float accum = 0f;
            int thermalTubes = 0;
            Assert.True(T3PLLa38ElectricsMath.StepTubeThermalWear(0.25f, true, 90f, 1f, ref accum, ref thermalTubes, 4));
            Assert.Equal(T3TubeCondition.BurnedOut, T3PLLa38ControlMath.GetTubeCondition(thermalTubes, 4));
        }

        [Fact]
        public void TubeServiceAction_EnforcesPowerOffAndSpareParts()
        {
            Assert.Equal(T3TubeServiceResult.AlreadyWorking,
                T3PLLa38ElectricsMath.EvaluateTubeServiceAction(false, T3TubeCondition.Working, false, true));
            Assert.Equal(T3TubeServiceResult.NeedPowerOff,
                T3PLLa38ElectricsMath.EvaluateTubeServiceAction(true, T3TubeCondition.Broken, true, true));
            Assert.Equal(T3TubeServiceResult.NeedSpareParts,
                T3PLLa38ElectricsMath.EvaluateTubeServiceAction(false, T3TubeCondition.Broken, false, false));
            Assert.Equal(T3TubeServiceResult.Replaced,
                T3PLLa38ElectricsMath.EvaluateTubeServiceAction(false, T3TubeCondition.Broken, false, true));
            Assert.Equal(T3TubeServiceResult.Replaced,
                T3PLLa38ElectricsMath.EvaluateTubeServiceAction(false, T3TubeCondition.BurnedOut, true, false));
            Assert.Contains("AUS", T3PLLa38ElectricsMath.FormatTubeTooltipHint(
                T3TubeCondition.Broken, true, false, T3TubeServiceResult.AlreadyWorking, "Russian"));
        }

        [Fact]
        public void StartupSurgeBurnout_TriggersOnlyOnColdOvervoltedPowerOn()
        {
            int tubes = 0;
            // Normal trimmer -> safe cold start
            Assert.False(T3PLLa38ElectricsMath.TryApplyStartupSurgeBurnout(true, 0f, 0f, 1f, 2, ref tubes));
            Assert.Equal(0, tubes);

            // Already warm -> no cold inrush surge
            Assert.False(T3PLLa38ElectricsMath.TryApplyStartupSurgeBurnout(true, 0.8f, 90f, 1f, 2, ref tubes));
            Assert.Equal(0, tubes);

            // Cold start with H-Trimmer redlined (+90 deg, 4.60V) -> burns out one working slot
            Assert.True(T3PLLa38ElectricsMath.TryApplyStartupSurgeBurnout(true, 0f, 90f, 1f, 2, ref tubes));
            Assert.Equal(T3TubeCondition.BurnedOut, T3PLLa38ControlMath.GetTubeCondition(tubes, 2));
        }

        [Fact]
        public void ReceiverTexts_GermanCoverEveryControlAndDifferFromEnglish()
        {
            foreach (T3ControlKind kind in Enum.GetValues(typeof(T3ControlKind)))
            {
                Assert.Equal(
                    T3PLLa38ControlMath.GetControlLabel(kind, "English").Length > 0,
                    T3PLLa38ControlMath.GetControlLabel(kind, "German").Length > 0);
            }
            foreach (T3BatteryServiceResult result in Enum.GetValues(typeof(T3BatteryServiceResult)))
            {
                string english = T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(result, "English");
                if (english.Length > 0)
                    Assert.NotEqual(english, T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(result, "German"));
            }
            Assert.Equal("Röhre II: durchgebrannt", T3PLLa38ControlMath.FormatTubeCondition(1, T3TubeCondition.BurnedOut, "German"));
            Assert.Equal(
                "Peilrahmen — SP: 042.5° | Kurs: 287.0° | rwP: 329.5° (Kreisel aus)",
                T3PLLa38DfMath.FormatLoopReadout(42.5f, 287.0f, "German", T3HeadingSource.GyroDisabled));
            Assert.StartsWith(
                "T3PLLä38 (Heizung): 4.0 V / 4.0 V (EIN)\nEntladung: -",
                T3PLLa38ElectricsMath.FormatBatteryTooltipSection(1f, 1f, true, "German"));
            Assert.StartsWith("Peillinien gelöscht: 2", RadioBearingLopPlot.FormatClearedFeedback(2, "German"));
        }
    }
}
