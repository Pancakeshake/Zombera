// Region STEP 1 verification arm. leaveInPlayMode=true so the joined session STAYS in play mode and can be
// probed from the outside with RegionPhase2Probe.TickSequence (see queue-region-step1-probe).
//
// settle=5 matches the recorded baseline window, so frames.txt and the stage table stay comparable;
// leaveInPlayMode is the only deviation and it does not affect anything measured during the settle window.
return Zombera.Editor.PlayTest.PlayTestHarness.Arm("region-step1", 5, false, false, false, true);
