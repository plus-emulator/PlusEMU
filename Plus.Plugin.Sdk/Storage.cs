using System.Linq.Expressions;

namespace Plus.Plugin;

/// <summary>
/// Makes a class a table of the plugin. The emulator creates the table and adds new columns and indexes.
/// The table name in the database is <c>plg_&lt;plugin id&gt;_&lt;name&gt;</c>.
/// A column is a <c>bool</c>, <c>int</c>, <c>long</c>, <c>double</c>, <c>string</c>, <see cref="DateTime"/> (stored as UTC), an enum,
/// or a typed id such as <see cref="PlayerId"/>, <see cref="RoomId"/> or <see cref="FurniId"/>. A typed id may also be a key.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class TableAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>Marks the key of a table. A table has one key column or a key of several columns.</summary>
/// <param name="order">The place of this column in a key of several columns, from 0. Key values are given in this order.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class KeyAttribute(int order = 0) : Attribute
{
    public int Order { get; } = order;
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class IndexAttribute : Attribute;

/// <summary>Sets the largest length of a text column. Without it a text column holds 255 characters.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MaxLengthAttribute(int length) : Attribute
{
    public int Length { get; } = length;
}

/// <summary>
/// Makes a class one row per player. The SDK loads the row when the player logs in and saves it after a change.
/// Read it with <see cref="IPlayer.Data{TData}"/>. Columns follow the rules of <see cref="TableAttribute"/>.
/// The class has a property <c>public PlayerId PlayerId { get; set; }</c>. The SDK fills it, and it is the key of the row.
/// Read and write the row of a player who is offline through <see cref="ITable{TRow}"/>.
/// A table read does not see changes of online players that are not saved yet.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PlayerDataAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public interface IStorage
{
    ITable<TRow> Table<TRow>() where TRow : class, new();

    /// <summary>Runs writes on the plugin's own tables so that all of them happen or none.</summary>
    ValueTask TransactionAsync(Func<IStorage, ValueTask> work);
}

/// <summary>A narrow set of queries on one table. There are no joins and no free SQL.</summary>
public interface ITable<TRow> where TRow : class, new()
{
    /// <summary>The row with this key, or null. The values of a key of several columns come in <see cref="KeyAttribute.Order"/>.</summary>
    ValueTask<TRow?> GetAsync(params object[] key);
    ValueTask<IReadOnlyList<TRow>> GetManyAsync(IEnumerable<object> keys);

    /// <summary>Rows whose indexed column is between two values, in the order of that column.</summary>
    ValueTask<IReadOnlyList<TRow>> RangeAsync<TValue>(Expression<Func<TRow, TValue>> column, TValue from, TValue to, int limit, bool descending = false);

    /// <summary>Rows whose indexed column equals a value.</summary>
    ValueTask<IReadOnlyList<TRow>> WhereAsync<TValue>(Expression<Func<TRow, TValue>> column, TValue value, int limit);

    /// <summary>The rows with the highest values of an indexed column.</summary>
    ValueTask<IReadOnlyList<TRow>> TopAsync<TValue>(Expression<Func<TRow, TValue>> column, int count);

    ValueTask<long> CountAsync();

    /// <summary>Adds the row, or replaces the row with the same key.</summary>
    ValueTask UpsertAsync(TRow row);

    /// <summary>Adds an amount to a number column in one step and returns the new value. The row is created when it is missing.</summary>
    ValueTask<long> AddAsync(Expression<Func<TRow, long>> column, long amount, params object[] key);

    ValueTask<bool> DeleteAsync(params object[] key);
}
