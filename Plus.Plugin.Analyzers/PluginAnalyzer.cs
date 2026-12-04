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
            var hook = HookTypes.Of(start.Compilation);
            var player = start.Compilation.GetTypeByMetadataName("Plus.Plugin.IPlayer");
            var message = start.Compilation.GetTypeByMetadataName("Plus.Plugin.MessageAttribute");
            var dateTime = start.Compilation.GetSpecialType(SpecialType.System_DateTime);

            if (hook.IsEmpty) {
                return;
            }

            var pluginId = PluginIdOf(start.Options.AdditionalFiles, start.CancellationToken);

            start.RegisterOperationAction(operation => CheckCall(operation, hook, player), OperationKind.Invocation);
            start.RegisterOperationAction(operation => CheckAwait(operation, hook), OperationKind.Await);
            start.RegisterOperationAction(operation => CheckClock(operation, dateTime), OperationKind.PropertyReference);
            start.RegisterSymbolAction(symbol => CheckField(symbol, hook), SymbolKind.Field);
            start.RegisterSymbolAction(symbol => CheckProperty(symbol, hook), SymbolKind.Property);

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

    private static void CheckCall(OperationAnalysisContext context, HookTypes hook, INamedTypeSymbol? player)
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

    private static void CheckAwait(OperationAnalysisContext context, HookTypes hook)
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

    private static void CheckField(SymbolAnalysisContext context, HookTypes hook)
    {
        var field = (IFieldSymbol)context.Symbol;

        if (field is { IsReadOnly: false, IsConst: false, IsImplicitlyDeclared: false } && hook.IsHookClass(field.ContainingType)) {
            context.ReportDiagnostic(Diagnostic.Create(Rules.HookField, field.Locations[0], field.Name));
        }
    }

    /// <summary>An auto-property with a setter keeps its value in a hidden field that can change.</summary>
    private static void CheckProperty(SymbolAnalysisContext context, HookTypes hook)
    {
        var property = (IPropertySymbol)context.Symbol;

        if (property.SetMethod is { IsInitOnly: false } && hook.IsHookClass(property.ContainingType)
            && property.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(field => SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property))) {
            context.ReportDiagnostic(Diagnostic.Create(Rules.HookField, property.Locations[0], property.Name));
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

    /// <summary>True for code in a hook method of a hook class, such as <c>Handle</c>, but not inside a lambda, which the queue may run later.</summary>
    private static bool InHookHandle(IOperation operation, HookTypes hook)
    {
        for (var node = operation.Syntax.Parent; node != null; node = node.Parent) {
            switch (node) {
                case AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax:
                    return false;
                case MethodDeclarationSyntax method:
                    return operation.SemanticModel?.GetDeclaredSymbol(method) is { ContainingType: var type }
                        && hook.IsHookMethod(type, method.Identifier.Text);
            }
        }

        return false;
    }
}

/// <summary>The interfaces whose methods run on hook threads while the game waits, with the names of those methods.</summary>
internal sealed class HookTypes
{
    private static readonly (string Type, string[] Methods)[] Known =
    [
        ("Plus.Plugin.IHook`1", ["Handle"]),
        ("Plus.Plugin.IWiredEffect", ["Run"]),
        ("Plus.Plugin.IWiredCondition", ["Check"]),
        ("Plus.Plugin.IFurniInteraction", ["OnUse", "OnWalkOn", "OnWalkOff", "OnPlace", "OnMove"]),
    ];

    private readonly ImmutableArray<(INamedTypeSymbol Type, string[] Methods)> _types;

    private HookTypes(ImmutableArray<(INamedTypeSymbol Type, string[] Methods)> types) => _types = types;

    public bool IsEmpty => _types.IsEmpty;

    public static HookTypes Of(Compilation compilation) =>
        new(Known.Select(known => (Type: compilation.GetTypeByMetadataName(known.Type), known.Methods))
            .Where(known => known.Type != null)
            .Select(known => (known.Type!, known.Methods))
            .ToImmutableArray());

    public bool IsHookClass(INamedTypeSymbol? type) => type != null && _types.Any(hook => Implements(type, hook.Type));

    public bool IsHookMethod(INamedTypeSymbol type, string name) => _types.Any(hook => hook.Methods.Contains(name) && Implements(type, hook.Type));

    private static bool Implements(INamedTypeSymbol type, INamedTypeSymbol contract) =>
        type.AllInterfaces.Any(candidate => candidate.OriginalDefinition.Equals(contract, SymbolEqualityComparer.Default));
}
