using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace RadioNavigation.Analyzers.Tests
{
    public class UnityNullAnalyzerTests
    {
        private static readonly ImmutableArray<MetadataReference> References =
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(';')
                .Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
                .ToImmutableArray();

        private const string UnityStub = @"
namespace UnityEngine
{
    public class Object {}
    public class Component : Object { public void Ping() {} }
    public class MonoBehaviour : Component {}
    public class GameObject : Object { public T GetComponent<T>() => default(T); }
}
public class Rig : UnityEngine.MonoBehaviour { public bool PowerOn; }
public class Plain { public void Ping() {} public bool Flag; }
public static class Ext { public static T OrNull<T>(this T o) where T : UnityEngine.Object => o; }
";

        private static List<Diagnostic> Run(string source)
        {
            var compilation = CSharpCompilation.Create("TestAssembly",
                new[] { CSharpSyntaxTree.ParseText(UnityStub + source) }, References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            return compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new UnityNullAnalyzer()))
                .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult().ToList();
        }

        [Fact]
        public void ConditionalAccessOnMonoBehaviour_ReportsRN0011()
        {
            var diags = Run("public class C { Rig rig; void F() { rig?.Ping(); } }");
            Assert.Contains(diags, d => d.Id == "RN0011");
        }

        [Fact]
        public void ConditionalMemberReadOnMonoBehaviour_ReportsRN0011()
        {
            var diags = Run("public class C { Rig rig; bool F() { return rig?.PowerOn == true; } }");
            Assert.Contains(diags, d => d.Id == "RN0011");
        }

        [Fact]
        public void CoalesceOnGetComponent_ReportsRN0011()
        {
            var diags = Run("public class C { Rig F(UnityEngine.GameObject g, Rig other) { return g.GetComponent<Rig>() ?? other; } }");
            Assert.Contains(diags, d => d.Id == "RN0011");
        }

        [Fact]
        public void OrNullReceivers_AreNotReported()
        {
            var diags = Run(@"public class C
{
    Rig rig; Rig other;
    bool F() { rig.OrNull()?.Ping(); var r = (rig).OrNull() ?? other; return rig.OrNull()?.PowerOn == true; }
}");
            Assert.DoesNotContain(diags, d => d.Id == "RN0011");
        }

        [Fact]
        public void PlainClassesAndExplicitChecks_AreNotReported()
        {
            var diags = Run(@"public class C
{
    Plain plain; Rig rig; string s;
    void F() { plain?.Ping(); string t = s ?? """"; if (rig != null) rig.Ping(); }
}");
            Assert.DoesNotContain(diags, d => d.Id == "RN0011");
        }
    }
}
