namespace Plus.Core.Settings;

public interface ISettingsManager
{
    string TryGetValue(string value);
    // Callers that need a compatibility default must distinguish a missing setting from "0".
    string TryGetValue(string value, string defaultValue) => TryGetValue(value);
    // Unlike TryGetValue, absence must stay distinct from an explicit zero override.
    string? GetOptionalValue(string key);
    Task Reload();

    /// <summary>Returns the stored value of a setting. A setting that does not exist is stored with the default first.</summary>
    string Ensure(string key, string defaultValue) => TryGetValue(key, defaultValue);

    /// <summary>Forgets settings whose rows were deleted.</summary>
    void Forget(IReadOnlyCollection<string> keys) { }

    /// <summary>Raised after the settings were read from the database again.</summary>
    event Action? Reloaded
    {
        add { }
        remove { }
    }
}
