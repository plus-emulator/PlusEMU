using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Plus.Plugin.Contract;

/// <summary>Writes <c>messages.json</c>: the message records of a plugin, so the build of its client part can make types from them.</summary>
public static class MessageContract
{
    public const int Format = 1;

    private const string Carried = "Use bool, int, long, double, string, DateTime, a typed id such as PlayerId, an enum, a list of these or another record.";

    private static readonly Dictionary<Type, string> Simple = new()
    {
        [typeof(bool)] = "bool",
        [typeof(int)] = "int",
        [typeof(long)] = "long",
        [typeof(double)] = "double",
        [typeof(string)] = "string",
        [typeof(DateTime)] = "DateTime",
        [typeof(DateTimeOffset)] = "DateTime",
        [typeof(PlayerId)] = nameof(PlayerId),
        [typeof(RoomId)] = nameof(RoomId),
        [typeof(FurniId)] = nameof(FurniId),
        [typeof(AvatarId)] = nameof(AvatarId),
    };

    private static readonly HashSet<Type> Lists =
        [typeof(IReadOnlyList<>), typeof(IReadOnlyCollection<>), typeof(IEnumerable<>), typeof(IList<>), typeof(ICollection<>), typeof(List<>)];

    /// <summary>The text of <c>messages.json</c>, or null when the plugin has no messages and no <c>messages</c> number.</summary>
    /// <exception cref="MessageContractException">A record breaks a rule of the contract.</exception>
    public static string? Write(IReadOnlyCollection<Type> types, string pluginId, int messagesNumber)
    {
        var errors = new List<string>();
        var handled = types.SelectMany(type => type.GetInterfaces())
            .Where(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IMessageHandler<>))
            .Select(contract => contract.GetGenericArguments()[0])
            .ToHashSet();
        var records = types.Where(type => type.GetCustomAttribute<MessageAttribute>() != null || AnswerOf(type) != null)
            .Distinct()
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();

        if (records.Count == 0 && messagesNumber == 0) {
            return null;
        }

        var names = new Dictionary<string, Type>(StringComparer.Ordinal);
        var toClient = new List<(string Name, Type Type)>();
        var fromClient = new List<(string Name, Type Type)>();
        var requests = new List<(string Name, Type Type, Type Answer)>();
        var shapes = new Shapes(errors);

        foreach (var record in records) {
            var answer = AnswerOf(record);

            if (record.GetCustomAttribute<MessageAttribute>()?.Name is not { } name) {
                errors.Add($"{record.Name} implements IRequest<{answer!.Name}> and needs [Message(\"{pluginId}.<name>\")].");

                continue;
            }

            if (!name.StartsWith(pluginId + ".", StringComparison.Ordinal)) {
                errors.Add($"{record.Name} has the message name '{name}'. A message name of this plugin must start with '{pluginId}.'.");

                continue;
            }

            if (!names.TryAdd(name, record)) {
                errors.Add($"{names[name].Name} and {record.Name} have the same message name '{name}'.");

                continue;
            }

            shapes.Add(record);

            if (answer != null) {
                shapes.Add(answer);
                requests.Add((name, record, answer));
            }
            else if (handled.Contains(record)) {
                fromClient.Add((name, record));
            }
            else {
                toClient.Add((name, record));
            }
        }

        if (errors.Count > 0) {
            throw new MessageContractException(errors);
        }

