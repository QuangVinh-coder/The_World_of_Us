"""Phase 2B SQL semantics exercised on fresh PostgreSQL 16 databases only."""

import asyncio
import base64
import hashlib
import hmac
import secrets
import uuid

import psycopg
from psycopg.types.json import Jsonb

from workload import INITIAL_BALANCE, MAXIMUM_DURABILITY, TREASURY_CAP, balance_error, identity, resolution_error

# Match AccountSessionService so real login work includes PBKDF2 and a five-minute lease.
PASSWORD_ITERATIONS = 100_000
LEASE_SECONDS = 300
# At 25 actors, 12 retries exhausted on an OPEN row lock. Allow up to
# 32 fresh snapshots for the 50-way run. Begin at the Phase 2B five ms
# window and cap each wait at 200 ms to bound total backoff below six seconds.
MAXIMUM_RETRIES = 32
INITIAL_DELAY_SECONDS = 0.005
MAXIMUM_DELAY_SECONDS = 0.2


def password_digest(password, salt):
    return base64.b64encode(hashlib.pbkdf2_hmac("sha256", password, salt, PASSWORD_ITERATIONS)).decode()


async def seed_database(connection, actors):
    passwords = {}
    async with connection.transaction():
        for actor in range(actors):
            player = identity("player", actor)
            treasury = identity("treasury", actor)
            # Phase 2B uses a fresh 128-bit salt and a 256-bit random credential.
            salt = secrets.token_bytes(16)
            password = secrets.token_bytes(32)
            passwords[player] = (password, salt)
            digest = await asyncio.to_thread(password_digest, password, salt)
            await connection.execute(
                "INSERT INTO accounts(account_id,username,password_hash,password_salt) VALUES (%s,%s,%s,%s)",
                (player, f"bot-{actor}", digest, base64.b64encode(salt).decode()))
            await connection.execute("""
                INSERT INTO characters(character_id,account_id,display_name,last_seen_utc)
                VALUES (%s,%s,%s,clock_timestamp())""", (player, player, f"Resident {actor}"))
            await connection.execute("""
                INSERT INTO character_inventory_items(item_instance_id,character_id,item_definition_id,quantity,durability)
                VALUES (%s,%s,'equipment',1,%s)""", (player, player, MAXIMUM_DURABILITY))
            await connection.execute("""
                INSERT INTO currency_wallets(wallet_id,owner_type,owner_id,balance_minor_units,treasury_cap_minor_units)
                VALUES (%s,'CHARACTER',%s,%s,NULL),(%s,'NPC_TREASURY',%s,0,%s)""",
                                     (player, player, INITIAL_BALANCE, treasury, treasury, TREASURY_CAP))
    return passwords


async def rotate_lease(connection, player, credentials):
    # Version the parent row as well as locking it. Under SERIALIZABLE a
    # competing first login must restart its snapshot before issuing a lease.
    cursor = await connection.execute("""
        UPDATE accounts SET username=username WHERE account_id=%s
        RETURNING password_hash,password_salt""", (player,))
    digest, encoded = await cursor.fetchone()
    derived, salt = credentials
    if not hmac.compare_digest(salt, base64.b64decode(encoded)) or not hmac.compare_digest(derived, digest):
        raise RuntimeError("ERR_AUTH_INVALID_CREDENTIALS")
    await connection.execute("""
        UPDATE account_sessions SET is_active=false, revoked_at_utc=clock_timestamp()
        WHERE account_id=%s AND is_active""", (player,))
    # Store only the SHA-256 digest, exactly as for an issued session token.
    digest = hashlib.sha256(secrets.token_hex(32).encode()).hexdigest().upper()
    await connection.execute("""
        INSERT INTO account_sessions(session_id, account_id, token_sha256, is_active, issued_at_utc, expires_at_utc)
        VALUES (%s,%s,%s,true,statement_timestamp(),statement_timestamp()+make_interval(secs => %s))""",
                             (uuid.uuid4(), player, digest, LEASE_SECONDS))
    return "SUCCESS"


async def maintain(connection, request):
    # A paired wear and repair cycle changes exactly one owned item. Comparing
    # the old value prevents a no-op update from counting as maintenance.
    before, after = MAXIMUM_DURABILITY, MAXIMUM_DURABILITY - 1
    if request.action == "REPAIR":
        before, after = after, before
    result = await connection.execute("""
        UPDATE character_inventory_items SET durability=%s,updated_at_utc=clock_timestamp()
        WHERE item_instance_id=%s AND character_id=%s AND durability=%s""",
                                      (after, request.source, request.source, before))
    if result.rowcount != 1:
        raise RuntimeError("INVALID_EQUIPMENT_STATE")
    return "SUCCESS"


