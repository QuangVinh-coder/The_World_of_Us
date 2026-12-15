using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace GameProject3D.Persistence;

public enum SessionStatus
{
    Success,
    ERR_AUTH_INVALID_CREDENTIALS,
    ERR_SESSION_EXPIRED,
    ERR_SESSION_SUPERSEDED
}

// A record's generated ToString would expose the bearer token in diagnostics.
public sealed class SessionResult(SessionStatus status, Guid? accountId = null, string? token = null)
{
    public SessionStatus Status { get; } = status;
    public Guid? AccountId { get; } = accountId;
    public string? Token { get; } = token;
}

public sealed class AccountSessionService(NpgsqlDataSource database)
{
    // Five minutes bounds stale leases after a crash while allowing short reconnects.
    public const int SessionLeaseTtlSeconds = 300;
    // The spike fixes the work factor so stored hashes remain reproducible at login.
    // A later cost change requires a versioned migration for existing accounts.
    internal const int PasswordIterations = 100_000;
    // Independent 128-bit salts prevent equal passwords from sharing a stored hash.
    private const int SaltBytes = 16;
    // Match SHA-256 output width for both derived keys and random bearer tokens.
    private const int SecretBytes = 32;

    internal static (string Hash, string Salt) HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        return (Convert.ToBase64String(Derive(password, salt)), Convert.ToBase64String(salt));
    }

    private static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordIterations, HashAlgorithmName.SHA256, SecretBytes);

    internal static bool Matches(string password, string hash, string salt) =>
        CryptographicOperations.FixedTimeEquals(Derive(password, Convert.FromBase64String(salt)),
            Convert.FromBase64String(hash));

    private static string TokenDigest(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<Guid> RegisterAsync(string username, string password, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        var credentials = HashPassword(password);
        var accountId = Guid.NewGuid();
        await using var command = database.CreateCommand("""
            INSERT INTO accounts(account_id, username, password_hash, password_salt)
            VALUES ($1, $2, $3, $4)
            """);
        command.Parameters.AddWithValue(accountId);
        command.Parameters.AddWithValue(username);
        command.Parameters.AddWithValue(credentials.Hash);
        command.Parameters.AddWithValue(credentials.Salt);
        await command.ExecuteNonQueryAsync(cancellation);
        return accountId;
    }

    public async Task<SessionResult> LoginAsync(string username, string password,
        CancellationToken cancellation = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            return new(SessionStatus.ERR_AUTH_INVALID_CREDENTIALS);

        await using var connection = await database.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        // Lock the parent even on first login when there is no session row to lock.
        // A later issuer sees the previous commit before revoking and replacing it.
        await using var lookup = new NpgsqlCommand("""
            SELECT account_id, password_hash, password_salt FROM accounts WHERE username = $1 FOR UPDATE
            """, connection, transaction);
        lookup.Parameters.AddWithValue(username);
        Guid accountId;
        await using (var reader = await lookup.ExecuteReaderAsync(cancellation))
        {
            if (!await reader.ReadAsync(cancellation) || !Matches(password, reader.GetString(1), reader.GetString(2)))
                return new(SessionStatus.ERR_AUTH_INVALID_CREDENTIALS);
            accountId = reader.GetGuid(0);
        }

        await using var retire = new NpgsqlCommand("""
            UPDATE account_sessions SET is_active = FALSE, revoked_at_utc = clock_timestamp()
            WHERE account_id = $1 AND is_active
            """, connection, transaction);
        retire.Parameters.AddWithValue(accountId);
        await retire.ExecuteNonQueryAsync(cancellation);

        // Return the raw token only after commit. A failed insert restores the old lease.
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(SecretBytes));
        await using var issue = new NpgsqlCommand("""
            INSERT INTO account_sessions(session_id, account_id, token_sha256, is_active,
                                         issued_at_utc, expires_at_utc)
            VALUES ($1, $2, $3, TRUE, statement_timestamp(),
                    statement_timestamp() + make_interval(secs => $4))
            """, connection, transaction);
        issue.Parameters.AddWithValue(Guid.NewGuid());
        issue.Parameters.AddWithValue(accountId);
        issue.Parameters.AddWithValue(TokenDigest(token));
        issue.Parameters.AddWithValue(SessionLeaseTtlSeconds);
        await issue.ExecuteNonQueryAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return new(SessionStatus.Success, accountId, token);
    }

    public async Task<SessionResult> ValidateAsync(string token, CancellationToken cancellation = default)
    {
        // Only the database clock decides expiry, including the exact deadline.
        await using var command = database.CreateCommand("""
            SELECT account_id, is_active, expires_at_utc <= clock_timestamp()
            FROM account_sessions WHERE token_sha256 = $1
            """);
        command.Parameters.AddWithValue(TokenDigest(token));
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        if (!await reader.ReadAsync(cancellation) || !reader.GetBoolean(1))
            return new(SessionStatus.ERR_SESSION_SUPERSEDED);
        if (reader.GetBoolean(2))
            return new(SessionStatus.ERR_SESSION_EXPIRED);
        return new(SessionStatus.Success, reader.GetGuid(0));
    }

    public async Task<bool> RevokeAsync(string token, CancellationToken cancellation = default)
    {
        // A delayed logout must never revoke a replacement token on the same account.
        await using var command = database.CreateCommand("""
            UPDATE account_sessions SET is_active = FALSE, revoked_at_utc = clock_timestamp()
            WHERE token_sha256 = $1 AND is_active
            """);
        command.Parameters.AddWithValue(TokenDigest(token));
        return await command.ExecuteNonQueryAsync(cancellation) == 1;
    }
}
