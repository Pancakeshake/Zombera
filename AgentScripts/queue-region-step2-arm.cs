// Region STEP 2 verification arm. leaveInPlayMode=true so the joined session STAYS in play mode and can be
// probed from the outside with RegionPhase2Probe.PlayState (bands, live entity counts, spawn heights) and
// TickSequence (the step-1 ceiling still holding after the grid moved).
//
// settle=5 matches the recorded baseline window, so frames.txt and the stage table stay comparable;
// leaveInPlayMode is the only deviation and it does not affect anything measured during the settle window.
return Zombera.Editor.PlayTest.PlayTestHarness.Arm("region-step2", 5, false, false, false, true);