async def move(connection, request):
    debit, credit, amount = request.source, request.destination, request.amount
    opening = request.action == "OPEN"
    resolving = request.action in ("EXPIRED", "COMPLETED")
    deadline = None
    if opening:
        credit = request.contract
        await connection.execute("""
            INSERT INTO currency_wallets(wallet_id,owner_type,owner_id,balance_minor_units)
            VALUES (%s,'SYSTEM_ESCROW',%s,0)""", (credit, credit))
    if resolving:
        cursor = await connection.execute("""
            SELECT poster_wallet_id,recipient_wallet_id,locked_amount_minor_units,expires_at_utc
            FROM escrow_contracts WHERE contract_id=%s AND status='OPEN' FOR UPDATE""", (request.contract,))
        terms = await cursor.fetchone()
        if not terms:
            return "ERR_CONTRACT_NOT_OPEN"
        poster, recipient, amount, deadline = terms
        credit = poster if request.action == "EXPIRED" else recipient
        if (debit, credit, amount) != (request.contract, request.destination, request.amount):
            return "ERR_INVALID_TERMS"

    identifiers = [debit, credit]
    if opening:
        identifiers.append(request.destination)
    cursor = await connection.execute("""
        SELECT wallet_id,owner_type,balance_minor_units,treasury_cap_minor_units
        FROM currency_wallets WHERE wallet_id=ANY(%s) ORDER BY wallet_id ASC FOR UPDATE""", (identifiers,))
    wallets = {key: (kind, balance, cap) for key, kind, balance, cap in await cursor.fetchall()}
    if len(wallets) != len(identifiers):
        return "ERR_WALLET_MISSING"
    source_type, available, _ = wallets[debit]
    destination_type, balance, cap = wallets[credit]
    if (source_type == "SYSTEM_ESCROW") != resolving or (destination_type == "SYSTEM_ESCROW") != opening \
            or (opening and wallets[request.destination][0] != "CHARACTER"):
        return "ERR_RESERVED_WALLET"
    if resolving:
        # Recheck after all locks. A snapshot taken before a wait can otherwise
        # pay out a contract past the database deadline.
        cursor = await connection.execute("SELECT clock_timestamp() >= %s", (deadline,))
        error = resolution_error(request.action, (await cursor.fetchone())[0])
        if error:
            return error
    if error := balance_error(available, balance, cap, amount):
        return error

    update = await connection.execute("""
        UPDATE currency_wallets SET balance_minor_units=CASE WHEN wallet_id=%s THEN %s ELSE %s END,
        updated_at_utc=clock_timestamp() WHERE wallet_id IN (%s,%s)""",
                                      (debit, available - amount, balance + amount, debit, credit))
    if update.rowcount != 2:
        raise RuntimeError("INCOMPLETE_TRANSFER")
    if opening:
        await connection.execute("""
            INSERT INTO escrow_contracts(contract_id,poster_wallet_id,recipient_wallet_id,locked_amount_minor_units,
                status,expires_at_utc) VALUES (%s,%s,%s,%s,'OPEN',clock_timestamp()+%s * interval '1 millisecond')""",
                                 (credit, debit, request.destination, amount, request.lifetime))
    if resolving:
        update = await connection.execute("""
            UPDATE escrow_contracts SET status=%s,resolved_at_utc=clock_timestamp()
            WHERE contract_id=%s AND status='OPEN'""", (request.action, debit))
        if update.rowcount != 1:
            raise RuntimeError("ESCROW_ALREADY_RESOLVED")
    await connection.execute("""
        INSERT INTO economic_audit_ledger(transaction_group_id,idempotency_key,debit_wallet_id,
            credit_wallet_id,amount_minor_units,reason_code) VALUES (%s,%s,%s,%s,%s,%s)""",
                             (uuid.uuid4(), request.key, debit, credit, amount, request.action))
    return "SUCCESS"


async def execute_once(connection, request, credentials):
    claim = await connection.execute("""
        INSERT INTO idempotency_records(idempotency_key,operation_type,result_code,result_payload_json)
        VALUES (%s,%s,'PENDING',%s) ON CONFLICT (idempotency_key) DO NOTHING""",
                                     (request.key, request.action, Jsonb(request.payload())))
    if not claim.rowcount:
        cursor = await connection.execute("""
            SELECT operation_type,result_code,result_payload_json FROM idempotency_records
            WHERE idempotency_key=%s""", (request.key,))
        action, code, payload = await cursor.fetchone()
        if action != request.action or payload != request.payload():
            return "ERR_IDEMPOTENCY_CONFLICT", True
        return code, True

    # Keep a rejection receipt, but never a provisional escrow wallet. This
    # nested transaction is a savepoint within the same serializable claim.
    async with connection.transaction() as mutation:
        if request.action == "LOGIN":
            code = await rotate_lease(connection, request.source, credentials)
        elif request.action in ("WEAR", "REPAIR"):
            code = await maintain(connection, request)
        else:
            code = await move(connection, request)
        if code != "SUCCESS":
            raise psycopg.Rollback(mutation)
    receipt = await connection.execute("""
        UPDATE idempotency_records SET result_code=%s WHERE idempotency_key=%s""", (code, request.key))
    if receipt.rowcount != 1:
        raise RuntimeError("MISSING_RECEIPT")
    return code, False


async def submit(connection, request, passwords, generator):
    credentials = None
    if request.action == "LOGIN":
        # Hash once per login outside the lock. Recheck both the salt and the
        # digest against the locked account on every fresh snapshot.
        password, salt = passwords[request.source]
        credentials = (await asyncio.to_thread(password_digest, password, salt), salt)
    for attempt in range(MAXIMUM_RETRIES + 1):
        try:
            async with connection.transaction():
                await connection.execute("SET TRANSACTION ISOLATION LEVEL SERIALIZABLE")
                code, replay = await execute_once(connection, request, credentials)
            return code, replay, attempt
        except psycopg.errors.SerializationFailure as error:
            # SQLSTATE 40001 invalidates the whole snapshot, including the
            # claim. Never retry arbitrary errors or reuse a failed transaction.
            if attempt == MAXIMUM_RETRIES:
                print("Serialization retry budget exhausted", request.action,
                      error.diag.source_function, flush=True)
                raise
            ceiling = min(MAXIMUM_DELAY_SECONDS, INITIAL_DELAY_SECONDS * 2**attempt)
            await asyncio.sleep(generator.uniform(0, ceiling))
