using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Plus.Plugin;

/// <summary>Fills named placeholders such as <c>{player}</c> in a text, the same style as in the client part.</summary>
public static partial class TextFormat
{
    /// <summary>
    /// Replaces each <c>{name}</c> with the property <c>name</c> of <paramref name="values"/>, for example
    /// <c>texts.Value.Given.Format(new { player = "Anna" })</c>. A placeholder without a value stays as it is.
    /// Names ignore case. Numbers use the invariant culture, a date is written as <c>2026-12-07 12:00:00</c>.
    /// A dictionary of names and values works too.
    /// </summary>
    public static string Format(this string text, object values)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(values);
        var named = Named(values);

        return Placeholder().Replace(text, match => named.TryGetValue(match.Groups[1].Value, out var value) ? Show(value) : match.Value);
    }

    private static Dictionary<string, object?> Named(object values)
    {
        if (values is IDictionary dictionary) {
            var fromDictionary = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

            foreach (DictionaryEntry entry in dictionary) {
                fromDictionary[Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? ""] = entry.Value;
            }

            return fromDictionary;
        }

        return values.GetType().GetProperties()
            .Where(property => property.GetIndexParameters().Length == 0)
            .ToDictionary(property => property.Name, property => property.GetValue(values), StringComparer.OrdinalIgnoreCase);
    }

    private static string Show(object? value) => value switch
    {
        null => "",
        DateTime time => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset time => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    [GeneratedRegex(@"\{([A-Za-z_][A-Za-z0-9_]*)\}")]
    private static partial Regex Placeholder();
}
