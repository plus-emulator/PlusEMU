using System.Data;
using Dapper;
using MySqlConnector;
using Plus.Core;
using Plus.Database;

namespace Plus.HabboHotel.Rooms.Chat.Logs;

public sealed class ChatlogManager : IChatlogManager
{
    private readonly IDatabase _database;
    private const int FlushOnCount = 10;

    private const string InsertPrefix = "INSERT INTO chatlogs (user_id, room_id, `timestamp`, message) VALUES ";
    private const string InsertQuery = InsertPrefix + "(@PlayerId, @RoomId, @CreatedAt, @Message)";
    private static readonly (string Player, string Room, string Time, string Message)[] Slots = Enumerable.Range(0, FlushOnCount)
        .Select(i => ($"player{i}", $"room{i}", $"time{i}", $"message{i}")).ToArray();
    private static readonly string[] BatchQueries = Enumerable.Range(1, FlushOnCount)
        .Select(count => InsertPrefix + string.Join(", ", Slots.Take(count).Select(s => $"(@{s.Player}, @{s.Room}, @{s.Time}, @{s.Message})")))
        .ToArray();

    private readonly List<ChatlogEntry> _chatlogs;
    private readonly ReaderWriterLockSlim _lock;

    public ChatlogManager(IDatabase database)
    {
        _database = database;
        _chatlogs = new();
        _lock = new(LockRecursionPolicy.NoRecursion);
    }

    public void StoreChatlog(ChatlogEntry entry)
    {
        _lock.EnterUpgradeableReadLock();

        try {
            _chatlogs.Add(entry);
            OnChatlogStore();
        }
        finally {
            _lock.ExitUpgradeableReadLock();
        }
    }

    private void OnChatlogStore()
    {
        if (_chatlogs.Count >= FlushOnCount) {
            FlushAndSave();
        }
    }

    public void FlushAndSave()
    {
        _lock.EnterWriteLock();

        try {
            if (_chatlogs.Count == 0) {
                return;
            }

            using var connection = _database.Connection();
            connection.Open();

            try {
                using var transaction = connection.BeginTransaction();

                InsertBatch(connection, transaction);

                transaction.Commit();
            }
            catch (Exception) {
                // One refused entry fails the whole batch, so each entry is tried once on its own.
                foreach (var entry in _chatlogs) {
                    TryInsert(connection, entry);
                }
            }
        }
        catch (Exception exception) {
            ExceptionLogger.LogCriticalException(exception);
        }
        finally {
            _chatlogs.Clear();
            _lock.ExitWriteLock();
        }
    }

    private void InsertBatch(IDbConnection connection, IDbTransaction transaction)
    {
        // Keep unusually long messages in separate commands within the same transaction.
        if (_chatlogs.Count == 1 || _chatlogs.Sum(entry => entry.Message.Length) > 128 * 1024) {
            foreach (var entry in _chatlogs) {
                Insert(connection, entry, transaction);
            }

            return;
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = BatchQueries[_chatlogs.Count - 1];

        for (var i = 0; i < _chatlogs.Count; i++) {
            var entry = _chatlogs[i];
            var slot = Slots[i];
            Add(slot.Player, entry.PlayerId);
            Add(slot.Room, entry.RoomId);
            Add(slot.Time, entry.CreatedAt.UtcDateTime);
            Add(slot.Message, entry.Message);
        }

        command.ExecuteNonQuery();

        void Add(string name, object value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
    }

    private static void TryInsert(IDbConnection connection, ChatlogEntry entry)
    {
        try {
            Insert(connection, entry);
        }
        catch (Exception exception) {
            // The exception is not logged, because its message can quote the refused text.
            var reason = exception is MySqlException mysql ? mysql.ErrorCode.ToString() : exception.GetType().Name;
            ExceptionLogger.LogRefusedQuery(InsertQuery, $"{reason}, user {entry.PlayerId}, room {entry.RoomId}");
        }
    }

    private static void Insert(IDbConnection connection, ChatlogEntry entry, IDbTransaction? transaction = null)
    {
        connection.Execute(InsertQuery, new
        {
            entry.PlayerId,
            entry.RoomId,
            CreatedAt = entry.CreatedAt.UtcDateTime,
            entry.Message
        }, transaction);
    }
}
