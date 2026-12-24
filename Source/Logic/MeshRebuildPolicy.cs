using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Shared rebuild thresholds for the procedural sky meshes: how old the
    /// light, the horizon cut or the choice of bodies may get. Their places do
    /// not depend on it (SkyTurn). Pure mesh math.
    /// </summary>
    public static class MeshRebuildPolicy
    {
        public const float MaxCameraRotationDeg = 5f;
        public const double MaxLstDriftDeg = RebuildDrift.MaxLstDriftDeg;
        public const float MaxLatitudeDriftDeg = RebuildDrift.MaxLatitudeDriftDeg;

        /// <summary>Minimum realtime interval between full mesh rebuilds (P7):
        /// at ×32 the 0.1° LST threshold alone fires ~1.3×/s per mesh.</summary>
        public const float MinRebuildIntervalSeconds = RebuildDrift.MinRebuildIntervalSeconds;

        /// <summary>True when enough realtime passed since the last rebuild
        /// (the throttling half of the policy; trip conditions are separate).</summary>
        public static bool RebuildIntervalElapsed(float lastRebuildRealtime, float nowRealtime)
        {
            return RebuildDrift.RebuildIntervalElapsed(lastRebuildRealtime, nowRealtime);
        }

        /// <summary>Signed angular difference wrapped into [−180, 180]: the
        /// 359.9° → 0.1° wrap must not read as a 359.8° jump (P7).</summary>
        public static double AngularDifferenceDeg(double a, double b)
        {
            return RebuildDrift.AngularDifferenceDeg(a, b);
        }

        /// <summary>View direction or LST/latitude drift, for a set of bodies
        /// chosen by the view (the Sternspreiz streaks).</summary>
        public static bool NeedsRebuild(Quaternion camRot, Quaternion lastCamRot,
            double lstDeg, double lastLstDeg, float lat, float lastLat)
        {
            return Quaternion.Angle(camRot, lastCamRot) > MaxCameraRotationDeg
                || RebuildDrift.LstLatDrifted(lstDeg, lastLstDeg, lat, lastLat);
        }
    }
}
