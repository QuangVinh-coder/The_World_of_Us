using Npgsql;

namespace GameProject3D.Persistence.Tests;

[Category("PostgresIntegration"), NonParallelizable]
public sealed class PostgresTests
{
    // The plan requires 16 simultaneous attempts against one account or balance.
    private const int Contenders = 16;
    private static readonly string MigrationDirectory = Path.Combine(AppContext.BaseDirectory, "Migrations");
    private NpgsqlDataSource database = null!;
    private AccountSessionService sessions = null!;
    private EconomicTransactionService economy = null!;
    private int applied;

    [OneTimeSetUp]
    public async Task StartWithFreshCluster()
    {
        if (Environment.GetEnvironmentVariable("PERSISTENCE_TEST_PROJECT") is not { } project
            || !project.StartsWith("persistence-", StringComparison.Ordinal))
            throw new InvalidOperationException("Use the disposable Compose verification script.");
        database = PersistenceDatabase.OpenLocal();
        sessions = new(database);
        economy = new(database);
        Assert.That(await ScalarAsync<bool>("SELECT to_regclass('schema_migrations') IS NULL"), Is.True);
        applied = await new MigrationRunner(database).ApplyAsync(MigrationDirectory);
    }

    [OneTimeTearDown]
    public async Task CloseConnections()
    {
        if (database != null)
            await database.DisposeAsync();
    }

    private async Task<T> ScalarAsync<T>(string sql, params object[] values)
    {
        await using var command = database.CreateCommand(sql);
        foreach (var value in values)
            command.Parameters.AddWithValue(value);
        return (T)(await command.ExecuteScalarAsync() ?? throw new InvalidDataException("Expected a value."));
    }

    private async Task ExecuteAsync(string sql, params object[] values)
    {
        await using var command = database.CreateCommand(sql);
        foreach (var value in values)
            command.Parameters.AddWithValue(value);
        await command.ExecuteNonQueryAsync();
    }

    private static string NewKey() => Guid.NewGuid().ToString("N");

    private async Task<Guid> WalletAsync(long balance, Guid? owner = null)
    {
        var walletId = Guid.NewGuid();
        await ExecuteAsync("""
            INSERT INTO currency_wallets(wallet_id, owner_type, owner_id, balance_minor_units)
            VALUES ($1, 'CHARACTER', $2, $3)
            """, walletId, owner ?? Guid.NewGuid(), balance);
        return walletId;
    }

    private Task<long> BalanceAsync(Guid walletId) => ScalarAsync<long>(
        "SELECT balance_minor_units FROM currency_wallets WHERE wallet_id = $1", walletId);

    private Task<long> DebitsAsync(Guid walletId) => ScalarAsync<long>(
        "SELECT count(*) FROM economic_audit_ledger WHERE debit_wallet_id = $1", walletId);

