"""Run Tier A unit tests, live Docker PostgreSQL Tier B tests, and the PITR drill.

This Python 3.12 runner mirrors verify-persistence.ps1 and run-pitr-drill.ps1 using
only the Python standard library. It resolves Docker Desktop from the Windows
registry PATH when an inherited shell PATH predates installation, generates an
ephemeral in-memory database password so no secret touches disk or logs, and
always tears down disposable Compose containers and volumes in a finally block.
"""

from __future__ import annotations

import argparse
import datetime
import json
import os
import re
import secrets
import shutil
import socket
import subprocess
import sys
import time
import uuid
import xml.etree.ElementTree as ET
from pathlib import Path
from typing import Any

# Allow 120 s for cold PostgreSQL image initialization and 180 s for WAL replay
# and promotion under the 1 GiB container memory cap on a development laptop.
COMPOSE_PRIMARY_WAIT_TIMEOUT_SECONDS = 120
COMPOSE_RECOVERY_WAIT_TIMEOUT_SECONDS = 180
WAL_ARCHIVE_WAIT_TIMEOUT_SECONDS = 60
WAL_ARCHIVE_POLL_INTERVAL_SECONDS = 1.0

# Restrict PostgreSQL identifiers to simple local names so psql cannot reinterpret
# a database name as a connection string or bind additional ports.
SAFE_IDENTIFIER_PATTERN = re.compile(r"^[a-zA-Z_][a-zA-Z_0-9]*$")
WAL_SEGMENT_PATTERN = re.compile(r"^[A-F0-9]{24}$")
BASELINE_SNAPSHOT_PATTERN = re.compile(r"^1000\|1\|1\|[a-f0-9]{64}$")

DEFAULT_DATABASE_USER = "gameproject3d"
DEFAULT_DATABASE_NAME = "gameproject3d_dev"

# Baseline T1 seed: one non-login account, one owned keepsake item, and one paired
# 1000-unit transfer from NPC_TREASURY to CHARACTER with immutable ledger proof.
BASELINE_TRANSACTION_SQL = """
BEGIN;
INSERT INTO accounts(account_id, username, password_hash, password_salt)
VALUES (gen_random_uuid(), 'drill', encode(sha256(uuid_send(gen_random_uuid())), 'base64'),
        encode(uuid_send(gen_random_uuid()), 'base64'));
INSERT INTO characters(character_id, account_id, display_name, last_seen_utc)
SELECT gen_random_uuid(), account_id, 'Resident', now() FROM accounts;
INSERT INTO character_inventory_items(item_instance_id, character_id, item_definition_id, quantity, durability)
SELECT gen_random_uuid(), character_id, 'keepsake', 1, 100 FROM characters;
INSERT INTO currency_wallets(wallet_id, owner_type, owner_id, balance_minor_units, treasury_cap_minor_units)
VALUES (gen_random_uuid(), 'NPC_TREASURY', gen_random_uuid(), 1000, 1000);
INSERT INTO currency_wallets(wallet_id, owner_type, owner_id, balance_minor_units)
SELECT gen_random_uuid(), 'CHARACTER', character_id, 0 FROM characters;
INSERT INTO idempotency_records(idempotency_key, operation_type, result_code, result_payload_json)
VALUES ('drill_t1', 'FUND', 'SUCCESS', '{}');
UPDATE currency_wallets SET balance_minor_units = CASE WHEN owner_type='CHARACTER' THEN 1000 ELSE 0 END;
INSERT INTO economic_audit_ledger(transaction_group_id, idempotency_key, debit_wallet_id,
                                   credit_wallet_id, amount_minor_units, reason_code)
SELECT gen_random_uuid(), 'drill_t1', source.wallet_id, target.wallet_id, 1000, 'FUND'
FROM currency_wallets source CROSS JOIN currency_wallets target
WHERE source.owner_type='NPC_TREASURY' AND target.owner_type='CHARACTER';
COMMIT;
"""

# Snapshot captures balance, item count, ledger proof, and SHA-256 of full item JSON
# so any altered item ID, quantity, or durability fails equality immediately.
SNAPSHOT_QUERY_SQL = """
SELECT balance_minor_units,
    (SELECT count(*) FROM character_inventory_items),
    (SELECT count(*) FROM economic_audit_ledger WHERE amount_minor_units=1000 AND idempotency_key='drill_t1'),
    (SELECT encode(sha256(convert_to(jsonb_agg(to_jsonb(item))::text,'UTF8')),'hex')
     FROM character_inventory_items item)
FROM currency_wallets WHERE owner_type='CHARACTER';
"""

