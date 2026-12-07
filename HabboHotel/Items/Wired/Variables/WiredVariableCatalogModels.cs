namespace Plus.HabboHotel.Items.Wired.Variables;

public sealed record WiredVariableDescription(WiredVariableDefinition Definition, bool HasValue, bool ReadOnly)
{
    public IReadOnlyDictionary<long, string> TextConnector { get; init; } = new Dictionary<long, string>();
    public bool Interceptable { get; init; }
    // The client only reads this flag to keep a variable out of pickers used outside a running stack (Echo,
    // Variable Changed, FX override/audience, overview holder actions, leaderboard, pointer). Habbo sends it false
    // for every variable, context ones included, so context variables stay pickable there. Only a pointer sets it.
    public bool RequiresExecutionContext => Definition.IsPointer;
    public string? TextConnectorFallback { get; init; }
    public bool HasTextConnectorFallback => TextConnectorFallback is not null;
    public bool HasTextConnector => TextConnector.Count > 0 || HasTextConnectorFallback;
    public bool IsBuiltin { get; init; }
    public bool IsDerived { get; init; }
    /// <summary>Give and Remove Variable can pick it. Giving a quest variable starts its quest.</summary>
    public bool CanCreateAndDelete => IsQuest || !ReadOnly && !IsBuiltin && !IsDerived && Definition.Target is WiredVariableTarget.User or WiredVariableTarget.Furni;
    public bool CanWriteValue => !ReadOnly && HasValue;
    /// <summary>A quest or quest chain variable: its own builtin token reads each player's quest state.</summary>
    public bool IsQuest => !IsDerived && Definition.Link?.Source.Token is { } source && WiredQuestVariables.IsToken(source);
    /// <summary>
    /// A furni or user variable the Variables tab lists holder by holder: one of the room's own boxes, or an echo of one, which shows the
    /// holders of the variable it echoes. A quest variable lists the players in the room who started its quest.
    /// </summary>
    public bool HasHolders => IsQuest || !IsBuiltin && !IsDerived && !Definition.IsPointer && Definition.Target is WiredVariableTarget.User or WiredVariableTarget.Furni
        && (Definition.Link is null || IsEcho);
    /// <summary>A holder variable of its own whose values are kept when the holder leaves.</summary>
    public bool IsPermanent => HasHolders && !IsEcho && Definition.IsDurable;
    public const int EchoAvailability = 21;
    /// <summary>An Echo variable mirrors a variable of its own room.</summary>
    public bool IsEcho => !IsDerived && Definition.Link is { ReadOnly: false } link && link.SourceRoomId == Definition.RoomId;
    /// <summary>The availability the client is told: 21 for an Echo variable, whatever the variable it echoes has.</summary>
    public int WireAvailability => IsEcho ? EchoAvailability : (int)Definition.Availability;
    public bool CanReadTimestamps => !IsBuiltin && !IsDerived;
    /// <summary>A global variable lists canReadCreationTime false and canReadLastUpdateTime true.</summary>
    public bool CanReadCreationTime => CanReadTimestamps && Definition.Target != WiredVariableTarget.Global;
    public bool CanReadLastUpdateTime => CanReadTimestamps;
    // Catalog target/type codes differ from scalar editor target codes.
    public int CatalogTarget => Definition.Target switch
    {
        WiredVariableTarget.Global => 0,
        WiredVariableTarget.User => 1,
        WiredVariableTarget.Furni => 2,
        _ => 3
    };
    public string CatalogId => CatalogPrefix(Definition.Target) + Definition.ItemId;
    private static string CatalogPrefix(WiredVariableTarget target) => target switch
    {
        WiredVariableTarget.User => "user:",
        WiredVariableTarget.Furni => "furni:",
        WiredVariableTarget.Global => "room:",
        _ => "ctx:"
    };
    /// <summary>
    /// The one inverse of <see cref="CatalogId"/>: a definition id ("user:12" is custom:12) or a built-in's own token
    /// ("ctx:internal:@event.transaction_complete.multiplier"). The module still authorizes what the token names.
    /// </summary>
    public static bool TryParseCatalogId(string id, out WiredVariableTarget target, out string token)
    {
        token = "";
        target = default;

        // Habbo's own ids for built-in and smart variables ("-120", "~131").
        if (id is ['-' or '~', ..]) {
            return WiredHabboVariableIds.TryResolve(id, out target, out token);
        }

        foreach (var candidate in Enum.GetValues<WiredVariableTarget>()) {
            var prefix = CatalogPrefix(candidate);

            if (!id.StartsWith(prefix, StringComparison.Ordinal)) {
                continue;
            }

            var rest = id[prefix.Length..];

            if (uint.TryParse(rest, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var itemId)
                && itemId > 0 && itemId.ToString(System.Globalization.CultureInfo.InvariantCulture) == rest) {
                token = "custom:" + itemId;
            }
            else if (rest.Length > 10 && (rest.StartsWith("internal:@", StringComparison.Ordinal) || rest.StartsWith("internal:~", StringComparison.Ordinal))
                && rest.IndexOfAny(['\t', '\r', '\n']) < 0 && !WiredQuestVariables.IsToken(rest)) {
                token = rest;
            }
            else {
                continue;
            }

            target = candidate;

            return true;
        }

        return false;
    }

