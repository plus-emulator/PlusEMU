using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using Plus.Plugin;

namespace Plus.PluginHost;

/// <summary>The settings or the texts of one plugin, as the owner set them.</summary>
internal sealed class ValueStore(string pluginId, Action<string> warn)
{
    private readonly ConcurrentDictionary<string, string> _values = new();
    private int _version;

    public int Version => Volatile.Read(ref _version);

    public string Key(PropertyInfo property) => $"{pluginId}.{SnakeCase(property.Name)}";

    public IEnumerable<(string Key, string Default)> Defaults(Type type)
    {
        var defaults = Activator.CreateInstance(type)!;

        return Properties(type).Select(property => (Key(property), Format(property.GetValue(defaults))));
    }

    public void Set(string key, string value)
    {
        _values[key] = value;
        Interlocked.Increment(ref _version);
    }

    public T Build<T>() where T : class, new()
    {
        var instance = new T();

        foreach (var property in Properties(typeof(T))) {
            if (!_values.TryGetValue(Key(property), out var text)) {
                continue;
            }

            try {
                property.SetValue(instance, Parse(text, property.PropertyType));
            }
            catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or InvalidCastException) {
                warn($"The value '{text}' of '{Key(property)}' is not a valid {property.PropertyType.Name}. The default is used.");
            }
        }

        return instance;
    }

    private static IEnumerable<PropertyInfo> Properties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property is { CanRead: true, CanWrite: true });

    private static string Format(object? value) => value switch
    {
        null => "",
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    private static object Parse(string text, Type type)
    {
        if (type == typeof(string)) {
            return text;
        }

        if (type == typeof(TimeSpan)) {
            return TimeSpan.Parse(text, CultureInfo.InvariantCulture);
        }

        return type.IsEnum ? Enum.Parse(type, text, ignoreCase: true) : Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
    }

    private static string SnakeCase(string name)
    {
        var result = new StringBuilder(name.Length + 4);

        foreach (var character in name) {
            if (char.IsUpper(character) && result.Length > 0) {
                result.Append('_');
            }

            result.Append(char.ToLowerInvariant(character));
        }

        return result.ToString();
    }
}

internal sealed class SettingsHolder<TSettings>(PluginInstance plugin) : ISettings<TSettings>, IChangeListener where TSettings : class, new()
{
    private TSettings? _value;
    private int _version = -1;

    public event Action? Changed;

    public TSettings Value
    {
        get
        {
            var version = plugin.Settings.Version;

            if (_value == null || version != _version) {
                _value = plugin.Settings.Build<TSettings>();
                _version = version;
                plugin.Listen(this);
            }

            return _value;
        }
    }

    public void OnChanged() => Changed?.Invoke();
}

internal interface IChangeListener
{
    void OnChanged();
}

internal sealed class TextsHolder<TTexts>(PluginInstance plugin) : ITexts<TTexts> where TTexts : class, new()
{
    private TTexts? _value;
    private int _version = -1;

    public TTexts Value
    {
        get
        {
            var version = plugin.Texts.Version;

            if (_value == null || version != _version) {
                _value = plugin.Texts.Build<TTexts>();
                _version = version;
            }

            return _value;
        }
    }
}

internal sealed class HostLog(PluginInstance plugin) : IPluginLog
{
    public void Debug(string message) => plugin.Log(Plus.Plugin.Protocol.PluginLogLevel.Debug, message);

    public void Info(string message) => plugin.Log(Plus.Plugin.Protocol.PluginLogLevel.Information, message);

    public void Warning(string message) => plugin.Log(Plus.Plugin.Protocol.PluginLogLevel.Warning, message);

    public void Error(string message) => plugin.Log(Plus.Plugin.Protocol.PluginLogLevel.Error, message);

    public void Error(Exception exception, string message) => plugin.Log(Plus.Plugin.Protocol.PluginLogLevel.Error, $"{message} {exception}");
}