CORRUPTION_TRANSACTION_SQL = """
BEGIN;
DELETE FROM character_inventory_items;
UPDATE currency_wallets SET balance_minor_units=0 WHERE owner_type='CHARACTER';
COMMIT;
"""


def resolve_docker_executable() -> str | None:
    """Find docker.exe via process PATH, Windows Registry PATH, or Docker Desktop default paths."""
    direct = shutil.which("docker")
    if direct:
        return direct

    candidate_directories: list[Path] = []
    if os.name == "nt":
        try:
            import winreg

            registry_locations = [
                (winreg.HKEY_CURRENT_USER, r"Environment"),
                (
                    winreg.HKEY_LOCAL_MACHINE,
                    r"SYSTEM\CurrentControlSet\Control\Session Manager\Environment",
                ),
            ]
            for hive, subkey in registry_locations:
                try:
                    with winreg.OpenKey(hive, subkey) as key:
                        raw_path, _ = winreg.QueryValueEx(key, "Path")
                        for entry in str(raw_path).split(";"):
                            cleaned = os.path.expandvars(entry.strip())
                            if cleaned:
                                candidate_directories.append(Path(cleaned))
                except OSError:
                    # Missing registry keys are expected on restricted accounts; continue to known defaults.
                    continue
        except ImportError:
            pass

        local_app_data = os.environ.get("LOCALAPPDATA", "")
        program_files = os.environ.get("ProgramFiles", r"C:\Program Files")
        if local_app_data:
            candidate_directories.append(
                Path(local_app_data) / "Programs" / "DockerDesktop" / "resources" / "bin"
            )
            candidate_directories.append(
                Path(local_app_data) / "Programs" / "Docker" / "Docker" / "resources" / "bin"
            )
        candidate_directories.append(Path(program_files) / "Docker" / "Docker" / "resources" / "bin")

    for directory in candidate_directories:
        executable = directory / ("docker.exe" if os.name == "nt" else "docker")
        if executable.is_file():
            return str(executable)
    return None


def find_available_loopback_port() -> int:
    """Bind an ephemeral loopback socket so disposable drills never collide with local databases."""
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as probe:
        probe.bind(("127.0.0.1", 0))
        return int(probe.getsockname()[1])


def check_docker_runtime(docker_executable: str | None) -> tuple[str | None, dict[str, str]]:
    """Verify Docker daemon and Compose availability without leaking credentials."""
    if not docker_executable:
        return "BLOCKED_PENDING_DOCKER_INSTALL", {}

    info_result = subprocess.run(
        [docker_executable, "info", "--format", "{{.ServerVersion}}|{{.OSType}}"],
        capture_output=True,
        text=True,
        check=False,
    )
    if info_result.returncode != 0:
        return "BLOCKED_DOCKER_ENGINE_UNAVAILABLE", {}

    compose_result = subprocess.run(
        [docker_executable, "compose", "version", "--short"],
        capture_output=True,
        text=True,
        check=False,
    )
    if compose_result.returncode != 0:
        return "BLOCKED_COMPOSE_UNAVAILABLE", {}

    server_parts = info_result.stdout.strip().split("|")
    details = {
        "serverVersion": server_parts[0] if server_parts else "unknown",
        "osType": server_parts[1] if len(server_parts) > 1 else "unknown",
        "composeVersion": compose_result.stdout.strip(),
    }
    return None, details


