using Dapper;
using Microsoft.Extensions.Options;
using MySqlConnector;
using Plus.Database;
using Plus.Database.Migrator;

namespace Plus.Tests.Plugins;

/// <summary>A schema of its own with the tables of the hotel that a plugin or a purge can reach. It is gone after the test.</summary>
internal sealed class PluginTestDatabase : IDisposable
{
    private const string Variable = "ROOM_COMPONENT_DATABASE";

    private readonly string _server = Environment.GetEnvironmentVariable(Variable)!;
    private readonly string _schema = "plugin_tests_" + Guid.NewGuid().ToString("N");

    /// <param name="tables">Tables of a new hotel, in the order in which they can be made. The rows of the hotel are not in them.</param>
    public PluginTestDatabase(params string[] tables)
    {
        using var server = new MySqlConnection(_server);
        server.Execute($"CREATE DATABASE `{_schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        Configuration = ConfigurationOf(_schema);
        ConnectionString = Plus.Database.Database.ConnectionString(Configuration.Value);
        Database = new Database.Database(Configuration);
        using var connection = Open();

        foreach (var table in tables) {
            connection.Execute(Creates[table]);
        }
    }

    /// <summary>A schema on the server of the tests as the emulator has it in its configuration, so every option of a connection is the one of the emulator.</summary>
    /// <param name="schema">Null for the schema that the variable names.</param>
    public static IOptions<DatabaseConfiguration> ConfigurationOf(string? schema = null, string variable = Variable)
    {
        var server = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(variable)!);

        return Options.Create(new DatabaseConfiguration { Hostname = server.Server, Port = server.Port, Username = server.UserID, Password = server.Password, Name = schema ?? server.Database, MaximumPoolSize = 65 });
    }

    /// <summary>A database with every table of a new hotel, so nothing that can point at a row of a plugin is missing.</summary>
    public static PluginTestDatabase WholeHotel()
    {
        var hotel = new PluginTestDatabase();
        hotel.Loose(string.Join(";\n", Creates.Values));

        return hotel;
    }

    /// <summary>Runs statements without the checks of foreign keys, so a test only has to make the rows that it is about.</summary>
    public void Loose(string sql, object? values = null) => Run("SET FOREIGN_KEY_CHECKS = 0;\n" + sql, values);

    public IOptions<DatabaseConfiguration> Configuration { get; }
    public string ConnectionString { get; }
    public IDatabase Database { get; }

    private static readonly Dictionary<string, string> Creates = SqlScript.Split(File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql")))
        .Select(statement => statement.TrimStart()).Where(statement => statement.StartsWith("CREATE TABLE `", StringComparison.Ordinal)).ToDictionary(statement => statement.Split('`')[1]);

    public MySqlConnection Open()
    {
        var connection = new MySqlConnection(ConnectionString);
        connection.Open();

        return connection;
    }

    public void Run(string sql, object? values = null)
    {
        using var connection = Open();
        connection.Execute(sql, values);
    }

    public T Read<T>(string sql, object? values = null)
    {
        using var connection = Open();

        return connection.QuerySingle<T>(sql, values);
    }

    public IReadOnlyList<T> List<T>(string sql, object? values = null)
    {
        using var connection = Open();

        return connection.Query<T>(sql, values).ToList();
    }

    public void Dispose()
    {
        MySqlConnection.ClearAllPools();
        using var server = new MySqlConnection(_server);
        server.Execute($"DROP DATABASE IF EXISTS `{_schema}`");
    }
}
