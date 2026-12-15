using System.Data;
using System.Text.Json;
using Npgsql;

namespace GameProject3D.Persistence;

public sealed class EconomicTransactionService(NpgsqlDataSource database)
{
    // Five retries let a short 16-way burst drain while bounding work under sustained contention.
    internal const int MaxSerializationRetries = 5;
    // Start with a local round-trip sized window, then double it to avoid lockstep retries.
    private const int InitialJitterMilliseconds = 5;

    private sealed record Request(string Operation, Guid Source, Guid Destination = default,
        long Amount = 0, DateTime? Deadline = null);

    private sealed record Wallet(Guid WalletId, string OwnerType, long Balance, long? Cap);
    private sealed record Receipt(Request Request, EconomicResult Result);

    public Task<EconomicResult> TransferAsync(string key, Guid debit, Guid credit, long amount,
        CancellationToken cancellation = default) =>
        SubmitAsync(key, new("TRANSFER", debit, credit, amount), cancellation);

    public Task<EconomicResult> OpenEscrowAsync(string key, Guid poster, Guid recipient, long amount,
        DateTime expiresAtUtc, CancellationToken cancellation = default)
    {
        if (expiresAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Escrow requires a UTC deadline.", nameof(expiresAtUtc));
        return SubmitAsync(key, new("OPEN", poster, recipient, amount, expiresAtUtc), cancellation);
    }

    public Task<EconomicResult> SettleEscrowAsync(string key, Guid contractId,
        CancellationToken cancellation = default) =>
        SubmitAsync(key, new("COMPLETED", contractId), cancellation);

    public Task<EconomicResult> RefundExpiredAsync(string key, Guid contractId,
        CancellationToken cancellation = default) =>
        SubmitAsync(key, new("EXPIRED", contractId), cancellation);

    private async Task<EconomicResult> SubmitAsync(string key, Request request, CancellationToken cancellation)
    {
        key = EconomicRules.CanonicalKey(key);
        if (request.Operation is "TRANSFER" or "OPEN")
        {
            EconomicRules.ValidateAmount(request.Amount);
            EconomicRules.LockOrder(request.Source, request.Destination);
        }
        else if (request.Source == Guid.Empty)
            throw new ArgumentException("A contract identifier is required.");

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var connection = await database.OpenConnectionAsync(cancellation);
                await using var transaction = await connection.BeginTransactionAsync(
                    IsolationLevel.Serializable, cancellation);
                var result = await ExecuteAsync(transaction, key, request, cancellation);
                await transaction.CommitAsync(cancellation);
                return result;
            }
            catch (PostgresException error) when (error.SqlState == "40001" && attempt < MaxSerializationRetries)
            {
                // The snapshot is invalid. Discard the entire transaction before waiting.
                // Exhaustion and all unrelated failures propagate to the caller.
                var delay = Random.Shared.Next(1, (InitialJitterMilliseconds << attempt) + 1);
                await Task.Delay(delay, cancellation);
            }
        }
    }

    private static NpgsqlCommand Command(NpgsqlTransaction transaction, string sql, params object[] values)
    {
        var command = new NpgsqlCommand(sql, transaction.Connection, transaction);
        foreach (var value in values)
            command.Parameters.AddWithValue(value);
        return command;
    }

    private static async Task<EconomicResult> ExecuteAsync(NpgsqlTransaction transaction,
        string key, Request request, CancellationToken cancellation)
    {
        // Claim the key before taking wallet locks. A concurrent winner either
        // becomes visible on retry or rolls back, releasing its uncommitted claim.
        await using var claim = Command(transaction, """
            INSERT INTO idempotency_records(idempotency_key, operation_type, result_code, result_payload_json)
            VALUES ($1, $2, 'PENDING', '{}') ON CONFLICT (idempotency_key) DO NOTHING
            """, key, request.Operation);
        if (await claim.ExecuteNonQueryAsync(cancellation) == 0)
        {
            await using var replay = Command(transaction, """
                SELECT result_payload_json::text FROM idempotency_records WHERE idempotency_key = $1
                """, key);
            var payload = (string?)await replay.ExecuteScalarAsync(cancellation);
            var receipt = JsonSerializer.Deserialize<Receipt>(payload ?? throw new DataException("Missing receipt."))
                ?? throw new DataException("Invalid receipt.");
            return receipt.Request == request ? receipt.Result : new("ERR_IDEMPOTENCY_CONFLICT");
        }

        // Preserve the receipt even on a business rejection, but remove any provisional
        // escrow wallet. Infrastructure failures instead roll back the entire claim.
        await transaction.SaveAsync("before_mutation", cancellation);
        var result = await MoveAsync(transaction, key, request, cancellation);
        if (result.Code != "SUCCESS")
            await transaction.RollbackAsync("before_mutation", cancellation);

        await using var finish = Command(transaction, """
            UPDATE idempotency_records SET result_code = $2, result_payload_json = $3::jsonb
            WHERE idempotency_key = $1
            """, key, result.Code, JsonSerializer.Serialize(new Receipt(request, result)));
        if (await finish.ExecuteNonQueryAsync(cancellation) != 1)
            throw new DataException("Receipt was lost.");
        return result;
    }

    private static async Task<EconomicResult> MoveAsync(NpgsqlTransaction transaction,
        string key, Request request, CancellationToken cancellation)
    {
        var debit = request.Source;
        var credit = request.Destination;
        var amount = request.Amount;
        Guid? contractId = null;
        DateTime? deadline = request.Deadline;

        if (request.Operation == "OPEN")
        {
            // The contract and its dedicated holding wallet share one identifier.
            // Ordinary transfers must never be able to withdraw from this wallet.
            credit = Guid.NewGuid();
            contractId = credit;
            await using var create = Command(transaction, """
                INSERT INTO currency_wallets(wallet_id, owner_type, owner_id, balance_minor_units)
                VALUES ($1, 'SYSTEM_ESCROW', $1, 0)
                """, credit);
            await create.ExecuteNonQueryAsync(cancellation);
        }
        else if (request.Operation is "COMPLETED" or "EXPIRED")
        {
            contractId = request.Source;
            // Resolve from persisted terms. A second resolver cannot redirect funds.
            await using var contract = Command(transaction, """
                SELECT poster_wallet_id, recipient_wallet_id, locked_amount_minor_units, expires_at_utc
                FROM escrow_contracts WHERE contract_id = $1 AND status = 'OPEN' FOR UPDATE
                """, debit);
            await using var reader = await contract.ExecuteReaderAsync(cancellation);
            if (!await reader.ReadAsync(cancellation))
                return new("ERR_CONTRACT_NOT_OPEN");
            credit = reader.GetGuid(request.Operation == "COMPLETED" ? 1 : 0);
            amount = reader.GetInt64(2);
            deadline = reader.GetDateTime(3);
        }

        var wallets = new Dictionary<Guid, Wallet>();
        // SQL ORDER BY controls actual row acquisition even if the index scan
        // ignores array order. Include the recipient at opening to validate its type.
        var identifiers = EconomicRules.LockOrder(debit, credit);
        if (request.Operation == "OPEN")
            identifiers = [.. identifiers, request.Destination];
        await using var locked = Command(transaction, """
            SELECT wallet_id, owner_type, balance_minor_units, treasury_cap_minor_units
            FROM currency_wallets WHERE wallet_id = ANY($1) ORDER BY wallet_id ASC FOR UPDATE
            """, identifiers);
        await using (var reader = await locked.ExecuteReaderAsync(cancellation))
        {
            while (await reader.ReadAsync(cancellation))
            {
                var wallet = new Wallet(reader.GetGuid(0), reader.GetString(1), reader.GetInt64(2),
                    reader.IsDBNull(3) ? null : reader.GetInt64(3));
                wallets.Add(wallet.WalletId, wallet);
            }
        }
        if (wallets.Count != identifiers.Length)
            return new("ERR_WALLET_MISSING");
        var source = wallets[debit];
        var destination = wallets[credit];
        if ((source.OwnerType == "SYSTEM_ESCROW") != (request.Operation is "COMPLETED" or "EXPIRED")
            || (destination.OwnerType == "SYSTEM_ESCROW") != (request.Operation == "OPEN")
            || (request.Operation == "OPEN" && wallets[request.Destination].OwnerType == "SYSTEM_ESCROW"))
            return new("ERR_RESERVED_WALLET");

        if (deadline.HasValue)
        {
            // Recheck after lock waits. A transaction that started before expiry
            // may now be eligible only for refund.
            await using var check = Command(transaction, "SELECT clock_timestamp() >= $1", deadline.Value);
            var expired = await check.ExecuteScalarAsync(cancellation) is true;
            if (expired != (request.Operation == "EXPIRED"))
                return new(expired ? "ERR_CONTRACT_EXPIRED" : "ERR_CONTRACT_NOT_EXPIRED");
        }

        var rejection = EconomicRules.CheckBalances(source.Balance, destination.Balance, destination.Cap, amount);
        if (rejection != null)
            return new(rejection);

        await using var balances = Command(transaction, """
            UPDATE currency_wallets SET balance_minor_units =
                CASE WHEN wallet_id = $1 THEN $3 ELSE $4 END, updated_at_utc = clock_timestamp()
            WHERE wallet_id IN ($1, $2)
            """, debit, credit, source.Balance - amount, destination.Balance + amount);
        if (await balances.ExecuteNonQueryAsync(cancellation) != 2)
            throw new DataException("Both sides of a transfer are required.");

        if (request.Operation == "OPEN")
        {
            await using var insert = Command(transaction, """
                INSERT INTO escrow_contracts(contract_id, poster_wallet_id, recipient_wallet_id,
                    locked_amount_minor_units, status, expires_at_utc)
                VALUES ($1, $2, $3, $4, 'OPEN', $5)
                """, credit, debit, request.Destination, amount, request.Deadline!.Value);
            await insert.ExecuteNonQueryAsync(cancellation);
        }
        else if (contractId.HasValue)
        {
            await using var resolve = Command(transaction, """
                UPDATE escrow_contracts SET status = $2, resolved_at_utc = clock_timestamp()
                WHERE contract_id = $1 AND status = 'OPEN'
                """, debit, request.Operation);
            if (await resolve.ExecuteNonQueryAsync(cancellation) != 1)
                throw new DataException("Contract resolution failed.");
        }

        var group = Guid.NewGuid();
        await using var audit = Command(transaction, """
            INSERT INTO economic_audit_ledger(transaction_group_id, idempotency_key,
                debit_wallet_id, credit_wallet_id, amount_minor_units, reason_code)
            VALUES ($1, $2, $3, $4, $5, $6)
            """, group, key, debit, credit, amount, request.Operation);
        await audit.ExecuteNonQueryAsync(cancellation);
        return new("SUCCESS", group, contractId);
    }
}
