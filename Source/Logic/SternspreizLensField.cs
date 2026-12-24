using System;
using System.Collections.Generic;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>Camera basis and projection for the lens field. Unity-free.</summary>
    public struct LensCamera
    {
        public float Rx, Ry, Rz;   // camera right (screen +x)
        public float Ux, Uy, Uz;   // camera up (screen +y)
        public float Fx, Fy, Fz;   // camera forward
        public float TanHalfFovX;
        public float TanHalfFovY;
    }

    /// <summary>
    /// Streak optics. LineLengthDeg is a caller-supplied parameter: no source
    /// publishes a measured line length for the Sternspreizglas, so this is a
    /// mathematical baseline (docs/sternspreiz-phase1-psf.md).
    /// </summary>
    public struct LensOptics
    {
        public float LineLengthDeg;
        public float ThicknessDeg;    // independent angular thickness of the optical line
        public float RollDeg;         // small roll of the line, SternspreizLensTilt
        public float DistanceM;       // draw distance (same shell the star mesh uses)
    }

    /// <summary>
    /// Sternspreizglas streak field: the points of the star layer → batched quads.
    ///
    /// Physics pinned here (Celestaire / instrument description):
    /// - the streak is horizontal *in the observer's frame*, not in world
    ///   space, so quads are built from the camera's right/up vectors;
    /// - the line is centred on the star, so the sight reading is unbiased;
    /// - the length is angular (zoom independent), converted to world units at
    ///   the star's shell distance.
    ///
    /// The caller hands over every point the star layer draws and gets a few
    /// dozen quads in each frame, so no star in the field waits for its streak.
    /// The quads stand round the eye in the sky of the points; the caller's draw
    /// matrix carries them to the present eye and sky.
    /// </summary>
    public static class SternspreizLensField
    {
        public const int VerticesPerStreak = 4;
        public const int IndicesPerStreak = 6;

        public static int PositionFloatCount(int maxStars)
        {
            return maxStars * VerticesPerStreak * 3;
        }

        public static int ColorFloatCount(int maxStars)
        {
            return maxStars * VerticesPerStreak * 4;
        }

        public static int UvFloatCount(int maxStars)
        {
            return maxStars * VerticesPerStreak * 2;
        }

        public static int IndexCount(int maxStars)
        {
            return maxStars * IndicesPerStreak;
        }

        /// <summary>
        /// Emits one quad for each point whose streak reaches into the view, in
        /// the order of the list (the brightest first) up to the capacity of the
        /// caller-owned arrays. The eye is at the origin and the camera basis is
        /// in the sky of the points. Vertices are ordered bottom-left,
        /// bottom-right, top-right, top-left in the camera's (right, up) frame,
        /// which is front-facing under Unity's clockwise winding rule; indices
        /// are 0-3-2 and 0-2-1. Returns the number of streaks emitted.
        /// </summary>
        public static int BuildStreakMesh(List<SkyPoint> sky, LensCamera camera,
            LensOptics optics, float[] positions, float[] colors, float[] uvs, int[] indices)
        {
            if (sky == null)
                throw new ArgumentNullException("sky");
            if (positions == null)
                throw new ArgumentNullException("positions");
            if (colors == null)
                throw new ArgumentNullException("colors");
            if (uvs == null)
                throw new ArgumentNullException("uvs");
            if (indices == null)
                throw new ArgumentNullException("indices");

            float halfLength = SternspreizLineProfile.AngularWidthMeters(
                optics.LineLengthDeg, optics.DistanceM) * 0.5f;
            float halfThickness = SternspreizLineProfile.AngularWidthMeters(
                optics.ThicknessDeg, optics.DistanceM) * 0.5f;
            if (halfLength <= 0f)
                return 0;

            // How far the rolled streak reaches along the camera's right and up,
            // at unit distance.
            double roll = optics.RollDeg * Math.PI / 180d;
            float cos = (float)Math.Abs(Math.Cos(roll));
            float sin = (float)Math.Abs(Math.Sin(roll));
            float reachX = (halfLength * cos + halfThickness * sin) / optics.DistanceM;
            float reachY = (halfLength * sin + halfThickness * cos) / optics.DistanceM;
            LensCamera rolled = SternspreizLensTilt.ApplyRoll(camera, optics.RollDeg);
            int maxEmittable = Math.Min(
                Math.Min(positions.Length / (VerticesPerStreak * 3), colors.Length / (VerticesPerStreak * 4)),
                Math.Min(uvs.Length / (VerticesPerStreak * 2), indices.Length / IndicesPerStreak));

            int emitted = 0;
            for (int i = 0; i < sky.Count && emitted < maxEmittable; i++)
            {
                SkyPoint star = sky[i];
                float x = (float)star.East;
                float y = (float)star.Up;
                float z = (float)star.North;
                if (!StreakIntersectsFrustum(x, y, z, camera, reachX, reachY))
                    continue;

                EmitStreak(star, rolled, x * optics.DistanceM, y * optics.DistanceM, z * optics.DistanceM,
                    halfLength, halfThickness, emitted, positions, colors, uvs, indices);
                emitted++;
            }
            return emitted;
        }

        /// <summary>
        /// A star just outside the view still shows the end of its streak. The
        /// projection divides by the forward depth; the inequality is multiplied
        /// by it here, because the streak lies on the spherical star shell.
        /// </summary>
        private static bool StreakIntersectsFrustum(float x, float y, float z, LensCamera camera,
            float reachX, float reachY)
        {
            float forward = x * camera.Fx + y * camera.Fy + z * camera.Fz;
            return forward > 0f
                && Math.Abs(x * camera.Rx + y * camera.Ry + z * camera.Rz)
                    <= camera.TanHalfFovX * forward + reachX
                && Math.Abs(x * camera.Ux + y * camera.Uy + z * camera.Uz)
                    <= camera.TanHalfFovY * forward + reachY;
        }

        private static void EmitStreak(SkyPoint star, LensCamera camera,
            float cx, float cy, float cz, float halfLength, float halfThickness,
            int slot, float[] positions, float[] colors, float[] uvs, int[] indices)
        {
            int v = slot * VerticesPerStreak;
            // Screen-space corner signs: (x, y) with x along the line.
            EmitVertex(camera, cx, cy, cz, -halfLength, -halfThickness, v + 0, star, positions, colors, uvs);
            EmitVertex(camera, cx, cy, cz, halfLength, -halfThickness, v + 1, star, positions, colors, uvs);
            EmitVertex(camera, cx, cy, cz, halfLength, halfThickness, v + 2, star, positions, colors, uvs);
            EmitVertex(camera, cx, cy, cz, -halfLength, halfThickness, v + 3, star, positions, colors, uvs);

            int i = slot * IndicesPerStreak;
            indices[i + 0] = v + 0;
            indices[i + 1] = v + 3;
            indices[i + 2] = v + 2;
            indices[i + 3] = v + 0;
            indices[i + 4] = v + 2;
            indices[i + 5] = v + 1;
        }

        private static void EmitVertex(LensCamera camera,
            float cx, float cy, float cz, float alongLength, float alongThickness,
            int vertex, SkyPoint star, float[] positions, float[] colors, float[] uvs)
        {
            int p = vertex * 3;
            positions[p + 0] = cx + camera.Rx * alongLength + camera.Ux * alongThickness;
            positions[p + 1] = cy + camera.Ry * alongLength + camera.Uy * alongThickness;
            positions[p + 2] = cz + camera.Rz * alongLength + camera.Uz * alongThickness;

            int c = vertex * 4;
            colors[c + 0] = star.R;
            colors[c + 1] = star.G;
            colors[c + 2] = star.B;
            colors[c + 3] = star.Alpha;

            int uv = vertex * 2;
            bool isTop = alongThickness > 0f;
            bool isRight = alongLength > 0f;
            uvs[uv + 0] = isRight ? 1f : 0f;
            uvs[uv + 1] = isTop ? 1f : 0f;
        }
    }
}
