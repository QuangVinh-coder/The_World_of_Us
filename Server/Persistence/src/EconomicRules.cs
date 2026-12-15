using System.Text;

namespace GameProject3D.Persistence;

public sealed record EconomicResult(string Code, Guid? TransactionGroupId = null, Guid? ContractId = null);

internal static class EconomicRules
{
    // Small opaque keys keep retries cheap to index while allowing several UUIDs.
    // Limit encoded bytes so multi-byte text cannot bypass the storage budget.
    internal const int MaximumKeyBytes = 256;

    internal static string CanonicalKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var canonical = key.Trim().Normalize(NormalizationForm.FormC);
        if (canonical.Any(char.IsControl) || Encoding.UTF8.GetByteCount(canonical) > MaximumKeyBytes)
            throw new ArgumentException("Invalid idempotency key.", nameof(key));
        return canonical;
    }

    internal static Guid[] LockOrder(Guid debit, Guid credit)
    {
        if (debit == Guid.Empty || credit == Guid.Empty || debit == credit)
            throw new ArgumentException("Two distinct wallets are required.");
        return debit.CompareTo(credit) < 0 ? [debit, credit] : [credit, debit];
    }

    internal static void ValidateAmount(long amount)
    {
        if (amount <= 0)
            throw new ArgumentOutOfRangeException(nameof(amount));
    }

    internal static string? CheckBalances(long available, long destination, long? treasuryCap, long amount)
    {
        ValidateAmount(amount);
        if (available < amount)
            return "ERR_INSUFFICIENT_FUNDS";
        // Compare remaining capacity before adding. An overflowing BIGINT could
        // otherwise turn a credit into a negative balance or abort the transaction.
        if (amount > long.MaxValue - destination)
            return "ERR_BALANCE_OVERFLOW";
        if (treasuryCap.HasValue && amount > treasuryCap.Value - destination)
            return "ERR_TREASURY_CAP";
        return null;
    }
}
