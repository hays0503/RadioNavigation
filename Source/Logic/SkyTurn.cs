using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// The turn of the sky from one sidereal time and latitude to another, as a
    /// quaternion in Unity axes (x east, y up, z north). The sky turns about
    /// the pole at (0, sin lat, cos lat), and a change of latitude tips it
    /// about the east. Exact for every direction of AstroMath.RaDecToEnu, so a
    /// finished sky mesh can follow the sky without a rebuild. No Unity.
    /// </summary>
    public struct SkyTurn
    {
        public float X, Y, Z, W;

        public static SkyTurn Between(double fromLstDeg, double fromLatDeg,
            double toLstDeg, double toLatDeg)
        {
            const double halfDegree = Math.PI / 360.0;
            double hour = (toLstDeg - fromLstDeg) * halfDegree;
            double tip = (fromLatDeg - toLatDeg) * halfDegree;
            double middleLat = (fromLatDeg + toLatDeg) * halfDegree;

            // The two rotations multiplied out. Sidereal time stepping from 360
            // to 0 only flips the sign of all four, which is the same turn.
            SkyTurn turn;
            turn.X = (float)(Math.Sin(tip) * Math.Cos(hour));
            turn.Y = (float)(Math.Sin(hour) * Math.Sin(middleLat));
            turn.Z = (float)(Math.Sin(hour) * Math.Cos(middleLat));
            turn.W = (float)(Math.Cos(tip) * Math.Cos(hour));
            return turn;
        }
    }
}
