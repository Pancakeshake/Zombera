# Orchestration benchmark catalogue

`catalog.json` is the small, versioned task index for the Testing section. It contains fourteen
automatically scoreable tasks and two engineering-review tasks. Ten tasks are the original
orchestration cases; six are fixed Unity calibration cases. It points to `samples.json` and
`expected.json`; these data packs are separate so the UI can show concise task descriptions and
criteria without embedding the sample log or answer key in the page. Every sample is self-contained
and sanitized.

The six Unity cases carry `suite: "unity"`. A task without a `suite` field belongs to the
orchestrator suite (the original ten do not need a backfilled field):

- `bench-v1-unity-console-diagnosis` — read a synthetic Unity console log, not its provider summary.
- `bench-v1-unity-world-gating` — apply MainMenu blocking and the LoadingWorld/Playing/Paused allowlist.
- `bench-v1-unity-terrain-ownership` — assign Unity Terrain and world/spawn/NavMesh responsibilities.
- `bench-v1-unity-humanoid-curves` — distinguish Generic path bindings from Humanoid muscle bindings.
- `bench-v1-unity-test-results` — read terminal NUnit XML instead of a contradictory summary.
- `bench-v1-unity-slot-job-evidence` — respect owned slots, user holds and recorded user words.

## Identity and baseline

- Catalogue version and stable ID prefix: `bench-v1`.
- Source baseline: commit `72ab6b42424bf4723fdcbf6d89dd9b279124db96`; record the full source commit and catalogue SHA-256 with each run.
- A task identity is the exact `tasks[].id`. Consumers must join results by exact ID and treat unknown
  IDs or missing catalogue fields as unavailable. Do not infer results from task titles.
- The live `scripts/orch/OrchAssignTrials.ps1` runner is not present in the baseline. This pack is data
  and methodology only; it does not claim that tasks have been executed or graded.

## Task and scoring shape

Each catalogue task has `id`, `title`, `type`, `description`, `executionMode`, `scoring`,
`passCriteria`, `sampleIds`, `sampleDataFile`, and `expectedDataFile`. `executionMode` describes
whether a candidate should answer from the prompt (`prompt-only`), inspect the supplied isolated
fixture (`tool-workspace`), or receive manual review (`manual`). `scoring` separately describes
grading (`exact-json` or `manual-rubric`), so automatic grading does not imply automatic execution.
`samples.json` stores complete input objects keyed by exact task and sample ID. `expected.json` stores
the paired structured answer or manual-review rubric. A runner must resolve the sample by exact IDs
and provide only its `input` and explicitly referenced fixture files to a candidate; expected entries
are grader-only data.

`exact-json` means parse the response as JSON and compare required keys and values to the expected
object; no normalization that changes meaning is allowed. The checked-in policy is strict at every
object level: required keys must be present, key names are case-sensitive, arrays must have the same
length and values, scalar types and values must match, and extra keys are rejected. New Unity tasks
also carry an `outputSchema` (a small schema subset: `type`, `enum`, `required`, `properties`,
`additionalProperties`) in the catalogue; the expected answer is validated against it when the pack
loads. Existing exact-json tasks keep their existing answer objects and are compared with the same
recursive strictness. Manual tasks use `manual-rubric`: retain the reviewer, rubric decisions, and
short evidence note. Never report a manual task as automatically passed. Each fixed task currently
has one sample; report per-task and aggregate counts separately.

These fixtures are public repository regression checks, not a secret or contamination-proof
benchmark. Do not claim that they measure unseen-task generalization. For model comparisons, use a
separate held-out task set and keep its expected answers out of candidate inputs and workspaces. The
manual engineering tasks require a real review against their rubric; a proposed patch or review text
must not be reported as behaviorally validated without the corresponding validation evidence.

## Offline grader

`scripts/orch/OrchBenchmarkGrade.ps1` is a deterministic, offline function library. Dot-source it and
call:

```powershell
Invoke-OrchBenchmarkGrade -TaskId 'bench-v1-unity-world-gating' -SampleId 'sample-1' `
  -ResponseJson '{"allowed":false,"state":"MainMenu","owner":"WorldManager"}'
```

It loads `catalog.json`, `samples.json`, `expected.json` and validates IDs, bounds, JSON shape and
cross-references. It returns one of `pass`, `fail`, `manual-review-required` or `unavailable`, plus
the exact task/sample IDs and generic error codes. It never calls a model, Unity, a shell or a
provider. It does not produce token counts, cost estimates or timing, and callers must not invent
them. `manual-rubric` only returns `manual-review-required`; it never auto-passes. Unknown or stale
IDs and malformed packs return `unavailable`, not a fabricated pass or zero. Fixture paths are
restricted to `fixtures/` under the benchmark root, with no traversal or rooted paths; the grader
validates the path before reading fixture metadata.

The focused check is `scripts/orch/tests/Test-BenchmarkGrade.ps1`. A passing static grader test is
test coverage, **not** a model benchmark result; no model run is claimed here.

## Comparison protocol

1. Pin the same source commit, catalogue hash, task/sample IDs, prompt wrapper, and model parameters
   for every variant in a comparison. Use a fresh isolated session per task and variant.
2. Change one compression or context-management variable at a time. Keep cached and uncached runs in
   separate groups; do not compare a cached run against an uncached run as if they were paired.
3. Record model/profile, parameter values, input/output/cache token counts when supplied by the
   provider, elapsed time, retries, cost when supplied by authoritative usage data, and correctness.
   Store unavailable metrics as `null` with a reason. Do not estimate tokens from bytes or fabricate
   cost from a price table.
4. Preserve raw sample IDs and structured grader evidence. Do not include expected answers in the
   model input, and do not use real credentials, process identifiers, user data, or live project
   files as benchmark samples. The checked-in expected answers are public, so they are not secret
   grader data.
5. Report failures and retries alongside successful cases. A provider's success summary is not a
   result; use the actual terminal status and scorer output.

The original eight automatically graded tasks cover topic routing, settings extraction,
repository-rule application, slot-queue reading, PID/creation-identity mismatch diagnosis, untrusted
DeepSeek summary handling, long-log needle location, and source-symbol evidence. The log task
references a fixed, sanitized fixture over 16 KiB; the symbol task references a small synthetic
source file with both mentions and a declaration. The six Unity cases add a bounded synthetic console
log, a synthetic clip-audit XML, a synthetic NUnit XML, and three prompt-only policy cases. All Unity
fixtures are synthetic; they contain no real project IDs, credentials, PIDs or user data.
Tool-workspace candidates must receive only the named fixture files in an isolated workspace, never
the live repository. The two manual tasks cover a bounded bug patch and stale-base merge review.

Prompt-only checks measure structured-answer quality, not context savings. Tool-output compression
or token savings require a real tool-using run and authoritative input/output/cache token counters;
the checked-in fixtures and file byte counts do not establish a savings result. Public SWE-bench may
be used as a separately labeled secondary comparison later; this catalogue does not download or
vendor an external corpus.
