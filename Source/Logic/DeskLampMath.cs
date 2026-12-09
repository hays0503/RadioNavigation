using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// One stock scissor-arm wall lamp baked into a shared interior mesh. Both stations on Type IXC
    /// carry the same lamp model; its geometry is carved out of the navigation table's mesh (the
    /// only one that allows GPU readback) and placed at each station through an alignment. Box
    /// coordinates are in the station mesh's object space; everything else is in the lamp's source
    /// space (the navigation table mesh).
    /// </summary>
    internal sealed class DeskLampSpec
    {
        public string Id;
        public string MeshName;
        public int Slot;
        /// <summary>Submesh bounds centre that proves this is the boat whose lamp was measured.</summary>
        public float[] SubmeshCenter;
        /// <summary>Box holding the stock lamp in the station mesh (cut out of the stock render).</summary>
        public float[] PartMin;
        public float[] PartMax;
        /// <summary>True: rebuild the stock mesh without the lamp; false: clip it with the StubCutout shader.</summary>
        public bool CarveMesh;
        /// <summary>
        /// Lamp source space to station mesh space: p -> Yaw * (Tilt * (p - wall mid) + wall mid) + offset,
        /// Tilt about the scissor pin axis (the radio lamp hangs 24 degrees steeper), Yaw about +Y.
        /// </summary>
        public float AlignYawDeg;
        public float AlignTiltDeg;
        public float[] AlignOffset;
        /// <summary>Point on the scissor axis that folding keeps still: 0 = wall pins, 1 = first cross pin.</summary>
        public float FoldAnchorLambda;
        /// <summary>Point on the scissor axis the swivel line passes through (the wall surface).</summary>
        public float SwivelLambda;
        /// <summary>Parked pose: scissor fold and swivel along the wall (degrees).</summary>
        public float StowFoldDeg;
        public float StowSwingDeg;
    }

    internal static class DeskLampMath
    {
        internal const float SwingSeconds = 0.8f;
        internal const float QuickTapSeconds = 0.3f;
        internal const float SubmeshCenterToleranceM = 0.02f;

        /// <summary>Lamp source: submesh 0 ("Control Room IXC") of the Type IXC "Command Station" mesh.</summary>
        internal const string SourceMeshName = "Command Station";
        internal const int SourceSlot = 0;

        /// <summary>Bulb at the mouth of the shade, aimed straight down, lamp source space.</summary>
        internal static readonly float[] LightPos = { -1.64f, 0.975f, 1.55f };

        // Measured 2026-12-09 on Type IXC from the game's asset bundle. Navigation table: the lamp
        // is 30 connected pieces of the "Command Station" submesh 0 (x -1.91..-1.56). Radio room:
        // the same model in "Radio Room 01" submesh 0 (x 0.954..1.229, y 0.880..1.102, z
        // -6.857..-6.486), reproduced by the alignment below to 0.1 mm except the wall stubs. The
        // swivel line lies where the scissor axis meets the wall surface; the fold anchor too,
        // except at the navigation table, where a frame rib stands 1 cm behind the first cross pin
        // and the fold therefore holds that pin. Stow poses were swept against the surrounding
        // stock meshes for clearance.
        internal static readonly DeskLampSpec[] Specs =
        {
            new DeskLampSpec
            {
                Id = "nav",
                MeshName = SourceMeshName,
                Slot = SourceSlot,
                SubmeshCenter = new[] { -1.79f, 0.57f, 1.63f },
                PartMin = new[] { -1.93f, 0.93f, 1.385f },
                PartMax = new[] { -1.54f, 1.19f, 1.65f },
                CarveMesh = true,
                AlignYawDeg = 0f,
                AlignTiltDeg = 0f,
                AlignOffset = new[] { 0f, 0f, 0f },
                FoldAnchorLambda = 1f,
                SwivelLambda = 0.655f,
                StowFoldDeg = 12f,
                StowSwingDeg = -50f
            },
            new DeskLampSpec
            {
                Id = "radio",
                MeshName = "Radio Room 01",
                Slot = 0,
                SubmeshCenter = new[] { 1.07f, 1.18f, -6.66f },
                PartMin = new[] { 0.935f, 0.87f, -6.87f },
                PartMax = new[] { 1.24f, 1.20f, -6.465f },
                CarveMesh = false,
                AlignYawDeg = -95.05f,
                AlignTiltDeg = 24f,
                AlignOffset = new[] { 2.4516f, -0.1596f, -4.8343f },
                FoldAnchorLambda = 0.415f,
                SwivelLambda = 0.415f,
                StowFoldDeg = 20f,
                StowSwingDeg = -40f
            }
        };

        /// <summary>Index of the spec for this mesh and submesh centre, or -1 (other boat or mesh).</summary>
        internal static int FindSpec(string meshName, int submeshCount, float cx, float cy, float cz)
        {
            for (int i = 0; i < Specs.Length; i++)
            {
                DeskLampSpec s = Specs[i];
                if (!string.Equals(s.MeshName, meshName, StringComparison.Ordinal) || s.Slot >= submeshCount)
                    continue;
                if (Math.Abs(s.SubmeshCenter[0] - cx) <= SubmeshCenterToleranceM
                    && Math.Abs(s.SubmeshCenter[1] - cy) <= SubmeshCenterToleranceM
                    && Math.Abs(s.SubmeshCenter[2] - cz) <= SubmeshCenterToleranceM)
                    return i;
            }
            return -1;
        }

        /// <summary>True when the point lies inside the axis-aligned box (inclusive).</summary>
        internal static bool InBox(float[] min, float[] max, float x, float y, float z)
        {
            return x >= min[0] && x <= max[0] && y >= min[1] && y <= max[1] && z >= min[2] && z <= max[2];
        }

        /// <summary>Advances the swing (0 = stock pose over the desk, 1 = parked aside) at constant speed.</summary>
        internal static float StepSwing(float current, bool stowed, float dt)
        {
            float step = dt > 0f ? dt / SwingSeconds : 0f;
            float target = stowed ? 1f : 0f;
            if (current < target)
                return Math.Min(target, current + step);
            return Math.Max(target, current - step);
        }

        /// <summary>Smoothstep easing of the swing progress.</summary>
        internal static float Ease(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return t * t * (3f - 2f * t);
        }

        /// <summary>True when an RMB press that started over the lamp was released fast enough to be a tap, not a look.</summary>
        internal static bool IsQuickTap(float pressTime, float releaseTime)
        {
            float held = releaseTime - pressTime;
            return held >= 0f && held <= QuickTapSeconds;
        }

        internal static string FormatTooltip(string langCode, bool lit, bool stowed)
        {
            if (langCode == "ru")
                return "Лампа [ЛКМ: " + (lit ? "выключить" : "включить") + " · ПКМ: " + (stowed ? "придвинуть" : "отодвинуть") + "]";
            if (langCode == "de")
                return "Lampe [LMB: " + (lit ? "aus" : "ein") + " · RMB: " + (stowed ? "heranziehen" : "wegschwenken") + "]";
            return "Lamp [LMB: " + (lit ? "turn off" : "turn on") + " · RMB: " + (stowed ? "pull over" : "swing away") + "]";
        }
    }

    /// <summary>
    /// RMB tap on a lamp: the press must start over the lamp (hover from the frame before) and end
    /// quickly; a longer hold stays the station's look-around.
    /// </summary>
    internal sealed class DeskLampTapTracker<T> where T : class
    {
        private T pressed;
        private float pressTime;

        /// <summary>Returns the lamp to act on when this frame completes a tap, otherwise null.</summary>
        internal T Step(T hovered, bool rmbDown, bool rmbUp, float now)
        {
            if (rmbDown)
            {
                pressed = hovered;
                pressTime = now;
            }
            if (!rmbUp)
                return null;
            T tapped = pressed != null && DeskLampMath.IsQuickTap(pressTime, now) ? pressed : null;
            pressed = null;
            return tapped;
        }

        internal void Reset()
        {
            pressed = null;
        }
    }
}
