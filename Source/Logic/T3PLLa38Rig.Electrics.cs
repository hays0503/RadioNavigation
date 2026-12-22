using System;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Sandbox;
using UBOAT.Game.Scene.Effects;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Items;
using UBOAT.Game.Scene.Utilities;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    public sealed partial class T3PLLa38Rig
    {
        internal bool IsSeiteMissingTopAntenna
        {
            get { return seiteMode && !coverAntennaOpen; }
        }

        internal string FormatReadout(T3ControlKind kind, string language)
        {
            int tube = T3PLLa38ControlMath.GetTubeIndex(kind);
            if (tube >= 0)
            {
                T3TubeCondition cond = T3PLLa38ControlMath.GetTubeCondition(tubeConditions, tube);
                string baseText = T3PLLa38ControlMath.FormatTubeCondition(tube, cond, language);
                bool showFeedback = tubeFeedbackTimer > 0f && tubeFeedbackSlot == tube;
                string hint = T3PLLa38ElectricsMath.FormatTubeTooltipHint(
                    cond, powerOn, showFeedback, tubeFeedbackResult, language);
                return baseText + hint;
            }

            if (kind == T3ControlKind.LoopAzimuth)
            {
                T3HeadingSource src = compassRig.IsNotNull() ? compassRig.HeadingSource : T3HeadingSource.HullFallback;
                bool ru = string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
                return T3PLLa38DfMath.FormatLoopReadout(loopRelativeDeg, ResolveIndicatedGyroHeadingDeg(), language, src)
                    + (ru ? " [P: на карту]" : " [P: plot]");
            }
            string title = T3PLLa38ControlMath.GetControlLabel(kind, language);
            string detail = FormatControlValue(kind, language);
            return string.IsNullOrEmpty(detail) ? title : title + ": " + detail;
        }

        private string FormatControlValue(T3ControlKind kind, string language)
        {
            string tuning = FormatTuningOrLevelValue(kind);
            return tuning != null ? tuning : FormatSwitchOrDoorValue(kind, language);
        }

        private string FormatTuningOrLevelValue(T3ControlKind kind)
        {
            if (kind == T3ControlKind.DialCursor || kind == T3ControlKind.TuningCrank)
            {
                float panelAngle = T3PLLa38ControlMath.DialDegToCursorPanelAngle(dialBlenderDeg);
                float freq = DialConfig.AngleToFrequency(panelAngle + Constants.CursorOffsetDeg, bandIndex);
                return DialConfig.FormatFrequency(freq, bandIndex);
            }
            if (kind == T3ControlKind.Volume)
            {
                float volUnit = (volumeDeg / T3PLLa38ControlMath.VolumeMaxDeg + 1f) * 0.5f;
                return Mathf.RoundToInt(Mathf.Clamp01(volUnit) * 100f) + "%";
            }
            if (kind == T3ControlKind.Feedback)
            {
                float fbUnit = (feedbackDeg / T3PLLa38ControlMath.FeedbackMaxDeg + 1f) * 0.5f;
                return Mathf.RoundToInt(Mathf.Clamp01(fbUnit) * 100f) + "%";
            }
            if (kind == T3ControlKind.ReglerPeilen)
            {
                int deg = Mathf.RoundToInt(reglerPeilenDeg);
                return (deg > 0 ? "+" : string.Empty) + deg + "°";
            }
            if (kind == T3ControlKind.ReglerSeite)
                return T3PLLa38ControlMath.ComputeReglerSeiteScale(reglerSeiteDeg) + " / 20";
            if (kind == T3ControlKind.HTrimmer)
                return T3PLLa38ElectricsMath.ComputeEffectiveHeaterVolts(powerOn, hTrimmerDeg, heaterBattery01).ToString("F2") + " V";
            return null;
        }

        private string FormatSwitchOrDoorValue(T3ControlKind kind, string language)
        {
            if (kind == T3ControlKind.PowerSwitch)
                return (powerOn ? "EIN" : "AUS") + FormatOutageSuffix(language);
            if (kind == T3ControlKind.BandSelector) return T3PLLa38ControlMath.BandRoman[T3PLLa38ControlMath.ClampInt(bandIndex, 0, DialConfig.Bands.Length - 1)];
            if (kind == T3ControlKind.BattRohrenSwitch)
                return FormatBattTestValue(language);
            if (kind == T3ControlKind.RundEmpfang) return rundEmpfangOn ? "Rundempfang" : "Peilen";
            if (kind == T3ControlKind.SeitePeilen)
                return T3PLLa38ControlMath.FormatSeitePeilenState(seiteMode, coverAntennaOpen, language);
            if (kind == T3ControlKind.GroundPost)
                return T3PLLa38ControlMath.FormatGroundState(groundConnected, language);
            if (kind == T3ControlKind.LidFront)
                return T3PLLa38ControlMath.FormatFrontLidState(lidAttached, lidOpen, language);
            if (kind == T3ControlKind.DoorTubes)
                return T3PLLa38ControlMath.FormatOpenState(doorTubesOpen, language);
            if (kind == T3ControlKind.CapBattery)
                return FormatCapBatteryState(language);
            if (kind == T3ControlKind.CoverTopAntenna)
                return T3PLLa38ControlMath.FormatOpenState(coverAntennaOpen, language);
            return string.Empty;
        }

        private string FormatOutageSuffix(string language)
        {
            return T3PLLa38ElectricsMath.FormatOutageStatusSuffix(
                equipmentOutage, outageFlooded, outageFireOrEvac, outageRadioDamaged, language);
        }

        private string FormatBattTestValue(string language)
        {
            int idx = T3PLLa38ControlMath.ClampInt(battTestIndex, 0, T3PLLa38ControlMath.BattTestNames.Length - 1);
            string name = T3PLLa38ControlMath.BattTestNames[idx];
            if (idx == 1 && screenGridHealth01 < 0.95f)
                name += " (" + Mathf.RoundToInt(screenGridHealth01 * 100f) + "%)";
            return name + FormatOutageSuffix(language);
        }

        private string FormatCapBatteryState(string language)
        {
            string doorState = T3PLLa38ControlMath.FormatOpenState(capBatteryOpen, language);
            if (!capBatteryOpen)
                return doorState;

            float vH = T3PLLa38ElectricsMath.ComputeHeaterBatteryVolts(heaterBattery01);
            float vA = T3PLLa38ElectricsMath.ComputeAnodeBatteryVolts(anodeBattery01);
            string sPart = screenGridHealth01 < 0.95f
                ? " / S " + Mathf.RoundToInt(screenGridHealth01 * 100f) + "%"
                : string.Empty;
            string voltages = doorState + " (" + vH.ToString("F1") + "V / " + Mathf.RoundToInt(vA) + "V" + sPart + ")";
            if (capFeedbackTimer > 0f)
            {
                string note = T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(capFeedbackResult, language);
                if (!string.IsNullOrEmpty(note))
                    return voltages + " \u2014 " + note;
            }
            return voltages;
        }

        private static PlayerShip ResolveCurrentPlayerShip()
        {
            InjectionFramework framework = InjectionFramework.Instance;
            if (framework == null)
                return null;

            IPlayerShipProxy proxy = framework.GetInstance<IPlayerShipProxy>();
            return proxy != null ? proxy.CurrentShip : framework.GetInstance<PlayerShip>();
        }

        private static bool IsReplacementPart(Cargo cargo)
        {
            if (cargo == null)
                return false;
            return string.Equals(cargo.name, "Replacement Parts", StringComparison.Ordinal)
                || string.Equals(cargo.Name, "Replacement Parts", StringComparison.Ordinal);
        }

        private static bool HasShipReplacementPart(PlayerShip ship)
        {
            if (ship == null || ship.MainStorage == null)
                return false;

            Storage storage = ship.MainStorage;
            float total = 0f;
            for (int i = storage.SlotCount - 1; i >= 0; i--)
            {
                if (storage.GetItemAt(i) is Cargo cargo && IsReplacementPart(cargo))
                {
                    total += cargo.Count;
                    if (total >= 1f)
                        return true;
                }
            }
            return false;
        }

        private static bool TryConsumeShipReplacementPart(PlayerShip ship)
        {
            if (!HasShipReplacementPart(ship))
                return false;

            Storage storage = ship.MainStorage;
            float remaining = 1f;
            for (int i = storage.SlotCount - 1; i >= 0 && remaining > 0f; i--)
            {
                if (!(storage.GetItemAt(i) is Cargo cargo) || !IsReplacementPart(cargo) || cargo.Count <= 0f)
                    continue;
                float take = Math.Min(cargo.Count, remaining);
                cargo.Consume(take);
                remaining -= take;
            }
            return remaining <= 0.001f;
        }

        private void StepShipAndBatteries()
        {
            Sandbox currentSandbox = Sandbox.Instance;
            if (currentSandbox == null)
            {
                lastSandboxInstance = null;
                sampledShip = null;
                cachedInteriorLighting = null;
                hasLastGameTime = false;
                exteriorAntenna.Reset();
                SampleDockAndDieselState(null);
                return;
            }

            if (!ReferenceEquals(currentSandbox, lastSandboxInstance))
            {
                lastSandboxInstance = currentSandbox;
                sampledShip = null;
                cachedInteriorLighting = null;
                hasLastGameTime = false;
                SampleDockAndDieselState(null);
                shipPollTimer = 0f;
            }

            shipPollTimer -= Time.unscaledDeltaTime;
            if (shipPollTimer <= 0f)
            {
                shipPollTimer = 0.5f;
                SampleShipState();
            }

            DateTime nowUtc = GameTimeResolver.GetUtcNow();
            float dtHours = T3PLLa38ElectricsMath.ComputeElapsedGameHours(lastGameTimeUtc, nowUtc, hasLastGameTime);
            lastGameTimeUtc = nowUtc;
            hasLastGameTime = true;

            if (dtHours > 0f)
            {
                bool activePower = powerOn && !equipmentOutage;
                T3PLLa38ElectricsMath.StepBatteries(
                    dtHours, activePower, cachedInPortDocked, cachedDieselsRunning,
                    ref heaterBattery01, ref anodeBattery01);

                bool wetOrFlooded = cachedCompartment.IsNotNull() && cachedCompartment.WaterElevationAboveFloor > 0.05f;
                bool fireOrEvac = cachedCompartment.IsNotNull() && cachedCompartment.Evacuation;
                T3PLLa38ElectricsMath.StepScreenGridHumidity(
                    dtHours, wetOrFlooded, fireOrEvac, activePower, cachedInPortDocked, ref screenGridHealth01);

                int wearSlot = UnityEngine.Random.Range(0, 6);
                int beforeWear = tubeConditions;
                if (T3PLLa38ElectricsMath.StepTubeThermalWear(
                        dtHours, activePower, hTrimmerDeg, heaterBattery01,
                        ref tubeOverheatHours, ref tubeConditions, wearSlot))
                {
                    TriggerFaultAnimations(beforeWear, tubeConditions, activePower && warmup01 > 0.1f);
                    UpdateVoltmeterNeedle();
                    UpdateLighting();
                    audioFx?.Play(T3MechanicalSoundKind.TubeBurnout);
                }
            }
        }

        private void SampleShipState()
        {
            PlayerShip ship = ResolveCurrentPlayerShip();
            sampledShip = ship;
            if (ship == null)
            {
                UnsubscribeDamageEvents();
                exteriorAntenna.Reset();
                SampleDockAndDieselState(null);
                equipmentOutage = false;
                return;
            }

            SubscribeDamageEvents(ship);
            exteriorAntenna.Sync(ship, loopRelativeDeg);

            if (!cachedInteriorLighting.IsNotNull())
                cachedInteriorLighting = ResolveInteriorLighting(ship);

            SampleDockAndDieselState(ship);
            UpdateEquipmentOutage(ship);
        }

        private void SubscribeDamageEvents(PlayerShip ship)
        {
            if (!ReferenceEquals(subscribedShip, ship))
            {
                UnsubscribeDamageEvents();
                subscribedShip = ship;
                ship.Damaged += OnShipDamaged;
            }

            PlayerShipRadio radio = ship.Radio;
            if (!ReferenceEquals(subscribedRadio, radio))
            {
                if (subscribedRadio != null)
                    subscribedRadio.Damaged -= OnRadioEquipmentDamaged;
                subscribedRadio = radio;
                if (subscribedRadio != null)
                {
                    subscribedRadio.Damaged += OnRadioEquipmentDamaged;
                    if (!cachedCompartment.IsNotNull())
                        cachedCompartment = subscribedRadio.GetComponentInParent<Compartment>();
                }
            }

            if (!ReferenceEquals(subscribedCompartment, cachedCompartment))
            {
                if (subscribedCompartment != null)
                    subscribedCompartment.EvacuationChanged -= OnCompartmentEvacuationChanged;
                subscribedCompartment = cachedCompartment;
                if (subscribedCompartment != null)
                    subscribedCompartment.EvacuationChanged += OnCompartmentEvacuationChanged;
            }
        }

        private void UnsubscribeDamageEvents()
        {
            if (subscribedShip != null)
            {
                subscribedShip.Damaged -= OnShipDamaged;
                subscribedShip = null;
            }
            if (subscribedRadio != null)
            {
                subscribedRadio.Damaged -= OnRadioEquipmentDamaged;
                subscribedRadio = null;
            }
            if (subscribedCompartment != null)
            {
                subscribedCompartment.EvacuationChanged -= OnCompartmentEvacuationChanged;
                subscribedCompartment = null;
            }
        }

        private void OnCompartmentEvacuationChanged(Compartment compartment)
        {
            UpdateEquipmentOutage(sampledShip);
            SyncElectricsToBus();
            UpdateVoltmeterNeedle();
            UpdateLighting();
        }

        private void OnShipDamaged(DamageEvent e)
        {
            if (e == null || e.DamageType == DamageType.Collision || e.Radius <= 12.5f || e.Damage <= 0f)
                return;
            if (Time.unscaledTime - lastShockTime < 1.5f)
                return;
            lastShockTime = Time.unscaledTime;

            float severity = Mathf.Clamp(e.Damage * 0.02f, 0.14f, 0.65f);
            ApplyShockFault(severity);
        }

        private void OnRadioEquipmentDamaged(EquipmentDamageEvent e)
        {
            if (e.Damage <= 0f)
                return;
            if (Time.unscaledTime - lastShockTime < 0.75f)
                return;
            lastShockTime = Time.unscaledTime;

            float severity = Mathf.Clamp01(e.Damage);
            ApplyShockFault(severity);
        }

        private void ApplyShockFault(float severity)
        {
            int nextTubes;
            bool nextGround;
            T3PLLa38ElectricsMath.EvaluateShockDamage(
                severity, tubeConditions, groundConnected, UnityEngine.Random.Range(0, 6),
                out nextTubes, out nextGround);
            if (nextTubes == tubeConditions && nextGround == groundConnected)
                return;

            int beforeTubes = tubeConditions;
            bool tubeDamaged = nextTubes != tubeConditions;
            bool newlyBroken = HasNewlyBrokenTube(tubeConditions, nextTubes);
            tubeConditions = nextTubes;
            groundConnected = nextGround;
            TriggerFaultAnimations(beforeTubes, tubeConditions, powerOn && !equipmentOutage && warmup01 > 0.1f);
            UpdatePostErdeVisual();
            SyncElectricsToBus();
            UpdateVoltmeterNeedle();
            UpdateLighting();
            if (newlyBroken)
                audioFx?.Play(T3MechanicalSoundKind.TubeShatter);
            else if (tubeDamaged)
                audioFx?.Play(T3MechanicalSoundKind.TubeBurnout);
        }

        private void TriggerFaultAnimations(int before, int after, bool wasPowered)
        {
            for (int i = 0; i < 6; i++)
            {
                T3TubeCondition prev = T3PLLa38ControlMath.GetTubeCondition(before, i);
                T3TubeCondition next = T3PLLa38ControlMath.GetTubeCondition(after, i);
                if (prev == next)
                    continue;
                if (next == T3TubeCondition.Broken)
                    tubeAnimator.TriggerShatter(i, wasPowered);
                else if (next == T3TubeCondition.BurnedOut)
                    tubeAnimator.TriggerBurnout(i, wasPowered);
            }
        }

        private static bool HasNewlyBrokenTube(int before, int after)
        {
            for (int i = 0; i < 6; i++)
            {
                if (T3PLLa38ControlMath.GetTubeCondition(before, i) != T3TubeCondition.Broken
                    && T3PLLa38ControlMath.GetTubeCondition(after, i) == T3TubeCondition.Broken)
                {
                    return true;
                }
            }
            return false;
        }

        private void UpdateEquipmentOutage(PlayerShip ship)
        {
            outageFlooded = cachedCompartment.IsNotNull() && cachedCompartment.WaterElevationAboveFloor >= 0.35f;
            outageRadioDamaged = subscribedRadio.IsNotNull() && subscribedRadio.HasDisableFlag(DeviceDisableFlag.Damage);
            outageFireOrEvac = cachedCompartment.IsNotNull() && cachedCompartment.Evacuation && ship != null && !cachedInPortDocked;
            equipmentOutage = outageFlooded || outageRadioDamaged || outageFireOrEvac;
        }

        private void SampleDockAndDieselState(PlayerShip ship)
        {
            if (ship == null)
            {
                T3PLLa38ElectricsMath.ResolveDockAndDieselFlags(
                    false, false, false, false, false, 0, false,
                    out cachedInPortDocked, out cachedDieselsRunning);
                return;
            }

            PlayerShipEngine diesel = ship.DieselEngine;
            bool hasDiesel = diesel != null;
            T3PLLa38ElectricsMath.ResolveDockAndDieselFlags(
                true,
                ship.Docked,
                hasDiesel,
                hasDiesel && ship.ActiveEngine == diesel,
                hasDiesel && diesel.enabled,
                hasDiesel ? diesel.GearIndex : 0,
                hasDiesel && diesel.LoadBatteryStationary,
                out cachedInPortDocked,
                out cachedDieselsRunning);
        }

        private static PlayerShipInteriorLighting ResolveInteriorLighting(PlayerShip ship)
        {
            InjectionFramework framework = InjectionFramework.Instance;
            PlayerShipInteriorLighting lighting = framework?.GetInstance<PlayerShipInteriorLighting>();
            if (lighting.IsNotNull())
                return lighting;
            if (!ship.IsNotNull() || !ship.Interior.IsNotNull())
                return null;
            return ship.Interior.GetComponent<PlayerShipInteriorLighting>();
        }

        private void SyncElectricsToBus()
        {
            bool activePower = powerOn && !equipmentOutage;
            float tubeGain = T3PLLa38ElectricsMath.ComputeEffectiveTubeAudioGain(
                activePower, warmup01, hTrimmerDeg, heaterBattery01, anodeBattery01,
                screenGridHealth01, tubeConditions, equipmentOutage);
            T3PowerNoiseProfile noise = T3PLLa38ElectricsMath.ComputePowerNoise(
                activePower, warmup01, hTrimmerDeg, heaterBattery01,
                groundConnected, cachedInPortDocked, cachedDieselsRunning, bandIndex);

            float extraBrush, extraOverheat;
            T3PLLa38ElectricsMath.ComputeFaultNoiseLevels(
                activePower, warmup01, screenGridHealth01, tubeConditions, equipmentOutage,
                out extraBrush, out extraOverheat);

            RadioPowerBus.TryPublishOwnerState(
                this,
                activePower,
                groundConnected,
                tubeGain,
                noise.Hum50HzLevel,
                noise.UmformerLevel,
                noise.BrushNoiseLevel + extraBrush,
                noise.OverheatNoiseLevel + extraOverheat,
                heaterBattery01,
                anodeBattery01);
        }
    }
}
