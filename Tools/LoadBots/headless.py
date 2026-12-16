"""Optional Phase 2B FishNet player and Windows per-process VRAM sampling."""

import asyncio
import hashlib
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
from time import monotonic

from local_database import EVIDENCE, ROOT, free_port
from workload import DURATION_SECONDS

# Pause one second between inventory calls to keep OS measurement overhead low.
SAMPLE_INTERVAL_SECONDS = 1
# Allow cold PowerShell startup while bounding a failed counter provider.
COUNTER_TIMEOUT_SECONDS = 12
# Match DedicatedServerBootstrap's join and reliable delivery windows.
JOIN_SECONDS = 120
DRAIN_SECONDS = 15
# Windows may serialize Unity player teardown across 51 processes. Reserve
# the cold-start budget for exit only after every player has produced its
# report. This does not extend the simulation or reliable delivery deadline.
EXIT_SECONDS = JOIN_SECONDS
# Four readiness checks per second avoid spinning during process startup.
POLL_SECONDS = 0.25


def dedicated_bytes(processes):
    if os.name != "nt":
        raise RuntimeError("GPU_COUNTER_UNAVAILABLE")
    # A headless PID normally has no GPU instance. Only accept that observation
    # when Windows supplies a nonempty, working counter inventory.
    script = r"""
    $inventory = Get-Counter '\GPU Process Memory(*)\Dedicated Usage' -ErrorAction SilentlyContinue -ErrorVariable failures
    $samples = @($inventory.CounterSamples | Where-Object { $_.Status -in 0,1 })
    if (!$samples.Count) { exit 2 }
    $result = @{}
    foreach ($identity in @(""" + ",".join(str(number) for number in processes) + r""")) {
        $bytes = 0
        foreach ($counter in $inventory.CounterSamples) {
            if ($counter.InstanceName -like "pid_$($identity)_*") {
                if ($counter.Status -notin 0,1) { exit 3 }
                $bytes += $counter.CookedValue
            }
        }
        $result["$identity"] = $bytes
    }
    ConvertTo-Json -Compress -InputObject @{values=$result;inventoryChanges=$failures.Count}
    """
    result = subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script],
                            capture_output=True, text=True, check=True, timeout=COUNTER_TIMEOUT_SECONDS)
    return json.loads(result.stdout)


async def monitor(stop, children):
    peak, samples, changes = 0, 0, 0
    while not stop.is_set():
        running = [os.getpid(), *(child.pid for child in children if child.poll() is None)]
        sample = await asyncio.to_thread(dedicated_bytes, running)
        if set(sample["values"]) != set(map(str, running)):
            raise RuntimeError("GPU_COUNTER_INCOMPLETE")
        peak = max(peak, sum(sample["values"].values()))
        samples += 1
        changes += sample["inventoryChanges"]
        try:
            await asyncio.wait_for(stop.wait(), SAMPLE_INTERVAL_SECONDS)
        except TimeoutError:
            continue  # The interval elapsed, so collect another independent inventory.
    if not samples:
        raise RuntimeError("GPU_NOT_SAMPLED")
    return dict(vram_mib=peak / 1024**2, gpu_samples=samples, gpu_inventory_changes=changes,
                measured_processes=len(children) + 1, gpu_counter="GPU Process Memory / Dedicated Usage")


class FishNet:
    def __init__(self, executable, actors):
        self.executable = executable
        self.actors = actors
        self.children = []
        self.reports = []
        self.temporary = None

    def verify_build(self):
        # Only launch the previously measured build. Never rebuild the project
        # or fall back to a different stack when the original files are absent.
        managed = self.executable.parent / "Bakeoff_Data" / "Managed"
        paths = [self.executable, managed / "GameProject3D.Domain.dll", managed / "GameProject3D.Networking.dll",
                 managed / "GameProject3D.Networking.FishNet.dll"]
        hashes = {path.name: hashlib.sha256(path.read_bytes()).hexdigest().upper() for path in paths}
        for history in (ROOT / "QA_Artifacts/Phase-2B/NetcodeBakeoff").glob("*/player.sha256"):
            evidence = {line.split()[1]: line.split()[0] for line in history.read_text().splitlines() if line.strip()}
            if evidence == hashes:
                return hashes
        raise RuntimeError("FISHNET_BUILD_MISMATCH")

    def launch(self, role):
        report = self.directory / f"{role}-{len(self.children)}.json"
        command = [str(self.executable), "-batchmode", "-nographics", "-job-worker-count", "1",
                   "-stack", "fishnet", "-role", role, "-port", str(self.port), "-botCount", str(self.actors),
                   "-durationSeconds", str(DURATION_SECONDS), "-reportPath", str(report),
                   "-logFile", str(report.with_suffix(".log"))]
        self.children.append(subprocess.Popen(command, cwd=self.directory, stdout=subprocess.DEVNULL,
                                              stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW))
        self.reports.append(report)

    async def ready(self, deadline):
        while not all(Path(str(path) + ".ready").is_file() for path in self.reports):
            if monotonic() >= deadline or any(child.poll() is not None for child in self.children):
                raise RuntimeError("FISHNET_JOIN_FAILED")
            await asyncio.sleep(POLL_SECONDS)

    async def start(self):
        if self.executable is None:
            return
        self.hashes = self.verify_build()
        self.temporary = tempfile.TemporaryDirectory(dir=EVIDENCE)
        self.directory = Path(self.temporary.name)
        self.port = free_port(socket.SOCK_DGRAM)
        deadline = monotonic() + JOIN_SECONDS
        self.launch("server")
        await self.ready(deadline)
        for _ in range(self.actors):
            self.launch("bot")
        await self.ready(deadline)

    async def finish(self):
        if not self.children:
            return {"status": "NOT_REQUESTED"}
        deadline = monotonic() + DRAIN_SECONDS
        while not all(path.is_file() for path in self.reports):
            if monotonic() >= deadline:
                raise RuntimeError("FISHNET_DRAIN_TIMEOUT")
            await asyncio.sleep(POLL_SECONDS)
        deadline = monotonic() + EXIT_SECONDS
        while any(child.poll() is None for child in self.children):
            if monotonic() >= deadline:
                raise RuntimeError("FISHNET_EXIT_TIMEOUT")
            await asyncio.sleep(POLL_SECONDS)
        if any(child.returncode for child in self.children):
            raise RuntimeError("FISHNET_PLAYER_FAILED")
        server, *clients = [json.loads(path.read_text(encoding="utf-8-sig")) for path in self.reports]
        snapshots = DURATION_SECONDS * 30  # Phase 2B authoritative tick rate is 30 Hz.
        if (server["stack"] != "fishnet" or server["confirmedBots"] != self.actors
                or server["commands"] != snapshots * self.actors or server["connectSuccessRatio"] != 1
                or any(report["status"] != "COMPLETED" or report["graphicsDevice"] != "Null"
                       for report in [server, *clients])
                or any(client["verifiedSnapshots"] != snapshots for client in clients)):
            raise RuntimeError("INVALID_FISHNET_REPORT")
        return dict(status="PASS", confirmed_bots=server["confirmedBots"], commands=server["commands"],
                    verified_snapshots_per_bot=snapshots, graphics_device=server["graphicsDevice"],
                    average_tick_ms=server["averageTickMilliseconds"], p99_tick_ms=server["percentile99TickMilliseconds"],
                    build_sha256=self.hashes)

    def close(self):
        for child in self.children:
            if child.poll() is None:
                child.kill()
            child.wait()
        if self.temporary:
            self.temporary.cleanup()
