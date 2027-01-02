namespace Plus.Core.Language;

public interface ILanguageManager
{
    string TryGetValue(string value);
    Task Reload();

    /// <summary>Returns the stored text for a key. A text that does not exist is stored with the default first.</summary>
    string Ensure(string key, string defaultValue) => defaultValue;

    /// <summary>Forgets texts whose rows were deleted.</summary>
    void Forget(IReadOnlyCollection<string> keys) { }

    /// <summary>Raised after the texts were read from the database again.</summary>
    event Action? Reloaded
    {
        add { }
        remove { }
    }
}
