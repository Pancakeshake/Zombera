// Phase 1 measurement run. Queues the play-test harness with leaveInPlayMode so the joined session STAYS
// in play mode and can be probed from the outside with RegionPhase1Probe.PlayState.
//
// settle=5 matches the baseline window, so the numbers stay comparable to a normal run; leaveInPlayMode is
// the only deviation and it does not affect anything measured during the settle window.
return Zombera.Editor.PlayTest.PlayTestHarness.Arm("region-phase1", 5, false, false, false, true);