    /// <summary>
    /// The id Habbo stores in a variable slot of Give Variable, Change Variable Value and Remove Variable. The slot keeps any number, whether or not
    /// a variable has that id, with a "-" or "~" in front or not. A number is stored in its plain form, after its prefix ("+5" and "007" as "5", "-007" as "-7",
    /// "~+5" as "~5", "-00" as "-0", an Arabic digit as its value). Any other text, and a number a long cannot hold, is stored as "0", the id of no
    /// variable. A catalog id of this hotel is a variable id and stays.
    /// </summary>
    public static string StoredId(string id)
    {
        if (TryParseCatalogId(id, out _, out _)) {
            return id;
        }

        var prefix = id is ['-' or '~', ..] ? id[..1] : "";

        return TryParseJavaLong(id[prefix.Length..], out var number)
            ? prefix + number.ToString(System.Globalization.CultureInfo.InvariantCulture) : WiredVariableAbsent.WireId;
    }

    // Java's Long.parseLong: an optional sign, then decimal digits of any script, within the range of a long.
    private static bool TryParseJavaLong(string text, out long value)
    {
        value = 0;
        var index = text.Length > 0 && text[0] is '-' or '+' ? 1 : 0;

        if (index == text.Length) {
            return false;
        }

        var negative = text[0] == '-';
        UInt128 magnitude = 0;

        for (; index < text.Length; index++) {
            var digit = System.Globalization.CharUnicodeInfo.GetDecimalDigitValue(text[index]);

            if (digit < 0) {
                return false;
            }

            magnitude = magnitude * 10 + (uint)digit;

            if (magnitude > (UInt128)long.MaxValue + 1) {
                return false;
            }
        }

        if (!negative && magnitude > (UInt128)long.MaxValue) {
            return false;
        }

        value = negative ? unchecked((long)(0 - (ulong)magnitude)) : (long)magnitude;

        return true;
    }

    public int Hash
    {
        get
        {
            var hash = StableHash(CatalogId);

            foreach (var value in new[] { StableHash(Definition.Name), CatalogTarget, (int)Definition.Availability, CatalogTarget,
                HasValue ? 1 : 0, HasTextConnector ? 2 : 0, ReadOnly ? 4 : 0, IsBuiltin ? 1 : 0, IsDerived ? 1 : 0,
                RequiresExecutionContext ? 1 : 0 }) {
                hash = unchecked(hash * 31 + value);
            }

            foreach (var (key, value) in WiredTextConnector.ToWire(TextConnector)) {
                hash = unchecked(hash * 31 + key);
                hash = unchecked(hash * 31 + StableHash(value));
            }

            if (HasTextConnector) {
                hash = unchecked(hash * 31 + (HasTextConnectorFallback ? 1 : 0));

                if (HasTextConnectorFallback) {
                    hash = unchecked(hash * 31 + StableHash(TextConnectorFallback!));
                }
            }

            return hash;
        }
    }
    private static int StableHash(string text)
    {
        var hash = 0;

        foreach (var character in text) {
            hash = unchecked(hash * 31 + character);
        }

        return hash;
    }
}

