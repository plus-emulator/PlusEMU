namespace Plus.Plugin;

/// <summary>Fills named placeholders such as <c>{player}</c> in a text, the same style as in the client part.</summary>
public static class TextFormat
{
    /// <summary>
    /// Replaces each <c>{name}</c> with the property <c>name</c> of <paramref name="values"/>, for example
    /// <c>texts.Value.Given.Format(new { player = "Anna" })</c>. A placeholder without a value stays as it is.
    /// </summary>
    public static string Format(this string text, object values) => throw new NotImplementedException();
}
