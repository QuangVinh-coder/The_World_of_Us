# P3-03 headless load bots

Run these commands from `Tools/LoadBots` in Windows PowerShell with Python 3.12,
uv, Docker Desktop and Windows GPU Process Memory counters available.

```powershell
$env:UV_CACHE_DIR = Join-Path $PWD '.uv-cache'
uv sync --frozen --python 3.12
uv run --offline --frozen pytest -m unit
uv run --frozen python run_load_bots.py -batchmode -nographics
```

For the simultaneous FishNet and PostgreSQL run, use the verified Phase 2B
Windows player. Its four recorded hashes must match the Phase 2B evidence.

```powershell
$player = Join-Path $env:TEMP 'GameProject3D_NetcodeBakeoff/Windows/Bakeoff.exe'
uv run --frozen python run_load_bots.py -batchmode -nographics --fishnet "$player"
```

The database clients exercise the existing schema directly. FishNet runs the
independent 30 Hz server workload on loopback. Neither workload sends SQL through
the other. The process sampler measures the Python runner and, when selected,
the server and every FishNet bot. A missing counter inventory fails the run.
The reported VRAM value is a sampled peak, not a continuous hardware trace.

Each load level creates a dedicated Compose project with a random loopback port.
Compose must support the YAML reset tag. An in-memory override replaces the
password environment variable with a shared-memory file supplied via stdin.
The credential never enters a host file or command line. Database migrations
are read and hashed from the project. Cleanup checks container, volume and
network labels for the unique Compose project.

## Interpreting the evidence

The seed controls requests and retry jitter. Credentials and transaction IDs
remain unpredictable. Workers acquire all connections before the timed barrier.
On the disposable worker connections, sequential scans and bitmap scans are
discouraged to prefer the existing primary keys for point lookups. The small
fixture otherwise produces relation-wide predicate locks even for unrelated
items. This is a session setting, with no migration or database-wide change.
Workers compute PBKDF2 once per login and validate the salt and hash against
the locked row on every serialization retry.
For twenty seconds each worker admits blocks of twenty requests, including two
replays, one overdraft and one cap rejection. Started blocks drain to completion.
The full-block ratios and final ledger audit include the drain. Use
`window_requests_per_second` for the fixed 20-second rate and
`requests_per_second` for the rate including the drain. The latter can differ
substantially when Windows is also shutting down many Unity players.

The JSON and CSV under `QA_Artifacts/Phase-3/UnityV2AndBots` describe the most
recent run. Exit codes are 0 for verified success, 1 for a failed measurement
or cleanup and 2 for a missing or unreachable Docker installation. A failed
level stops the run. Offline tests never replace live evidence.
