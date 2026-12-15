CREATE TABLE currency_wallets (
    wallet_id UUID PRIMARY KEY,
    owner_type TEXT NOT NULL CHECK (owner_type IN ('CHARACTER', 'NPC_TREASURY', 'SYSTEM_ESCROW')),
    owner_id UUID NOT NULL,
    balance_minor_units BIGINT NOT NULL CHECK (balance_minor_units >= 0),
    treasury_cap_minor_units BIGINT NULL CHECK (treasury_cap_minor_units >= 0),
    updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT clock_timestamp(),
    UNIQUE (owner_type, owner_id),
    -- A missing cap would silently turn the fallback treasury into an unlimited wallet.
    CONSTRAINT npc_treasury_cap CHECK (owner_type <> 'NPC_TREASURY' OR
        (treasury_cap_minor_units IS NOT NULL AND balance_minor_units <= treasury_cap_minor_units))
);

-- Each contract uses its own SYSTEM_ESCROW wallet with owner_id equal to contract_id.
CREATE TABLE escrow_contracts (
    contract_id UUID PRIMARY KEY,
    poster_wallet_id UUID NOT NULL REFERENCES currency_wallets(wallet_id),
    recipient_wallet_id UUID NULL REFERENCES currency_wallets(wallet_id),
    locked_amount_minor_units BIGINT NOT NULL CHECK (locked_amount_minor_units > 0),
    status TEXT NOT NULL CHECK (status IN ('OPEN', 'COMPLETED', 'CANCELLED', 'EXPIRED')),
    expires_at_utc TIMESTAMPTZ NOT NULL,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT clock_timestamp(),
    resolved_at_utc TIMESTAMPTZ NULL
);
