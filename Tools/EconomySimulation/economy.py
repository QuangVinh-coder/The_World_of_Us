"""Single-writer simulation. All money is counted in integer minor units."""

from dataclasses import dataclass
from enum import StrEnum


def require_positive(value: int) -> None:
    # bool is a subclass of int. Accepting it would turn a flag into money.
    if type(value) is not int or value <= 0:
        raise ValueError("Expected a positive integer")


class DuplicateSettlementError(ValueError):
    """A settlement key has already paid a beneficiary."""


class EconomicLedger:
    def __init__(self, wallets: dict[str, int], npc_treasury_cap: int, opening_balance: int):
        for value in [*wallets.values(), npc_treasury_cap, opening_balance]:
            if type(value) is not int or value < 0:
                raise ValueError("Invalid opening amount")
        if opening_balance > npc_treasury_cap:
            raise ValueError("Treasury exceeds cap")
        self.npc_treasury_cap = npc_treasury_cap
        self.initial_supply = sum(wallets.values()) + opening_balance
        self._accounts = {("player", name): value for name, value in wallets.items()}
        self._accounts[("treasury", "")] = opening_balance
        # These external accounts balance the two sides of issuance and destruction.
        self._accounts[("issuance", "")] = 0
        self._accounts[("sink", "")] = 0
        self.entries = []
        self._settled = set()

    @property
    def player_balances(self):
        return {name: amount for (kind, name), amount in self._accounts.items() if kind == "player"}

    @property
    def escrow_balances(self):
        return {name: amount for (kind, name), amount in self._accounts.items() if kind == "escrow"}

    @property
    def npc_treasury_balance(self):
        return self._accounts["treasury", ""]

    @property
    def total_minted(self):
        return -self._accounts["issuance", ""]

    @property
    def total_burned(self):
        return self._accounts["sink", ""]

    def check_conservation(self):
        supply = sum(self.player_balances.values()) + sum(self.escrow_balances.values())
        if supply + self.npc_treasury_balance != self.initial_supply + self.total_minted - self.total_burned:
            raise ArithmeticError("Unbalanced currency supply")
        if not 0 <= self.npc_treasury_balance <= self.npc_treasury_cap:
            raise ArithmeticError("Treasury outside budget")

    def _transfer(self, source, destination, amount):
        require_positive(amount)
        # Validate both sides before posting. A rejected payment must leave no debit.
        if source == destination or source not in self._accounts:
            raise ValueError("Invalid source")
        if destination not in self._accounts and destination[0] != "escrow":
            raise ValueError("Unknown destination")
        if source[0] != "issuance" and self._accounts[source] < amount:
            raise ValueError("Insufficient funds")
        if destination[0] == "treasury" and self.npc_treasury_balance + amount > self.npc_treasury_cap:
            raise ValueError("Treasury cap exceeded")
        self._accounts[source] -= amount
        self._accounts[destination] = self._accounts.get(destination, 0) + amount
        self.entries.append((source, destination, amount))

    def mint(self, player, amount):
        self._transfer(("issuance", ""), ("player", player), amount)

    def burn(self, player, amount):
        self._transfer(("player", player), ("sink", ""), amount)

    def npc_buys(self, player, amount):
        self._transfer(("treasury", ""), ("player", player), amount)

    def npc_sells(self, player, amount):
        self._transfer(("player", player), ("treasury", ""), amount)

    def reserve(self, reference, player, amount):
        if not reference or ("escrow", reference) in self._accounts:
            raise ValueError("Invalid or reused contract reference")
        self._transfer(("player", player), ("escrow", reference), amount)

    def check_key(self, idempotency_key):
        if not isinstance(idempotency_key, str) or not idempotency_key.strip():
            raise ValueError("Missing settlement key")
        if idempotency_key in self._settled:
            raise DuplicateSettlementError(idempotency_key)

    def release(self, reference, player, idempotency_key):
        self.check_key(idempotency_key)
        account = ("escrow", reference)
        self._transfer(account, ("player", player), self._accounts[account])
        self._settled.add(idempotency_key)


class ContractState(StrEnum):
    OPEN = "OPEN"
    ACCEPTED = "ACCEPTED"
    COMPLETED = "COMPLETED"
    CANCELLED = "CANCELLED"
    EXPIRED = "EXPIRED"


class EscrowContract:
    def __init__(self, ledger, reference, poster, amount, deadline):
        require_positive(deadline)
        ledger.reserve(reference, poster, amount)
        self.ledger = ledger
        self.reference = reference
        self.poster = poster
        self.deadline = deadline
        self.state = ContractState.OPEN
        self.worker = None

    def expire(self, day):
        require_positive(day)
        # Deadline is exclusive. Returning money before checking late requests
        # prevents a previously accepted order from paying after its deadline.
        if self.state in (ContractState.OPEN, ContractState.ACCEPTED) and day >= self.deadline:
            self._refund(ContractState.EXPIRED)
            return True
        return False

    def _refund(self, state):
        self.ledger._transfer(("escrow", self.reference), ("player", self.poster),
                              self.ledger.escrow_balances[self.reference])
        self.state = state

    def accept(self, worker, day):
        if self.expire(day) or self.state != ContractState.OPEN:
            raise ValueError("Contract unavailable")
        if worker == self.poster or worker not in self.ledger.player_balances:
            raise ValueError("Invalid counterparty")
        self.worker = worker
        self.state = ContractState.ACCEPTED

    def cancel(self, day):
        if self.expire(day) or self.state not in (ContractState.OPEN, ContractState.ACCEPTED):
            raise ValueError("Contract unavailable")
        self._refund(ContractState.CANCELLED)

    def complete(self, day, idempotency_key):
        # Expiry is independent of request validity. A malformed late request
        # must not strand the poster's money in an overdue order.
        self.expire(day)
        self.ledger.check_key(idempotency_key)
        if self.state != ContractState.ACCEPTED:
            raise ValueError("Contract unavailable")
        self.ledger.release(self.reference, self.worker, idempotency_key)
        self.state = ContractState.COMPLETED


# Phase 2A uses a percentage scale and reserves the last fifth for maintenance.
# Worn equipment stays owned even when repairs cannot be paid for immediately.
MAX_DURABILITY = 100
MAINTENANCE_THRESHOLD = 20


@dataclass
class Equipment:
    durability: int = MAX_DURABILITY
    recycled_parts: int = 0

    def __post_init__(self):
        if type(self.durability) is not int or not 0 <= self.durability <= MAX_DURABILITY:
            raise ValueError("Invalid durability")
        if type(self.recycled_parts) is not int or self.recycled_parts not in (0, 1):
            raise ValueError("Invalid salvage balance")

    def wear(self, amount):
        require_positive(amount)
        self.durability = max(0, self.durability - amount)

    def maintain(self, ledger, player, cost):
        if self.durability > MAINTENANCE_THRESHOLD:
            raise ValueError("Maintenance not due")
        # Salvage one worn component per service. Two used parts rebuild one
        # replacement, so recycling offsets some cost without minting currency.
        require_positive(cost)
        if self.recycled_parts:
            self.recycled_parts -= 1
            recycled = True
        else:
            ledger.burn(player, cost)
            self.recycled_parts += 1
            recycled = False
        self.durability = MAX_DURABILITY
        return recycled
