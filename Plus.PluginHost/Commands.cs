using System.Globalization;
using System.Reflection;
using System.Text;
using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>One chat command of a plugin: its class and how its arguments are read.</summary>
internal sealed class CommandBinding
{
    private readonly Type _type;
    private readonly ConstructorInfo? _arguments;
    private readonly MethodInfo? _typedExecute;

    public CommandBinding(Type type, CommandAttribute attribute)
    {
        _type = type;
        Attribute = attribute;
        var typed = type.GetInterfaces().FirstOrDefault(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(ICommand<>));

        if (typed != null) {
            _arguments = typed.GetGenericArguments()[0].GetConstructors().Single();
            _typedExecute = typed.GetMethod(nameof(ICommand<object>.ExecuteAsync))!;
        }
        else if (!typeof(ICommand).IsAssignableFrom(type)) {
            throw new InvalidOperationException($"The command class {type.Name} must implement ICommand or ICommand<TArguments>.");
        }
    }

    public CommandAttribute Attribute { get; }

    public string Usage => _arguments == null ? "" : string.Join(' ', _arguments.GetParameters().Select(parameter => parameter.HasDefaultValue ? $"[{Label(parameter)}]" : $"<{Label(parameter)}>"));

    public ValueTask ExecuteAsync(IServiceProvider services, CommandContext context)
    {
        var command = services.GetService(_type) ?? throw new InvalidOperationException($"The command class {_type.Name} is not in the plugin's container.");

        if (_arguments == null) {
            return ((ICommand)command).ExecuteAsync(context);
        }

        if (!TryRead(context.Arguments, out var arguments)) {
            context.Reply($"Use it like this: :{Attribute.Name} {Usage}");

            return ValueTask.CompletedTask;
        }

        return (ValueTask)_typedExecute!.Invoke(command, BindingFlags.DoNotWrapExceptions, null, [context, _arguments.Invoke(BindingFlags.DoNotWrapExceptions, null, arguments, null)], null)!;
    }

    private bool TryRead(IReadOnlyList<string> words, out object?[] arguments)
    {
        var parameters = _arguments!.GetParameters();
        arguments = new object?[parameters.Length];
        var used = 0;

        for (var i = 0; i < parameters.Length; i++) {
            var parameter = parameters[i];

            if (used >= words.Count) {
                if (!parameter.HasDefaultValue) {
                    return false;
                }

                arguments[i] = parameter.DefaultValue;

                continue;
            }

            if (parameter.GetCustomAttribute<RestAttribute>() != null) {
                arguments[i] = string.Join(' ', words.Skip(used));
                used = words.Count;

                continue;
            }

            if (!TryConvert(words[used++], parameter.ParameterType, out arguments[i])) {
                return false;
            }
        }

        return used == words.Count;
    }

    private static bool TryConvert(string word, Type type, out object? value)
    {
        try {
            value = type.IsEnum ? Enum.Parse(type, word, ignoreCase: true) : Convert.ChangeType(word, type, CultureInfo.InvariantCulture);

            return true;
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or InvalidCastException) {
            value = null;

            return false;
        }
    }

    private static string Label(ParameterInfo parameter)
    {
        var label = new StringBuilder();

        foreach (var character in parameter.Name!) {
            if (char.IsUpper(character) && label.Length > 0) {
                label.Append('-');
            }

            label.Append(char.ToLowerInvariant(character));
        }

        return label.ToString();
    }
}

internal sealed class HostCommandContext(PluginInstance plugin, HostPlayer player, IReadOnlyList<string> arguments) : CommandContext
{
    public override IPlayer Player => player;
    public override IReadOnlyList<string> Arguments => arguments;
    public override CancellationToken Cancellation => plugin.Stopping;

    public override void Reply(string text) => plugin.Forget(player.WhisperAsync(text), "reply to a command");
}

/// <summary>A player as the emulator described them when it handed work to the plugin.</summary>
internal sealed class HostPlayer(PluginInstance plugin, PlayerSnapshot snapshot) : IPlayer
{
    private const string NotYet = "This part of the plugin SDK is not available in this emulator version.";

    public PlayerId Id => new(snapshot.Id);
    public string Name => snapshot.Name;
    public string Look => snapshot.Look;
    public string Gender => "";
    public string Motto => snapshot.Motto;
    public int Rank => snapshot.Rank;
    public RoomId? RoomId => snapshot.RoomId == 0 ? null : new(snapshot.RoomId);
    public AvatarId? Avatar => throw new NotSupportedException(NotYet);
    public bool IsIdle => false;
    public bool IsOnline => true;

    public TData Data<TData>() where TData : class, new() => throw new NotSupportedException(NotYet);

    public bool Has(string permissionKey) => throw new NotSupportedException(NotYet);

    public int Number(string permissionKey, int fallback) => throw new NotSupportedException(NotYet);

    public async ValueTask WhisperAsync(string text) => await plugin.CallAsync(CallKind.PlayerWhisper, WireCodec.Encode(new PlayerText(Id.Value, text)));

    public async ValueTask AlertAsync(string text) => await plugin.CallAsync(CallKind.PlayerAlert, WireCodec.Encode(new PlayerText(Id.Value, text)));

    public ValueTask BubbleAsync(string text, string image = "") => throw new NotSupportedException(NotYet);
}