class DisposablePersistenceContext:
    """Own an isolated Docker Compose project and ephemeral in-memory credentials."""

    def __init__(self, docker_executable: str, persistence_root: Path, report_directory: Path) -> None:
        self.docker_executable = docker_executable
        self.persistence_root = persistence_root
        self.report_directory = report_directory
        self.compose_file = persistence_root / "docker" / "docker-compose.yml"
        self.project_name = f"persistence-{uuid.uuid4().hex}"
        self.compose_started = False

        database_user = os.environ.get("POSTGRES_USER") or DEFAULT_DATABASE_USER
        database_name = os.environ.get("POSTGRES_DB") or DEFAULT_DATABASE_NAME
        if not SAFE_IDENTIFIER_PATTERN.match(database_user) or not SAFE_IDENTIFIER_PATTERN.match(database_name):
            raise ValueError("Invalid local PostgreSQL identifier.")

        # Generate a 256-bit ephemeral password strictly in process memory so no secret
        # ever exists on disk, in .env files, or in terminal logs.
        ephemeral_password = secrets.token_urlsafe(32)
        loopback_port = str(find_available_loopback_port())

        self.process_environment = os.environ.copy()
        docker_directory = str(Path(docker_executable).parent)
        self.process_environment["PATH"] = docker_directory + os.pathsep + self.process_environment.get("PATH", "")
        self.process_environment["POSTGRES_USER"] = database_user
        self.process_environment["POSTGRES_PASSWORD"] = ephemeral_password
        self.process_environment["POSTGRES_DB"] = database_name
        self.process_environment["POSTGRES_PORT"] = loopback_port
        self.process_environment["PERSISTENCE_TEST_PROJECT"] = self.project_name
        self.process_environment.pop("RECOVERY_TARGET_TIME", None)

    def compose(self, arguments: list[str]) -> str:
        """Execute docker compose while withholding raw diagnostics that could expose env values."""
        command = [
            self.docker_executable,
            "compose",
            "--project-name",
            self.project_name,
            "--file",
            str(self.compose_file),
            "--profile",
            "drill",
            *arguments,
        ]
        result = subprocess.run(
            command,
            env=self.process_environment,
            capture_output=True,
            text=True,
            check=False,
        )
        if result.returncode != 0:
            raise RuntimeError(
                f"Docker Compose '{arguments[0]}' failed in project {self.project_name} "
                f"with exit code {result.returncode}."
            )
        return result.stdout.strip()

    def start_primary(self) -> None:
        """Start the disposable postgres:16-alpine primary container and wait for health."""
        self.compose_started = True
        self.compose(
            [
                "up",
                "-d",
                "--wait",
                "--wait-timeout",
                str(COMPOSE_PRIMARY_WAIT_TIMEOUT_SECONDS),
                "postgres",
            ]
        )

    def stop_all(self) -> None:
        """Tear down all containers and named volumes owned by this disposable project."""
        if self.compose_started:
            self.compose(["down", "--volumes", "--remove-orphans"])
            self.compose_started = False

    def query(self, service: str, sql: str) -> str:
        """Execute a single SQL command inside a container over its local unix socket."""
        return self.compose(
            [
                "exec",
                "-T",
                service,
                "psql",
                "-X",
                "-qAt",
                "-w",
                "-U",
                self.process_environment["POSTGRES_USER"],
                "-d",
                self.process_environment["POSTGRES_DB"],
                "-v",
                "ON_ERROR_STOP=1",
                "-c",
                sql,
            ]
        )

    def archive_current_wal_segment(self) -> str:
        """Force a restore point and WAL switch, then wait for atomic publication into /archive."""
        segment = self.query("postgres", "SELECT pg_walfile_name(pg_create_restore_point('drill_boundary'))")
        if not WAL_SEGMENT_PATTERN.match(segment):
            raise RuntimeError(f"Unexpected WAL segment identifier: {segment!r}")
        self.query("postgres", "SELECT pg_switch_wal()")
        deadline = time.monotonic() + WAL_ARCHIVE_WAIT_TIMEOUT_SECONDS
        while time.monotonic() < deadline:
            ready = self.query("postgres", f"SELECT (pg_stat_file('/archive/{segment}', true)).size > 0")
            if ready == "t":
                return segment
            time.sleep(WAL_ARCHIVE_POLL_INTERVAL_SECONDS)
        raise TimeoutError(f"WAL archive did not publish segment {segment} within timeout.")

    def run_dotnet_tests(self, filter_expression: str, report_name: str, write_xml: bool = True) -> dict[str, Any]:
        """Run dotnet test with a fresh TRX directory and publish sanitized XML outcomes."""
        project_path = self.persistence_root / "tests" / "Persistence.Tests.csproj"
        staging_directory = self.persistence_root / "tests" / "obj" / f"{self.project_name}-{report_name}"
        staging_directory.mkdir(parents=True, exist_ok=True)
        trx_path = staging_directory / f"{report_name}.trx"

        command = [
            "dotnet",
            "test",
            str(project_path),
            "--configuration",
            "Release",
            "--filter",
            filter_expression,
            "--results-directory",
            str(staging_directory),
            "--logger",
            f"trx;LogFileName={report_name}.trx",
        ]
        result = subprocess.run(
            command,
            env=self.process_environment,
            capture_output=True,
            text=True,
            check=False,
        )
        if not trx_path.is_file():
            raise RuntimeError(f"dotnet test for {report_name} did not produce a TRX report (exit {result.returncode}).")

        tree = ET.parse(trx_path)
        root = tree.getroot()
        namespace = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
        counters = root.find(".//t:Counters", namespace)
        if counters is None:
            raise RuntimeError(f"TRX report for {report_name} is missing result counters.")

        total = int(counters.attrib.get("total", "0"))
        passed = int(counters.attrib.get("passed", "0"))
        failed = int(counters.attrib.get("failed", "0"))
        skipped = int(counters.attrib.get("notExecuted", "0"))

        if write_xml:
            suite_element = ET.Element(
                "testsuite",
                {"name": report_name, "tests": str(total), "failures": str(failed)},
            )
            for test_result in root.findall(".//t:UnitTestResult", namespace):
                outcome = test_result.attrib.get("outcome", "Unknown")
                case_element = ET.SubElement(
                    suite_element,
                    "testcase",
                    {"name": test_result.attrib.get("testName", "Unknown"), "outcome": outcome},
                )
                if outcome != "Passed":
                    ET.SubElement(case_element, "failure")
            xml_path = self.report_directory / f"{report_name}.xml"
            ET.ElementTree(suite_element).write(xml_path, encoding="utf-8", xml_declaration=True)

        if result.returncode != 0 or total == 0 or total != passed:
            raise RuntimeError(
                f"Test suite {report_name} failed (exit={result.returncode}, total={total}, passed={passed}, failed={failed})."
            )

        return {
            "status": "PASS",
            "total": total,
            "passed": passed,
            "failed": failed,
            "skipped": skipped,
            "xml": f"{report_name}.xml" if write_xml else None,
        }


