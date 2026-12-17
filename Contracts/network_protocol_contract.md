# NETWORK PROTOCOL, SERVER AUTHORITY & ANTI-CHEAT CONTRACT (`v1.0`)

> **Document Status:** `OWNER_APPROVED` (`v1.0`, `2026-12-17`) · **Verification Status:** `UNVERIFIED` *(Enforced and verified across `P4-02`–`P4-05` and Blind Gate 2 `P4-QA`)*
> **Authoritative Tech Locks:** `FishNet 4.7.5` (`D108`, `D113`) behind Pure C# `INetworkTransportAdapter` (`D110`, `"noEngineReferences": true`), `.NET 8` Local Loopback Persistence Gateway (`127.0.0.1`), and `PostgreSQL 16` + `Npgsql` `SERIALIZABLE` ACID (`D98`, `D99`, `D107`).

---

## 1. Protocol Versioning, Framing & Environment Bind Guards

1. **Explicit Handshake Lock (`ERR_PROTOCOL_MISMATCH`):**
   - `ProtocolHandshake.CurrentProtocolVersion = 2` (Vertical Slice Online Protocol).
   - Every client connection must complete `ClientHello(protocolVersion, clientBuildTag, sessionToken)` within `HandshakeTimeoutSeconds = 5` (rationale: prevents slow-loris unauthenticated socket exhaustion while accommodating high-latency residential links) before any gameplay or world RPC is accepted.
   - Mismatched versions receive a structured `HandshakeReject(ERR_PROTOCOL_MISMATCH, serverProtocolVersion)` packet and clean disconnect (`0` silent drops).
2. **Payload & Framing Ceiling:**
   - `MaxPayloadBytes = 4096` per application message (rationale: covers contract-board and inventory snapshots below fragmented UDP jumbo limits while preventing allocation amplification attacks). Oversized or malformed payloads are rejected immediately with `ERR_INVALID_PAYLOAD` and English structured server logging (redacting all tokens).
3. **`Dev / Playtest / Prod` Environment & Gateway Guards:**
   - `Server/Gateway` binds **exclusively** to loopback (`127.0.0.1` or `::1`) and fails closed at startup if configured with any non-loopback address or if `GATEWAY_INTERNAL_SECRET` has fewer than `32` characters.
   - Every `/v1/**` Gateway endpoint (except `/v1/health`) verifies `X-Gateway-Secret` using constant-time comparison (`CryptographicOperations.FixedTimeEquals`) and enforces `GatewayRequestTimeoutSeconds = 5`.
   - Windows Client builds **MUST NEVER** contain `Npgsql`, database connection strings, or `GATEWAY_INTERNAL_SECRET`.

---

## 2. Five Mandatory Anti-Cheat, Authority & Persistence Locks (`P4-02` Gate)

### Lock 1 — Server-Derived Identity (`Zero Client-Trust IDs`, `D45`, `D92`)
- **Rule:** Every authenticated gameplay, combat, gathering, crafting, contract, trade, or moderation RPC derives `AccountId` and `CharacterId` **exclusively** from the server's authoritative `connectionId -> ActiveSessionLease` map.
- **Prohibition:** Any client-provided `accountId`, `characterId`, `walletId`, `ownerId`, or `rewardAmount` parameter is strictly forbidden as an authority input; spoofed or unauthenticated requests fail closed with `ERR_UNAUTHORIZED_SESSION` and emit a structured security warning log.

### Lock 2 — Per-Connection Rate Limiting & Burst Caps
- **Rule:** The Dedicated Server enforces deterministic per-connection token-bucket / sliding-window rate limits on every client-initiated RPC category:
  - `MovementInput` (`30 Hz` nominal tick, max `45` packets/s burst — rationale: absorbs transient Wi-Fi jitter at `30 Hz` tick rate without permitting speed-tick flooding);
  - `CombatAndInteract` (max `6` requests/s, burst `8` — rationale: exceeds fastest legal attack/interact cadence while stopping macro/packet-spam exploits);
  - `EconomyAndContractMutation` (max `2` requests/s, burst `4` — rationale: protects `PostgreSQL 16` `SERIALIZABLE` pool from lock-contention DoS);
  - `ChatAndModeration` (max `1` message / `1.5 s`, burst `3` — rationale: prevents spam flooding in settlement hubs per `D58`).
- **Behavior on Excess:** Reject cleanly with localized `ERR_RATE_LIMITED` (`0` silent drops, `0` server exception); sustained abuse (`>= 30` violations in `60 s`) disconnects the offending connection cleanly.

