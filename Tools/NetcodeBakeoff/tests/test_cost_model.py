import csv
import json

import pytest

from cost_model import CONFIG, generate, monthly_cost


@pytest.fixture
def settings():
    return json.loads(CONFIG.read_text(encoding="utf-8"))


@pytest.mark.parametrize("peak,fee", [
    (1, 0), (25, 0), (99, 0), (100, 0), (101, 125), (250, 125),
    (499, 125), (500, 125), (501, 250), (1000, 250), (1001, 500),
    (1999, 500), (2000, 500), (2001, 1000.50), (5000, 2500),
])
def test_tiers_and_shared_charges(settings, peak, fee):
    row = monthly_cost(peak, settings)
    assert row["photon_ccu_fee_usd"] == fee
    assert row["photon_overage_usd"] == 0
    assert row["fishnet_ccu_fee_usd"] == 0
    assert row["fusion_monthly_usd"] == row["fishnet_monthly_usd"] + fee
    assert row["linux_servers"] == (peak + 99) // 100


@pytest.mark.parametrize("peak", [0, -1, True, 1.5, float("nan"), float("inf")])
def test_invalid_population(settings, peak):
    with pytest.raises(ValueError):
        monthly_cost(peak, settings)


def test_overages_are_separate(settings):
    settings["photon"]["cloud_gb_per_peak_ccu"] = 4
    row = monthly_cost(1000, settings)
    assert row["host_bandwidth_usd"] == 10
    assert row["photon_overage_usd"] == 100
    assert row["fishnet_monthly_usd"] == 454
    assert row["fusion_monthly_usd"] == 804
    assert row["fusion_usd_per_ccu"] == 0.804
    assert monthly_cost(250, settings)["photon_overage_usd"] == 0
    assert monthly_cost(5000, settings)["photon_overage_usd"] == 500
    with pytest.raises(ValueError, match="Free Photon"):
        monthly_cost(100, settings)


def test_invalid_price(settings):
    settings["linux"]["monthly_postgresql_usd"] = -1
    with pytest.raises(ValueError):
        monthly_cost(100, settings)


def test_reproducible_reports(tmp_path):
    generate(CONFIG, tmp_path)
    original = {path.name: path.read_bytes() for path in tmp_path.iterdir()}
    generate(CONFIG, tmp_path)
    assert original == {path.name: path.read_bytes() for path in tmp_path.iterdir()}
    rows = json.loads(original["cost_per_ccu_report.json"])["comparison"]
    assert [row["peak_ccu"] for row in rows] == [25, 100, 250, 500, 1000, 2000, 5000]
    exported = list(csv.DictReader(original["cost_per_ccu_comparison.csv"].decode().splitlines()))
    assert exported == [{key: str(value) for key, value in row.items()} for row in rows]
