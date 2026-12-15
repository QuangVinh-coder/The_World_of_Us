CREATE TABLE idempotency_records (
    idempotency_key TEXT PRIMARY KEY,
    operation_type TEXT NOT NULL,
    result_code TEXT NOT NULL,
    result_payload_json JSONB NOT NULL,
    created_at_utc TIMESTAMPTZ NOT NULL DEFAULT clock_timestamp()
);

-- One entry pairs the debit and credit so a retry cannot add half a transfer.
CREATE TABLE economic_audit_ledger (
    entry_id BIGSERIAL PRIMARY KEY,
    transaction_group_id UUID NOT NULL,
    idempotency_key TEXT NOT NULL UNIQUE REFERENCES idempotency_records(idempotency_key),
    debit_wallet_id UUID NOT NULL REFERENCES currency_wallets(wallet_id),
    credit_wallet_id UUID NOT NULL REFERENCES currency_wallets(wallet_id),
    amount_minor_units BIGINT NOT NULL CHECK (amount_minor_units > 0),
    reason_code TEXT NOT NULL,
    recorded_at_utc TIMESTAMPTZ NOT NULL DEFAULT clock_timestamp(),
    CHECK (debit_wallet_id <> credit_wallet_id)
);

-- Reject whole statements, including TRUNCATE which skips row-level triggers.
CREATE FUNCTION reject_ledger_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'Economic audit history is append-only';
END;
$$;

CREATE TRIGGER immutable_economic_history
BEFORE UPDATE OR DELETE OR TRUNCATE ON economic_audit_ledger
FOR EACH STATEMENT EXECUTE FUNCTION reject_ledger_mutation();
