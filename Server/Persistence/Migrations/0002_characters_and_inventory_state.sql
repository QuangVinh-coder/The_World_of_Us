-- A resident can return without choosing a profession. Absence never expires ownership.
CREATE TABLE characters (
    character_id UUID PRIMARY KEY,
    account_id UUID NOT NULL REFERENCES accounts(account_id),
    display_name TEXT NOT NULL,
    primary_profession_id TEXT NULL,
    last_seen_utc TIMESTAMPTZ NOT NULL,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT clock_timestamp()
);

CREATE TABLE character_inventory_items (
    item_instance_id UUID PRIMARY KEY,
    character_id UUID NOT NULL REFERENCES characters(character_id),
    item_definition_id TEXT NOT NULL,
    quantity INTEGER NOT NULL CHECK (quantity > 0),
    -- Durability is a whole percentage. A broken item still belongs to its owner.
    durability INTEGER NOT NULL CHECK (durability BETWEEN 0 AND 100),
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT clock_timestamp()
);
