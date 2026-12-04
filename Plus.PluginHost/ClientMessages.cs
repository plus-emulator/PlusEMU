using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>One class of a plugin that handles a message from its client part, and how to call it.</summary>
/// <param name="Run">Runs the handler and returns the answer of a request handler, or null.</param>
internal sealed record MessageBinding(Type Class, Type Message, Func<object, object, MessageContext, ValueTask<object?>> Run)
{
    /// <summary>The message handlers and request handlers that a plugin class implements, with the message type and the answer type, if any.</summary>
    public static IEnumerable<(Type Message, Type? Answer, Func<object, object, MessageContext, ValueTask<object?>> Run)> Of(Type type)
    {
        foreach (var contract in type.GetInterfaces().Where(contract => contract.IsGenericType)) {
            var arguments = contract.GetGenericArguments();

            if (contract.GetGenericTypeDefinition() == typeof(IMessageHandler<>)) {
                yield return (arguments[0], null, Bind(nameof(BindMessage), arguments));
            }
            else if (contract.GetGenericTypeDefinition() == typeof(IRequestHandler<,>)) {
                yield return (arguments[0], arguments[1], Bind(nameof(BindRequest), arguments));
            }
        }
    }

    private static Func<object, object, MessageContext, ValueTask<object?>> Bind(string method, Type[] arguments) =>
        (Func<object, object, MessageContext, ValueTask<object?>>)typeof(MessageBinding).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(arguments).Invoke(null, null)!;

    private static Func<object, object, MessageContext, ValueTask<object?>> BindMessage<TMessage>() where TMessage : class =>
        async (handler, message, context) =>
        {
            await ((IMessageHandler<TMessage>)handler).HandleAsync((TMessage)message, context);

            return null;
        };

    private static Func<object, object, MessageContext, ValueTask<object?>> BindRequest<TRequest, TAnswer>() where TRequest : class, IRequest<TAnswer> where TAnswer : class =>
        async (handler, request, context) => await ((IRequestHandler<TRequest, TAnswer>)handler).HandleAsync((TRequest)request, context);
}

/// <summary>
/// How message records become JSON and back: property names in camel case, enums as their names, typed ids as numbers.
/// A body from a client must fit the record: a missing value, a null where the record has none, or a wrong type drops the message.
/// </summary>
internal static class ClientJson
{
    private static readonly ConcurrentDictionary<Type, string?> Names = new();

    public static JsonSerializerOptions NewOptions() => new()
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

    /// <summary>The name in the <see cref="MessageAttribute"/> of a record, or null.</summary>
    public static string? NameOf(Type type) => Names.GetOrAdd(type, record => record.GetCustomAttribute<MessageAttribute>()?.Name);

    private sealed class IdConverter<TId>(Func<int, TId> make, Func<TId, int> value) : JsonConverter<TId>
    {
        public override TId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number) ? make(number) : throw new JsonException($"A {typeof(TId).Name} is a whole number.");

        public override void Write(Utf8JsonWriter writer, TId id, JsonSerializerOptions options) => writer.WriteNumberValue(value(id));
    }
}

internal sealed class HostClientMessages(PluginInstance plugin) : IClientMessages
{
    public bool IsReady(IPlayer player) => plugin.IsReady(player.Id.Value);

    public ValueTask SendAsync(IPlayer player, object message) => plugin.SendToClientAsync(player.Id.Value, message, 0);
}

internal sealed class HostMessageContext(IPlayer player, CancellationToken cancellation) : MessageContext
{
    public override IPlayer Player => player;
    public override CancellationToken Cancellation => cancellation;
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
