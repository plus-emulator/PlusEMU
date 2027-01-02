using System.Text.Json;

namespace Plus.Plugins.Purge;

/// <summary>What a purge can find, in the order in which it is removed.</summary>
internal enum PurgeKind
{
    CatalogOffer,
    CatalogPage,
    Furniture,
    Setting,
    Text,
    PermissionKey,
    OnceKeys,
    Table,
    Folder,

    /// <summary>A hotel resource on record. Nothing in the emulator makes one yet, so a purge keeps it.</summary>
    Resource,
    WiredBox,
    Interaction,
    Ball,
    SavedEvent,
}

/// <summary>Something that points at a thing of the plugin.</summary>
internal readonly record struct PurgeUse(string What, long Count);

/// <summary>One thing that a purge removes or keeps.</summary>
/// <param name="Count">The rows of a table, the number of once-only keys, or 1.</param>
internal sealed record PurgeItem(PurgeKind Kind, string Name, long Count = 1)
{
    /// <summary>The <see cref="Target"/> of a folder item for what earlier purges moved aside and could not delete.</summary>
    public const long RestOfFolder = 1;

    /// <summary>The place in the plan.</summary>
    public int Position { get; init; }

    /// <summary>The id of the row in the table of its kind, or 0 when the name says which one it is.</summary>
    public long Target { get; init; }

    /// <summary>Why it stays. It goes when this is <see cref="PluginReason.None"/>.</summary>
    public PluginReason Keep { get; init; } = PluginReason.None;

    public IReadOnlyList<PurgeUse> Uses { get; init; } = [];

    /// <summary>How much of it was removed, and whether the purge is done with it.</summary>
    public long Removed { get; init; }
    public bool Done { get; init; }

    /// <summary>True for a folder that has the name <see cref="PluginPurge.Aside"/> now.</summary>
    public bool IsAside { get; init; }

    public bool Goes => Keep.Code == ReasonCode.None;

    /// <summary>True when it had to go and is still there.</summary>
    public bool IsLeft => Keep.Code is ReasonCode.CouldNotRemove or ReasonCode.RowsAdded;

    public static string Word(PurgeKind kind) => JsonNamingPolicy.SnakeCaseLower.ConvertName(kind.ToString());

    public object Json => new { kind = Word(Kind), name = Name, count = Count, action = Goes ? "remove" : "keep", reason = Keep.Text, reasonCode = PluginReason.Word(Keep.Code), uses = Uses, done = Done, removed = Removed };
}

/// <summary>The numbers for the question that the owner gets.</summary>
internal sealed record PurgeTotals
{
    /// <summary>What goes.</summary>
    public long Tables { get; init; }
    public long Rows { get; init; }

    /// <summary>The players who have at least one row in a table of the plugin with the player in its key.</summary>
    public long Players { get; init; }

    /// <summary>True when the count of the players took too long. <see cref="Players"/> is 0 then.</summary>
    public bool PlayersUnknown { get; init; }
    public long Settings { get; init; }
    public long Texts { get; init; }
    public long Keys { get; init; }

    /// <summary>What ranks and single players hold of the keys that go, and the limits of ranks.</summary>
    public long RankRights { get; init; }
    public long PlayerRights { get; init; }
    public long RankLimits { get; init; }
    public long OnceKeys { get; init; }
    public long Furniture { get; init; }
    public long Catalog { get; init; }
    public long WiredBoxes { get; init; }
    public long Interactions { get; init; }
    public long Balls { get; init; }
    public long Folders { get; init; }

    /// <summary>What stays.</summary>
    public long KeptFurniture { get; init; }
    public long KeptKeys { get; init; }
    public long KeptOther { get; init; }

    /// <summary>The furni that stay in the hotel without the behaviour that the plugin gave them.</summary>
    public long Furni { get; init; }
}
