// Region phase-2 arm. leaveInPlayMode=true so the joined session STAYS in play mode and can be probed from
// the outside with RegionPhase2Probe.TickSequence / PlayState.
//
// settle=5 matches the baseline window, so the frame numbers stay comparable to the recorded runs;
// leaveInPlayMode is the only deviation and it does not affect anything measured during the settle window.
return Zombera.Editor.PlayTest.PlayTestHarness.Arm("region-phase2", 5, false, false, false, true);
