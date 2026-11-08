# orch

## `orch mcp` — on-demand Unity MCP tool sets

The Unity editor hosts the IvanMurzak MCP plugin, and every enabled tool definition costs tokens in
every MCP client. `orch mcp` turns on only the tool sets a task needs, for the length of one booked
Unity slot, and returns to the minimal set when that slot is released.

- `orch mcp status` — sets on, slot, utc and `pendingReset`, plus the live `enabled N / total M` and
  token totals when the editor has written them. **Offline: this never calls the editor.**
- `orch mcp sets` — the named-set table. Offline too.
- `orch mcp enable <set>[,<set>...] -Slot <id>` — enables the union of `minimal` and the requested
  sets (aliases: `terrain`, `navigation`, `particlesystem`, `lighting`, `physics`, `profiler` mean
  `rql`). `all` enables every tool the editor has.
- `orch mcp reset -Slot <id>` — back to `minimal` only.
- `orch mcp dump -Slot <id>` — refresh `mcp\live.json` from the editor without changing anything.

Sets: `minimal` (`unity-tool-list`, `tool-set-enabled-state`, always on), `rql`, `terrain`,
`navigation`, `particlesystem`, `lighting`, `physics`, `profiler`, `animation`, `scripts`,
`screenshots`, `packages`, `tests`, and `all`.

Unity CLI stdout comes in three shapes: table, envelope (`--format json`) and bare. The shared parser
is `scripts\orch\OrchUnityCliOutput.ps1`; it is the only place that knows those shapes.
Parse unity CLI stdout only through it.

A flip is an **editor call**, so it needs the booking currently holding the slot (`-Slot <id>`,
otherwise exit 6). `probuilder`, `inputsystem`, `timeline` and `splines` have no set: those tools are
manual-only, and only `all` reaches them.

On `queue release` the hook resets the tool set before the booking is released. If that reset fails
the release still succeeds, `state.json` gets `pendingReset: true`, and the output tells you to run
`orch mcp reset -Slot <next>` in the next slot. State lives under `<orch root>\mcp\`
(`desired.json`, `state.json`, and the editor-written `live.json`).
