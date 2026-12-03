using Microsoft.CodeAnalysis;

namespace Plus.Plugin.Analyzers;

/// <summary>The house rules of plugin code that tests do not catch. Each rule says what to do instead.</summary>
public static class Rules
{
    private const string Category = "Plus.Plugin";

    public static readonly DiagnosticDescriptor HookCall = new("PLUS0001", "A hook cannot make calls",
        "A hook cannot make calls, because the game waits for its answer. Use IPluginQueue.Post for '{0}'.", Category, DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor MessagePrefix = new("PLUS0002", "A message name starts with the plugin id",
        "The message name '{0}' must start with '{1}.', the id in plugin.json", Category, DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor KeyText = new("PLUS0003", "Name a permission key through its field",
        "Name the permission key '{0}' through a [PermissionKey] const string field, so a typo does not compile", Category, DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor HookField = new("PLUS0004", "A hook class has no field that changes",
        "The field '{0}' of a hook class can change. Hooks run at the same time on several threads. Make it readonly, or keep shared state in a thread-safe service.",
        Category, DiagnosticSeverity.Warning, true);

    public static readonly DiagnosticDescriptor WallClock = new("PLUS0006", "Read the time from TimeProvider",
        "Read the time from TimeProvider, not DateTime.{0}, so a test can move it", Category, DiagnosticSeverity.Warning, true);
}
