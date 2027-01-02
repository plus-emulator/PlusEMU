using Plus.Core;
using System.Data;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Plus.Database;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Dapper;

namespace Plus.HabboHotel.Items;

public class ItemDataManager : IItemDataManager, IStartable
{
    private readonly ILogger<ItemDataManager> _logger;
    private readonly IDatabase _database;
    private readonly Lock _swap = new();
    private readonly List<Change> _changes = [];
    public Dictionary<int, uint> Gifts { get; private set; } = new(0); //<SpriteId, Item>
    public Dictionary<uint, ItemDefinition> Items { get; private set; } = new(0);

    public ItemDataManager(ILogger<ItemDataManager> logger, IDatabase database)
    {
        _logger = logger;
        _database = database;
    }

    public int StartOrder => 10;
    public Task Start() => LoadAsync();

    public void Init() => LoadAsync().GetAwaiter().GetResult();

    private async Task LoadAsync()
    {
        var changedSince = Changes;
        using var connection = _database.Connection();
        using var reader = await connection.ExecuteReaderAsync("SELECT * FROM `furniture`").ConfigureAwait(false);
        await LoadRowsAsync(reader, changedSince).ConfigureAwait(false);
    }

    /// <summary>How many times the loaded rows were changed. A reload notes it before it reads the table <c>furniture</c>.</summary>
    internal int Changes
    {
        get
        {
            lock (_swap) {
                return _changes.Count;
            }
        }
    }

    internal void Load(DataTable? itemData) => Load(itemData, Changes);

    // Builds new tables and swaps them in, so a reload never shows readers a half-loaded furniture table. Rows that were added or deleted
    // after the read began are added or left out here, because the read may not have seen that.
    internal void Load(DataTable? itemData, int changedSince)
    {
        using var reader = itemData?.CreateDataReader();
        LoadRowsAsync(reader, changedSince).GetAwaiter().GetResult();
    }

    private async Task LoadRowsAsync(IDataReader? reader, int changedSince)
    {
        var gifts = new Dictionary<int, uint>();
        var items = new Dictionary<uint, ItemDefinition>();
        var furnidataDirections = new Dictionary<string, int>(StringComparer.Ordinal);
        var withoutFurnidata = new List<ItemDefinition>();

        if (reader != null) {
            var columns = Columns(reader);
            var row = new FurnitureRow(reader, columns);
            var names = new HashSet<string>(StringComparer.Ordinal);

            while (reader is System.Data.Common.DbDataReader db ? await db.ReadAsync().ConfigureAwait(false) : reader.Read()) {
                try {
                    var definition = Read(row);
                    definition.ProductType = Share(names, definition.ProductType);
                    definition.InteractionName = Share(names, definition.InteractionName);
                    definition.FurniLine = Share(names, definition.FurniLine);

                    // Rows sharing a classname take the defaultdir of its furnidata row.
                    if (row.Has("has_furnidata")) {
                        if (FurnitureNumbers.BooleanFromCell(row["has_furnidata"])) {
                            furnidataDirections[definition.ItemName] = definition.DefaultDirection;
                        }
                        else {
                            withoutFurnidata.Add(definition);
                        }
                    }

                    gifts.TryAdd(definition.SpriteId, definition.Id);
                    items.Add(definition.Id, definition);
                }
                // A bad row is skipped: reloads also run in the background, where waiting for a key would hang them.
                catch (Exception e) {
                    _logger.LogError(e, "Skipped furniture #{Id}: the row has invalid data", row["id"]);
                }
            }
        }

        foreach (var definition in withoutFurnidata) {
            if (furnidataDirections.TryGetValue(definition.ItemName, out var direction)) {
                definition.DefaultDirection = direction;
            }
        }

        lock (_swap) {
            foreach (var change in _changes.Skip(changedSince)) {
                foreach (var definition in ReadAdded(change.Added)) {
                    if (items.TryAdd(definition.Id, definition)) {
                        gifts.TryAdd(definition.SpriteId, definition.Id);
                    }
                }

                foreach (var id in change.Removed) {
                    items.Remove(id);
                }
            }

            Gifts = gifts.Values.All(items.ContainsKey) ? gifts : GiftsOf(items);
            Items = items;
        }

        _logger.LogInformation("Item Manager -> LOADED");
    }

    private static string Share(HashSet<string> names, string value)
    {
        if (names.TryGetValue(value, out var existing)) {
            return existing;
        }

        names.Add(value);

        return value;
    }

