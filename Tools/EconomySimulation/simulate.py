"""Run the four finite-horizon experiments and export reproducible evidence."""

import csv
import json
import random
from collections import Counter
from pathlib import Path

from economy import EconomicLedger, Equipment, EscrowContract, MAINTENANCE_THRESHOLD, MAX_DURABILITY

ROOT = Path(__file__).resolve().parent
OUTPUT = ROOT.parents[1] / "QA_Artifacts" / "Phase-2A" / "EconomySim"
CONFIG = json.loads((ROOT / "config/scenarios.json").read_text(encoding="utf-8"))

# The plan fixes the seed, 180 daily ticks, populations and 30-day absence.
# Each active resident offers one item and requests one complementary item.
# Prices 3/4/5 give each peer one extra unit compared with the NPC alternative.
# A wallet of 500 covers 180 spreads of 2 plus upkeep. A treasury of 300
# tolerates 100 unmatched purchases. Its 3600 cap covers the skewed cohort's
# expected net receipts, and 1500 units cover 8 * 180 missing daily supplies.
# Wear up to 8 exercises multiple repairs before day 60. A repair costs one
# fallback spread so we can measure the sink separately from trading losses.


def simulate(name, settings=CONFIG):
    generator = random.Random(settings["seed"])
    roles = settings["archetypes"]
    population = [
        role for role, count in zip(roles, settings["scenarios"][name], strict=True)
        for _ in range(count)
    ]
    residents = {f"resident_{index}": role for index, role in enumerate(population)}
    ledger = EconomicLedger(dict.fromkeys(residents, settings["initial_wallet"]),
                            settings["npc_treasury_cap"], settings["npc_initial_balance"])
    equipment = {player: Equipment() for player in residents}
    stock = Counter({role["produces"]: settings["npc_stock_per_item"] for role in roles.values()})
    initial_stock = sum(stock.values())
    offers = Counter()
    totals = Counter()
    circulation_base = 0
    absence = {}
    absent = list(residents)[:settings["absent_players"]] if name == "returning_absent_player" else []
    peer_price = settings["peer_price"]
    purchase = settings["npc_purchase_price"]
    sale = settings["npc_sale_price"]

    def snapshot(player):
        return dict(wallet=ledger.player_balances[player], goods=offers[player],
                    durability=equipment[player].durability, parts=equipment[player].recycled_parts)

    for day in range(1, settings["simulation_days"] + 1):
        if day == settings["absence_start"]:
            absence = {player: {"before": snapshot(player)} for player in absent}
        if day == settings["return_day"]:
            for player in absent:
                absence[player]["returned"] = snapshot(player)
                if absence[player]["before"] != absence[player]["returned"]:
                    raise ArithmeticError("Absent resident lost assets")

        offline = absent if settings["absence_start"] <= day < settings["return_day"] else []
        active = [player for player in residents if player not in offline]
        generator.shuffle(active)
        totals["active_days"] += len(active)
        circulation_base += sum(ledger.player_balances.values())
        for player in active:
            tool = equipment[player]
            if tool.durability <= MAINTENANCE_THRESHOLD:
                cost = settings["maintenance_cost"]
                if tool.recycled_parts or ledger.player_balances[player] >= cost:
                    recycled = tool.maintain(ledger, player, cost)
                    totals["recycled" if recycled else "paid_repairs"] += 1
                else:
                    totals["deferred_repairs"] += 1
            if tool.durability:
                offers[player] += 1
                totals["produced"] += 1
                tool.wear(generator.randint(1, settings["maximum_daily_wear"]))

        # Match players first. Payment is reserved for a single delivery with
        # a next-day deadline, preventing a missing supplier from locking funds.
        unmatched = []
        for buyer in active:
            needed = roles[residents[buyer]]["needs"]
            seller = next((player for player in active if player != buyer and offers[player]
                           and roles[residents[player]]["produces"] == needed), None)
            if seller is None or ledger.player_balances[buyer] < peer_price:
                unmatched.append(buyer)
                continue
            reference = f"{day}/{buyer}"
            contract = EscrowContract(ledger, reference, buyer, peer_price, day + 1)
            contract.accept(seller, day)
            contract.complete(day, reference)
            offers[seller] -= 1
            totals["peer_trades"] += 1

        # Only paid purchases replenish stock. Unmatched offers remain
        # owned when the treasury runs dry. An NPC can buy at most one per
        # active seller each day to avoid clearing a whole backlog at once.
        for player in active:
            if offers[player] and ledger.npc_treasury_balance >= purchase:
                ledger.npc_buys(player, purchase)
                offers[player] -= 1
                stock[roles[residents[player]]["produces"]] += 1
                totals["npc_purchases"] += 1
        for buyer in unmatched:
            needed = roles[residents[buyer]]["needs"]
            if (stock[needed] and ledger.player_balances[buyer] >= sale
                    and ledger.npc_treasury_balance + sale <= ledger.npc_treasury_cap):
                ledger.npc_sells(buyer, sale)
                stock[needed] -= 1
                totals["npc_sales"] += 1
            else:
                totals["unmet_demand"] += 1
        if day == settings["return_day"]:
            for player in absent:
                absence[player]["after_first_day"] = snapshot(player)
        ledger.check_conservation()
        consumed = totals["peer_trades"] + totals["npc_sales"]
        if initial_stock + totals["produced"] != sum(stock.values()) + sum(offers.values()) + consumed:
            raise ArithmeticError("Unbalanced item supply")
        if any(ledger.escrow_balances.values()):
            raise ArithmeticError("Open escrow after daily delivery")

    consumed = totals["peer_trades"] + totals["npc_sales"]
    if consumed + totals["unmet_demand"] != totals["active_days"]:
        raise ArithmeticError("Unaccounted demand")
    # Velocity counts final payments once, excluding the internal escrow leg.
    # Inflation here measures money supply change, not a consumer price index.
    payments = totals["peer_trades"] * peer_price + totals["npc_sales"] * sale
    payments += totals["npc_purchases"] * purchase
    metrics = dict(
        scenario=name, seed=settings["seed"], days=settings["simulation_days"],
        players=len(residents), active_days=totals["active_days"],
        produced=totals["produced"], consumed=consumed, unmet_demand=totals["unmet_demand"],
        peer_trades=totals["peer_trades"], npc_purchases=totals["npc_purchases"],
        npc_sales=totals["npc_sales"], npc_inflow=totals["npc_sales"] * sale,
        npc_outflow=totals["npc_purchases"] * purchase,
        cooperation_savings=totals["peer_trades"] * (sale - purchase),
        paid_repairs=totals["paid_repairs"], recycled=totals["recycled"],
        deferred_repairs=totals["deferred_repairs"], initial_supply=ledger.initial_supply,
        initial_player_money=settings["initial_wallet"] * len(residents),
        final_player_money=sum(ledger.player_balances.values()),
        minimum_final_wallet=min(ledger.player_balances.values()),
        total_minted=ledger.total_minted, total_burned=ledger.total_burned,
        npc_treasury_balance=ledger.npc_treasury_balance, npc_treasury_cap=ledger.npc_treasury_cap,
        daily_velocity=payments / circulation_base if circulation_base else 0,
        inflation_ratio=((ledger.total_minted - ledger.total_burned) / ledger.initial_supply
                         if ledger.initial_supply else None),
    )
    return dict(metrics=metrics, player_balances=ledger.player_balances, absence=absence,
                npc_stock=dict(stock), escrow_total=sum(ledger.escrow_balances.values()),
                unsold_goods=dict(offers))


def export(output=OUTPUT):
    reports = [simulate(name) for name in CONFIG["scenarios"]]
    output.mkdir(parents=True, exist_ok=True)
    (output / "economy_simulation_report.json").write_text(
        json.dumps(dict(assumptions=dict(CONFIG, max_durability=MAX_DURABILITY,
                                        maintenance_threshold=MAINTENANCE_THRESHOLD),
                        reports=reports), indent=2) + "\n", encoding="utf-8")
    with (output / "economy_simulation_metrics.csv").open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=reports[0]["metrics"])
        writer.writeheader()
        writer.writerows(report["metrics"] for report in reports)


if __name__ == "__main__":
    export()
