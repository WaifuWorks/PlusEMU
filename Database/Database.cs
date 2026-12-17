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
        _connectionStr = new MySqlConnectionStringBuilder
        {
            ConnectionTimeout = 10,
            Database = configuration.Value.Name,
            DefaultCommandTimeout = 30,
            MaximumPoolSize = configuration.Value.MaximumPoolSize,
            MinimumPoolSize = configuration.Value.MinimumPoolSize,
            Password = configuration.Value.Password,
            Pooling = true,
            Port = configuration.Value.Port,
            Server = configuration.Value.Hostname,
            UserID = configuration.Value.Username,
            AllowZeroDateTime = true,
            ConvertZeroDateTime = true,
            SslMode = MySqlSslMode.None
        }.ToString();
    }

    public bool IsConnected()
    {
        try {
            using var con = new MySqlConnection(_connectionStr);
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT 1+1";
            cmd.ExecuteNonQuery();
        }
        catch (MySqlException) {
            return false;
        }

        return true;
    }

    public IDbConnection Connection() => new MySqlConnection(_connectionStr);
}
