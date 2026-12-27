using System;
using System.Collections.Generic;
using Xunit;

namespace UBOAT.Mods.RadioNavigation
{
    // Type doubles for the test assembly ONLY. The real MonoBehaviour classes
    // live in Source/UI + Source/Logic and are deliberately NOT linked into
    // tests (they would drag the whole Unity-bound graph). Do NOT link the
    // real files while these doubles exist — duplicate definitions will fail
    // the build. Type identity vs the real classes is covered by the game
    // compile + SourceCheck; here we pin names, counts, order and guard logic.
    public sealed class StarsMesh { }
    public sealed class ConstellationMesh { }
    public sealed class MoonDiscRenderer { }
    public sealed class SunDiscRenderer { }
    public sealed class StationMapOverlay { }
    public sealed class LighthouseMapMarker { }
    public sealed class StationMapMarker { }
    public sealed class FixMapMarker
    {
        // World/map endpoints only. CelestialCaptureTests executes the actual
        // linked worksheet, not a duplicate of its measurement/save arithmetic.
        private static FixMarkerSnapshot snapshot = new FixMarkerSnapshot();
        public static void Clear() { snapshot = new FixMarkerSnapshot(); }
        public static void OnNewObservation() { }
        public static void Set(double lat, double lon, string label)
        {
            snapshot.HasFix = true;
            snapshot.Lat = lat;
            snapshot.Lon = lon;
            snapshot.Label = label;
        }
        public static void SetTriangle(double a, double b, double c, double d, double e, double f) { }
        public static FixMarkerSnapshot CaptureState() { return snapshot; }
        public static void RestoreState(FixMarkerSnapshot state) { snapshot = state; }
    }
    public sealed class SextantController { }
    public sealed class MapShapeEraser { }
    public sealed class LighthousePlacer { public static void EnsureRunning() { } }
    public sealed class StarSkyPhase0Probe { public static void EnsureRunning() { } }
    public sealed class SkyMaterialProbe { public static void EnsureRunning() { } }
}

namespace UBOAT.Mods.RadioNavigation.Tests
{
    public class SceneContentBuilderTests
    {
        private sealed class FakeHost : ISceneContentHost
        {
            public readonly HashSet<string> Existing = new HashSet<string>();
            public readonly List<string> Created = new List<string>();

            public bool Exists(string rootName) { return Existing.Contains(rootName); }

            public void CreateRoot(string rootName, Type componentType)
            {
                Existing.Add(rootName);
                Created.Add(rootName + ":" + componentType.Name);
            }
        }

        [Fact]
        public void SkyRoots_HasFourExpectedNamesInOrder()
        {
            var names = new List<string>();
            foreach (var root in SceneContentBuilder.SkyRoots)
                names.Add(root.Name);

            Assert.Equal(
                new[] { "StarSkyRoot", "ConstellationRoot", "MoonDiscRoot", "SunDiscRoot" },
                names);
        }

        [Fact]
        public void SkyRoots_ComponentTypesMatchRoots()
        {
            var pairs = new List<string>();
            foreach (var root in SceneContentBuilder.SkyRoots)
                pairs.Add(root.Name + ":" + root.ComponentType.Name);

            Assert.Equal(
                new[]
                {
                    "StarSkyRoot:StarsMesh",
                    "ConstellationRoot:ConstellationMesh",
                    "MoonDiscRoot:MoonDiscRenderer",
                    "SunDiscRoot:SunDiscRenderer"
                },
                pairs);
        }

        [Fact]
        public void MapComponents_HasSixExpectedTypesInOrder()
        {
            Assert.Equal(
                new[]
                {
                    typeof(StationMapOverlay),
                    typeof(LighthouseMapMarker),
                    typeof(StationMapMarker),
                    typeof(FixMapMarker),
                    typeof(SextantController),
                    typeof(MapShapeEraser)
                },
                SceneContentBuilder.MapComponents);
        }

        [Fact]
        public void EnsureSkyRoots_AllExist_CreatesNothing()
        {
            var host = new FakeHost();
            foreach (var root in SceneContentBuilder.SkyRoots)
                host.Existing.Add(root.Name);

            SceneContentBuilder.EnsureSkyRoots(host);

            Assert.Empty(host.Created);
        }

        [Fact]
        public void EnsureSkyRoots_Missing_CreatesOnceEach()
        {
            var host = new FakeHost();

            SceneContentBuilder.EnsureSkyRoots(host);
            SceneContentBuilder.EnsureSkyRoots(host);

            Assert.Equal(4, host.Created.Count);
            Assert.Contains("StarSkyRoot:StarsMesh", host.Created);
            Assert.Contains("MoonDiscRoot:MoonDiscRenderer", host.Created);
            Assert.Contains("SunDiscRoot:SunDiscRenderer", host.Created);
        }

        [Fact]
        public void FindSkyRootComponentType_ResolvesKnownRootsAndRejectsUnknown()
        {
            Assert.Equal(typeof(StarsMesh), SceneContentBuilder.FindSkyRootComponentType("StarSkyRoot"));
            Assert.Equal(typeof(SunDiscRenderer), SceneContentBuilder.FindSkyRootComponentType("SunDiscRoot"));
            Assert.Null(SceneContentBuilder.FindSkyRootComponentType("UnknownRoot"));
        }

        [Fact]
        public void EnsureMapComponents_Partial_OnlyMissingAdded()
        {
            var present = new HashSet<Type> { typeof(StationMapOverlay), typeof(FixMapMarker) };
            var added = new List<Type>();

            SceneContentBuilder.EnsureMapComponents(present.Contains, added.Add);

            Assert.Equal(4, added.Count);
            Assert.DoesNotContain(typeof(StationMapOverlay), added);
            Assert.Contains(typeof(SextantController), added);
            Assert.Contains(typeof(MapShapeEraser), added);
        }

        [Fact]
        public void EnsureRunners_InvokesBothOnce()
        {
            int lighthouse = 0;
            int probe = 0;

            SceneContentBuilder.EnsureRunners(() => lighthouse++, () => probe++);

            Assert.Equal(1, lighthouse);
            Assert.Equal(1, probe);
        }
    }
}
