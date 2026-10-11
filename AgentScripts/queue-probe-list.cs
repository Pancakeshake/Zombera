// Queues the cheapest useful editor job: the 'list' probe (budget 1, no world access).
// Passed to scripts\Run-UnityJob.ps1 -EvalFile, which is how a string literal reaches the C#
// compiler intact. See that script's header for why -Eval cannot carry quotes.
return Zombera.Editor.WorldProbeRunner.QueueProbe("list");
