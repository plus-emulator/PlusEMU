using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Plus.Plugin.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PluginAnalyzer : DiagnosticAnalyzer
{
    private static readonly Regex PluginId = new("\"id\"\\s*:\\s*\"([^\"]*)\"");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.HookCall, Rules.MessagePrefix, Rules.KeyText, Rules.HookField, Rules.WallClock);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var hook = start.Compilation.GetTypeByMetadataName("Plus.Plugin.IHook`1");
            var player = start.Compilation.GetTypeByMetadataName("Plus.Plugin.IPlayer");
            var message = start.Compilation.GetTypeByMetadataName("Plus.Plugin.MessageAttribute");
            var dateTime = start.Compilation.GetSpecialType(SpecialType.System_DateTime);

            if (hook == null) {
                return;
            }

            var pluginId = PluginIdOf(start.Options.AdditionalFiles, start.CancellationToken);

            start.RegisterOperationAction(operation => CheckCall(operation, hook, player), OperationKind.Invocation);
            start.RegisterOperationAction(operation => CheckAwait(operation, hook), OperationKind.Await);
            start.RegisterOperationAction(operation => CheckClock(operation, dateTime), OperationKind.PropertyReference);
            start.RegisterSymbolAction(symbol => CheckField(symbol, hook), SymbolKind.Field);

            if (pluginId != null && message != null) {
                start.RegisterSymbolAction(symbol => CheckMessage(symbol, message, pluginId), SymbolKind.NamedType);
            }
        });
    }

    private static string? PluginIdOf(ImmutableArray<AdditionalText> files, System.Threading.CancellationToken cancellation)
    {
        var manifest = files.FirstOrDefault(file => System.IO.Path.GetFileName(file.Path) == "plugin.json");
        var text = manifest?.GetText(cancellation)?.ToString();
        var match = text == null ? null : PluginId.Match(text);

        return match is { Success: true } ? match.Groups[1].Value : null;
    }

    private static void CheckCall(OperationAnalysisContext context, INamedTypeSymbol hook, INamedTypeSymbol? player)
    {
        var call = (IInvocationOperation)context.Operation;

        if (player != null && call.TargetMethod.ContainingType.Equals(player, SymbolEqualityComparer.Default)
            && call.TargetMethod.Name is "Has" or "Number"
            && call.Arguments.FirstOrDefault()?.Value is ILiteralOperation { ConstantValue: { HasValue: true, Value: string key } }) {
            context.ReportDiagnostic(Diagnostic.Create(Rules.KeyText, call.Arguments[0].Syntax.GetLocation(), key));
        }

        if (IsAwaitable(call.TargetMethod.ReturnType) && InHookHandle(call, hook)) {
            context.ReportDiagnostic(Diagnostic.Create(Rules.HookCall, call.Syntax.GetLocation(), call.TargetMethod.Name));
        }
    }

    private static void CheckAwait(OperationAnalysisContext context, INamedTypeSymbol hook)
    {
        var wait = (IAwaitOperation)context.Operation;

        if (wait.Operation is not IInvocationOperation && InHookHandle(wait, hook)) {
            context.ReportDiagnostic(Diagnostic.Create(Rules.HookCall, wait.Syntax.GetLocation(), "await"));
        }
    }

    private static void CheckClock(OperationAnalysisContext context, INamedTypeSymbol dateTime)
    {
        var property = ((IPropertyReferenceOperation)context.Operation).Property;

        if (property.IsStatic && property.ContainingType.Equals(dateTime, SymbolEqualityComparer.Default) && property.Name is "Now" or "UtcNow" or "Today") {
            context.ReportDiagnostic(Diagnostic.Create(Rules.WallClock, context.Operation.Syntax.GetLocation(), property.Name));
        }
    }

    private static void CheckField(SymbolAnalysisContext context, INamedTypeSymbol hook)
    {
        var field = (IFieldSymbol)context.Symbol;

        if (field is { IsReadOnly: false, IsConst: false, IsImplicitlyDeclared: false } && IsHookClass(field.ContainingType, hook)) {
            context.ReportDiagnostic(Diagnostic.Create(Rules.HookField, field.Locations[0], field.Name));
        }
    }

    private static void CheckMessage(SymbolAnalysisContext context, INamedTypeSymbol message, string pluginId)
    {
        foreach (var attribute in context.Symbol.GetAttributes()) {
            if (attribute.AttributeClass?.Equals(message, SymbolEqualityComparer.Default) == true
                && attribute.ConstructorArguments.FirstOrDefault().Value is string name
                && !name.StartsWith(pluginId + ".", System.StringComparison.Ordinal)) {
                var location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation() ?? context.Symbol.Locations[0];
                context.ReportDiagnostic(Diagnostic.Create(Rules.MessagePrefix, location, name, pluginId));
            }
        }
    }

    private static bool IsAwaitable(ITypeSymbol type) =>
        type.Name is "Task" or "ValueTask" && type.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";

    private static bool IsHookClass(INamedTypeSymbol? type, INamedTypeSymbol hook) =>
        type != null && type.AllInterfaces.Any(contract => contract.OriginalDefinition.Equals(hook, SymbolEqualityComparer.Default));

    /// <summary>True for code in the <c>Handle</c> method of a hook class, but not inside a lambda, which the queue may run later.</summary>
    private static bool InHookHandle(IOperation operation, INamedTypeSymbol hook)
    {
        for (var node = operation.Syntax.Parent; node != null; node = node.Parent) {
            switch (node) {
                case AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax:
                    return false;
                case MethodDeclarationSyntax method:
                    return method.Identifier.Text == "Handle"
                        && operation.SemanticModel?.GetDeclaredSymbol(method) is { ContainingType: var type }
                        && IsHookClass(type, hook);
            }
        }

        return false;
    }
}