### Lock 3 — Server-Side Movement, Speed, Reach & Clock Sanity Checks (`D45`, `D92`)
- **Rule:** The Dedicated Server validates every movement step, combat hit window, harvest node action, workbench creation, and NPC/board interaction authoritatively:
  - **Movement Speed & Teleport Bound:** Reject/reconcile position deltas exceeding `MaxWalkRunSpeedMetersPerSecond = 6.5` (`1.25x` sprint tolerance buffer for network jitter) over monotonic server tick `deltaTime`, and cap vertical step/teleport spikes (`MaxSingleStepMeters = 1.8`).
  - **Interaction & Combat Reach Bound:** Validate Euclidean distance against authoritative server positions before resolving effects: `MaxStationInteractDistanceMeters = 3.5`, `MaxHarvestDistanceMeters = 3.2`, `MaxMeleeReachMeters = 3.0` (derived from `1.732 m` character + staff reach + `0.35 m` latency margin).
  - **Monotonic Clock Law:** Never compare Server UTC timestamps directly against Client wall-clock `DateTime.UtcNow`; expire cooldowns, buffs, combat windows, and leases using monotonic server clocks (`Stopwatch` / server tick counters) plus server-supplied offsets.

### Lock 4 — Disconnect, Reconnect & Single-Active-Session Lease Idempotency (`D13`, `D29`, `D98`, `D99`)
- **Rule:**
  - Every currency, item, durability, contract-escrow, claim, cancellation, or NPC-fallback trade mutation carries a client/server-generated `idempotencyKey` persisted inside `PostgreSQL 16` `SERIALIZABLE` transactions with strictly ascending wallet/escrow lock ordering, bounded SQLSTATE `40001` retries (`MaxSerializationRetries = 5`), and immutable audit ledger triggers (`D98`, `D99`).
  - Single-active-session leases expire after `SessionLeaseTtlSeconds = 300` (renewed via `60 s` server heartbeats); a duplicate login on an active account atomically invalidates or rejects per the lease policy without splitting wallet/inventory state.
  - Mid-combat, mid-craft, or mid-contract client disconnects deterministically cancel uncommitted local action states, preserve persisted checkpoint/inventory/escrow durability (`character_world_checkpoints`), and allow clean reconnect with `0` duplication and `0` stuck escrow locks.

### Lock 5 — Real-Data PostgreSQL Migration Safety Gate (`D99`, `D107`)
- **Rule:** Existing checksummed migrations (`0001`–`0004`) are **immutable**. Every new forward-only SQL migration (`0005+`) must pass an automated live-Docker upgrade verification test against a **non-empty seeded pre-upgrade database** (containing active accounts, wallets with non-zero balances, active leases, open escrow contracts, and audit ledger rows) proving:
  1. `0` migration failures and `0` altered checksums on `0001`–`0004`;
  2. `0` row loss or balance drift across all pre-existing wallets and ledger entries;
  3. Immutable audit triggers remain enforced post-migration;
  4. Point-in-time WAL backup/restore (`T1`/`T2`) succeeds cleanly on the upgraded schema.

---

## 3. Canonical Localized Client Error Codes (`vi.json` & `en.json` Parity Required)

Every rejection path must return a stable English code mapped 1:1 in both `Assets/StreamingAssets/Localization/vi.json` and `en.json`:

| Error Code | Trigger Condition | Client UX Expectation |
|---|---|---|
| `ERR_PROTOCOL_MISMATCH` | Client protocol version `!= 2` | Clear localized version mismatch notice + return to title. |
| `ERR_UNAUTHORIZED_SESSION` | Missing/expired/invalid session lease or spoofed ID | Clean disconnect + prompt re-login without losing saved state. |
| `ERR_RATE_LIMITED` | Per-connection RPC burst ceiling exceeded | Non-fatal localized cooldown toast (`0` state desync). |
| `ERR_OUT_OF_RANGE` | Movement/combat/station action outside authoritative reach | Server reconciles position / rejects action cleanly. |
| `ERR_CONTRACT_ALREADY_CLAIMED` | Concurrent claim race lost inside `SERIALIZABLE` DB | Refresh board snapshot + localized notice (`0` double payout). |
| `ERR_TREASURY_CAP` | NPC fallback counterparty reached its economic cap (`D09`) | Localized notice explaining NPC budget replenishment window. |
| `ERR_INSUFFICIENT_FUNDS` / `ERR_INVENTORY_FULL` | Insufficient balance or bag capacity boundary (`LIMIT`) | Atomic rejection (`0` partial debit/item loss). |
| `ERR_PERSISTENCE_UNAVAILABLE` | Loopback Gateway timeout (`> 5 s`) or DB unavailable | Fail closed (`0` optimistic client credit) + retryable notice. |
