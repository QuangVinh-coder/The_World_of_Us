"""Tier B. Run two disposable databases and optionally the verified FishNet workload."""

import argparse
import asyncio
import csv
from datetime import datetime, timezone
import json
import logging
import math
import os
from pathlib import Path
import random
import re
import sys
from time import perf_counter

import psycopg
from psycopg_pool import AsyncConnectionPool

from audit import Trace, audit, verified, wallets
from headless import FishNet, monitor
from local_database import DockerUnavailable, EVIDENCE, LocalDatabase, initialize
from transactions import seed_database, submit
from workload import DURATION_SECONDS, LEVELS, SEED, cycle


async def run_workers(pool, actors, passwords, trace, children):
    ready = asyncio.Barrier(actors + 1)
    start = asyncio.Event()
    stop = asyncio.Event()
    completed = [0] * actors
    in_window = [0] * actors
    deadline = 0

    async def worker(actor):
        jitter = random.Random(SEED + actor)
        async with pool.connection() as connection:
            # EXPLAIN on the small 50-player fixture selected full table scans
            # for item and account lookups. Prefer existing indexes to avoid
            # relation-wide predicate locks between unrelated serializable writes.
            await connection.execute("SET enable_seqscan=off")
            await connection.execute("SET enable_bitmapscan=off")
            await ready.wait()
            await start.wait()
            while perf_counter() < deadline:
                # Admit complete blocks for twenty seconds. Drain admitted work
                # to preserve the exact 10/5 mix and leave no unresolved escrow.
                for request in cycle(actor, actors, completed[actor]):
                    before = perf_counter()
                    outcome = await submit(connection, request, passwords, jitter)
                    finished = perf_counter()
                    if finished <= deadline:
                        in_window[actor] += 1
                    trace.record(request, *outcome, (finished - before) * 1000)
                completed[actor] += 1

    async with asyncio.TaskGroup() as group:
        workers = [group.create_task(worker(actor)) for actor in range(actors)]
        await ready.wait()
        sampling = group.create_task(monitor(stop, children))
        started = perf_counter()
        deadline = started + DURATION_SECONDS
        start.set()
        await asyncio.gather(*workers)
        elapsed = perf_counter() - started
        stop.set()
    if min(completed) < 1 or min(in_window) < 1 or elapsed < DURATION_SECONDS:
        raise RuntimeError("INCOMPLETE_WORKLOAD")
    return dict(admission_seconds=DURATION_SECONDS, elapsed_with_drain_seconds=round(elapsed, 3),
                completed_in_window=sum(in_window), minimum_in_window_per_bot=min(in_window),
                window_requests_per_second=sum(in_window) / DURATION_SECONDS,
                completed_during_drain=len(trace.latencies) - sum(in_window),
                completed_blocks_per_bot=completed, **sampling.result())


async def measure(database, actors, fishnet):
    trace = Trace()
    options = database.options()
    async with await psycopg.AsyncConnection.connect(**options) as connection:
        if connection.info.server_version // 10000 != 16:
            raise RuntimeError("INVALID_DATABASE_VERSION")
        version = connection.info.server_version
        history = await initialize(connection)
        passwords = await seed_database(connection, actors)
        initial = await wallets(connection)
        # One checked-out connection per worker gives actual concurrent snapshots.
        # A one-minute cold-start allowance matches the Compose health budget.
        async with AsyncConnectionPool(kwargs=options, min_size=actors, max_size=actors, open=False) as pool:
            await pool.wait(timeout=60)
            await fishnet.start()
            timings = await run_workers(pool, actors, passwords, trace, fishnet.children)
            network = await fishnet.finish()
        metrics = await audit(connection, actors, trace, initial)
    passed = verified(metrics, trace, actors) and timings["vram_mib"] == 0
    # Nearest-rank p99 exposes slow requests including serialization retries.
    latencies = sorted(trace.latencies)
    return dict(status="PASS" if passed else "FAIL", actors=actors, postgres_version=version,
                migrations=history, isolation="SERIALIZABLE", seed=SEED,
                worker_settings={"enable_seqscan": "off", "enable_bitmapscan": "off"},
                requests=len(latencies), duplicate_replays=trace.duplicates,
                overdrafts=trace.outcomes["ERR_INSUFFICIENT_FUNDS"],
                cap_rejections=trace.outcomes["ERR_TREASURY_CAP"], serialization_retries=trace.retries,
                actions=trace.actions, outcomes=trace.outcomes,
                requests_per_second=round(len(latencies) / timings["elapsed_with_drain_seconds"], 2),
                p99_request_ms=round(latencies[math.ceil(len(latencies) * 0.99) - 1], 3),
                fishnet=network, **timings, **metrics)


