using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>Rigid placement of one lamp part: p -> Rot(FoldAxis, FoldDeg) * p + (X, Y, Z), lamp source space.</summary>
    internal struct DeskLampPartPose
    {
        public float FoldDeg;
        public float X;
        public float Y;
        public float Z;
    }

    /// <summary>
    /// Scissor (pantograph) linkage of the stock wall lamp, measured from the navigation table mesh
    /// (lamp source space). The arm is a chain of parallelograms: links of family A turn by +fold
    /// about the common pin axis, family B by -fold, pins only translate, and the shade keeps its
    /// orientation. The wall end is held at an anchor on the scissor axis (a fraction of the way
    /// from the wall pins to the first cross pin) so folding neither pulls the wall stubs out of the
    /// wall nor pushes the first pins into it. The swivel turns the whole lamp about a line through
    /// that anchor parallel to the two wall pins.
    /// </summary>
    internal static class DeskLampLinkage
    {
        internal const int PartCount = 16;
        internal const int ShadePart = 0;
        internal const float ComponentToleranceM = 0.004f;
        /// <summary>Fold at which neighbouring links of the measured lamp start to touch.</summary>
        internal const float MaxFoldDeg = 30f;

        /// <summary>Common axis of all scissor pins (normal of the scissor plane).</summary>
        internal static readonly float[] FoldAxis = { -0.4688f, 0f, 0.8833f };

        /// <summary>Wall ends of the first link pair (upper on link L48, lower on link L46).</summary>
        internal static readonly float[] WallPinUpper = { -1.8770f, 1.1783f, 1.4159f };
        internal static readonly float[] WallPinLower = { -1.9118f, 1.0844f, 1.3974f };

        // Pin centres by pin number: 2 = shade hinge, 3..9 = scissor pins.
        private static readonly float[][] Pins =
        {
            null,
            null,
            new[] { -1.6761f, 1.0990f, 1.5225f },
            new[] { -1.8002f, 1.0227f, 1.4567f },
            new[] { -1.8644f, 1.1156f, 1.4226f },
            new[] { -1.7759f, 1.1314f, 1.4696f },
            new[] { -1.8156f, 1.1485f, 1.4485f },
            new[] { -1.8135f, 1.0866f, 1.4496f },
            new[] { -1.8599f, 1.0537f, 1.4250f },
            new[] { -1.7623f, 1.0680f, 1.4768f }
        };

        // Parts: shade, arm (rides pins 3 and 9), pins 3..9, then the link pairs by the pins they join.
        internal static readonly string[] PartNames =
        {
            "Shade", "Arm", "Pin3", "Pin4", "Pin5", "Pin6", "Pin7", "Pin8", "Pin9",
            "Link46", "Link48", "Link87", "Link67", "Link75", "Link73", "Link59"
        };

        private static readonly int[] PartFamily = { 0, 1, 0, 0, 0, 0, 0, 0, 0, 1, -1, 1, -1, 1, -1, -1 };
        private static readonly int[] PartPivot = { 2, 3, 3, 4, 5, 6, 7, 8, 9, 4, 4, 8, 6, 7, 7, 5 };

        /// <summary>
        /// Bounds centres of the 30 connected pieces of the lamp geometry and the part each belongs
        /// to (measured 2026-12-09 from the Type IXC "Command Station" mesh, submesh 0).
        /// </summary>
        internal static readonly float[][] ComponentCenters =
        {
            new[] { -1.6364f, 1.0372f, 1.5456f }, new[] { -1.7446f, 1.0586f, 1.4870f },
            new[] { -1.6761f, 1.0990f, 1.5225f }, new[] { -1.8002f, 1.0227f, 1.4567f },
            new[] { -1.8644f, 1.1156f, 1.4226f }, new[] { -1.7759f, 1.1314f, 1.4696f },
            new[] { -1.8156f, 1.1485f, 1.4485f }, new[] { -1.8135f, 1.0866f, 1.4496f },
            new[] { -1.8599f, 1.0537f, 1.4250f }, new[] { -1.7623f, 1.0680f, 1.4768f },
            new[] { -1.8114f, 1.0544f, 1.4614f }, new[] { -1.8023f, 1.0544f, 1.4444f },
            new[] { -1.8432f, 1.1326f, 1.4425f }, new[] { -1.8359f, 1.1326f, 1.4287f },
            new[] { -1.7735f, 1.0997f, 1.4817f }, new[] { -1.7648f, 1.0997f, 1.4652f },
            new[] { -1.7986f, 1.1083f, 1.4672f }, new[] { -1.7908f, 1.1083f, 1.4526f },
            new[] { -1.8187f, 1.1173f, 1.4577f }, new[] { -1.8099f, 1.1173f, 1.4413f },
            new[] { -1.8399f, 1.0703f, 1.4439f }, new[] { -1.8332f, 1.0703f, 1.4312f },
            new[] { -1.8663f, 1.0851f, 1.4319f }, new[] { -1.8578f, 1.0851f, 1.4159f },
            new[] { -1.6535f, 1.1015f, 1.5212f }, new[] { -1.6652f, 1.1015f, 1.5433f },
            new[] { -1.8709f, 1.1380f, 1.4272f }, new[] { -1.8646f, 1.1415f, 1.4138f },
            new[] { -1.8799f, 1.1055f, 1.4210f }, new[] { -1.8779f, 1.1029f, 1.4078f }
        };

        internal static readonly int[] ComponentPart =
        {
            0, 1, 0, 2, 3, 4, 5, 6, 7, 8,
            14, 14, 9, 9, 15, 15, 13, 13, 12, 12,
            11, 11, 10, 10, 0, 0, 10, 10, 9, 9
        };

        /// <summary>Index into <see cref="ComponentCenters"/> of the piece centred here, or -1.</summary>
        internal static int FindComponent(float x, float y, float z)
        {
            for (int i = 0; i < ComponentCenters.Length; i++)
            {
                float[] c = ComponentCenters[i];
                if (Math.Abs(c[0] - x) <= ComponentToleranceM && Math.Abs(c[1] - y) <= ComponentToleranceM
                    && Math.Abs(c[2] - z) <= ComponentToleranceM)
                    return i;
            }
            return -1;
        }

        /// <summary>Unit direction of the swivel line (lower wall pin minus upper wall pin).</summary>
        internal static float[] SwivelAxis()
        {
            return ToFloat(Normalize(Sub(ToDouble(WallPinLower), ToDouble(WallPinUpper))));
        }

        /// <summary>Anchor point at rest; folding keeps it fixed and the swivel turns about it.</summary>
        internal static float[] Anchor(float anchorLambda)
        {
            return ToFloat(AnchorAt(ToDouble(WallPinLower), ToDouble(Pins[4]), anchorLambda));
        }

        /// <summary>Midpoint of the two wall pins at rest (radio alignment pivot).</summary>
        internal static float[] WallMid()
        {
            return ToFloat(Scale(Add(ToDouble(WallPinUpper), ToDouble(WallPinLower)), 0.5));
        }

        /// <summary>Places every part for a fold angle (0 = stock pose); swivel not applied.</summary>
        internal static void Solve(float foldDeg, float anchorLambda, DeskLampPartPose[] poses)
        {
            double[] axis = Normalize(ToDouble(FoldAxis));
            double[][] q = SolvePins(axis, foldDeg);
            double[] lowerWall = Add(q[4], Rotate(Sub(ToDouble(WallPinLower), P(4)), axis, foldDeg));
            double[] shift = Sub(AnchorAt(ToDouble(WallPinLower), P(4), anchorLambda), AnchorAt(lowerWall, q[4], anchorLambda));
            for (int part = 0; part < PartCount; part++)
            {
                int pivot = PartPivot[part];
                float fold = PartFamily[part] * foldDeg;
                double[] t = Add(Sub(q[pivot], Rotate(P(pivot), axis, fold)), shift);
                poses[part] = new DeskLampPartPose { FoldDeg = fold, X = (float)t[0], Y = (float)t[1], Z = (float)t[2] };
            }
        }

        /// <summary>Pin positions after folding, chained from the fixed upper wall pin.</summary>
        internal static double[][] SolvePins(double[] axis, float foldDeg)
        {
            var q = new double[Pins.Length][];
            double[] upper = ToDouble(WallPinUpper);
            q[4] = Add(upper, Rotate(Sub(P(4), upper), axis, -foldDeg));
            q[6] = Add(q[4], Rotate(Sub(P(6), P(4)), axis, foldDeg));
            q[8] = Add(q[4], Rotate(Sub(P(8), P(4)), axis, -foldDeg));
            q[7] = Add(q[8], Rotate(Sub(P(7), P(8)), axis, foldDeg));
            q[5] = Add(q[7], Rotate(Sub(P(5), P(7)), axis, foldDeg));
            q[3] = Add(q[7], Rotate(Sub(P(3), P(7)), axis, -foldDeg));
            q[9] = Add(q[5], Rotate(Sub(P(9), P(5)), axis, -foldDeg));
            q[2] = Add(q[3], Rotate(Sub(P(2), P(3)), axis, foldDeg));
            return q;
        }

        private static double[] AnchorAt(double[] lowerWall, double[] crossPin, float anchorLambda)
        {
            double[] wallMid = Scale(Add(ToDouble(WallPinUpper), lowerWall), 0.5);
            return Add(wallMid, Scale(Sub(crossPin, wallMid), anchorLambda));
        }

        private static double[] P(int pin)
        {
            return ToDouble(Pins[pin]);
        }

        /// <summary>Rodrigues rotation of v about the unit axis by deg (same sense as Unity's AngleAxis).</summary>
        internal static double[] Rotate(double[] v, double[] axis, double deg)
        {
            double a = deg * Math.PI / 180.0;
            double c = Math.Cos(a), s = Math.Sin(a);
            double dot = axis[0] * v[0] + axis[1] * v[1] + axis[2] * v[2];
            double[] cross = { axis[1] * v[2] - axis[2] * v[1], axis[2] * v[0] - axis[0] * v[2], axis[0] * v[1] - axis[1] * v[0] };
            var r = new double[3];
            for (int i = 0; i < 3; i++)
                r[i] = v[i] * c + cross[i] * s + axis[i] * dot * (1.0 - c);
            return r;
        }

        internal static double[] ToDouble(float[] v)
        {
            return new double[] { v[0], v[1], v[2] };
        }

        private static float[] ToFloat(double[] v)
        {
            return new[] { (float)v[0], (float)v[1], (float)v[2] };
        }

        internal static double[] Add(double[] a, double[] b)
        {
            return new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };
        }

        internal static double[] Sub(double[] a, double[] b)
        {
            return new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        }

        private static double[] Scale(double[] a, double k)
        {
            return new[] { a[0] * k, a[1] * k, a[2] * k };
        }

        private static double[] Normalize(double[] a)
        {
            double len = Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]);
            return Scale(a, 1.0 / len);
        }
    }
}