/// <summary>A request-scoped, authorized catalog. Hashes are deterministic across processes.</summary>
public sealed class WiredVariableCatalog(IReadOnlyList<WiredVariableDescription> variables)
{
    public IReadOnlyList<WiredVariableDescription> Variables { get; } = variables;
    public int Hash => Variables.Aggregate(Variables.Count, (hash, variable) => unchecked(hash * 31 + variable.Hash));
    public WiredVariableDescription? Find(string id) => Variables.FirstOrDefault(x => x.CatalogId == id);
    public IReadOnlyList<WiredVariableCatalogDiff> Diff(IReadOnlyDictionary<string, int> known)
    {
        var current = Variables.ToDictionary(x => x.CatalogId);
        var removed = known.Keys.Where(x => !current.ContainsKey(x)).Order(StringComparer.Ordinal).ToArray();
        var changed = Variables.Where(x => !known.TryGetValue(x.CatalogId, out var hash) || x.Hash != hash).ToArray();

        return [new WiredVariableCatalogDiff(Hash, true, removed, changed)];
    }
}
public sealed record WiredVariableCatalogDiff(int Hash, bool LastChunk, IReadOnlyList<string> Removed,
    IReadOnlyList<WiredVariableDescription> Changed);
public sealed record WiredVariableMenuSnapshot(uint RoomId, IReadOnlyList<WiredVariableDescription> Definitions,
    IReadOnlyList<WiredVariableStoredHolder> Assignments);
public sealed record WiredVariableStoredHolder(WiredVariableKey Key, string Name, WiredVariableValue Value);
public sealed record WiredVariableHolderPage(int Total, int Page, int PageSize, IReadOnlyList<WiredVariableStoredHolder> Holders);

internal static class WiredVariablePaging
{
    // Sorts 0 to 2 are the editor's own (value up, value down, name); every other sort orders by holder id.
    public const int ValueAscending = 0, ValueDescending = 1, CreatedAscending = 3, CreatedDescending = 4, UpdatedAscending = 5, UpdatedDescending = 6;

    public static WiredVariableHolderPage Page(IEnumerable<WiredVariableStoredHolder> values, int page, int size, int sort)
    {
        page = Math.Max(1, page);
        size = Math.Clamp(size, 1, 200);
        var ordered = sort switch
        {
            0 => values.OrderBy(x => x.Value.Value).ThenBy(x => x.Key.HolderId),
            1 => values.OrderByDescending(x => x.Value.Value).ThenBy(x => x.Key.HolderId),
            2 => values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Key.HolderId),
            CreatedAscending => values.OrderBy(x => x.Value.CreatedAt).ThenBy(x => x.Key.HolderId),
            CreatedDescending => values.OrderByDescending(x => x.Value.CreatedAt).ThenBy(x => x.Key.HolderId),
            UpdatedAscending => values.OrderBy(x => x.Value.UpdatedAt).ThenBy(x => x.Key.HolderId),
            UpdatedDescending => values.OrderByDescending(x => x.Value.UpdatedAt).ThenBy(x => x.Key.HolderId),
            _ => values.OrderBy(x => x.Key.HolderId)
        };
        var all = ordered.ToArray();
        var offset = (int)Math.Min((long)(page - 1) * size, all.Length);

        return new(all.Length, page, size, all.Skip(offset).Take(size).ToArray());
    }
}

/// <summary>The picker's "no variable" sentinel (WiredVariable "n"); an empty id means the same.</summary>
public static class WiredVariableAbsent
{
    public const string Id = "n";
    /// <summary>The wire id of a slot that names no variable. The client's own constant is "n"; the official hotel's editor frames carry "0".</summary>
    public const string WireId = "0";
    public static bool Is(string? id) => string.IsNullOrEmpty(id) || id == Id || id == WireId;
}
