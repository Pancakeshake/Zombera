# Real unity CLI stdout, copied byte-for-byte (no editor call)

| file | source | command |
|---|---|---|
| table-eval-devbuild-queued.txt | A:\ZomberaTemp\orch-lab-recipes3\artifacts\orch-recipes\4e83f563-d342-4687-a3c8-d038fb68b45f\stdout.txt (slot orch-recipes3, 2026-11-08 15:57) | `command eval "return Zombera.Editor.Build.DevelopmentBuild.Queue();" --project-path A:\Zombera` |
| table-runscript-dryrun.txt | A:\ZomberaTemp\orch-lab-mcp-switch-20261108\slot\step1.txt (slot mcp-switch, 2026-11-08) | `command run_script --file ...McpToolState.cs --entry McpToolState.Dump --dry_run true` |
| json-console-failed.json | A:\Zombera\artifacts\jobs\last-console-delta.json (Run-UnityJob, 2026-11-04 23:27) | `command console --format json --no-banner --no-pager` (failed: connection reset) |

Not yet captured for real (next booked slot): a table row with Success=false, a `--format json` success, and a
`run_script` table whose result is a string (MCP_OK).
