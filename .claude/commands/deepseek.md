---
description: Hand an implementation task to DeepSeek, then review the diff it produced
argument-hint: <what to implement>
allowed-tools: Bash, Read, Write, Grep, Glob
---

Delegate the following task to DeepSeek Harness, then verify the result:

$ARGUMENTS

1. Write a self-contained brief to `artifacts/agent-bridge/brief.md`. DeepSeek
   has no access to this conversation, so include the goal, the exact files or
   areas, the constraints from `AGENTS.md`, and the definition of done.
2. Delegate with the `deepseek-implementer` subagent, or run the bridge directly:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File A:\Zombera\scripts\agents\Invoke-DeepSeek.ps1 -LabRoot A:\ZomberaTemp\<name> -TaskFile artifacts/agent-bridge/brief.md
   ```

   Every run must declare where it writes, or it is refused (exit 3): `-LabRoot A:\ZomberaTemp\<name>`
   for a guarded run in a lab (name repo files by absolute path in the brief), or `-Live` for work
   that must write this checkout. A `-Continue` follow-up takes the same flag.
   Use the live path `A:\Zombera\scripts\agents\Invoke-DeepSeek.ps1`, never a worktree copy (it misses later fixes).

   Allow up to `timeout: 600000` for the command.
3. Do not trust its summary. Run `git status --short` and `git diff --stat`, read
   the changed hunks, and if `.cs` changed run `unity recompile --project-path A:\Zombera`.
4. Report what actually changed, and anything it got wrong.
