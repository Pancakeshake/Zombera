// Queues the kitchen room-layout build as an editor job. A file rather than an inline -Eval because the
// expression is long enough that PowerShell quoting would mangle it.
Zombera.Editor.KitchenLayoutPrefabBuilder.Queue();
return "queued";
