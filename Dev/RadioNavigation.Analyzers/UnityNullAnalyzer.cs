using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace RadioNavigation.Analyzers
{
    /// <summary>
    /// RN0011 — '?.', '??' and '??=' on a UnityEngine.Object.
    ///
    /// Unity overloads == so a destroyed object compares equal to null, but the
    /// C# null operators test the raw reference: on a destroyed object they let
    /// the call through (MissingReferenceException) or keep the dead object
    /// instead of the fallback. The mod's convention is IsNotNull()/IsNull()
    /// (or an explicit == / != null); obj.OrNull()?.Call() and obj.OrNull() ?? x
    /// keep the operator with Unity's semantics and are not reported. Roslynator's RCS1146/RCS1128 suggest the
    /// opposite rewrite, which is why they are off in Tools/analyze.ps1.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class UnityNullAnalyzer : DiagnosticAnalyzer
    {
        private const string UnityObject = "UnityEngine.Object";

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(Diagnostics.UnityNullPropagation);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterSyntaxNodeAction(AnalyzeConditionalAccess, SyntaxKind.ConditionalAccessExpression);
            context.RegisterSyntaxNodeAction(AnalyzeCoalesce, SyntaxKind.CoalesceExpression);
            context.RegisterSyntaxNodeAction(AnalyzeCoalesceAssignment, SyntaxKind.CoalesceAssignmentExpression);
        }

        private static void AnalyzeConditionalAccess(SyntaxNodeAnalysisContext context)
        {
            var node = (ConditionalAccessExpressionSyntax)context.Node;
            Report(context, node.Expression, "?.", node.OperatorToken.GetLocation());
        }

        private static void AnalyzeCoalesce(SyntaxNodeAnalysisContext context)
        {
            var node = (BinaryExpressionSyntax)context.Node;
            Report(context, node.Left, "??", node.OperatorToken.GetLocation());
        }

        private static void AnalyzeCoalesceAssignment(SyntaxNodeAnalysisContext context)
        {
            var node = (AssignmentExpressionSyntax)context.Node;
            Report(context, node.Left, "??=", node.OperatorToken.GetLocation());
        }

        private static void Report(SyntaxNodeAnalysisContext context, ExpressionSyntax receiver, string op, Location location)
        {
            if (IsOrNullCall(receiver))
                return; // obj.OrNull() already maps a destroyed object to real null
            ITypeSymbol type = context.SemanticModel.GetTypeInfo(receiver, context.CancellationToken).Type;
            if (!DerivesFromUnityObject(type))
                return;
            context.ReportDiagnostic(Diagnostic.Create(Diagnostics.UnityNullPropagation, location, op, receiver.ToString()));
        }

        private static bool IsOrNullCall(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax parens)
                expression = parens.Expression;
            return expression is InvocationExpressionSyntax call
                && call.ArgumentList.Arguments.Count == 0
                && call.Expression is MemberAccessExpressionSyntax access
                && access.Name.Identifier.Text == "OrNull";
        }

        private static bool DerivesFromUnityObject(ITypeSymbol type)
        {
            for (ITypeSymbol t = type; t != null; t = t.BaseType)
            {
                if (t.ToDisplayString() == UnityObject)
                    return true;
            }
            return false;
        }
    }
}
