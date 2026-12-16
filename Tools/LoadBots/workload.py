"""Reproducible P3-03 requests. Scheduling and transaction outcomes remain live."""

from dataclasses import dataclass
import random
from uuid import UUID, uuid5, NAMESPACE_OID

# Two levels and twenty seconds are the approved D101 concurrency samples.
LEVELS = (25, 50)
DURATION_SECONDS = 20
SEED = 303
# The first balance covers many cycles of small trades. The small treasury
# fills in one sale so the next sale exercises a real cap rejection.
INITIAL_BALANCE = 100_000
TREASURY_CAP = 20
# Match the existing durability check and the persistence service's UTF-8 key limit.
MAXIMUM_DURABILITY = 100
MAXIMUM_KEY_BYTES = 256
MAXIMUM_BALANCE = 2**63 - 1  # PostgreSQL signed BIGINT.
# One fast-expiring contract and one long-lived contract make both paths
# observable in twenty seconds without using the client's wall clock.
EXPIRY_MILLISECONDS = 5
SETTLEMENT_MILLISECONDS = 60_000


def identity(kind, number):
    return uuid5(NAMESPACE_OID, f"p303/{kind}/{number}")


@dataclass(frozen=True)
class Request:
    key: str
    action: str
    source: UUID
    destination: UUID | None = None
    amount: int = 0
    contract: UUID | None = None
    lifetime: int = 0

    def __post_init__(self):
        if not self.key.isascii() or not self.key.isprintable() or not self.key.strip() \
                or self.key != self.key.strip() or len(self.key.encode()) > MAXIMUM_KEY_BYTES:
            raise ValueError("INVALID_REQUEST_KEY")

    def payload(self):
        return dict(source=str(self.source), destination=str(self.destination), amount=self.amount,
                    contract=str(self.contract), lifetime=self.lifetime)


def balance_error(available, destination, cap, amount):
    if amount < 1:
        raise ValueError("INVALID_AMOUNT")
    if available < amount:
        return "ERR_INSUFFICIENT_FUNDS"
    if amount > MAXIMUM_BALANCE - destination:
        return "ERR_BALANCE_OVERFLOW"
    if cap is not None and amount > cap - destination:
        return "ERR_TREASURY_CAP"
    return None


def resolution_error(action, expired):
    if action == "EXPIRED" and not expired:
        return "ERR_CONTRACT_NOT_EXPIRED"
    if action == "COMPLETED" and expired:
        return "ERR_CONTRACT_EXPIRED"
    return None


def cycle(actor, actors, number, seed=SEED):
    # Schedule complete blocks of twenty. Two exact replays and one impossible
    # debit give 10% and 5% even if workers finish different numbers of blocks.
    generator = random.Random(f"{seed}/{actor}/{number}")
    player = identity("player", actor)
    peer = identity("player", (actor + generator.randrange(1, actors)) % actors)
    treasury = identity("treasury", actor)
    prefix = f"{actor}-{number}"

    def request(action, source=player, destination=None, amount=0, contract=None, lifetime=0):
        return Request(f"{prefix}-{len(requests)}", action, source, destination, amount, contract, lifetime)

    requests = []
    requests.append(request("LOGIN"))
    requests.append(request("TRANSFER", player, peer, generator.randint(1, TREASURY_CAP)))
    requests.append(requests[1])
    requests.append(request("NPC_SALE", player, treasury, TREASURY_CAP))
    requests.append(request("NPC_SALE", player, treasury, 1))
    requests.append(request("NPC_PURCHASE", treasury, player, TREASURY_CAP))
    requests.append(request("TRANSFER", player, peer, MAXIMUM_BALANCE))
    expiring = identity("refund", prefix)
    settlement = identity("settlement", prefix)
    requests.append(request("OPEN", player, peer, 1, expiring, EXPIRY_MILLISECONDS))
    requests.append(request("WEAR"))
    requests.append(request("REPAIR"))
    # Adjacent workers compete to replace the same lease on alternate logins.
    requests.append(request("LOGIN", identity("player", actor - actor % 2)))
    requests.append(request("EXPIRED", expiring, player, 1, expiring))
    requests.append(request("OPEN", player, peer, 1, settlement, SETTLEMENT_MILLISECONDS))
    requests.append(request("COMPLETED", settlement, peer, 1, settlement))
    requests.append(requests[-1])
    # Sample a fresh counterparty per direct payment. Sending all five to
    # the same peer can starve that peer's concurrent escrow lock requests.
    for offset in generator.sample(range(1, actors), 5):
        recipient = identity("player", (actor + offset) % actors)
        requests.append(request("TRANSFER", player, recipient, generator.randint(1, TREASURY_CAP)))
    return requests
