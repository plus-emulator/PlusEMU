namespace Plus.Plugin;

/// <summary>
/// Marks a class whose properties are settings of the plugin. The owner changes them without a rebuild.
/// The property values in the class are the defaults.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SettingsAttribute : Attribute;

public interface ISettings<out TSettings> where TSettings : class, new()
{
    /// <summary>The values right now. Read it each time you need a value.</summary>
    TSettings Value { get; }

    /// <summary>Raised on the plugin's queue after the owner changed a value.</summary>
    event Action? Changed;
}

/// <summary>
/// Marks a class whose string properties are texts of the plugin. The owner can translate them.
/// The property values in the class are the defaults.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class TextsAttribute : Attribute;

public interface ITexts<out TTexts> where TTexts : class, new()
{
    TTexts Value { get; }
}

public interface IPluginLog
{
    void Debug(string message);
    void Info(string message);
    void Warning(string message);
    void Error(string message);
    void Error(Exception exception, string message);
}