    private static Dictionary<string, int> Columns(IDataReader reader) =>
        Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, StringComparer.OrdinalIgnoreCase);

    private readonly record struct FurnitureRow(IDataRecord Record, Dictionary<string, int> Columns)
    {
        public object this[string name] => Record[Columns[name]];
        public bool Has(string name) => Columns.ContainsKey(name);
    }

    private static IEnumerable<ItemDefinition> ReadAdded(DataTable table)
    {
        if (table.Rows.Count == 0) {
            yield break;
        }

        using var reader = table.CreateDataReader();
        var row = new FurnitureRow(reader, Columns(reader));

        while (reader.Read()) {
            yield return Read(row);
        }
    }

    private static ItemDefinition Read(FurnitureRow row)
    {
        var productType = Convert.ToString(row["type"])?.ToLowerInvariant() ?? "s";

        var itemName = Convert.ToString(row["item_name"]) ?? string.Empty;
        var interaction = Convert.ToString(row["interaction_type"]) ?? string.Empty;
        var vending = Convert.ToString(row["vending_ids"]);
        var heights = Convert.ToString(row["height_adjustable"]);
        var wiredType = ReadWiredType(row["wired_id"]);
        var custom = row.Has("custom_params") ? Convert.ToString(row["custom_params"], CultureInfo.InvariantCulture) ?? "" : "";

        var publicName = Convert.ToString(row["public_name"]) ?? string.Empty;
        var furniName = row.Has("name") ? Convert.ToString(row["name"]) ?? "" : "";

        var definition = new ItemDefinition
        {
            Id = Convert.ToUInt32(row["id"]),
            SpriteId = Convert.ToInt32(row["sprite_id"]),
            ItemName = itemName,
            PublicName = publicName,
            FurniName = furniName == publicName ? publicName : furniName,
            ProductType = productType,
            Type = productType == "s" ? ItemType.Floor : ItemType.Wall,
            Width = Convert.ToInt32(row["width"]),
            Length = Convert.ToInt32(row["length"]),
            Height = FurnitureNumbers.FromCell(row["stack_height"]),
            Stackable = FurnitureNumbers.BooleanFromCell(row["can_stack"]),
            Walkable = FurnitureNumbers.BooleanFromCell(row["is_walkable"]),
            IsSeat = FurnitureNumbers.BooleanFromCell(row["can_sit"]),
            AllowEcotronRecycle = FurnitureNumbers.BooleanFromCell(row["allow_recycle"]),
            AllowTrade = FurnitureNumbers.BooleanFromCell(row["allow_trade"]),
            AllowMarketplaceSell = FurnitureNumbers.BooleanFromCell(row["allow_marketplace_sell"]),
            AllowGift = FurnitureNumbers.BooleanFromCell(row["allow_gift"]),
            AllowInventoryStack = FurnitureNumbers.BooleanFromCell(row["allow_inventory_stack"]),
            InteractionType = ReadInteractionType(itemName, interaction, wiredType),
            WiredType = wiredType,
            InteractionName = interaction,
            BehaviourData = Convert.ToInt32(row["behaviour_data"]),
            Modes = Convert.ToInt32(row["interaction_modes_count"]),
            EffectId = Convert.ToInt32(row["effect_id"]),
            IsRare = FurnitureNumbers.BooleanFromCell(row["is_rare"]),
            ExtraRot = FurnitureNumbers.BooleanFromCell(row["extra_rot"]),
            FurniLine = row.Has("furni_line") ? Convert.ToString(row["furni_line"], CultureInfo.InvariantCulture) ?? "" : "",
            Directions = FurnitureDirections.For(itemName),
            DefaultDirection = row.Has("default_dir") && row["default_dir"] is not DBNull ? Convert.ToInt32(row["default_dir"], CultureInfo.InvariantCulture) : 0,
            FigureSetIds = custom.Length == 0 ? [] : ReadFigureSetIds(custom),
            BreedingPetType = ReadBreedingPetType(itemName, custom),
            BreedingBabyType = ReadBreedingPetType(itemName, custom, 2),
            PetPackage = (custom.Length == 0 ? null : ReadPetPackage(custom)) ?? PetPackage.Hatchling(itemName),
            Revision = row.Has("revision") && row["revision"] is not DBNull ? Convert.ToInt32(row["revision"], CultureInfo.InvariantCulture) : 0,
            CustomParams = custom,
            SpecialType = row.Has("special_type") && row["special_type"] is not DBNull ? Convert.ToInt32(row["special_type"], CultureInfo.InvariantCulture) : 1,
        };

        if (vending is { Length: > 0 } and not "0") {
            definition.VendingIds = vending.Split(",").Select(FurnitureNumbers.ParseInt).ToList();
        }

        if (heights is { Length: > 0 } and not "0") {
            definition.AdjustableHeights = heights.Split(",").Select(FurnitureNumbers.Parse).ToList();
        }

        return definition;
    }

    /// <summary>Adds the definitions of new furniture rows to the loaded ones. A definition that is loaded already keeps its object.</summary>
    internal void Add(DataTable rows)
    {
        lock (_swap) {
            _changes.Add(new(rows, []));
            var items = new Dictionary<uint, ItemDefinition>(Items);
            var gifts = new Dictionary<int, uint>(Gifts);

            foreach (var definition in ReadAdded(rows)) {
                if (items.TryAdd(definition.Id, definition)) {
                    gifts.TryAdd(definition.SpriteId, definition.Id);
                }
            }

            Gifts = gifts;
            Items = items;
        }
    }

    /// <summary>Forgets the definitions of furniture rows that were deleted, also when a reload read them before that.</summary>
    internal void Remove(IReadOnlyCollection<uint> ids)
    {
        if (ids.Count == 0) {
            return;
        }

        lock (_swap) {
            _changes.Add(new(new(), ids));
            var items = Items.Where(item => !ids.Contains(item.Key)).ToDictionary();
            Gifts = GiftsOf(items);
            Items = items;
        }
    }

    private static Dictionary<int, uint> GiftsOf(Dictionary<uint, ItemDefinition> items)
    {
        var gifts = new Dictionary<int, uint>();

        foreach (var definition in items.Values) {
            gifts.TryAdd(definition.SpriteId, definition.Id);
        }

        return gifts;
    }

    /// <summary>One change of the loaded rows: rows that a plugin added, or the ids of rows that were deleted.</summary>
    private readonly record struct Change(DataTable Added, IReadOnlyCollection<uint> Removed);

    public ItemDefinition? GetItemByName(string name)
    {
        foreach (var entry in Items) {
            var item = entry.Value;

            if (item.ItemName == name) {
                return item;
            }
        }

        return null;
    }

    /// <summary>Sets the interaction type again on each definition with one of these interaction names. Returns how many changed.</summary>
    internal static int RefreshInteractions(IEnumerable<ItemDefinition> definitions, IReadOnlyCollection<string> names)
    {
        var wanted = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changed = 0;

        foreach (var definition in definitions.Where(definition => wanted.Contains(definition.InteractionName))) {
            var type = ReadInteractionType(definition.ItemName, definition.InteractionName, definition.WiredType);

            if (definition.InteractionType != type) {
                definition.InteractionType = type;
                changed++;
            }
        }

        return changed;
    }

    internal static InteractionType ReadInteractionType(string itemName, string interactionType, WiredBoxType wiredType = WiredBoxType.None)
    {
        // A plugin box is found by its interaction name only. It gives the category of the box.
        if (WiredBoxRegistry.TryGetPlugin(interactionType, out var plugin)) {
            return plugin.Category switch
            {
                WiredBoxCategory.Trigger => InteractionType.WiredTrigger,
                WiredBoxCategory.Condition => InteractionType.WiredCondition,
                _ => InteractionType.WiredEffect
            };
        }

        // A ball of a plugin is a ball of the hotel with the plugin's numbers.
        if (PluginFurni.TryGetBall(interactionType, out _)) {
            return InteractionType.Football;
        }

        if (itemName is "sb_rail" or "sb_ramp" or "sb_block") {
            return InteractionType.Skateboard;
        }

        // Explicit generic legacy rows keep their category; a canonical descriptor still guides modern factories.
        if (WiredBoxTypeUtility.IsLegacyConstructible(wiredType)
            && interactionType.ToLowerInvariant() is "wired_effect" or "wired_trigger" or "wired_condition") {
            return InteractionTypes.GetTypeFromString(interactionType);
        }

        if (WiredBoxRegistry.TryGet(interactionType, out _) || WiredBoxRegistry.TryGet(itemName, out _)) {
            return InteractionTypes.GetTypeFromString(WiredBoxRegistry.TryGet(interactionType, out _) ? interactionType : itemName);
        }

        return InteractionTypes.GetTypeFromString(interactionType);
    }

    // A breeding box is a pet_breeding_ classname; its customparams start with the pet type it is for and end with the type of the baby, as in "0,10,29".
    internal static int? ReadBreedingPetType(string? itemName, object? cell, int index = 0)
    {
        if (itemName?.StartsWith("pet_breeding_", StringComparison.Ordinal) != true) {
            return null;
        }

        var value = (Convert.ToString(cell, CultureInfo.InvariantCulture) ?? string.Empty).Split(',').ElementAtOrDefault(index);

        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var type) ? type : null;
    }

    // Habbo writes clothing customparams as "3442, 3443" or "3592," as well as "3375".
    internal static IReadOnlyList<int> ReadFigureSetIds(object? cell)
    {
        var ids = new List<int>();

        foreach (var value in (Convert.ToString(cell, CultureInfo.InvariantCulture) ?? string.Empty).Split(',')) {
            if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0 && !ids.Contains(id)) {
                ids.Add(id);
            }
        }

        return ids;
    }

    /// <summary>Habbo writes a pet package's customparams as "pet type, furni name", such as "1 newbie_nest".</summary>
    internal static PetPackage? ReadPetPackage(object? cell)
    {
        var parts = (Convert.ToString(cell, CultureInfo.InvariantCulture) ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return parts.Length >= 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var petType)
            ? new PetPackage(petType, parts[1])
            : null;
    }

    internal static WiredBoxType ReadWiredType(object cell)
    {
        if (cell is null or DBNull) {
            return WiredBoxType.None;
        }

        return int.TryParse(Convert.ToString(cell, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? WiredBoxTypeUtility.FromWiredId(id)
            : WiredBoxType.None;
    }
}
