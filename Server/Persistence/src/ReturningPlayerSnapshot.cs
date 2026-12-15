using Npgsql;

namespace GameProject3D.Persistence;

public sealed record ReturningPlayerSnapshot(long BalanceMinorUnits, string InventoryJson)
{
    public static async Task<ReturningPlayerSnapshot> ReadAsync(NpgsqlDataSource database,
        Guid accountId, Guid characterId, CancellationToken cancellation = default)
    {
        // One statement reads money and inventory at the same snapshot. Stable item
        // order prevents a different query plan from looking like lost equipment.
        await using var command = database.CreateCommand("""
            SELECT wallet.balance_minor_units,
                COALESCE((SELECT jsonb_agg(to_jsonb(item) ORDER BY item.item_instance_id)
                          FROM character_inventory_items AS item
                          WHERE item.character_id = resident.character_id), '[]'::jsonb)::text
            FROM characters AS resident
            JOIN currency_wallets AS wallet ON wallet.owner_type = 'CHARACTER'
                AND wallet.owner_id = resident.character_id
            WHERE resident.account_id = $1 AND resident.character_id = $2
            """);
        command.Parameters.AddWithValue(accountId);
        command.Parameters.AddWithValue(characterId);
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        if (!await reader.ReadAsync(cancellation))
            throw new InvalidOperationException("Owned character or wallet missing.");
        return new(reader.GetInt64(0), reader.GetString(1));
    }
}
