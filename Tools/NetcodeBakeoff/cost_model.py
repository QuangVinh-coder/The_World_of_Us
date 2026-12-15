"""Calculate monthly hosting estimates without contacting any paid service."""

import argparse
import csv
import json
from decimal import Decimal, ROUND_HALF_UP
from pathlib import Path

DIRECTORY = Path(__file__).resolve().parent
CONFIG = DIRECTORY / "config/pricing_assumptions.json"
OUTPUT = DIRECTORY.parents[1] / "QA_Artifacts/Phase-2B/NetcodeBakeoff"


def money(value, precision="0.01"):
    return float(value.quantize(Decimal(precision), rounding=ROUND_HALF_UP))


def nonnegative(value):
    number = Decimal(str(value))
    if not number.is_finite() or number < 0:
        raise ValueError("Prices and traffic must be finite and nonnegative")
    return number


def monthly_cost(peak_ccu, settings):
    linux = settings["linux"]
    photon = settings["photon"]
    capacity = linux["peak_ccu_per_server"]
    if any(type(value) is not int or value <= 0 for value in (peak_ccu, capacity)):
        raise ValueError("Peak CCU and server capacity must be positive integers")

    servers = (peak_ccu + capacity - 1) // capacity
    compute = servers * nonnegative(linux["monthly_compute_usd"])
    database = nonnegative(linux["monthly_postgresql_usd"])
    transfer = peak_ccu * nonnegative(linux["outbound_gib_per_peak_ccu"])
    included = servers * nonnegative(linux["included_outbound_gib_per_server"])
    included += nonnegative(linux["postgresql_included_gib"])
    bandwidth = max(0, transfer - included) * nonnegative(linux["additional_usd_per_gib"])
    shared = compute + database + bandwidth

    tiers = sorted((int(limit), nonnegative(price))
                   for limit, price in photon["public_monthly_usd"].items())
    for subscribed, fee in tiers:
        if peak_ccu <= subscribed:
            plan = "Public"
            break
    else:
        plan = "Premium"
        subscribed = peak_ccu
        fee = max(nonnegative(photon["premium_minimum_usd"]),
                  peak_ccu * nonnegative(photon["premium_usd_per_peak_ccu"]))

    usage = peak_ccu * nonnegative(photon["cloud_gb_per_peak_ccu"])
    allowance = subscribed * nonnegative(photon["included_gb_per_subscribed_ccu"])
    # A capped free plan has no published paid overage rate. Do not quote an
    # impossible free deployment or silently upgrade it to an unrelated plan.
    if fee == 0 and usage > allowance:
        raise ValueError("Free Photon traffic exhausted. Select a paid tier in the configuration.")
    overage = max(0, usage - allowance) * nonnegative(photon["asia_additional_usd_per_gb"])
    fusion = shared + fee + overage
    return {
        "peak_ccu": peak_ccu,
        "linux_servers": servers,
        "compute_usd": money(compute),
        "postgresql_usd": money(database),
        "host_bandwidth_usd": money(bandwidth),
        "fishnet_ccu_fee_usd": 0,
        "fishnet_monthly_usd": money(shared),
        "fishnet_usd_per_ccu": money(shared / peak_ccu, "0.0001"),
        "photon_plan": plan,
        "photon_subscribed_ccu": subscribed,
        "photon_included_gb": float(allowance),
        "photon_usage_gb": float(usage),
        "photon_ccu_fee_usd": money(fee),
        "photon_overage_usd": money(overage),
        "fusion_monthly_usd": money(fusion),
        "fusion_usd_per_ccu": money(fusion / peak_ccu, "0.0001"),
    }


def generate(config, output):
    settings = json.loads(config.read_text(encoding="utf-8"))
    rows = [monthly_cost(peak, settings) for peak in settings["peak_ccu"]]
    output.mkdir(parents=True, exist_ok=True)
    report = json.dumps({"inputs": settings, "comparison": rows}, indent=2, allow_nan=False)
    (output / "cost_per_ccu_report.json").write_text(report + "\n", encoding="utf-8", newline="\n")
    with (output / "cost_per_ccu_comparison.csv").open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(rows[0]), lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", type=Path, default=CONFIG)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    arguments = parser.parse_args()
    generate(arguments.config, arguments.output)
