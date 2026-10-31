# inventory-craft — bugs and open questions

KnownBug tests: **none**. Every target behaved as its own documentation states, so no test is tagged
`[Category("KnownBug")]` and no gate is bent.

## Questions

Intent is not stated clearly enough to call these bugs; each is recorded here instead of being encoded
as a failing test.

### 1. `ContainerLootTransfer.TakeAll` return value is a unit count, but its doc says "instances"

- `01_Game/06_Inventory/Containers/ContainerLootTransfer.cs:26-27` — "Returns the number of item
  instances moved"; the implementation adds `takenQuantity` (`:72`), which is a quantity of units from
  `ContainerTheft.Take`. `ItemStoreOps.ConfiscateStolen` (same wording in its own callers) counts one
  per instance instead.
- Tests assert the observable value the caller consumes (units moved), e.g.
  `ContainerLootTransferTests.TakeAll_WhenEverythingFits_MovesEveryUnit` expects 5 for a 3-unit and a
  2-unit stack. If the documented "instances" is the intended contract, this is a bug; if "items" means
  units, only the wording is wrong.

### 2. `ContainerSessionCache.CopyContents` drops the tail when the new store is smaller

- `01_Game/06_Inventory/Containers/ContainerSessionCache.cs:61` — `if (!to.TryAdd(item, out _)) return;`
  abandons every remaining stack once one does not fit. The class doc (`:9-10`) only promises that "a
  stream-out/in of one house keeps its contents"; it says nothing about a re-own that shrinks the
  volume, and the cache has no logging or caller signal for the loss.
- Not tested: the same-id/same-volume path reuses the store outright, so the truncation branch is not
  reachable from the documented stream-out/in scenario.

### 3. `ContainerKindSupport.TryParse` accepts a numeric string

- `01_Game/06_Inventory/Containers/ContainerKindSupport.cs:29` — `Enum.TryParse("13", true, out kind)`
  succeeds and yields `ContainerKind.Crate`. The doc says "Parses a serialised kind name", so an
  out-of-range number (`"99"`) also parses to an undefined `ContainerKind` value that is not `None`
  and therefore counts as a real kind. No test asserts either way.
