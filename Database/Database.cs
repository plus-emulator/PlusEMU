using System.Data;
using Microsoft.Extensions.Options;
using MySqlConnector;
using Dapper;

namespace Plus.Database;

public sealed class Database : IDatabase
{
    private readonly string _connectionStr;

    public Database(IOptions<DatabaseConfiguration> configuration)
    {
        SqlMapper.AddTypeHandler(new UtcDateTimeOffsetHandler());
        _connectionStr = ConnectionString(configuration.Value);
    }

    /// <summary>How the emulator connects. The options decide what a column reads back as: a date column is a <see cref="MySqlDateTime"/>.</summary>
    internal static string ConnectionString(DatabaseConfiguration configuration) => new MySqlConnectionStringBuilder
    {
        ConnectionTimeout = 10,
        Database = configuration.Name,
        DefaultCommandTimeout = 30,
        MaximumPoolSize = configuration.MaximumPoolSize,
        MinimumPoolSize = configuration.MinimumPoolSize,
        Password = configuration.Password,
        Pooling = true,
        Port = configuration.Port,
        Server = configuration.Hostname,
        UserID = configuration.Username,
        AllowZeroDateTime = true,
        ConvertZeroDateTime = true,
        SslMode = MySqlSslMode.None
    }.ToString();

    public bool IsConnected()
    {
        try {
            var con = new MySqlConnection(_connectionStr);
            con.Open();
            var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT 1+1";
            cmd.ExecuteNonQuery();
            cmd.Dispose();
            con.Close();
        }
        catch (MySqlException) {
            return false;
        }

        return true;
    }

    public IDbConnection Connection() => new MySqlConnection(_connectionStr);
}
