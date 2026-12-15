import pytest

from economy import (
    ContractState, DuplicateSettlementError, EconomicLedger, Equipment, EscrowContract,
    MAINTENANCE_THRESHOLD, MAX_DURABILITY,
)
from simulate import CONFIG, simulate

CAP = CONFIG["npc_treasury_cap"]


@pytest.mark.parametrize("amount", [0, 1, CAP - 1, CAP, CAP + 1])
def test_budget_both_directions(amount):
    ledger = EconomicLedger({"poster": CAP + 1}, CAP, 0)
    if 0 < amount <= CAP:
        ledger.npc_sells("poster", amount)
        assert ledger.npc_treasury_balance == amount
        ledger.npc_buys("poster", amount)
    else:
        with pytest.raises(ValueError):
            ledger.npc_sells("poster", amount)
    with pytest.raises(ValueError):
        ledger.npc_buys("poster", 1)
    assert ledger.npc_treasury_balance == 0
    assert ledger.player_balances["poster"] == CAP + 1
    ledger.check_conservation()


@pytest.mark.parametrize("amount", [-1, 0, True, 1.1])
def test_invalid_quantity_is_atomic(amount):
    ledger = EconomicLedger({"poster": 5}, 0, 0)
    for operation in (ledger.mint, ledger.burn, ledger.npc_buys, ledger.npc_sells):
        with pytest.raises(ValueError):
            operation("poster", amount)
    with pytest.raises(ValueError):
        EscrowContract(ledger, "order", "poster", amount, 2)
    assert not ledger.entries
    assert not ledger.escrow_balances


def test_aggregate_supply_and_integer_precision():
    actors = max(sum(counts) for counts in CONFIG["scenarios"].values())
    ledger = EconomicLedger({str(index): CAP for index in range(actors)}, CAP, 0)
    assert ledger.initial_supply == actors * CAP
    # Exceed double precision to detect any hidden conversion through float.
    ledger.mint("0", 2**54 + 1)
    ledger.burn("0", 2**54)
    assert ledger.player_balances["0"] == CAP + 1
    ledger.check_conservation()


@pytest.fixture
def ledger():
    return EconomicLedger({"poster": 10, "worker": 0}, CAP, 0)


def test_single_delivery_and_global_key_replay(ledger):
    order = EscrowContract(ledger, "order", "poster", 5, 3)
    assert ledger.escrow_balances == {"order": 5}
    ledger.check_conservation()
    with pytest.raises(ValueError):
        order.complete(1, "transfer")
    order.accept("worker", 1)
    order.complete(2, "transfer")
    assert order.state == ContractState.COMPLETED
    with pytest.raises(DuplicateSettlementError):
        order.complete(2, "transfer")
    with pytest.raises(ValueError):
        order.complete(2, "different")
    other = EscrowContract(ledger, "other", "poster", 5, 3)
    other.accept("worker", 2)
    with pytest.raises(DuplicateSettlementError):
        other.complete(2, "transfer")
    assert ledger.player_balances["worker"] == 5
    assert ledger.escrow_balances["other"] == 5
    ledger.check_conservation()


@pytest.mark.parametrize("day", [2, 3, 4])
def test_cancel_or_expire_once(ledger, day):
    order = EscrowContract(ledger, "order", "poster", 10, 3)
    order.accept("worker", 1)
    if day < order.deadline:
        order.cancel(day)
        assert order.state == ContractState.CANCELLED
    else:
        with pytest.raises(ValueError):
            order.complete(day, "late")
        assert order.state == ContractState.EXPIRED
    assert not order.expire(5)
    assert ledger.player_balances == {"poster": 10, "worker": 0}
    assert ledger.escrow_balances["order"] == 0
    ledger.check_conservation()


def test_maintenance_preserves_equipment(ledger):
    tool = Equipment()
    tool.wear(MAX_DURABILITY - MAINTENANCE_THRESHOLD - 1)
    with pytest.raises(ValueError):
        tool.maintain(ledger, "poster", 2)
    tool.wear(1)
    assert not tool.maintain(ledger, "poster", 2)
    tool.wear(MAX_DURABILITY + 1)
    assert tool.durability == 0
    assert tool.maintain(ledger, "poster", 2)
    assert tool.durability == MAX_DURABILITY
    assert ledger.total_burned == 2
    ledger.check_conservation()


@pytest.mark.parametrize("name", CONFIG["scenarios"])
def test_scenario_replay_and_item_conservation(name):
    report = simulate(name)
    assert report == simulate(name)
    metrics = report["metrics"]
    assert metrics["unmet_demand"] == metrics["total_minted"] == report["escrow_total"] == 0
    assert metrics["paid_repairs"] > 0 and metrics["recycled"] > 0
    initial_stock = CONFIG["npc_stock_per_item"] * len(CONFIG["archetypes"])
    remaining = sum(report["npc_stock"].values()) + sum(report["unsold_goods"].values())
    assert initial_stock + metrics["produced"] == remaining + metrics["consumed"]
    if name == "returning_absent_player":
        assert len(report["absence"]) == 2
        assert metrics["active_days"] == 10 * 180 - 2 * 30
        for history in report["absence"].values():
            assert history["before"] == history["returned"]
            assert history["after_first_day"] != history["returned"]
    if name == "solo_online":
        assert metrics["npc_sales"] == metrics["npc_purchases"] == 180
    if name == "balanced_small_community":
        assert metrics["peer_trades"] == metrics["active_days"]
    if name == "skewed_small_community":
        assert metrics["npc_sales"] > 0 and metrics["cooperation_savings"] > 0


def test_exhaustion_is_visible():
    settings = dict(CONFIG, npc_treasury_cap=0, npc_initial_balance=0)
    report = simulate("solo_online", settings)
    assert report["metrics"]["unmet_demand"] == settings["simulation_days"]
    assert report["metrics"]["npc_treasury_balance"] == 0


def test_overdue_invalid_request_still_refunds(ledger):
    order = EscrowContract(ledger, "overdue", "poster", 7, 3)
    order.accept("worker", 1)
    with pytest.raises(ValueError):
        order.complete(4, "")
    assert order.state == ContractState.EXPIRED
    assert ledger.player_balances["poster"] == 10
    ledger.check_conservation()


def test_zero_initial_supply_has_no_inflation_denominator():
    report = simulate("solo_online", dict(CONFIG, initial_wallet=0, npc_initial_balance=0))
    assert report["metrics"]["inflation_ratio"] is None
    assert report["metrics"]["unmet_demand"] == CONFIG["simulation_days"]


@pytest.mark.parametrize("durability", [-1, MAX_DURABILITY + 1, 1.5])
def test_invalid_starting_durability(durability):
    with pytest.raises(ValueError):
        Equipment(durability)


def test_treasury_at_cap_rejects_additional_income():
    ledger = EconomicLedger({"player": 1}, CAP, CAP)
    with pytest.raises(ValueError):
        ledger.npc_sells("player", 1)
    assert ledger.player_balances["player"] == 1
    assert ledger.npc_treasury_balance == CAP
    ledger.check_conservation()
