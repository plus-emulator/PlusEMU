using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Plus.Plugin.Testing;

/// <summary>One class that handles an event or answers a hook, found by its interfaces as in the plugin process.</summary>
internal sealed record HandlerBinding(Type Class, Type Subject, int Priority, bool CancelOnError, MethodInfo Method)
{
    public static IEnumerable<HandlerBinding> Of(Type type)
    {
        var options = type.GetCustomAttribute<HookOptionsAttribute>();

        foreach (var contract in type.GetInterfaces().Where(contract => contract.IsGenericType)) {
            var definition = contract.GetGenericTypeDefinition();

            if (definition == typeof(IEventHandler<>) || definition == typeof(IHook<>)) {
                var method = definition == typeof(IEventHandler<>) ? nameof(IEventHandler<IPluginEvent>.HandleAsync) : nameof(IHook<IPluginHook>.Handle);

                yield return new(type, contract.GetGenericArguments()[0], options?.Order ?? 0, options?.CancelOnError ?? false, contract.GetMethod(method)!);
            }
        }
    }

    public object? Invoke(object handler, params object[] arguments) => Method.Invoke(handler, BindingFlags.DoNotWrapExceptions, null, arguments, null);
}

/// <summary>One class that handles a message or a request from the client part.</summary>
internal sealed record MessageBinding(Type Class, Type Message, Type? Answer, MethodInfo Method)
{
    public static IEnumerable<MessageBinding> Of(Type type)
    {
        foreach (var contract in type.GetInterfaces().Where(contract => contract.IsGenericType)) {
            var arguments = contract.GetGenericArguments();

            if (contract.GetGenericTypeDefinition() == typeof(IMessageHandler<>)) {
                yield return new(type, arguments[0], null, contract.GetMethod("HandleAsync")!);
            }
            else if (contract.GetGenericTypeDefinition() == typeof(IRequestHandler<,>)) {
                yield return new(type, arguments[0], arguments[1], contract.GetMethod("HandleAsync")!);
            }
        }
    }

    public async ValueTask<object?> RunAsync(object handler, object message, MessageContext context)
    {
        var result = Method.Invoke(handler, BindingFlags.DoNotWrapExceptions, null, [message, context], null)!;

        if (Answer == null) {
            await (ValueTask)result;

            return null;
        }

        // A ValueTask of the answer type: its AsTask method gives a Task with a Result.
        var task = (Task)result.GetType().GetMethod(nameof(ValueTask<object>.AsTask))!.Invoke(result, null)!;
        await task;

        return task.GetType().GetProperty(nameof(Task<object>.Result))!.GetValue(task);
    }
}

/// <summary>One chat command and how its arguments are read, as in the plugin process.</summary>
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

    public string Name => Attribute.Name.ToLowerInvariant();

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

    private static string Label(ParameterInfo parameter) => ValueStore.Words(parameter.Name!, '-');
}

/// <summary>The names that the emulator accepts from a plugin.</summary>
internal static partial class Names
{
    public static readonly HashSet<string> ReservedIds =
    [
        "plus", "admin", "core", "volt", "system", "official", "standard", "plugins", "themes", "releases", "con", "prn", "aux", "nul",
        .. Enumerable.Range(0, 10).SelectMany(number => new[] { $"com{number}", $"lpt{number}" }),
        "ambassador", "avatar", "bot", "camera", "campaign", "catalog", "chat", "club", "command", "furni", "group", "housekeeping", "limit", "moderation", "navigator", "rewardtrack", "room", "staff", "stress",
    ];

    public static bool IsCommand(string name) => CommandRule().IsMatch(name) && name != "commands";

    public static bool IsRconCommand(string pluginId, string name) =>
        Owns(pluginId, name) && name.Length <= 64 && name.All(letter => letter is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '.');

    public static bool IsMessageOf(string pluginId, string name) =>
        MessageRule().IsMatch(name) && name.Length > pluginId.Length && name[pluginId.Length] == '.' && name.StartsWith(pluginId, StringComparison.Ordinal);

    public static string? MessageName(Type type) => type.GetCustomAttribute<MessageAttribute>()?.Name;

    private static bool Owns(string pluginId, string name) => name.StartsWith(pluginId + ".", StringComparison.Ordinal) && name.Length > pluginId.Length + 1;

    [GeneratedRegex(@"^[a-z][a-z0-9]{2,23}\z")]
    public static partial Regex IdRule();

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?\z")]
    public static partial Regex VersionRule();

