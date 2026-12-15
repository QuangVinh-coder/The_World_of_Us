using Npgsql;

namespace GameProject3D.Persistence;

public static class PersistenceDatabase
{
    // Never log arbitrary connection options. Password aliases, file paths and
    // application names may contain credentials even after removing Password.
    public static string Redact(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        return $"PostgreSQL port={settings.Port} credentials=[REDACTED]";
    }

    public static NpgsqlDataSource OpenLocal()
    {
        static string Required(string name) =>
            Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
                ? value : throw new InvalidOperationException($"Missing {name}.");

        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = int.Parse(Required("POSTGRES_PORT"), System.Globalization.CultureInfo.InvariantCulture),
            Username = Required("POSTGRES_USER"),
            Password = Required("POSTGRES_PASSWORD"),
            Database = Required("POSTGRES_DB"),
            IncludeErrorDetail = false,
            LogParameters = false
        };
        return NpgsqlDataSource.Create(settings.ConnectionString);
    }
}
