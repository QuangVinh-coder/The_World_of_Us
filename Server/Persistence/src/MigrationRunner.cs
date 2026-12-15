using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace GameProject3D.Persistence;

public sealed class MigrationChecksumMismatchException(string version)
    : InvalidOperationException($"Applied migration {version} has changed. Add a new version instead.");

public sealed class MigrationRunner(NpgsqlDataSource database)
{
    internal static string Checksum(byte[] contents) => Convert.ToHexString(SHA256.HashData(contents));

    internal static void Verify(string version, string recorded, string current)
    {
        if (!string.Equals(recorded, current, StringComparison.Ordinal))
            throw new MigrationChecksumMismatchException(version);
    }

    public async Task<int> ApplyAsync(string directory, CancellationToken cancellation = default)
    {
        var files = Directory.GetFiles(directory, "*.sql").Order(StringComparer.Ordinal).ToArray();
        if (files.Length == 0)
            throw new InvalidDataException("No migrations found.");

        await using var connection = await database.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        // Serialize startup before inspecting the catalog. Two servers could otherwise
        // both see an empty database and race to install the first table.
        await using var startup = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtext('GameProject3D.Migrations'))", connection, transaction);
        await startup.ExecuteNonQueryAsync(cancellation);
        await using var exists = new NpgsqlCommand(
            "SELECT to_regclass('schema_migrations') IS NOT NULL", connection, transaction);
        var history = new Dictionary<string, string>();
        if (await exists.ExecuteScalarAsync(cancellation) is true)
        {
            await using var query = new NpgsqlCommand(
                "SELECT version, checksum_sha256 FROM schema_migrations", connection, transaction);
            await using var reader = await query.ExecuteReaderAsync(cancellation);
            while (await reader.ReadAsync(cancellation))
                history.Add(reader.GetString(0), reader.GetString(1));
        }

        if (history.Count > files.Length)
            throw new InvalidDataException("Missing files for applied migrations.");

        for (var index = 0; index < files.Length; index++)
        {
            // The four-digit prefix is the version contract. Gaps must stop deployment.
            var version = (index + 1).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
            if (!Path.GetFileName(files[index]).StartsWith(version + "_", StringComparison.Ordinal))
                throw new InvalidDataException($"Expected migration {version}.");

            var bytes = await File.ReadAllBytesAsync(files[index], cancellation);
            var checksum = Checksum(bytes);
            if (index < history.Count)
            {
                if (!history.TryGetValue(version, out var recorded))
                    throw new InvalidDataException($"Migration history skips {version}.");
                Verify(version, recorded, checksum);
                continue;
            }

            // Run exactly the bytes we hashed. Failure rolls back both DDL and its receipt.
            await using var migration = new NpgsqlCommand(
                new UTF8Encoding(false, true).GetString(bytes), connection, transaction);
            await migration.ExecuteNonQueryAsync(cancellation);
            await using var receipt = new NpgsqlCommand(
                "INSERT INTO schema_migrations(version, checksum_sha256) VALUES ($1, $2)",
                connection, transaction);
            receipt.Parameters.AddWithValue(version);
            receipt.Parameters.AddWithValue(checksum);
            await receipt.ExecuteNonQueryAsync(cancellation);
        }
        await transaction.CommitAsync(cancellation);
        return files.Length - history.Count;
    }
}
