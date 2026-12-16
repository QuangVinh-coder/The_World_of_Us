"""Own only a unique Compose project. Never attach to an existing developer database."""

import hashlib
import json
import os
from pathlib import Path
import secrets
import shutil
import socket
import subprocess
import uuid

ROOT = Path(__file__).resolve().parents[2]
PERSISTENCE = ROOT / "Server" / "Persistence"
COMPOSE = PERSISTENCE / "docker" / "docker-compose.yml"
EVIDENCE = ROOT / "QA_Artifacts" / "Phase-3" / "UnityV2AndBots"


class DockerUnavailable(RuntimeError):
    """A missing client or an unreachable daemon is a blocked run, not test evidence."""


def docker_executable():
    found = shutil.which("docker")
    if found:
        return found
    if os.name == "nt":
        import winreg

        # An IDE may have inherited PATH before Docker Desktop was installed.
        try:
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER, "Environment") as registry:
                user_path = winreg.QueryValueEx(registry, "Path")[0]
        except FileNotFoundError:
            user_path = ""
        for folder in user_path.split(";") + [
            r"%LOCALAPPDATA%\Programs\DockerDesktop\resources\bin",
            r"%ProgramFiles%\Docker\Docker\resources\bin",
        ]:
            candidate = Path(os.path.expandvars(folder.strip().strip('"'))) / "docker.exe"
            if candidate.is_absolute() and candidate.is_file():
                return str(candidate)
    raise DockerUnavailable("DOCKER_NOT_FOUND")


def free_port(kind=socket.SOCK_STREAM):
    with socket.socket(socket.AF_INET, kind) as listener:
        listener.bind(("127.0.0.1", 0))
        return listener.getsockname()[1]


class LocalDatabase:
    # A cold launch can include an image pull and the full 60 second Compose
    # health window. Bound each CLI invocation so cleanup can still run on failure.
    command_seconds = 150

    def __init__(self):
        self.project = "p303-" + uuid.uuid4().hex
        self.port = free_port()
        self.password = secrets.token_urlsafe(32)  # Match the 256-bit random credential budget in Phase 2B.
        self.started = False
        self.environment = {
            **os.environ,
            "COMPOSE_DISABLE_ENV_FILE": "1",
            "POSTGRES_PORT": str(self.port),
            "POSTGRES_USER": "loadbot",
            "POSTGRES_DB": "loadbot",
            # Compose requires a value during interpolation. The in-memory override
            # removes this placeholder before Docker creates the container.
            "POSTGRES_PASSWORD": "PLACEHOLDER",
        }
        self.environment.pop("COMPOSE_ENV_FILES", None)
        self.compose = ["compose", "-p", self.project, "-f", str(COMPOSE)]

    def command(self, *arguments, data=None):
        result = subprocess.run(
            [self.client, *arguments], input=data, text=True, env=self.environment,
            capture_output=True, timeout=self.command_seconds, check=False,
        )
        if result.returncode:
            # Never propagate provider stderr, command input or connection options.
            raise RuntimeError("DOCKER_COMMAND_" + arguments[0].upper() + "_FAILED")
        return result.stdout.strip()

    def start(self):
        self.client = docker_executable()
        try:
            self.command("version", "--format", "{{.Server.Version}}")
            self.command("compose", "version")
        except (OSError, RuntimeError, subprocess.TimeoutExpired) as error:
            raise DockerUnavailable("DOCKER_UNREACHABLE") from error

        service = json.loads(self.command(*self.compose, "config", "--format", "json"))["services"]["postgres"]
        entrypoint = service["entrypoint"]
        if entrypoint[:2] != ["/bin/sh", "-ec"] or service["image"] != "postgres:16-alpine":
            raise RuntimeError("UNEXPECTED_COMPOSE_CONTRACT")
        # Preserve the Phase 2B entrypoint. Block it until docker exec supplies
        # the password via stdin into Linux shared memory. Plain env injection
        # would leave the value in Docker's persisted container configuration.
        password_file = "/dev/shm/loadbot-password"
        # Ten checks per second keep the bootstrap delay below the two-second
        # health interval. The outer command budget bounds a failed handoff.
        wait = f"while [ ! -s {password_file} ]; do sleep 0.1; done\n"
        override = (
            "services:\n  postgres:\n    environment:\n"
            "      POSTGRES_PASSWORD: !reset null\n"
            f"      POSTGRES_PASSWORD_FILE: {password_file}\n"
            "    entrypoint: " + json.dumps([*entrypoint[:2], wait + entrypoint[2]]) + "\n"
        )
        self.started = True
        self.command(*self.compose, "-f", "-", "up", "-d", "postgres", data=override)
        container = self.command(*self.compose, "ps", "-q", "postgres")
        if not container:
            raise RuntimeError("DATABASE_CONTAINER_MISSING")
        self.command("exec", "-i", container, "sh", "-ec",
                     f"umask 077; cat > {password_file}.tmp; mv {password_file}.tmp {password_file}",
                     data=self.password)
        # The original service checks TCP every two seconds, up to thirty tries.
        # The extra ten seconds cover Docker CLI startup and health propagation.
        self.command(*self.compose, "-f", "-", "up", "--no-recreate", "--wait",
                     "--wait-timeout", "70", "postgres", data=override)
        self.command("exec", container, "rm", "-f", password_file)

    def options(self):
        # Local connections get a short bounded wait. A stalled transaction
        # cannot outlive an entire twenty-second measurement.
        return dict(host="127.0.0.1", hostaddr="127.0.0.1", port=self.port, user="loadbot", dbname="loadbot",
                    password=self.password, autocommit=True, connect_timeout=10,
                    options="-c statement_timeout=10000 -c default_transaction_isolation=serializable")

    def close(self):
        self.password = None
        if not self.started:
            return None
        self.command(*self.compose, "down", "--volumes", "--remove-orphans")
        label = "label=com.docker.compose.project=" + self.project
        for operation in [["ps", "-aq"], ["volume", "ls", "-q"], ["network", "ls", "-q"]]:
            if self.command(*operation, "--filter", label):
                raise RuntimeError("COMPOSE_RESOURCE_REMAINS")
        self.started = False
        return True


def migrations():
    files = sorted((PERSISTENCE / "Migrations").glob("*.sql"))
    if [path.name.split("_")[0] for path in files] != ["0001", "0002", "0003", "0004"]:
        raise RuntimeError("MIGRATION_SEQUENCE_CHANGED")
    for path in files:
        data = path.read_bytes()
        yield path.name[:4], hashlib.sha256(data).hexdigest().upper(), data.decode("utf-8")


async def initialize(connection):
    history = {}
    async with connection.transaction():
        await connection.execute("SELECT pg_advisory_xact_lock(hashtext('GameProject3D.Migrations'))")
        for version, checksum, sql in migrations():
            await connection.execute(sql)
            await connection.execute("INSERT INTO schema_migrations(version,checksum_sha256) VALUES (%s,%s)",
                                     (version, checksum))
            history[version] = checksum
        observed = await connection.execute("SELECT version, checksum_sha256 FROM schema_migrations")
        if dict(await observed.fetchall()) != history:
            raise RuntimeError("MIGRATION_HISTORY_CHANGED")
    return history