    [GeneratedRegex(@"^\d{1,4}\.\d{1,4}\z")]
    public static partial Regex SdkRule();

    [GeneratedRegex(@"^[a-z0-9_]{1,32}\z")]
    private static partial Regex CommandRule();

    [GeneratedRegex(@"^[a-z][a-z0-9]{2,23}\.[A-Za-z0-9_.-]{1,64}\z")]
    private static partial Regex MessageRule();
}

/// <summary>Message records as JSON, with the rules of the plugin process: camel case names, enums as names, typed ids as numbers.</summary>
internal static class ClientJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters =
        {
            new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false),
            new IdConverter<PlayerId>(value => new(value), id => id.Value),
            new IdConverter<RoomId>(value => new(value), id => id.Value),
            new IdConverter<FurniId>(value => new(value), id => id.Value),
            new IdConverter<AvatarId>(value => new(value), id => id.Value),
        },
    };

    /// <summary>A body that does not fit the record is null. It comes from a player, so it is not an error of the plugin.</summary>
    public static object? Read(byte[] body, Type type)
    {
        try {
            return JsonSerializer.Deserialize(body, type, Options);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or ArgumentException) {
            return null;
        }
    }

    private sealed class IdConverter<TId>(Func<int, TId> make, Func<TId, int> value) : JsonConverter<TId>
    {
        public override TId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number) ? make(number) : throw new JsonException($"A {typeof(TId).Name} is a whole number.");

        public override void Write(Utf8JsonWriter writer, TId id, JsonSerializerOptions options) => writer.WriteNumberValue(value(id));
    }
}

internal sealed class FakeClient(FakeHotel hotel) : IClientMessages
{
    public bool IsReady(IPlayer player) => hotel.Ready.ContainsKey(player.Id);

    public async ValueTask SendAsync(IPlayer player, object message) => await hotel.SendToClientAsync(player, message, answer: false);
}

internal sealed class FakeQueue(FakeHotel hotel) : IPluginQueue
{
    public void Post(Func<CancellationToken, ValueTask> work) => hotel.Post("posted work", () => work(hotel.Stopping));
}

internal sealed class FakeEventContext(CancellationToken cancellation) : EventContext
{
    public override CancellationToken Cancellation => cancellation;
}

internal sealed class FakeMessageContext(IPlayer player, CancellationToken cancellation) : MessageContext
{
    public override IPlayer Player => player;
    public override CancellationToken Cancellation => cancellation;
}

internal sealed class FakeCommandContext(FakeHotel hotel, FakePlayer player, IReadOnlyList<string> arguments) : CommandContext
{
    public override IPlayer Player => player;
    public override IReadOnlyList<string> Arguments => arguments;
    public override CancellationToken Cancellation => hotel.Stopping;

    public override void Reply(string text) => hotel.Forget(player.WhisperAsync(text), "reply to a command");
}

/// <summary>The time of the fake hotel: the start time plus the fake time that passed. Only <see cref="FakeHotel.AdvanceAsync"/> moves it.</summary>
internal sealed class FakeClock(FakeHotel hotel, DateTimeOffset startsAt) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => startsAt + hotel.Now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => hotel.Now.Ticks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        throw new NotSupportedException("A plugin runs timed work as a [Schedule] job, not with a timer of TimeProvider.");
}

/// <summary>The permission keys that a class declares: on the class itself, or on its <c>const string</c> fields.</summary>
internal static class DeclaredKeys
{
    public static IEnumerable<(string Key, string Description, bool HasNumber)> Of(Type type)
    {
        foreach (var key in type.GetCustomAttributes<PermissionKeyAttribute>()) {
            yield return key.Key.Length > 0
                ? (key.Key, key.Description, key.HasNumber)
                : throw new InvalidOperationException($"[PermissionKey] on {type.Name} has no key. Put it on a const string field, whose value is the key, or give the key.");
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)) {
            foreach (var key in field.GetCustomAttributes<PermissionKeyAttribute>()) {
                yield return field is { IsLiteral: true } && field.FieldType == typeof(string) && field.GetRawConstantValue() is string value
                    ? (key.Key.Length > 0 ? key.Key : value, key.Description, key.HasNumber)
                    : throw new InvalidOperationException($"[PermissionKey] on {type.Name}.{field.Name} needs a const string field.");
            }
        }
    }
}
