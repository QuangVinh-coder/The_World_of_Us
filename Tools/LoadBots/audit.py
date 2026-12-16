"""Compare live receipts and wallet history against the submitted requests."""

from collections import Counter
from dataclasses import dataclass, field

from workload import INITIAL_BALANCE, MAXIMUM_BALANCE, MAXIMUM_DURABILITY, TREASURY_CAP, identity


@dataclass
class Trace:
    requests: dict = field(default_factory=dict)
    ledger: dict = field(default_factory=dict)
    outcomes: Counter = field(default_factory=Counter)
    actions: Counter = field(default_factory=Counter)
    latencies: list = field(default_factory=list)
    retries: int = 0
    duplicates: int = 0

    def record(self, request, code, replay, retries, milliseconds):
        expected = "SUCCESS"
        if request.amount == MAXIMUM_BALANCE:
            expected = "ERR_INSUFFICIENT_FUNDS"
        if request.action == "NPC_SALE" and request.amount == 1:
            expected = "ERR_TREASURY_CAP"
        if code != expected or replay != (request.key in self.requests):
            raise RuntimeError("WRONG_RESULT_" + request.action + "_" + code)
        self.latencies.append(milliseconds)
        self.retries += retries
        if replay:
            if self.requests[request.key] != (request.action, code, request.payload()):
                raise RuntimeError("MISMATCHED_REPLAY")
            self.duplicates += 1
            return
        self.requests[request.key] = (request.action, code, request.payload())
        self.actions[request.action] += 1
        self.outcomes[code] += 1
        if request.amount and code == "SUCCESS":
            credit = request.contract if request.action == "OPEN" else request.destination
            self.ledger[request.key] = (request.source, credit, request.amount, request.action)


def reconcile(initial, final, entries, expected):
    # Global supply alone cannot detect a credit sent to the wrong wallet.
    # Replay each immutable pair and compare all keys, including zero wallets.
    balances = initial.copy()
    observed = {}
    duplicates = 0
    for key, debit, credit, amount, reason in entries:
        duplicates += key in observed
        observed[key] = (debit, credit, amount, reason)
        balances[debit] = balances.get(debit, 0) - amount
        balances[credit] = balances.get(credit, 0) + amount
    return {
        "initial_supply": sum(initial.values()),
        "final_supply": sum(final.values()),
        "currency_drift": sum(final.values()) - sum(initial.values()),
        "negative_balances": sum(balance < 0 for balance in final.values()),
        "double_credits": duplicates,
        "ledger_entries": len(entries),
        "ledger_mismatches": sum(observed.get(key) != expected.get(key) for key in observed.keys() | expected.keys()),
        "unlogged_wallet_diffs": sum(final.get(key) != balances.get(key) for key in final.keys() | balances.keys()),
    }


async def rows(connection, query):
    return await (await connection.execute(query)).fetchall()


async def wallets(connection):
    return dict(await rows(connection, "SELECT wallet_id,balance_minor_units FROM currency_wallets"))


async def audit(connection, actors, trace, initial):
    async with connection.transaction():
        final = await wallets(connection)
        entries = await rows(connection, """
            SELECT idempotency_key,debit_wallet_id,credit_wallet_id,amount_minor_units,reason_code
            FROM economic_audit_ledger ORDER BY entry_id""")
        receipts = {key: (action, code, payload) for key, action, code, payload in await rows(connection, """
            SELECT idempotency_key,operation_type,result_code,result_payload_json FROM idempotency_records""")}
        sessions = await rows(connection, """
            SELECT account_id, count(*), count(*) FILTER (WHERE is_active AND expires_at_utc > clock_timestamp()
                AND revoked_at_utc IS NULL),count(*) FILTER (WHERE NOT is_active AND revoked_at_utc IS NOT NULL)
            FROM account_sessions GROUP BY account_id""")
        contracts = await rows(connection, """
            SELECT contract_id,status,poster_wallet_id,recipient_wallet_id,locked_amount_minor_units,
                   (status='EXPIRED' AND resolved_at_utc >= expires_at_utc)
                   OR (status='COMPLETED' AND resolved_at_utc < expires_at_utc)
            FROM escrow_contracts""")
        inventory = await rows(connection, """
            SELECT character_id,durability,quantity FROM character_inventory_items""")
        treasuries = await rows(connection, """
            SELECT wallet_id,treasury_cap_minor_units FROM currency_wallets WHERE owner_type='NPC_TREASURY'""")
    metrics = reconcile(initial, final, entries, trace.ledger)
    players = {identity("player", index) for index in range(actors)}
    expected_sessions = Counter(payload["source"] for action, _, payload in trace.requests.values() if action == "LOGIN")
    opened = {payload["contract"]: payload for action, _, payload in trace.requests.values() if action == "OPEN"}
    resolved = {payload["contract"]: action for action, _, payload in trace.requests.values()
                if action in ("EXPIRED", "COMPLETED")}
    metrics.update({
        "receipt_mismatches": sum(receipts.get(key) != trace.requests.get(key)
                                  for key in receipts.keys() | trace.requests.keys()),
        "active_leases": sum(active for _, _, active, _ in sessions),
        "lease_errors": len(players.symmetric_difference(key for key, *_ in sessions)) + sum(
            active != 1 or revoked != total - 1 or total != expected_sessions[str(key)]
            for key, total, active, revoked in sessions),
        "escrow_errors": abs(len(contracts) - len(opened)) + sum(
            not timing or resolved.get(str(key)) != status or final.get(key) != 0
            or str(poster) != opened[str(key)]["source"] or str(recipient) != opened[str(key)]["destination"]
            or amount != opened[str(key)]["amount"] for key, status, poster, recipient, amount, timing in contracts),
        "equipment_errors": len(players.symmetric_difference(row[0] for row in inventory))
            + sum(value != MAXIMUM_DURABILITY or quantity != 1 for _, value, quantity in inventory),
        "treasury_errors": abs(len(treasuries) - actors)
            + sum(cap != TREASURY_CAP or final[key] > cap or final[key] < 0 for key, cap in treasuries),
    })
    return metrics


def verified(metrics, trace, actors):
    counts = len(trace.latencies)
    zeros = ("currency_drift", "negative_balances", "double_credits", "unlogged_wallet_diffs",
             "ledger_mismatches", "receipt_mismatches", "escrow_errors", "equipment_errors",
             "treasury_errors", "lease_errors")
    return (all(metrics[name] == 0 for name in zeros)
            and metrics["initial_supply"] == actors * INITIAL_BALANCE and metrics["active_leases"] == actors
            and counts >= actors * 20 and counts == trace.duplicates * 10
            and counts == trace.outcomes["ERR_INSUFFICIENT_FUNDS"] * 20
            and counts == trace.outcomes["ERR_TREASURY_CAP"] * 20
            and all(trace.actions[action] for action in
                    ("LOGIN", "TRANSFER", "NPC_SALE", "NPC_PURCHASE", "OPEN", "EXPIRED", "COMPLETED", "REPAIR")))