        return Json(pluginId, messagesNumber, toClient, fromClient, requests, shapes);
    }

    /// <summary>The answer type of a request record, from its <see cref="IRequest{TAnswer}"/>.</summary>
    private static Type? AnswerOf(Type type) => type.GetInterfaces()
        .FirstOrDefault(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IRequest<>))
        ?.GetGenericArguments()[0];

    private static string Json(string pluginId, int messagesNumber, List<(string Name, Type Type)> toClient, List<(string Name, Type Type)> fromClient,
        List<(string Name, Type Type, Type Answer)> requests, Shapes shapes)
    {
        var buffer = new MemoryStream();
        var options = new JsonWriterOptions { Indented = true, IndentSize = 2, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        using (var json = new Utf8JsonWriter(buffer, options)) {
            json.WriteStartObject();
            json.WriteString("$comment", "Written by the build from the [Message] records. Do not edit.");
            json.WriteNumber("format", Format);
            json.WriteString("plugin", pluginId);
            json.WriteNumber("messages", messagesNumber);
            WriteList(json, "toClient", toClient.Select(message => (message.Name, message.Type, (Type?)null)));
            WriteList(json, "fromClient", fromClient.Select(message => (message.Name, message.Type, (Type?)null)));
            WriteList(json, "requests", requests.Select(request => (request.Name, request.Type, (Type?)request.Answer)));
            json.WriteStartObject("types");

            foreach (var (name, shape) in shapes.All.OrderBy(pair => pair.Key, StringComparer.Ordinal)) {
                json.WriteStartObject(name);
                shape(json);
                json.WriteEndObject();
            }

            json.WriteEndObject();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    private static void WriteList(Utf8JsonWriter json, string list, IEnumerable<(string Name, Type Type, Type? Answer)> messages)
    {
        json.WriteStartArray(list);

        foreach (var (name, type, answer) in messages.OrderBy(message => message.Name, StringComparer.Ordinal)) {
            json.WriteStartObject();
            json.WriteString("name", name);
            json.WriteString("type", type.Name);

            if (answer != null) {
                json.WriteString("answer", answer.Name);
            }

            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    /// <summary>The records and enums that the messages use, each written once under its C# name.</summary>
    private sealed class Shapes(List<string> errors)
    {
        private readonly NullabilityInfoContext _nullability = new();
        private readonly Dictionary<string, Type> _owners = new(StringComparer.Ordinal);

        public Dictionary<string, Action<Utf8JsonWriter>> All { get; } = new(StringComparer.Ordinal);

        public void Add(Type type)
        {
            if (_owners.TryGetValue(type.Name, out var known)) {
                if (known != type) {
                    errors.Add($"Two message types are named {type.Name}: {known.FullName} and {type.FullName}. Give one of them another name.");
                }

                return;
            }

            _owners[type.Name] = type;

            if (type.IsEnum) {
                var members = Enum.GetNames(type);
                All[type.Name] = json =>
                {
                    json.WriteString("kind", "enum");
                    json.WriteStartArray("members");

                    foreach (var member in members) {
                        json.WriteStringValue(member);
                    }

                    json.WriteEndArray();
                };

                return;
            }

            var fields = Fields(type).ToList();
            All[type.Name] = json =>
            {
                json.WriteString("kind", "record");
                json.WriteStartArray("fields");

                foreach (var (name, text, optional) in fields) {
                    json.WriteStartObject();
                    json.WriteString("name", name);
                    json.WriteString("type", text);

                    if (optional) {
                        json.WriteBoolean("optional", true);
                    }

                    json.WriteEndObject();
                }

                json.WriteEndArray();
            };
        }

        /// <summary>The public properties in the order of the constructor parameters, as JSON writes them.</summary>
        private IEnumerable<(string Name, string Type, bool Optional)> Fields(Type record)
        {
            var parameters = record.GetConstructors().MaxBy(constructor => constructor.GetParameters().Length)?.GetParameters() ?? [];
            var properties = record.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.GetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0)
                .Select(property => (Property: property, Parameter: parameters.FirstOrDefault(parameter => string.Equals(parameter.Name, property.Name, StringComparison.OrdinalIgnoreCase))))
                .OrderBy(pair => pair.Parameter?.Position ?? int.MaxValue)
                .ThenBy(pair => pair.Property.MetadataToken);

            foreach (var (property, parameter) in properties) {
                var text = Text(property.PropertyType, _nullability.Create(property), $"{record.Name}.{property.Name}");

                if (text != null) {
                    yield return (JsonNamingPolicy.CamelCase.ConvertName(property.Name), text, parameter?.HasDefaultValue == true);
                }
            }
        }

        private string? Text(Type type, NullabilityInfo nullability, string field)
        {
            if (Nullable.GetUnderlyingType(type) is { } inner) {
                return Text(inner, nullability, field) + "?";
            }

            var text = BaseText(type, nullability, field);

            return text != null && !type.IsValueType && nullability.ReadState == NullabilityState.Nullable ? text + "?" : text;
        }

        private string? BaseText(Type type, NullabilityInfo nullability, string field)
        {
            if (Simple.TryGetValue(type, out var simple)) {
                return simple;
            }

            if (type.IsArray && type.GetArrayRank() == 1) {
                return Text(type.GetElementType()!, nullability.ElementType!, field) + "[]";
            }

            if (type.IsGenericType && Lists.Contains(type.GetGenericTypeDefinition())) {
                return Text(type.GetGenericArguments()[0], nullability.GenericTypeArguments[0], field) + "[]";
            }

            if (type.IsEnum || (type is { IsClass: true, IsAbstract: false, IsGenericType: false } && type.Namespace?.StartsWith("System", StringComparison.Ordinal) != true)
                || (type is { IsValueType: true, IsPrimitive: false, IsGenericType: false } && type.Namespace?.StartsWith("System", StringComparison.Ordinal) != true)) {
                Add(type);

                return type.Name;
            }

            errors.Add($"{field} has the type {Display(type)}, which a message cannot carry. {Carried}");

            return null;
        }

        private static string Display(Type type) => type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(Display))}>"
            : type.Name;
    }
}

/// <summary>The records of the plugin break rules of the contract. <see cref="Errors"/> has one text per mistake.</summary>
public sealed class MessageContractException(IReadOnlyList<string> errors) : Exception(string.Join(Environment.NewLine, errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}
