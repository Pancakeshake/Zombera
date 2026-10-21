// Ends the armed region-step1 run: exits play mode so the harness restores the flags it flipped and
// clears the scene dirty flags it set. Queued (never run inline) because leaving play mode triggers a
// domain reload, which would drop the CLI connection the caller is using.
return Zombera.Editor.PlayTest.PlayTestHarness.Abort();
