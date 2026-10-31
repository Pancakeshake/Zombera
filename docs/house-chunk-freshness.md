# House chunk freshness

`HousePlanBaker.ComputeSourceHash` decides whether a baked house is stale. It hashes a source prefab's asset dependencies but **not scripts**: a script edit rarely changes baked data, and hashing scripts failed the player build on no-op edits.

**A script or baker change that alters chunk output must bump `BakerVersion`, or stale chunks will pass the check.** The same goes for `ProxyBakerVersion` and proxy output. Nothing detects a missed bump.

- `HouseChunkBuildCheck` only checks, and never bakes.
- `HousePlanBaker.StampFreshnessOnly` and `BuildingProxyBaker.StampProxiesOnly` re-stamp without baking. Use them only after showing that no dependency changed output. Stamp plans before proxies, because a proxy stamp includes its plan's hash.
- `StampFreshnessOnly` saves plan by plan and can outrun the CLI's 30 s main-thread limit. The client reports a timeout while the work still finishes, so check the plan files and `CheckFreshness` before calling it again.
