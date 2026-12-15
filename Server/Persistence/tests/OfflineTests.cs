using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace GameProject3D.Persistence.Tests;

[Category("Unit")]
public sealed class OfflineTests
{
    [Test]
    public void PasswordUsesRandomSaltAndTheAgreedWorkFactor()
    {
        var secret = Guid.NewGuid().ToString();
        var first = AccountSessionService.HashPassword(secret);
        var second = AccountSessionService.HashPassword(secret);
        Assert.That(first.Salt != second.Salt && first.Hash != second.Hash);
        var salt = Convert.FromBase64String(first.Salt);
        Assert.That(salt, Has.Length.EqualTo(16));
        // Recompute independently so a matching pair of weakened helpers cannot pass.
        var expected = Rfc2898DeriveBytes.Pbkdf2(secret, salt, 100_000, HashAlgorithmName.SHA256, 32);
        Assert.That(Convert.ToBase64String(expected) == first.Hash);
        Assert.That(AccountSessionService.Matches(secret, first.Hash, first.Salt));
        Assert.That(AccountSessionService.Matches(secret + "!", first.Hash, first.Salt), Is.False);
    }

    [Test]
    public void ConnectionAndSessionDiagnosticsOmitSecrets()
    {
        var secret = Guid.NewGuid().ToString();
        var settings = new NpgsqlConnectionStringBuilder
        {
            Username = secret, Password = secret + ";", ApplicationName = secret, Port = 5432
        };
        var message = PersistenceDatabase.Redact(settings.ConnectionString);
        Assert.That(message, Is.EqualTo("PostgreSQL port=5432 credentials=[REDACTED]"));
        Assert.That(new SessionResult(SessionStatus.Success, token: secret).ToString()!.Contains(secret), Is.False);
    }

    [Test]
    public void MigrationBytesDetectEvenASingleAppendedByte()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Migrations"), "*.sql");
        Assert.That(files, Has.Length.EqualTo(4));
        foreach (var path in files)
        {
            var bytes = File.ReadAllBytes(path);
            var version = Path.GetFileName(path)[..4];
            var checksum = Convert.ToHexString(SHA256.HashData(bytes));
            MigrationRunner.Verify(version, checksum, MigrationRunner.Checksum(bytes));
            Assert.Throws<MigrationChecksumMismatchException>(() =>
                MigrationRunner.Verify(version, checksum, MigrationRunner.Checksum([.. bytes, 0])));
        }
    }

    [Test]
    public void ReverseTransfersUseTheSameUnsignedUuidOrder()
    {
        var lower = Guid.Parse("7fffffff-ffff-ffff-ffff-ffffffffffff");
        var higher = Guid.Parse("80000000-0000-0000-0000-000000000000");
        Assert.That(EconomicRules.LockOrder(lower, higher), Is.EqualTo(new[] { lower, higher }));
        Assert.That(EconomicRules.LockOrder(higher, lower), Is.EqualTo(new[] { lower, higher }));
        Assert.Throws<ArgumentException>(() => EconomicRules.LockOrder(higher, higher));
        Assert.Throws<ArgumentException>(() => EconomicRules.LockOrder(Guid.Empty, lower));
    }

    [TestCase(-1L)]
    [TestCase(0L)]
    [TestCase(long.MinValue)]
    public void NonPositiveTransfersAreInvalid(long amount) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EconomicRules.ValidateAmount(amount));

    // Match the 100-unit fixture, including all 16 contenders' aggregate demand.
    [TestCase(1L, null)]
    [TestCase(99L, null)]
    [TestCase(100L, null)]
    [TestCase(101L, "ERR_INSUFFICIENT_FUNDS")]
    [TestCase(1600L, "ERR_INSUFFICIENT_FUNDS")]
    public void WalletBoundary(long amount, string? expected) =>
        Assert.That(EconomicRules.CheckBalances(100, 0, null, amount), Is.EqualTo(expected));

    [Test]
    public void CreditCannotOverflowOrBypassTreasuryLimit()
    {
        Assert.That(EconomicRules.CheckBalances(long.MaxValue, 0, null, long.MaxValue), Is.Null);
        Assert.That(EconomicRules.CheckBalances(long.MaxValue, 1, null, long.MaxValue),
            Is.EqualTo("ERR_BALANCE_OVERFLOW"));
        Assert.That(EconomicRules.CheckBalances(1, 99, 100, 1), Is.Null);
        Assert.That(EconomicRules.CheckBalances(1, 100, 100, 1), Is.EqualTo("ERR_TREASURY_CAP"));
    }

    [Test]
    public void CanonicalKeysPreserveCaseAndLimitEncodedBytes()
    {
        Assert.That(EconomicRules.CanonicalKey("  e\u0301 "), Is.EqualTo("\u00e9"));
        Assert.That(EconomicRules.CanonicalKey("Key"), Is.Not.EqualTo(EconomicRules.CanonicalKey("key")));
        var maximum = new string('\u00e9', EconomicRules.MaximumKeyBytes / 2);
        Assert.That(Encoding.UTF8.GetByteCount(EconomicRules.CanonicalKey(maximum)), Is.EqualTo(256));
        Assert.Throws<ArgumentException>(() => EconomicRules.CanonicalKey(maximum + "x"));
        Assert.Throws<ArgumentException>(() => EconomicRules.CanonicalKey(" "));
        Assert.Throws<ArgumentException>(() => EconomicRules.CanonicalKey("a\0b"));
    }
}
