using UBOAT.Game.Scene.Entities;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    public sealed partial class T3PLLa38Rig
    {
        private void TryPushFullStateToSonne()
        {
            if (!RadioPowerBus.IsActiveOwner(this))
                return;

            SonneController sonne = SonneController.Instance;
            if (sonne == null)
                return;

            sonneInitialSyncDone = true;
            PushTuningToSonne(sonne);
            sonne.SetVolumeSpinnerAngle(T3PLLa38ControlMath.SymmetricDegToSpinnerAngle(volumeDeg, T3PLLa38ControlMath.VolumeMaxDeg));
            sonne.SetFeedbackSpinnerAngle(T3PLLa38ControlMath.SymmetricDegToSpinnerAngle(feedbackDeg, T3PLLa38ControlMath.FeedbackMaxDeg));
            PublishDfState(sonne);
        }

        private float ResolvePhysicalHullHeadingDeg()
        {
            PlayerShip ship = ResolveCurrentPlayerShip();
            if (ship != null)
                return T3PLLa38DfMath.Normalize360(ship.transform.eulerAngles.y);
            return compassRig != null ? compassRig.CurrentHeadingDeg : 0f;
        }

        private float ResolveIndicatedGyroHeadingDeg()
        {
            if (compassRig != null)
                return compassRig.CurrentHeadingDeg;
            PlayerShip ship = ResolveCurrentPlayerShip();
            return ship != null ? T3PLLa38DfMath.Normalize360(ship.transform.eulerAngles.y) : 0f;
        }

        private void SetLoopRelativeDeg(float targetDeg)
        {
            loopRelativeDeg = T3PLLa38DfMath.Normalize360(targetDeg);
            compassRig.OrNull()?.SetLoopAngle(loopRelativeDeg);
            exteriorAntenna.Sync(ResolveCurrentPlayerShip(), loopRelativeDeg);
            PushDfStateToSonne();
        }

        private void SyncHeadingAndDfIfChanged()
        {
            float heading = ResolvePhysicalHullHeadingDeg();
            bool headingChanged = float.IsNaN(lastSyncedHeadingDeg)
                || Mathf.Abs(Mathf.DeltaAngle(lastSyncedHeadingDeg, heading)) > 0.1f;
            if (headingChanged)
                exteriorAntenna.Sync(ResolveCurrentPlayerShip(), loopRelativeDeg);

            float loss = ResolveLoopLoss01();
            bool lossChanged = float.IsNaN(lastSyncedLoopLoss01)
                || Mathf.Abs(lastSyncedLoopLoss01 - loss) >= 0.002f
                || ((loss == 0f || loss == 1f) && lastSyncedLoopLoss01 != loss);
            if (headingChanged || lossChanged)
                PushDfStateToSonne();
        }

        private void PushDfStateToSonne()
        {
            if (!RadioPowerBus.IsActiveOwner(this))
                return;
            SonneController sonne = SonneController.Instance;
            if (sonne != null)
                PublishDfState(sonne);
        }

        private void PublishDfState(SonneController sonne)
        {
            T3PLLa38DfSnapshot state = CurrentDfSnapshot;
            lastSyncedHeadingDeg = state.ShipCourseDeg;
            lastSyncedLoopLoss01 = state.LoopSubmergenceLoss01;
            sonne.SetDfState(state);
        }

        private float ResolveLoopLoss01()
        {
            return sampledShip.IsNotNull()
                ? 1f - T3PLLa38DfMath.ComputeLoopDepthGainFactor(
                    exteriorAntenna.IsLoopStowed, sampledShip.DeckDepth, bandIndex)
                : 0f;
        }

        private void PushTuningToSonne(SonneController sonne)
        {
            if (sonne == null || !RadioPowerBus.IsActiveOwner(this))
                return;

            float panelAngle = T3PLLa38ControlMath.DialDegToCursorPanelAngle(dialBlenderDeg);
            float freqKHz = DialConfig.AngleToFrequency(panelAngle + Constants.CursorOffsetDeg, bandIndex);
            sonne.OnFrequencyChanged(freqKHz, bandIndex);
        }

        internal void SetCursorPanelAngleForProbe(float panelAngle)
        {
            SetDialFrom3D(T3PLLa38ControlMath.CursorPanelAngleToDialDeg(panelAngle));
        }

        internal void SetBandForProbe(int index)
        {
            SetBandFrom3D(index);
        }

        internal void SetPowerForProbe(bool on)
        {
            SetPowerFrom3D(on, false);
        }

        internal void ProbeTriggerTubeShatter(int slot, bool powered)
        {
            int idx = T3PLLa38ControlMath.ClampInt(slot, 0, 5);
            tubeConditions = T3PLLa38ControlMath.SetTubeCondition(tubeConditions, idx, T3TubeCondition.Broken);
            tubeAnimator.TriggerShatter(idx, powered);
            UpdateLighting(0f);
            audioFx?.Play(T3MechanicalSoundKind.TubeShatter);
        }

        internal void ProbeTriggerTubeBurnout(int slot, bool powered)
        {
            int idx = T3PLLa38ControlMath.ClampInt(slot, 0, 5);
            tubeConditions = T3PLLa38ControlMath.SetTubeCondition(tubeConditions, idx, T3TubeCondition.BurnedOut);
            tubeAnimator.TriggerBurnout(idx, powered);
            UpdateLighting(0f);
            audioFx?.Play(T3MechanicalSoundKind.TubeBurnout);
        }

        internal void ProbeTriggerTubeSwap(int slot)
        {
            int idx = T3PLLa38ControlMath.ClampInt(slot, 0, 5);
            T3TubeCondition prev = T3PLLa38ControlMath.GetTubeCondition(tubeConditions, idx);
            if (prev == T3TubeCondition.Working)
                prev = T3TubeCondition.Broken;
            tubeConditions = T3PLLa38ControlMath.SetTubeCondition(tubeConditions, idx, T3TubeCondition.Working);
            tubeAnimator.TriggerSwap(idx, prev);
            UpdateLighting(0f);
            audioFx?.Play(T3MechanicalSoundKind.BindingPost);
        }

        internal void ProbeStepTubeAnim(float dt)
        {
            UpdateLighting(dt);
        }

        private void SetPowerFrom3D(bool on, bool allowStartupSurge)
        {
            powerOn = on;
            int beforeSurge = tubeConditions;
            bool surged = allowStartupSurge && on && !equipmentOutage
                && T3PLLa38ElectricsMath.TryApplyStartupSurgeBurnout(
                    true, warmup01, hTrimmerDeg, heaterBattery01, UnityEngine.Random.Range(0, 6), ref tubeConditions);
            ApplyBlenderZ("Ctrl_Power_Aus_Ein", T3PLLa38ControlMath.ComputePowerSwitchBlenderDeg(powerOn));
            SyncElectricsToBus();
            TryPushFullStateToSonne();
            if (surged)
            {
                TriggerFaultAnimations(beforeSurge, tubeConditions, true);
                UpdateVoltmeterNeedle();
                UpdateLighting();
                audioFx?.Play(T3MechanicalSoundKind.TubeBurnout);
            }
        }

        private void SetBandFrom3D(int index)
        {
            bandIndex = T3PLLa38ControlMath.ClampInt(index, 0, DialConfig.Bands.Length - 1);
            ApplyBandTransform();
            PushTuningToSonne(SonneController.Instance);
            PushDfStateToSonne();
        }

        private void SetDialFrom3D(float targetDialDeg)
        {
            dialBlenderDeg = T3PLLa38ControlMath.Clamp(targetDialDeg, -T3PLLa38ControlMath.DialHalfSpanDeg, T3PLLa38ControlMath.DialHalfSpanDeg);
            ApplyDialTransform();
            PushTuningToSonne(SonneController.Instance);
        }

        private void SetVolumeDeg(float targetDeg, bool pushToMod)
        {
            volumeDeg = T3PLLa38ControlMath.Clamp(targetDeg, -T3PLLa38ControlMath.VolumeMaxDeg, T3PLLa38ControlMath.VolumeMaxDeg);
            ApplyBlenderY("Ctrl_Lautstaerke", volumeDeg);
            if (pushToMod && SonneController.Instance != null)
                SonneController.Instance.SetVolumeSpinnerAngle(T3PLLa38ControlMath.SymmetricDegToSpinnerAngle(volumeDeg, T3PLLa38ControlMath.VolumeMaxDeg));
        }

        private void SetFeedbackDeg(float targetDeg, bool pushToMod)
        {
            feedbackDeg = T3PLLa38ControlMath.Clamp(targetDeg, -T3PLLa38ControlMath.FeedbackMaxDeg, T3PLLa38ControlMath.FeedbackMaxDeg);
            ApplyBlenderY("Ctrl_Rueckkopplung", feedbackDeg);
            if (pushToMod && SonneController.Instance != null)
                SonneController.Instance.SetFeedbackSpinnerAngle(T3PLLa38ControlMath.SymmetricDegToSpinnerAngle(feedbackDeg, T3PLLa38ControlMath.FeedbackMaxDeg));
        }
    }
}
