"""Tier A. No sockets, containers, real credentials, or Editor processes."""

import asyncio
from contextlib import asynccontextmanager
import random
from unittest.mock import AsyncMock

import psycopg
import pytest

from audit import Trace, reconcile
from local_database import DockerUnavailable, LocalDatabase, migrations
from run_load_bots import error_name
import transactions
from workload import (LEVELS, MAXIMUM_BALANCE, MAXIMUM_KEY_BYTES, TREASURY_CAP, Request,
                      balance_error, cycle, identity, resolution_error)

pytestmark = pytest.mark.unit


@pytest.mark.parametrize("amount", [0, 1, TREASURY_CAP - 1, TREASURY_CAP, TREASURY_CAP + 1,
                                     max(LEVELS) * TREASURY_CAP])
def test_balance_boundaries(amount):
    if amount == 0:
        with pytest.raises(ValueError):
            balance_error(MAXIMUM_BALANCE, 0, TREASURY_CAP, amount)
    else:
        expected = "ERR_TREASURY_CAP" if amount > TREASURY_CAP else None
        assert balance_error(MAXIMUM_BALANCE, 0, TREASURY_CAP, amount) == expected


def test_bigint_overflow_and_empty_source():
    assert balance_error(1, MAXIMUM_BALANCE, None, 1) == "ERR_BALANCE_OVERFLOW"
    assert balance_error(0, 0, None, 1) == "ERR_INSUFFICIENT_FUNDS"
    assert balance_error(1, MAXIMUM_BALANCE - 1, None, 1) is None


@pytest.mark.parametrize("length", [0, 1, MAXIMUM_KEY_BYTES - 1, MAXIMUM_KEY_BYTES, MAXIMUM_KEY_BYTES + 1])
def test_payload_key_bytes(length):
    if length == 0 or length > MAXIMUM_KEY_BYTES:
        with pytest.raises(ValueError):
            Request("a" * length, "LOGIN", identity("player", 1))
    else:
        assert len(Request("a" * length, "LOGIN", identity("player", 1)).key) == length


def test_post_ttl_expiry():
    assert resolution_error("COMPLETED", True) == "ERR_CONTRACT_EXPIRED"
    assert resolution_error("COMPLETED", False) is None
    assert resolution_error("EXPIRED", True) is None
    assert resolution_error("EXPIRED", False) == "ERR_CONTRACT_NOT_EXPIRED"


@pytest.mark.parametrize("actors", LEVELS)
def test_seed_replay_mix_and_contract_ownership(actors):
    keys = set()
    for actor in range(actors):
        block = cycle(actor, actors, 0)
        assert block == cycle(actor, actors, 0)
        assert block != cycle(actor, actors, 0, seed=0)
        unique = {request.key for request in block}
        assert not keys.intersection(unique)
        keys.update(unique)
        assert len(block) == 20 and len(unique) == 18
        assert len(set(block)) == len(unique)
        assert sum(request.amount == MAXIMUM_BALANCE for request in block) == 1
        opened = {request.contract: request for request in block if request.action == "OPEN"}
        for request in block:
            if request.action == "EXPIRED":
                assert opened[request.contract].source == request.destination
            if request.action == "COMPLETED":
                assert opened[request.contract].destination == request.destination


def test_audit_detects_balanced_but_unlogged_credit_and_duplicate():
    entry = ("one", "source", "target", 1, "TRANSFER")
    initial = {"source": 5, "target": 0}
    expected = {"one": entry[1:]}
    wrong = reconcile(initial, {"source": 3, "target": 2}, [entry], expected)
    assert wrong["currency_drift"] == 0 and wrong["unlogged_wallet_diffs"] == 2
    duplicate = reconcile(initial, {"source": 3, "target": 2}, [entry, entry], expected)
    assert duplicate["double_credits"] == 1
    missing = reconcile(initial, initial, [], expected)
    assert missing["ledger_mismatches"] == 1
    invalid = reconcile(initial, {"source": -1, "target": 7}, [], {})
    assert invalid["negative_balances"] == 1 and invalid["currency_drift"] == 1


