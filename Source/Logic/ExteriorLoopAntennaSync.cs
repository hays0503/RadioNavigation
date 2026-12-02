using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Items;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Synchronizes rotatable exterior DF loop antenna transform(s) on the player submarine
    /// with the interior Funkpeil handwheel angle (LoopRelativeDeg), handling antenna swaps and cooldown rescans.
    /// </summary>
    internal sealed class ExteriorLoopAntennaSync
    {
        private sealed class BoundTransform
        {
            public readonly Transform Node;
            public readonly Quaternion BaseLocalRotation;

            public BoundTransform(Transform node)
            {
                Node = node;
                BaseLocalRotation = node.localRotation;
            }
        }

        private readonly ExteriorLoopBindingTracker<BoundTransform> tracker = new ExteriorLoopBindingTracker<BoundTransform>();
        private readonly List<object> antennaBuffer = new List<object>();
        private readonly List<ExteriorLoopCandidateInfo> candidateInfos = new List<ExteriorLoopCandidateInfo>();
        private readonly List<Transform> candidateTransforms = new List<Transform>();
        private static readonly Func<BoundTransform, bool> TargetIsAlive = IsTargetAlive;
        private static readonly Action<BoundTransform, float, float> RotateTarget = ApplyTargetRotation;
        private ExteriorLoopVisual visual;
        private Antenna fallbackLoopAntenna;
        private const string StockLoopName = "Funkpeilrahmen Antenna";

        internal int TargetCount
        {
            get { return tracker.TargetCount; }
        }

        internal bool IsLoopStowed
        {
            get
            {
                if (visual != null)
                    return visual.IsStowed;
                return fallbackLoopAntenna.IsNotNull()
                    && fallbackLoopAntenna.Hidden;
            }
        }

        internal void Sync(PlayerShip ship, float loopRelativeDeg)
        {
            if (ship == null)
            {
                Reset();
                return;
            }

            PopulateAntennaBuffer(ship, antennaBuffer);
            RadioDirectionFinder dfDevice = ship.GetEquipment<RadioDirectionFinder>();
            if (tracker.ShouldRebind(ship, dfDevice, antennaBuffer, IsTargetAlive, Time.unscaledTime))
                BindShip(ship, dfDevice, antennaBuffer);

            ApplyAngle(loopRelativeDeg, 0f);
            visual?.SyncVisibility();
        }

        internal void SyncAnimatedVisual(float loopRelativeDeg, float deltaTimeSec)
        {
            if (visual != null)
            {
                ApplyAngle(loopRelativeDeg, deltaTimeSec);
                visual.FinishAlignment();
                visual.SyncVisibility();
            }
        }

        private void ApplyAngle(float loopRelativeDeg, float deltaTimeSec)
        {
            float angle = visual != null ? visual.ResolveAngle(loopRelativeDeg, deltaTimeSec) : loopRelativeDeg;
            tracker.ApplyAngle(angle, TargetIsAlive, RotateTarget);
        }

        internal void Reset()
        {
            ReleaseVisual();
            tracker.Reset(IsTargetAlive, RestoreTargetRotation);
        }

        private static void PopulateAntennaBuffer(PlayerShip ship, List<object> buffer)
        {
            buffer.Clear();
            PlayerShipRadio radio = ship.GetEquipment<PlayerShipRadio>();
            if (!radio.IsNotNull() || radio.Antennas == null)
                return;

            ReadOnlyCollection<Antenna> antennas = radio.Antennas;
            for (int i = 0; i < antennas.Count; i++)
                buffer.Add(antennas[i]);
        }

        private void BindShip(PlayerShip ship, RadioDirectionFinder dfDevice, List<object> currentAntennas)
        {
            ReleaseVisual();
            tracker.BeginBind(ship, dfDevice, currentAntennas, Time.unscaledTime, IsTargetAlive, RestoreTargetRotation);

            CollectDeviceTargets(ship, dfDevice);
            if (tracker.TargetCount == 0)
                CollectNamedExteriorCandidates(ship);
            if (visual == null && !fallbackLoopAntenna.IsNotNull())
                fallbackLoopAntenna = FindStockLoop(ship);

            BoundTransform primary = tracker.GetPrimaryTarget();
            if (primary != null)
            {
                Debug.Log("[RadioNav][DF] Synced exterior loop antenna target: " + primary.Node.name);
            }
            else if (WarnOnce.ShouldLog("ExteriorLoopAntennaSync.NoTarget"))
            {
                Debug.Log("[RadioNav][DF] No rotatable exterior DF loop transform found on hull; interior dial active.");
            }
        }

        private void TryBindIntegratedLoopVisual(PlayerShip ship)
        {
            // On Type VIIB the loop mesh shares the device root with the mount
            // animator, collider and use slot. Turn only a child renderer.
            fallbackLoopAntenna = FindStockLoop(ship);
            if (fallbackLoopAntenna == null)
                return;

            visual = ExteriorLoopVisual.TryCreate(fallbackLoopAntenna);
            if (visual != null)
                tracker.AddTarget(new BoundTransform(visual.Node), 0f);
        }

        private static Antenna FindStockLoop(PlayerShip ship)
        {
            Antenna[] antennas = ship.GetComponentsInChildren<Antenna>(true);
            foreach (Antenna antenna in antennas)
            {
                if (antenna.name == StockLoopName && IsExteriorTransform(ship, antenna.transform))
                    return antenna;
            }
            return null;
        }

        private void ReleaseVisual()
        {
            visual?.Release();
            visual = null;
            fallbackLoopAntenna = null;
        }

        private void CollectNamedExteriorCandidates(PlayerShip ship)
        {
            Transform bestNode = SelectBestTransform(
                ship, ship.GetComponentsInChildren<Transform>(true), null, 89);

            if (bestNode != null)
            {
                tracker.AddTarget(new BoundTransform(bestNode), 0f);
                fallbackLoopAntenna = bestNode.GetComponentInParent<Antenna>();
            }
            else
            {
                TryBindIntegratedLoopVisual(ship);
            }
        }

        private void CollectDeviceTargets(PlayerShip ship, RadioDirectionFinder dfDevice)
        {
            if (dfDevice != null && IsExteriorTransform(ship, dfDevice.transform))
            {
                AddBestChildOrSelf(ship, dfDevice.transform);
                if (tracker.TargetCount > 0)
                    return;
            }

            PlayerShipRadio radio = ship.GetEquipment<PlayerShipRadio>();
            if (!radio.IsNotNull() || radio.Antennas == null)
                return;

            ReadOnlyCollection<Antenna> antennas = radio.Antennas;
            for (int i = 0; i < antennas.Count; i++)
            {
                Antenna ant = antennas[i];
                if (ant == null || !IsExteriorTransform(ship, ant.transform))
                    continue;
                Transform loopChild = FindBestChild(ship, ant.transform, 89);
                if (loopChild != null)
                {
                    tracker.AddTarget(new BoundTransform(loopChild), 0f);
                    if (!fallbackLoopAntenna.IsNotNull())
                        fallbackLoopAntenna = ant;
                }
            }
        }

        private void AddBestChildOrSelf(PlayerShip ship, Transform root)
        {
            Transform bestChild = FindBestChild(ship, root, 19);
            if (bestChild != null)
            {
                tracker.AddTarget(new BoundTransform(bestChild), 0f);
                return;
            }
            bool hasOwnRenderer = root.GetComponent<Renderer>() != null;
            bool hasChildCandidates = root.childCount > 0;
            bool hasDeviceDescendant = HasDescendantDevice(root);
            if (T3PLLa38DfMath.IsSafeExteriorLoopTarget(
                root.name, false, false, true, hasOwnRenderer, hasChildCandidates, hasDeviceDescendant))
            {
                tracker.AddTarget(new BoundTransform(root), 0f);
            }
        }

        private Transform FindBestChild(PlayerShip ship, Transform root, int minScore)
        {
            return SelectBestTransform(
                ship, root.GetComponentsInChildren<Transform>(true), root, minScore);
        }

        private Transform SelectBestTransform(
            PlayerShip ship,
            Transform[] nodes,
            Transform excludeNode,
            int minScore)
        {
            candidateInfos.Clear();
            candidateTransforms.Clear();
            Transform interiorRoot = ship.Interior != null ? ship.Interior.transform : null;

            for (int i = 0; i < nodes.Length; i++)
            {
                Transform t = nodes[i];
                if (t == null || t == excludeNode)
                    continue;

                candidateTransforms.Add(t);
                candidateInfos.Add(new ExteriorLoopCandidateInfo
                {
                    Name = t.name,
                    UnderInterior = interiorRoot != null && t.IsChildOf(interiorRoot),
                    IsRootShip = t == ship.transform,
                    IsDeviceRoot = t.GetComponent<Device>() != null,
                    HasOwnRenderer = t.GetComponent<Renderer>() != null,
                    HasChildCandidates = t.childCount > 0,
                    HasDeviceDescendant = HasDescendantDevice(t),
                    HasChildRenderer = HasDescendantRenderer(t)
                });
            }

            int bestIdx = T3PLLa38DfMath.SelectBestExteriorLoopCandidateIndex(candidateInfos, minScore);
            return bestIdx >= 0 ? candidateTransforms[bestIdx] : null;
        }

        private static bool HasDescendantDevice(Transform node)
        {
            Device[] subDevices = node.GetComponentsInChildren<Device>(true);
            for (int i = 0; i < subDevices.Length; i++)
            {
                Device d = subDevices[i];
                if (d != null && d.transform != node)
                    return true;
            }
            return false;
        }

        private static bool HasDescendantRenderer(Transform node)
        {
            Renderer[] subRenderers = node.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < subRenderers.Length; i++)
            {
                Renderer r = subRenderers[i];
                if (r != null && r.transform != node)
                    return true;
            }
            return false;
        }

        private static bool IsExteriorTransform(PlayerShip ship, Transform node)
        {
            if (node == null || node == ship.transform)
                return false;
            Transform interiorRoot = ship.Interior != null ? ship.Interior.transform : null;
            return interiorRoot == null || !node.IsChildOf(interiorRoot);
        }

        private static bool IsTargetAlive(BoundTransform target)
        {
            Transform node = target?.Node;
            return node.IsNotNull();
        }

        private static void RestoreTargetRotation(BoundTransform target, float ignoredAngle)
        {
            target.Node.localRotation = target.BaseLocalRotation;
        }

        private static void ApplyTargetRotation(BoundTransform target, float ignoredBase, float normalizedDeg)
        {
            target.Node.localRotation = target.BaseLocalRotation * Quaternion.Euler(0f, normalizedDeg, 0f);
        }
    }
}