    private static Task<T[]> RaceAsync<T>(Func<Task<T>> action)
    {
        // Arm every caller before release. Sequential awaits would hide the race.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contenders = Enumerable.Range(0, Contenders).Select(async _ =>
        {
            await start.Task;
            return await action();
        }).ToArray();
        start.SetResult();
        return Task.WhenAll(contenders);
    }

    [Test]
    public async Task FreshMigrationsAndReplay()
    {
        Assert.That(applied, Is.EqualTo(4));
        Assert.That(await ScalarAsync<long>("SELECT count(*) FROM schema_migrations"), Is.EqualTo(4));
        Assert.That(await new MigrationRunner(database).ApplyAsync(MigrationDirectory), Is.Zero);
    }

    [Test]
    public async Task TamperedChecksumBlocksDeployment()
    {
        var checksum = await ScalarAsync<string>("SELECT checksum_sha256 FROM schema_migrations WHERE version='0002'");
        try
        {
            await ExecuteAsync("UPDATE schema_migrations SET checksum_sha256='changed' WHERE version='0002'");
            Assert.ThrowsAsync<MigrationChecksumMismatchException>(async () =>
                await new MigrationRunner(database).ApplyAsync(MigrationDirectory));
        }
        finally
        {
            await ExecuteAsync("UPDATE schema_migrations SET checksum_sha256=$1 WHERE version='0002'", checksum);
        }
    }

    [Test]
    public async Task OnlyOneLoginSurvivesAndExpiredTokensFail()
    {
        var username = NewKey();
        var secret = NewKey();
        var accountId = await sessions.RegisterAsync(username, secret);
        var issued = await RaceAsync(() => sessions.LoginAsync(username, secret));
        Assert.That(issued.All(result => result.Status == SessionStatus.Success));
        Assert.That((await sessions.LoginAsync(username, NewKey())).Status,
            Is.EqualTo(SessionStatus.ERR_AUTH_INVALID_CREDENTIALS));
        Assert.That(await ScalarAsync<long>(
            "SELECT count(*) FROM account_sessions WHERE account_id=$1 AND is_active", accountId), Is.EqualTo(1));
        var checks = await Task.WhenAll(issued.Select(result => sessions.ValidateAsync(result.Token!)));
        Assert.That(checks.Count(result => result.Status == SessionStatus.ERR_SESSION_SUPERSEDED),
            Is.EqualTo(Contenders - 1));
        var winner = Array.FindIndex(checks, result => result.Status == SessionStatus.Success);
        Assert.That(winner, Is.GreaterThanOrEqualTo(0));
        Assert.That(checks[winner].AccountId, Is.EqualTo(accountId));
        Assert.That(await ScalarAsync<bool>("""
            SELECT expires_at_utc - issued_at_utc = interval '300 seconds'
            FROM account_sessions WHERE account_id=$1 AND is_active
            """, accountId));
        var duplicate = Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync("""
            INSERT INTO account_sessions(session_id,account_id,token_sha256,is_active,issued_at_utc,expires_at_utc)
            VALUES (gen_random_uuid(),$1,$2,true,now(),now()+interval '300 seconds')
            """, accountId, NewKey()));
        Assert.That(duplicate!.ConstraintName, Is.EqualTo("ux_account_sessions_single_active"));

        await ExecuteAsync("""
            UPDATE account_sessions SET expires_at_utc=clock_timestamp() WHERE account_id=$1 AND is_active
            """, accountId);
        var token = issued[winner].Token!;
        Assert.That((await sessions.ValidateAsync(token)).Status, Is.EqualTo(SessionStatus.ERR_SESSION_EXPIRED));
        var replacement = await sessions.LoginAsync(username, secret);
        Assert.That(await sessions.RevokeAsync(token), Is.False);
        Assert.That(await sessions.RevokeAsync(replacement.Token!), Is.True);
        Assert.That((await sessions.ValidateAsync(replacement.Token!)).Status,
            Is.EqualTo(SessionStatus.ERR_SESSION_SUPERSEDED));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OnlyOneFullWithdrawalCommits(bool escrow)
    {
        var source = await WalletAsync(100);
        var target = await WalletAsync(0);
        var deadline = await FutureDeadlineAsync();
        var attempts = await RaceAsync(() => escrow
            ? economy.OpenEscrowAsync(NewKey(), source, target, 100, deadline)
            : economy.TransferAsync(NewKey(), source, target, 100));
        Assert.That(attempts.Count(result => result.Code == "SUCCESS"), Is.EqualTo(1));
        Assert.That(attempts.Count(result => result.Code == "ERR_INSUFFICIENT_FUNDS"),
            Is.EqualTo(Contenders - 1));
        Assert.That(await BalanceAsync(source), Is.Zero);
        Assert.That(await DebitsAsync(source), Is.EqualTo(1));
        var credited = attempts.Single(result => result.Code == "SUCCESS").ContractId ?? target;
        Assert.That(await BalanceAsync(credited), Is.EqualTo(100));
        Assert.That(await BalanceAsync(target), Is.EqualTo(escrow ? 0 : 100));
        Assert.That(await ScalarAsync<long>("""
            SELECT count(*) FROM escrow_contracts WHERE poster_wallet_id=$1 AND status='OPEN'
            """, source), Is.EqualTo(escrow ? 1 : 0));
    }

    [Test]
    public async Task DuplicateKeyReplaysOneCommittedReceipt()
    {
        var source = await WalletAsync(100);
        var target = await WalletAsync(0);
        var key = NewKey();
        var attempts = await RaceAsync(() => economy.TransferAsync(key, source, target, 1));
        Assert.That(attempts.Distinct().Count(), Is.EqualTo(1));
        Assert.That(attempts[0].Code, Is.EqualTo("SUCCESS"));
        Assert.That(attempts[0].TransactionGroupId, Is.Not.Null);
        // Recreate the service to rule out an in-memory deduplication cache.
        Assert.That(await new EconomicTransactionService(database).TransferAsync(" " + key, source, target, 1),
            Is.EqualTo(attempts[0]));
        Assert.That((await economy.TransferAsync(key, source, target, 2)).Code,
            Is.EqualTo("ERR_IDEMPOTENCY_CONFLICT"));
        Assert.That(await BalanceAsync(source), Is.EqualTo(99));
        Assert.That(await BalanceAsync(target), Is.EqualTo(1));
        Assert.That(await DebitsAsync(source), Is.EqualTo(1));
    }

    // A one-hour fixture is safely beyond the test runtime. Move the deadline
    // explicitly to exercise expiry without timing-dependent sleeps.
    private Task<DateTime> FutureDeadlineAsync() =>
        ScalarAsync<DateTime>("SELECT clock_timestamp() + interval '1 hour'");

    [TestCase(true)]
    [TestCase(false)]
    public async Task EscrowResolvesExactlyOnce(bool expire)
    {
        var poster = await WalletAsync(100);
        var recipient = await WalletAsync(0);
        var opened = await economy.OpenEscrowAsync(NewKey(), poster, recipient, 100, await FutureDeadlineAsync());
        Assert.That(opened.Code, Is.EqualTo("SUCCESS"));
        var contractId = opened.ContractId!.Value;
        Assert.That((await economy.TransferAsync(NewKey(), contractId, poster, 100)).Code,
            Is.EqualTo("ERR_RESERVED_WALLET"));
        Assert.That((await economy.RefundExpiredAsync(NewKey(), contractId)).Code,
            Is.EqualTo("ERR_CONTRACT_NOT_EXPIRED"));
        if (expire)
        {
            await ExecuteAsync("UPDATE escrow_contracts SET expires_at_utc=clock_timestamp() WHERE contract_id=$1",
                contractId);
            Assert.That((await economy.SettleEscrowAsync(NewKey(), contractId)).Code,
                Is.EqualTo("ERR_CONTRACT_EXPIRED"));
        }
        var resolved = expire ? await economy.RefundExpiredAsync(NewKey(), contractId)
                              : await economy.SettleEscrowAsync(NewKey(), contractId);
        Assert.That(resolved.Code, Is.EqualTo("SUCCESS"));
        Assert.That((await economy.SettleEscrowAsync(NewKey(), contractId)).Code, Is.EqualTo("ERR_CONTRACT_NOT_OPEN"));
        Assert.That(await BalanceAsync(contractId), Is.Zero);
        Assert.That(await BalanceAsync(poster), Is.EqualTo(expire ? 100 : 0));
        Assert.That(await BalanceAsync(recipient), Is.EqualTo(expire ? 0 : 100));
        Assert.That(await DebitsAsync(contractId), Is.EqualTo(1));
    }

    [Test]
    public async Task TreasuryAtCapRejectsExtraCreditWithoutDebit()
    {
        var source = await WalletAsync(100);
        var treasury = Guid.NewGuid();
        await ExecuteAsync("""
            INSERT INTO currency_wallets(wallet_id,owner_type,owner_id,balance_minor_units,treasury_cap_minor_units)
            VALUES ($1,'NPC_TREASURY',gen_random_uuid(),99,100)
            """, treasury);
        Assert.That((await economy.TransferAsync(NewKey(), source, treasury, 1)).Code, Is.EqualTo("SUCCESS"));
        Assert.That((await economy.TransferAsync(NewKey(), source, treasury, 1)).Code, Is.EqualTo("ERR_TREASURY_CAP"));
        Assert.That(await BalanceAsync(treasury), Is.EqualTo(100));
        Assert.That(await BalanceAsync(source), Is.EqualTo(99));
        Assert.That(await DebitsAsync(source), Is.EqualTo(1));
    }

    [Test]
    public async Task LedgerRejectsEditsAndDeletion()
    {
        var source = await WalletAsync(100);
        var target = await WalletAsync(0);
        var result = await economy.TransferAsync(NewKey(), source, target, 100);
        Assert.That(result.Code, Is.EqualTo("SUCCESS"));
        foreach (var statement in new[]
        {
            "UPDATE economic_audit_ledger SET amount_minor_units=1 WHERE debit_wallet_id=$1",
            "DELETE FROM economic_audit_ledger WHERE debit_wallet_id=$1"
        })
        {
            var error = Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(statement, source));
            Assert.That(error!.SqlState, Is.EqualTo(PostgresErrorCodes.RaiseException));
            Assert.That(error.MessageText, Does.Contain("append-only"));
        }
        Assert.That(await ScalarAsync<long>(
            "SELECT amount_minor_units FROM economic_audit_ledger WHERE debit_wallet_id=$1", source),
            Is.EqualTo(100));
    }

    [Test]
    public async Task NinetyDaysOfflinePreservesTheEntireSnapshot()
    {
        var username = NewKey();
        var secret = NewKey();
        var account = await sessions.RegisterAsync(username, secret);
        var character = Guid.NewGuid();
        await ExecuteAsync("""
            INSERT INTO characters(character_id, account_id, display_name, last_seen_utc)
            VALUES ($1,$2,'Resident',now())
            """, character, account);
        await WalletAsync(1000, character);
        await ExecuteAsync("""
            INSERT INTO character_inventory_items(item_instance_id,character_id,item_definition_id,quantity,durability)
            VALUES (gen_random_uuid(),$1,'cloth',2,100), (gen_random_uuid(),$1,'tool',1,0)
            """, character);
        var before = await ReturningPlayerSnapshot.ReadAsync(database, account, character);
        Assert.That(before.BalanceMinorUnits, Is.EqualTo(1000));
        Assert.That(before.InventoryJson, Does.Contain("cloth").And.Contain("tool"));
        // Simulate the approved 90-day absence using the server clock, then
        // authenticate again before reading the inventory through its owner.
        await ExecuteAsync("""
            UPDATE characters SET last_seen_utc=clock_timestamp()-interval '90 days' WHERE character_id=$1
            """, character);
        var login = await sessions.LoginAsync(username, secret);
        var lease = await sessions.ValidateAsync(login.Token!);
        Assert.That(lease.Status, Is.EqualTo(SessionStatus.Success));
        Assert.That(await ReturningPlayerSnapshot.ReadAsync(database, lease.AccountId!.Value, character),
            Is.EqualTo(before));
    }
}
