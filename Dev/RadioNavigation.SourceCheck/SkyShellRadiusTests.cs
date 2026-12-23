using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace RadioNavigation.SourceCheck
{
    /// <summary>Runs the real CameraResolver.SafeRadius against a stub camera.
    /// Until 2026-12-23 opening the sextant froze the radius: opened inside the
    /// boat it kept the 34 m of the interior far clip on the bridge, and the
    /// stars slid off the constellation lines by up to 3 degrees.</summary>
    public sealed class SkyShellRadiusTests
    {
        // FPPCameraController.LateUpdate: inside, outside, dense fog.
        private const float Inside = 40f, Outside = 4500f, DenseFog = 300f;

        private static readonly Lazy<Type> Shell = new Lazy<Type>(CompileSlice);

        [Fact]
        public void SkyShell_OpenSextantCarriedOutOfTheBoatHasTheFullRadius()
        {
            Assert.Equal(34f, Radius(false, Inside), 3);

            float opened = Radius(true, Inside);
            Assert.Equal(Radius(true, Outside), opened);
            Assert.Equal(Radius(true, DenseFog), opened);
            // The far plane of the ocular cameras is tested against this number.
            Assert.Equal((float)(double)Shell.Value.GetField("OcularShell").GetValue(null), opened);

            Assert.Equal(3825f, Radius(false, Outside), 3);
            Assert.Equal(255f, Radius(false, DenseFog), 3);
            Assert.Equal(34f, Radius(false, Inside), 3);
        }

        private static float Radius(bool sextantOpen, float farClip)
        {
            return (float)Shell.Value.GetMethod("Radius").Invoke(null, new object[] { sextantOpen, farClip });
        }

        private static Type CompileSlice()
        {
            string logic = Path.Combine(ModCompiler.ModRoot, "Source", "Logic");
            var resolver = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(logic, "CameraResolver.cs")),
                ModCompiler.GameParityParseOptions).GetRoot();
            string members = resolver.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Single(f => f.Declaration.Variables[0].Identifier.ValueText == "WorldRadiusM").ToFullString()
                + resolver.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "SafeRadius").ToFullString();
            var trees = new[] { Stubs.Replace("/* MEMBERS */", members),
                    File.ReadAllText(Path.Combine(logic, "SextantPipClip.cs")) }
                .Select(text => CSharpSyntaxTree.ParseText(text, ModCompiler.GameParityParseOptions));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
            var compilation = CSharpCompilation.Create("SkyShell_" + Guid.NewGuid().ToString("N"), trees, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using (var stream = new MemoryStream())
            {
                var emit = compilation.Emit(stream);
                Assert.True(emit.Success, "SafeRadius may depend only on the camera and SextantController.IsOpen:\n"
                    + string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
                return Assembly.Load(stream.ToArray()).GetType("Shell", true);
            }
        }

        private const string Stubs = @"
using UnityEngine;
namespace UnityEngine {
    public class Camera { public float farClipPlane; }
    public static class Mathf { public static float Min(float a, float b) { return a < b ? a : b; } }
}
public static class SextantController { public static bool IsOpen; }
public static class Shell {
    public static readonly double OcularShell = UBOAT.Mods.RadioNavigation.SextantPipClip.CelestialShellRadius;
    public static float Radius(bool sextantOpen, float farClip) {
        SextantController.IsOpen = sextantOpen;
        return SafeRadius(new Camera { farClipPlane = farClip });
    }
/* MEMBERS */
}";
    }
}