def write_json_report(report_directory: Path, file_name: str, payload: dict[str, Any]) -> None:
    """Persist formatted UTF-8 JSON verification evidence without any credentials."""
    report_directory.mkdir(parents=True, exist_ok=True)
    target_path = report_directory / file_name
    serialized = json.dumps(payload, indent=2) + "\n"
    target_path.write_text(serialized, encoding="utf-8")
    print(f"[{file_name}]")
    print(serialized)


def run_verification(docker_executable: str, persistence_root: Path, report_directory: Path) -> int:
    """Run Tier A unit tests and Tier B live Docker PostgreSQL integration tests."""
    blocker, docker_details = check_docker_runtime(docker_executable)
    context = DisposablePersistenceContext(docker_executable or "docker", persistence_root, report_directory)
    report: dict[str, Any] = {
        "task": "P2B-01",
        "runner": "Server/Persistence/Scripts/run_persistence_checks.py",
        "executedAtUtc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
        "docker": docker_details,
        "unit": "UNVERIFIED",
        "postgresIntegration": "UNVERIFIED",
        "cleanup": "NOT_REQUIRED",
    }
    try:
        report["unit"] = "FAIL"
        report["unit"] = context.run_dotnet_tests("Category=Unit", "unit", write_xml=True)
        if blocker:
            report["postgresIntegration"] = blocker
        else:
            report["postgresIntegration"] = "FAIL"
            report["cleanup"] = "PENDING"
            try:
                context.start_primary()
                report["postgresIntegration"] = context.run_dotnet_tests(
                    "Category=PostgresIntegration",
                    "postgres_integration",
                    write_xml=True,
                )
            finally:
                context.stop_all()
                report["cleanup"] = "COMPLETE"
    finally:
        write_json_report(report_directory, "verification_report.json", report)

    return 2 if blocker else 0


