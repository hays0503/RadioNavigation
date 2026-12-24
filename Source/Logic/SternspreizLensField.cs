using System;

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
        public float DistanceM;       // draw distance (same shell the star mesh uses)
    }

    /// <summary>One visible star or planet ready for mesh emission. Unity-free.</summary>
    public struct LensStar
    {
        public float DirX, DirY, DirZ;
        public float R, G, B, Alpha;
    }

    /// <summary>
    /// Sternspreizglas streak field: planets and catalog → visible bodies → batched quads.
    ///
    /// Physics pinned here (Celestaire / instrument description):
    /// - the streak is horizontal *in the observer's frame*, not in world
    ///   space, so quads are built from the camera's right/up vectors;
    /// - the line is centred on the star, so the sight reading is unbiased;
    /// - the length is angular (zoom independent), converted to world units at
    ///   the star's shell distance.
    ///
    /// No per-frame mesh rebuild of the 5049-star catalog: the caller collects
    /// a capped visible subset and emits a few dozen quads, throttled by
    /// MeshRebuildPolicy on the runtime side. The quads stand round the eye in
    /// the sky of the collection; the caller's draw matrix carries them to the
    /// present eye and sky.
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
        /// Collects the visible planets and stars for the given observer/time/sky
        /// and PIP camera, capped at maxStars. The planets come first and the
        /// catalog is brightness-sorted, so the cap keeps the brightest bodies
        /// whose streaks actually intersect this camera's frustum. Returns the
        /// number written to <paramref name="buffer"/>.
        /// </summary>
        public static int CollectVisibleStars(SkyView view, LensCamera camera,
            float lineLengthDeg, float thicknessDeg, float rollDeg, int maxStars,
            LensStar[] buffer)
        {
            if (buffer == null)
                throw new ArgumentNullException("buffer");
            if (maxStars < 0)
                throw new ArgumentOutOfRangeException("maxStars");
            if (maxStars > buffer.Length)
                throw new ArgumentException("Buffer is smaller than maxStars.", "buffer");

            int bodies = CelestialBody.PlanetCount + StarCatalog.Stars.Length;
            double jd = AstroMath.ToJulianDay(view.Utc);
            int count = 0;
            for (int i = 0; i < bodies && count < maxStars; i++)
            {
                if (!TryProject(i, view, jd, out LensStar lensStar)
                    || !StreakIntersectsFrustum(lensStar, camera, lineLengthDeg,
                        thicknessDeg, rollDeg))
                    continue;

                buffer[count] = lensStar;
                count++;
            }
            return count;
        }

        /// <summary>
        /// Tests whether the screen-aligned streak quad intersects the camera
        /// frustum. The angular half-size is divided by forward depth because
        /// the streak is emitted on the spherical star shell; this also admits a
        /// star just outside the view when its streak itself crosses the edge.
        /// The rolled rectangle's projected half-extents are used so candidates
        /// near a viewport edge are neither dropped nor admitted by a loose
        /// circular padding approximation.
        /// </summary>
        public static bool StreakIntersectsFrustum(LensStar star, LensCamera camera,
            float lineLengthDeg, float thicknessDeg, float rollDeg)
        {
            float forward = star.DirX * camera.Fx + star.DirY * camera.Fy + star.DirZ * camera.Fz;
            if (!(forward > 0f)
                || !(camera.TanHalfFovX >= 0f)
                || !(camera.TanHalfFovY >= 0f)
                || !(lineLengthDeg >= 0f)
                || !(thicknessDeg >= 0f)
                || float.IsNaN(rollDeg)
                || float.IsInfinity(rollDeg))
                return false;

            float screenX = (star.DirX * camera.Rx + star.DirY * camera.Ry
                + star.DirZ * camera.Rz) / forward;
            float screenY = (star.DirX * camera.Ux + star.DirY * camera.Uy
                + star.DirZ * camera.Uz) / forward;
            float halfLength = (float)Math.Tan(lineLengthDeg * Math.PI / 360d) / forward;
            float halfThickness = (float)Math.Tan(thicknessDeg * Math.PI / 360d) / forward;
            double rollRadians = rollDeg * Math.PI / 180d;
            float cosRoll = (float)Math.Abs(Math.Cos(rollRadians));
            float sinRoll = (float)Math.Abs(Math.Sin(rollRadians));
            float extentX = halfLength * cosRoll + halfThickness * sinRoll;
            float extentY = halfLength * sinRoll + halfThickness * cosRoll;

            return Math.Abs(screenX) <= camera.TanHalfFovX + extentX
                && Math.Abs(screenY) <= camera.TanHalfFovY + extentY;
        }

        // Bodies are numbered planets first, then the catalog rows.
        private static bool TryProject(int body, SkyView view, double jd, out LensStar result)
        {
            result = default(LensStar);
            if (!TryPoint(body, view, jd, out SkyPoint point) || point.Alpha <= 0f)
                return false;

            double length = Math.Sqrt(point.East * point.East + point.North * point.North
                + point.Up * point.Up);
            if (length <= 0d)
                return false;

            result.DirX = (float)(point.East / length);
            result.DirY = (float)(point.Up / length);
            result.DirZ = (float)(point.North / length);
            result.R = point.R;
            result.G = point.G;
            result.B = point.B;
            result.Alpha = point.Alpha;
            return true;
        }

        private static bool TryPoint(int body, SkyView view, double jd, out SkyPoint point)
        {
            if (body < CelestialBody.PlanetCount)
                return SkyPoints.TryPlanet(body, view, out point);

            point = default(SkyPoint);
            StarEntry star = StarCatalog.Stars[body - CelestialBody.PlanetCount];
            if (star.Hip == 0)
                return false; // no-HIP sentinel: never sightable
            CelestialEphemeris.PrecessCatalog(star.RaDeg, star.DecDeg, jd,
                out double raRad, out double decRad);
            return SkyPoints.TryProject(raRad, decRad, star.Vmag, star.Bv, star.IsNav, view, out point);
        }

        /// <summary>
        /// Emits one quad per star into caller-owned arrays, with the eye at the
        /// origin and the camera basis in the sky of the stars. Vertices are
        /// ordered bottom-left, bottom-right, top-right, top-left in the
        /// camera's (right, up) frame, which is front-facing under Unity's
        /// clockwise winding rule; indices are 0-3-2 and 0-2-1. Returns the
        /// number of streaks emitted.
        /// </summary>
        public static int BuildStreakMesh(LensStar[] stars, int starCount, LensCamera camera,
            LensOptics optics, float[] positions, float[] colors, float[] uvs, int[] indices)
        {
            if (stars == null)
                throw new ArgumentNullException("stars");
            if (positions == null)
                throw new ArgumentNullException("positions");
            if (colors == null)
                throw new ArgumentNullException("colors");
            if (uvs == null)
                throw new ArgumentNullException("uvs");
            if (indices == null)
                throw new ArgumentNullException("indices");
            if (starCount < 0 || starCount > stars.Length)
                throw new ArgumentOutOfRangeException("starCount");

            float fullWidth = SternspreizLineProfile.AngularWidthMeters(
                optics.LineLengthDeg, optics.DistanceM);
            float fullThickness = SternspreizLineProfile.AngularWidthMeters(
                optics.ThicknessDeg, optics.DistanceM);
            if (fullWidth <= 0f)
                return 0;

            float halfLength = fullWidth * 0.5f;
            float halfThickness = fullThickness * 0.5f;
            int maxEmittable = Math.Min(
                Math.Min(positions.Length / (VerticesPerStreak * 3), colors.Length / (VerticesPerStreak * 4)),
                Math.Min(uvs.Length / (VerticesPerStreak * 2), indices.Length / IndicesPerStreak));

            int emitted = 0;
            for (int s = 0; s < starCount && emitted < maxEmittable; s++)
            {
                LensStar star = stars[s];
                float facing = star.DirX * camera.Fx + star.DirY * camera.Fy + star.DirZ * camera.Fz;
                if (facing <= 0f)
                    continue; // behind the camera: the projection would invert

                EmitStreak(star, camera, star.DirX * optics.DistanceM,
                    star.DirY * optics.DistanceM, star.DirZ * optics.DistanceM,
                    halfLength, halfThickness, emitted, positions, colors, uvs, indices);
                emitted++;
            }
            return emitted;
        }

        private static void EmitStreak(LensStar star, LensCamera camera,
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
            int vertex, LensStar star, float[] positions, float[] colors, float[] uvs)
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
