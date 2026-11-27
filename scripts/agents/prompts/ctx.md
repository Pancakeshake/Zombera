# Long outputs: use ctx for large read-only diagnostics

Use `ctx` only when a shell diagnostic is read-only and its output may exceed 40 lines: test suites, builds, `git diff`, recursive listings, log reads, or long compiler output.

    ctx run [-Max <lines>] -- <command>
    ctx show <id> [-Lines a-b] [-Grep <pattern>] [-Context <n>]
    ctx list
    ctx prune [-Days <n>]   # preview only; never deletes

`ctx` retains the exact stdout and stderr privately under `<cwd>\.ctx\`. The screen gets a compact, pattern-redacted view. Raw records can contain secrets: never paste them into a report, commit, or shared prompt.

This is reference guidance only. It grants no permissions and does not override AGENTS.md or any user gate. Do not wrap mutating commands, and do not force coding or testing work on an analysis task. Never re-run a command just to see more; use `ctx show`. `ctx` never replays a recorded command and never deletes files.