def run_pitr_drill(docker_executable: str, persistence_root: Path, report_directory: Path) -> int:
    """Execute the full pg_basebackup + WAL archive + T1/T2 corruption + PITR replay drill."""
    blocker, docker_details = check_docker_runtime(docker_executable)
    report: dict[str, Any] = {
        "task": "P2B-01",
        "runner": "Server/Persistence/Scripts/run_persistence_checks.py",
        "executedAtUtc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
        "docker": docker_details,
        "status": "UNVERIFIED",
        "cleanup": "NOT_REQUIRED",
    }
    if blocker:
        report["status"] = blocker
        write_json_report(report_directory, "pitr_drill_report.json", report)
        return 2

    context = DisposablePersistenceContext(docker_executable, persistence_root, report_directory)
    try:
        report["status"] = "FAIL"
        report["cleanup"] = "PENDING"
        try:
            context.start_primary()
            # Apply the real versioned SQL migrations cleanly without contaminating T1 data.
            migrations = context.run_dotnet_tests(
                "FullyQualifiedName~FreshMigrationsAndReplay",
                "pitr_migrations",
                write_xml=False,
            )
            if migrations["total"] != 1:
                raise RuntimeError("Expected exactly one migration bootstrap test.")
            report["migrations"] = {k: v for k, v in migrations.items() if v is not None}

            context.query("postgres", BASELINE_TRANSACTION_SQL)
            baseline_snapshot = context.query("postgres", SNAPSHOT_QUERY_SQL)
            report["t1"] = baseline_snapshot
            if not BASELINE_SNAPSHOT_PATTERN.match(baseline_snapshot):
                raise RuntimeError(f"Unexpected T1 baseline snapshot: {baseline_snapshot!r}")

            # Take a physical base backup excluding WAL (-X none) so recovery must replay /archive.
            context.compose(
                [
                    "exec",
                    "-T",
                    "--user",
                    "postgres",
                    "postgres",
                    "pg_basebackup",
                    "-U",
                    context.process_environment["POSTGRES_USER"],
                    "-w",
                    "-D",
                    "/backup/cluster",
                    "-X",
                    "none",
                    "--checkpoint=fast",
                ]
            )
            report["backup_segment"] = context.archive_current_wal_segment()

            # Commit a post-backup marker so recovery proves real WAL replay past the base backup.
            marker_query = "SELECT extract(epoch FROM last_seen_utc)::text FROM characters"
            marker_before = context.query("postgres", marker_query)
            context.query("postgres", "UPDATE characters SET last_seen_utc=clock_timestamp()")
            marker_after = context.query("postgres", marker_query)
            if not marker_after or marker_after == marker_before:
                raise RuntimeError("Post-backup replay marker did not advance.")
            report["marker"] = marker_after

            recovery_target_time = context.query("postgres", "SET TIME ZONE 'UTC'; SELECT clock_timestamp()::text")
            context.process_environment["RECOVERY_TARGET_TIME"] = recovery_target_time
            report["recovery_target_time"] = recovery_target_time

            # Simulate accidental T2 corruption on the disposable primary and archive its WAL.
            context.query("postgres", CORRUPTION_TRANSACTION_SQL)
            corrupted_snapshot = context.query("postgres", SNAPSHOT_QUERY_SQL)
            report["t2"] = corrupted_snapshot
            if corrupted_snapshot != "0|0|1|":
                raise RuntimeError(f"Simulated T2 corruption was not observed: {corrupted_snapshot!r}")
            report["corruption_segment"] = context.archive_current_wal_segment()

            # Boot an isolated recovery container (network_mode: none) to replay archived WAL up to target time.
            context.compose(
                [
                    "up",
                    "-d",
                    "--no-deps",
                    "--wait",
                    "--wait-timeout",
                    str(COMPOSE_RECOVERY_WAIT_TIMEOUT_SECONDS),
                    "recovery",
                ]
            )
            restored_snapshot = context.query("recovery", SNAPSHOT_QUERY_SQL)
            restored_marker = context.query("recovery", marker_query)
            report["restored"] = restored_snapshot
            report["restored_marker"] = restored_marker
            if restored_snapshot != baseline_snapshot or restored_marker != marker_after:
                raise RuntimeError("Restored snapshot or replay marker differs from target state.")
        finally:
            context.stop_all()
            report["cleanup"] = "COMPLETE"
        report["status"] = "PASS"
    finally:
        write_json_report(report_directory, "pitr_drill_report.json", report)
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="Run Phase 2B PostgreSQL persistence verification and PITR drill.")
    parser.add_argument(
        "--mode",
        choices=("verify", "pitr", "all"),
        default="all",
        help="Verification mode to execute (default: all).",
    )
    arguments = parser.parse_args()

    persistence_root = Path(__file__).resolve().parent.parent
    repository_root = persistence_root.parent.parent
    report_directory = repository_root / "QA_Artifacts" / "Phase-2B" / "Persistence"
    docker_executable = resolve_docker_executable()

    if arguments.mode in ("verify", "all"):
        exit_code = run_verification(docker_executable or "", persistence_root, report_directory)
        if exit_code != 0:
            return exit_code

    if arguments.mode in ("pitr", "all"):
        exit_code = run_pitr_drill(docker_executable or "", persistence_root, report_directory)
        if exit_code != 0:
            return exit_code

    return 0


if __name__ == "__main__":
    sys.exit(main())
