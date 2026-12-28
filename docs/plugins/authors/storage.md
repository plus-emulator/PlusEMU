# Storage and player data

A plugin keeps its data in its own tables. You declare a table as a class. The emulator makes the table and runs every query. The plugin gets no database login.

## A table

Mark a class with `[Table]` and its key with `[Key]`:

<!-- sample: docs/plugins/authors/samples/Guide/Storage.cs#table -->
```csharp
[Table("points")]
public sealed class PointsRow
{
    [Key]
    public PlayerId PlayerId { get; set; }

    [Index]
    public long Points { get; set; }
}
```

- The table in the database is `plg_<id>_<name>`, here `plg_guide_points`.
- A table name has 1 to 24 lower-case letters, digits and underscores, and starts with a letter. Each table name is used once in a plugin.
- A column name is the name of the property. It has 1 to 48 letters, digits and underscores, and starts with a letter. Two columns cannot have names that differ only in upper and lower case.
- A column is a `bool`, `int`, `long`, `double`, `string`, `DateTime` (stored as UTC), an enum, or a typed id such as `PlayerId`, `RoomId` or `FurniId`.
- A text column holds 255 characters. `[MaxLength(n)]` sets another length, up to 16,000.
- All columns of one row together take at most 65,535 bytes in the database. A text column takes 4 bytes for each character, a `bool` 1, an `int` 4 and other columns 8. A wider table does not start. For example, four texts of `[MaxLength(4096)]` are too wide.
- A text column that is a key or has `[Index]` holds at most 191 characters. So it needs `[MaxLength(n)]` with n at most 191. Without it, the plugin does not start.
- Every column has a value. A row that `AddAsync` makes has zero, `false`, an empty text or 1970-01-01 in its other columns.
- A key of several columns uses `[Key(0)]`, `[Key(1)]` and so on. Give the key values in that order.
- `[Index]` lets you search and sort on a column that is not the key.
- Texts compare exactly: "Ann" and "ann" are two keys.

## Queries

Ask for `IStorage` and take a table with `storage.Table<TRow>()`. A table has a small set of queries:

| Query | What it does |
|---|---|
| `GetAsync(key)` | The row with this key, or null. |
| `GetManyAsync(keys)` | The rows with these keys, at most 1,000 keys. |
| `WhereAsync(column, value, limit)` | Rows whose column has this value. |
| `RangeAsync(column, from, to, limit)` | Rows whose column is between two values, sorted by that column. |
| `TopAsync(column, count)` | The rows with the highest values of a column. |
| `CountAsync()` | The number of rows. |
| `UpsertAsync(row)` | Adds the row, or replaces the row with the same key. |
| `AddAsync(column, amount, key)` | Adds an amount to a number column in one step and returns the new value. It makes the row when it is missing. |
| `DeleteAsync(key)` | Deletes the row. True when there was one. |

`WhereAsync`, `RangeAsync` and `TopAsync` need a key column or a column with `[Index]`. A limit is 1 to 1,000. There are no joins and no free SQL.

<!-- sample: docs/plugins/authors/samples/Guide/Storage.cs#top -->
```csharp
[Command("toppoints", Description = "Shows the players with the most points")]
public sealed class TopPointsCommand(IStorage storage, IPlayers players, ITexts<GuideTexts> texts) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var rows = await storage.Table<PointsRow>().TopAsync(row => row.Points, 5);
        var names = await players.ProfilesAsync(rows.Select(row => row.PlayerId).ToList());
        var list = new StringBuilder(texts.Value.TopTitle);

        foreach (var row in rows) {
            list.Append($"\n{names.GetValueOrDefault(row.PlayerId)?.Name ?? "?"}: {row.Points}");
        }

        await context.Player.AlertAsync(list.ToString());
    }
}
```

A row is a copy. When you change a row object, the table does not change until you call `UpsertAsync`.

## Transactions

`TransactionAsync` runs writes on the plugin's own tables so that all of them happen or none. Use the `IStorage` that it gives you. An exception rolls everything back:

<!-- sample: docs/plugins/authors/samples/Guide/Storage.cs#transaction -->
```csharp
public sealed class PointsTransfer(IStorage storage)
{
    /// <summary>Moves points from one player to another. Both changes happen, or none.</summary>
    public ValueTask MoveAsync(PlayerId from, PlayerId to, long amount) => storage.TransactionAsync(async tables =>
    {
        var points = tables.Table<PointsRow>();

        if (await points.AddAsync(row => row.Points, -amount, from) < 0) {
            throw new InvalidOperationException("Not enough points.");
        }

        await points.AddAsync(row => row.Points, amount, to);
    });
}
```

A transaction is open for at most 10 seconds, and a plugin has at most 4 open at the same time.

## Player data

`[PlayerData]` makes a class one row per player. The SDK loads the row when the player logs in and saves it when it changes. A player without a row gets a new object of the class, with the default values of the class. It is saved only after it changes. You read and change it with `player.Data<T>()`, without a call:

<!-- sample: docs/plugins/authors/samples/Guide/Storage.cs#playerdata -->
```csharp
[PlayerData("visits")]
public sealed class Visits
{
    public PlayerId PlayerId { get; set; }

    [MaxLength(10)]
    public string LastDay { get; set; } = "";

    public int Count { get; set; }
}

public sealed class CountVisits : IEventHandler<PlayerLoggedIn>
{
    public ValueTask HandleAsync(PlayerLoggedIn e, EventContext context)
    {
        e.Player.Data<Visits>().Count++;

        return ValueTask.CompletedTask;
    }
}
```

- The class has the property `public PlayerId PlayerId { get; set; }`. It is the key.
- The row is there before the plugin gets any event or command for the player.
- The SDK saves rows that changed every 5 seconds, at logout and when the plugin stops.
- `Data<T>()` works only for players who are online. For other players, read the table with `storage.Table<Visits>()`.
- A table read does not see changes that are not saved yet.
- A row whose value does not fit, such as a text that is too long, is not saved. The log names the player, the table and the reason. The row is tried again with each later save. Plus Manager cannot update the plugin while there is such a row.
- Hooks can read the row too. The row belongs to the queue, so a hook must treat it as shared state.

## Errors

A query that breaks a rule throws `PluginCallException` with `CallError.Invalid` and a text that names the rule. A query has 5 seconds.

## Test storage

The fake hotel keeps the tables in memory with the same rules. `hotel.Storage` gives a test the plugin's tables:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#playerdata -->
```csharp
[Fact]
public async Task VisitsAreSavedWhenThePlayerLogsOut()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = await hotel.LoginAsync("Frank");
    await hotel.LogoutAsync(frank);
    await hotel.LoginAsync(frank);

    Assert.Equal(2, frank.Data<Visits>().Count);
    Assert.Equal(1, (await hotel.Storage.Table<Visits>().GetAsync(frank.Id))!.Count);
}
```