def test_false_replay_and_wrong_business_rejection_fail():
    trace = Trace()
    request = cycle(0, 25, 0)[1]
    with pytest.raises(RuntimeError):
        trace.record(request, "SUCCESS", True, 0, 1)
    trace.record(request, "SUCCESS", False, 0, 1)
    with pytest.raises(RuntimeError):
        trace.record(request, "SUCCESS", False, 0, 1)
    with pytest.raises(RuntimeError):
        trace.record(cycle(0, 25, 0)[6], "SUCCESS", False, 0, 1)


class FakeConnection:
    def __init__(self):
        self.execute = AsyncMock()
        self.transactions = 0

    @asynccontextmanager
    async def transaction(self):
        self.transactions += 1
        yield


def test_serialization_retry_enters_new_transaction(monkeypatch):
    execute = AsyncMock(side_effect=[psycopg.errors.SerializationFailure(), ("SUCCESS", False)])
    monkeypatch.setattr(transactions, "execute_once", execute)
    connection = FakeConnection()
    result = asyncio.run(transactions.submit(connection, cycle(0, 25, 0)[1], {}, random.Random(0)))
    assert result == ("SUCCESS", False, 1)
    assert connection.transactions == 2
    connection.execute.assert_called_with("SET TRANSACTION ISOLATION LEVEL SERIALIZABLE")


@pytest.mark.parametrize("failure", [psycopg.errors.SerializationFailure, psycopg.errors.UniqueViolation])
def test_retry_bound_and_other_sql_states(monkeypatch, failure):
    monkeypatch.setattr(transactions, "execute_once", AsyncMock(side_effect=failure()))
    monkeypatch.setattr(transactions.asyncio, "sleep", AsyncMock())
    connection = FakeConnection()
    with pytest.raises(failure):
        asyncio.run(transactions.submit(connection, cycle(0, 25, 0)[1], {}, random.Random(0)))
    retries = transactions.MAXIMUM_RETRIES if failure == psycopg.errors.SerializationFailure else 0
    assert connection.transactions == retries + 1


def test_pinned_migration_sequence_and_schema():
    files = list(migrations())
    assert [version for version, _, _ in files] == ["0001", "0002", "0003", "0004"]
    assert "npc_treasury_cap" in files[2][2]
    assert "immutable_economic_history" in files[3][2]


def test_different_payload_cannot_reuse_claim():
    connection = FakeConnection()
    request = cycle(0, 25, 0)[1]
    existing = AsyncMock()
    existing.rowcount = 0
    existing.fetchone.return_value = (request.action, "SUCCESS", {**request.payload(), "amount": 0})
    connection.execute.return_value = existing
    assert asyncio.run(transactions.execute_once(connection, request, None)) == ("ERR_IDEMPOTENCY_CONFLICT", True)
    assert connection.execute.await_count == 2


def test_changed_salt_prevents_issuing_or_revoking_a_lease():
    connection = FakeConnection()
    account = AsyncMock()
    account.fetchone.return_value = ("digest", "YQ==")
    connection.execute.return_value = account
    with pytest.raises(RuntimeError, match="ERR_AUTH_INVALID_CREDENTIALS"):
        asyncio.run(transactions.rotate_lease(connection, identity("player", 0), ("digest", b"b")))
    assert connection.execute.await_count == 1


def test_cleanup_checks_labels_and_reports_leaks(monkeypatch):
    monkeypatch.setattr("local_database.free_port", lambda: 5432)
    database = LocalDatabase()
    database.started = True
    commands = []

    def leftover(*arguments):
        commands.append(arguments)
        return "remaining" if arguments[0] == "volume" else ""

    monkeypatch.setattr(database, "command", leftover)
    with pytest.raises(RuntimeError, match="COMPOSE_RESOURCE_REMAINS"):
        database.close()
    assert "--volumes" in commands[0] and database.project in commands[0]
    assert commands[-1][-1] == "label=com.docker.compose.project=" + database.project


def test_unreachable_docker_is_blocked_and_errors_are_redacted(monkeypatch):
    monkeypatch.setattr("local_database.free_port", lambda: 5432)
    monkeypatch.setattr("local_database.docker_executable", lambda: "docker")
    database = LocalDatabase()

    def unavailable(*arguments):
        raise OSError(database.password)

    monkeypatch.setattr(database, "command", unavailable)
    with pytest.raises(DockerUnavailable) as result:
        database.start()
    assert database.password not in error_name(result.value)
    assert database.password not in error_name(OSError(database.password))
    assert database.close() is None
