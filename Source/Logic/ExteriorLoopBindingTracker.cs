using System;
using System.Collections.Generic;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pure state machine tracking exterior DF loop target identity, antenna list membership,
    /// periodic rescan cooldown when no rotatable node is initially present, and rotation restore.
    /// Zero UnityEngine dependency; offline-testable in RadioNavigation.Tests.
    /// </summary>
    internal sealed class ExteriorLoopBindingTracker<TNode> where TNode : class
    {
        private sealed class BoundNode
        {
            public TNode Node;
            public float BaseAngleDeg;
        }

        internal const float DefaultRescanIntervalSec = 5f;

        private readonly List<BoundNode> targets = new List<BoundNode>();
        private readonly List<object> lastKnownAntennas = new List<object>();
        private object boundShip;
        private object lastBoundDfDevice;
        private bool resolvedForShip;
        private float nextRescanTime;
        private float lastAppliedDeg = float.NaN;

        internal int TargetCount
        {
            get { return targets.Count; }
        }

        internal bool ShouldRebind(
            object ship,
            object dfDevice,
            IReadOnlyList<object> currentAntennas,
            Func<TNode, bool> isAlive,
            float unscaledTime)
        {
            if (ship == null)
                return false;
            if (!ReferenceEquals(ship, boundShip) || !resolvedForShip)
                return true;
            if (HasDeadTarget(isAlive))
                return true;
            if (!ReferenceEquals(dfDevice, lastBoundDfDevice))
                return true;
            if (HaveAntennasChanged(currentAntennas))
                return true;
            return targets.Count == 0 && unscaledTime >= nextRescanTime;
        }

        internal void BeginBind(
            object ship,
            object dfDevice,
            IReadOnlyList<object> currentAntennas,
            float unscaledTime,
            Func<TNode, bool> isAlive,
            Action<TNode, float> restoreBaseAngle)
        {
            Reset(isAlive, restoreBaseAngle);
            boundShip = ship;
            resolvedForShip = true;
            lastBoundDfDevice = dfDevice;
            nextRescanTime = unscaledTime + DefaultRescanIntervalSec;
            if (currentAntennas == null)
                return;

            for (int i = 0; i < currentAntennas.Count; i++)
                lastKnownAntennas.Add(currentAntennas[i]);
        }

        internal void AddTarget(TNode node, float baseAngleDeg)
        {
            if (node == null)
                return;
            targets.Add(new BoundNode { Node = node, BaseAngleDeg = baseAngleDeg });
        }

        internal TNode GetPrimaryTarget()
        {
            return targets.Count > 0 ? targets[0].Node : null;
        }

        internal void Reset(Func<TNode, bool> isAlive, Action<TNode, float> restoreBaseAngle)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                BoundNode entry = targets[i];
                if (isAlive == null || isAlive(entry.Node))
                    restoreBaseAngle?.Invoke(entry.Node, entry.BaseAngleDeg);
            }
            targets.Clear();
            lastKnownAntennas.Clear();
            boundShip = null;
            lastBoundDfDevice = null;
            resolvedForShip = false;
            nextRescanTime = 0f;
            lastAppliedDeg = float.NaN;
        }

        internal bool ApplyAngle(
            float loopRelativeDeg,
            Func<TNode, bool> isAlive,
            Action<TNode, float, float> applyNodeAngle)
        {
            float normalized = T3PLLa38DfMath.Normalize360(loopRelativeDeg);
            // Apply the exact slot heading even if the final visual step was tiny.
            if (lastAppliedDeg == normalized
                || (normalized != 0f && Math.Abs(DeltaAngleDeg(lastAppliedDeg, normalized)) <= 0.02f))
                return false;

            lastAppliedDeg = normalized;
            for (int i = 0; i < targets.Count; i++)
            {
                BoundNode entry = targets[i];
                if (isAlive == null || isAlive(entry.Node))
                    applyNodeAngle?.Invoke(entry.Node, entry.BaseAngleDeg, normalized);
            }
            return true;
        }

        private bool HasDeadTarget(Func<TNode, bool> isAlive)
        {
            if (isAlive == null)
                return false;
            for (int i = 0; i < targets.Count; i++)
            {
                if (!isAlive(targets[i].Node))
                    return true;
            }
            return false;
        }

        private bool HaveAntennasChanged(IReadOnlyList<object> currentAntennas)
        {
            int curCount = currentAntennas != null ? currentAntennas.Count : 0;
            if (curCount != lastKnownAntennas.Count)
                return true;
            for (int i = 0; i < curCount; i++)
            {
                if (!ReferenceEquals(currentAntennas[i], lastKnownAntennas[i]))
                    return true;
            }
            return false;
        }

        private static float DeltaAngleDeg(float a, float b)
        {
            float d = (b - a) % 360f;
            if (d >= 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }
    }
}
