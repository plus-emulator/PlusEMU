using System.Globalization;
using System.Reflection;
using System.Text;

namespace Plus.Plugin.Testing;

/// <summary>The settings or the texts of the plugin, as the owner set them. Same keys and same parsing as in the plugin process.</summary>
internal sealed class ValueStore(string pluginId, Action<string> warn)
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public int Version { get; private set; }

    public string Key(string name) => $"{pluginId}.{name}";

    public bool Has(string key) => _values.ContainsKey(key);

    public IEnumerable<(string Key, string Default)> Defaults(Type type)
    {
        var defaults = Activator.CreateInstance(type)!;

        return Properties(type).Select(property => (Key(SnakeCase(property.Name)), Format(property.GetValue(defaults))));
    }

    public void Set(string key, string value)
    {
        _values[key] = value;
        Version++;
    }

    public T Build<T>() where T : class, new()
    {
        var instance = new T();

        foreach (var property in Properties(typeof(T))) {
            var key = Key(SnakeCase(property.Name));

            if (!_values.TryGetValue(key, out var text)) {
                continue;
            }

            try {
                property.SetValue(instance, Parse(text, property.PropertyType));
            }
            catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or InvalidCastException) {
                warn($"The value '{text}' of '{key}' is not a valid {property.PropertyType.Name}. The default is used.");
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

    public static string SnakeCase(string name) => Words(name, '_');

    public static string Words(string name, char separator)
    {
        var result = new StringBuilder(name.Length + 4);

        foreach (var character in name) {
            if (char.IsUpper(character) && result.Length > 0) {
                result.Append(separator);
            }

            result.Append(char.ToLowerInvariant(character));
        }

        return result.ToString();
    }
}

internal sealed class SettingsHolder<TSettings>(FakeHotel hotel) : ISettings<TSettings>, IChangeListener where TSettings : class, new()
{
    private (int Version, TSettings Value)? _current;

    public event Action? Changed;

    public TSettings Value
    {
        get
        {
            var version = hotel.Settings.Version;

            // Only a holder that was read hears of changes, as in the plugin process.
            if (_current is not { } current || current.Version != version) {
                _current = current = (version, hotel.Settings.Build<TSettings>());
                hotel.Listen(this);
            }

            return current.Value;
        }
    }

    public void OnChanged() => Changed?.Invoke();
}

internal interface IChangeListener
{
    void OnChanged();
}

internal sealed class TextsHolder<TTexts>(FakeHotel hotel) : ITexts<TTexts> where TTexts : class, new()
{
    private (int Version, TTexts Value)? _current;

    public TTexts Value
    {
        get
        {
            var version = hotel.Texts.Version;

            if (_current is not { } current || current.Version != version) {
                _current = current = (version, hotel.Texts.Build<TTexts>());
            }

            return current.Value;
        }
    }
}

internal sealed class FakeLog(FakeHotel hotel) : IPluginLog
{
    public void Debug(string message) => hotel.AddLog(PluginLogLevel.Debug, message);

    public void Info(string message) => hotel.AddLog(PluginLogLevel.Info, message);

    public void Warning(string message) => hotel.AddLog(PluginLogLevel.Warning, message);

    public void Error(string message) => hotel.AddLog(PluginLogLevel.Error, message);

    public void Error(Exception exception, string message) => hotel.AddLog(PluginLogLevel.Error, $"{message} {exception}");
}