def error_name(error):
    # Expose stable codes and SQLSTATE only. A driver message can contain
    # connection details, rejected row payloads or provider-specific secrets.
    if isinstance(error, BaseExceptionGroup):
        return ",".join(sorted({error_name(child) for child in error.exceptions}))
    if isinstance(error, RuntimeError) and re.fullmatch("[A-Z0-9_]+", str(error)):
        return str(error)
    return type(error).__name__ + (f"_{error.sqlstate}" if getattr(error, "sqlstate", None) else "")


def write_reports(report):
    directory = EVIDENCE
    (directory / "load_bots_report.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    columns = ["actors", "status", "admission_seconds", "elapsed_with_drain_seconds", "seed", "requests",
               "completed_in_window", "minimum_in_window_per_bot", "window_requests_per_second",
               "completed_during_drain", "requests_per_second", "p99_request_ms", "serialization_retries", "duplicate_replays",
               "overdrafts", "cap_rejections", "initial_supply", "final_supply", "currency_drift",
               "negative_balances", "double_credits", "ledger_entries", "unlogged_wallet_diffs",
               "ledger_mismatches", "receipt_mismatches", "active_leases", "lease_errors",
               "escrow_errors", "equipment_errors", "treasury_errors", "gpu_samples", "vram_mib",
               "cleanup_verified", "error"]
    with (directory / "load_bots_report.csv").open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, columns, extrasaction="ignore")
        writer.writeheader()
        writer.writerows(report["runs"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("-batchmode", action="store_true", default=True, help="Headless only")
    parser.add_argument("-nographics", action="store_true", default=True, help="No graphics backend")
    parser.add_argument("--fishnet", type=Path, help="Path to the verified Phase 2B Windows Bakeoff.exe")
    options = parser.parse_args()
    EVIDENCE.mkdir(parents=True, exist_ok=True)
    if os.name == "nt":
        # Psycopg's async sockets require a selector on Windows.
        asyncio.set_event_loop_policy(asyncio.WindowsSelectorEventLoopPolicy())
    logging.getLogger("psycopg.pool").setLevel(logging.ERROR)
    report = dict(timestamp=datetime.now(timezone.utc).isoformat(), python=sys.version.split()[0],
                  psycopg=psycopg.__version__, headless=["-batchmode", "-nographics"],
                  fishnet_requested=options.fishnet is not None, runs=[])
    for actors in LEVELS:
        database = LocalDatabase()
        fishnet = FishNet(options.fishnet, actors)
        result = dict(actors=actors, status="FAIL")
        print(f"Starting {actors} bots", flush=True)
        try:
            database.start()
            result = asyncio.run(measure(database, actors, fishnet))
        except DockerUnavailable as error:
            result.update(status="BLOCKED", error=error_name(error))
        except Exception as error:
            result.update(status="FAIL", error=error_name(error))
        finally:
            try:
                try:
                    fishnet.close()
                finally:
                    result["cleanup_verified"] = database.close()
            except Exception as error:
                result.update(status="FAIL", cleanup_verified=False, cleanup_error=error_name(error))
            report["runs"].append(result)
            print(actors, result["status"], result.get("error", ""), result.get("cleanup_error", ""), flush=True)
        if result["status"] != "PASS":
            break
    report["status"] = report["runs"][-1]["status"]
    write_reports(report)
    return {"PASS": 0, "FAIL": 1, "BLOCKED": 2}[report["status"]]


if __name__ == "__main__":
    raise SystemExit(main())
