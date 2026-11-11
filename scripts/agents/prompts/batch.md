Every step you take re-sends this whole conversation, so the number of steps is the cost.

- Join look-ups: one command that reads several files or greps several patterns, not one step each.
- Read a file once. Do not re-read a file you just wrote or edited; the edit result is the proof.
- Write a new file in one write.
- Run all checks in one step: `powershell -NoProfile -ExecutionPolicy Bypass -File {RUN_CHECKS} -Script <a>,<b>`
  prints one line per script. Open a log only for a script that failed.
