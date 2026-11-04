# NPC dialogue — corpus validator (P0c)

Offline validator for the PLAN §8 dialogue-line corpus. It has no runtime dependency: a .NET 10
console project that links the Unity-free social core read-only, so every line it accepts is parsed
by the **same** `SocialJson` / `DialogueLineLibrary` the game runs.

```
tools/npc-dialogue/
  Validate-Corpus.ps1          build -> control must fail -> real corpus -> merge (only when clean)
  validator/
    NpcLineValidator.csproj    net10.0 Exe, LangVersion 9.0, links Core/Social + Core/Factions read-only
    denylist.txt               R10 words, [global] + [seduce] sections
  corpus/
    raw/*.json                 the corpus under test (never edited by this tool)
    control/bad.json           known-bad control: one deliberate R01-R12 violation each, sparse cells
```

## Run

```powershell
powershell -File tools\npc-dialogue\Validate-Corpus.ps1
powershell -File tools\npc-dialogue\Validate-Corpus.ps1 -SelfTest
```

Or drive the binary directly (also useful while iterating):

```powershell
dotnet tools\npc-dialogue\validator\NpcLineValidator.csproj -c Release
dotnet tools\npc-dialogue\validator\bin\Release\net10.0\NpcLineValidator.dll --selftest
dotnet tools\npc-dialogue\validator\bin\Release\net10.0\NpcLineValidator.dll `
  --input tools\npc-dialogue\corpus\raw --out artifacts\npc-dialogue\p1
```

| Option | Meaning |
|---|---|
| `--input <dir>` | folder of `*.json` arrays (default `tools/npc-dialogue/corpus/raw`) |
| `--out <dir>` | report folder (default `artifacts/npc-dialogue/p1`) |
| `--denylist <file>` | R10 word list (default `denylist.txt` beside the binary) |
| `--selftest` | run in-process checks of the rule helpers, write nothing, exit 0/3 |
| `--merge <file>` | write the merged sorted corpus array (refuses if the corpus has an ERROR) |
| `--sha <file>` | write the merged file's SHA-256 in `sha256sum` format |

Exit codes: **0** no ERROR, **7** at least one ERROR, **3** could not run.

`Validate-Corpus.ps1` exits 3 with `control did not fail` if the known-bad corpus does not produce
exit 7, and also verifies the control reported every one of R01–R12. It deletes stale
`lines.merged.*` first, then writes the merge **only** when the real corpus exits 0.

## Rules

| Rule | Severity | Check |
|---|---|---|
| R01 | ERROR | all ten fields present with the right type (`id option outcome text traitsAny voice tone minTrust maxTrust weight`) |
| R02 | ERROR | `id` unique across all files |
| R03 | ERROR | `id` matches `dlg.<option>.<outcome>.<nnn>` and the line's own option/outcome |
| R04 | ERROR | option/outcome/voice/tone/traits from the enums; tone 1–2; `traitsAny` 0–3 |
| R05 | ERROR | tokens ⊆ `{name,npc,place,item,amount}`; unbalanced braces |
| R06 | ERROR | `{amount}` required in `beg.accept` + `beg.crit_success`; allowed only in `beg`/`threaten`/`trade` |
| R07 | ERROR | `{name}` only when `minTrust >= 10` |
| R08 | ERROR | 4–22 words and ≤ 140 characters |
| R09 | ERROR | duplicates: exact text, normalised text, same first 4 normalised words, trigram Jaccard ≥ 0.8 |
| R10 | ERROR | deny list; `seduce` additionally bans body-part / physical-contact words |
| R11 | ERROR | seduce tones ⊆ `{flirty,warm,wry,cold,tired}` |
| R12 | ERROR | `minTrust <= maxTrust` when both set; both in −100..100 |
| R13 | WARN → ERROR | each follow/beg/recruit/seduce × six outcomes cell ≥ 12 lines (**ERROR** under 12); `greet.open` ≥ 40, `bye.bye` ≥ 20 and each of plain/street/folksy ≥ 2 per cell (**WARN**) |
| R14 | WARN | ≥ 20% of corpus lines use a token |

R09's normalisation is lowercase + **remove** punctuation (not replace it with a space), so
`don't` becomes `dont`. Comparisons only run against earlier lines, so a group of N produces N−1
findings rather than N×(N−1) pairs.

R10 matches whole words case-insensitively. `denylist.txt` is the single source of truth:
`[global]` applies everywhere, `[seduce]` only to `option: seduce` — which is why `body` and `bed`
are legal outside seduce and banned inside it. `damn`/`hell` are deliberately absent.

## Outputs (`--out`)

| File | Contents |
|---|---|
| `validate.json` | per-rule counts, totals, and every violation `{rule, severity, id, file, detail}` |
| `validate.md` | summary table + the first 50 violations |
| `coverage.json` | every option × outcome cell with total, voice counts (`plain/street/folksy/other`) and tone counts, plus corpus voice/tone totals |
| `lines.merged.json` | **only after a clean run** — all lines sorted by id, canonical field order |
| `lines.merged.sha256` | `<hex>  lines.merged.json` for the exact merged bytes |
| `control/validate.*` | the same reports for the control run, kept separate |

The merge is deterministic: `SocialJsonWriter` (fixed member order, `\n`, invariant culture), lines
sorted by `id`, and `minTrust`/`maxTrust` written as `null` when absent.

## Control corpus

`corpus/control/bad.json` is the audit's control, in the `street-dress/control.py` spirit: a
plausible-looking array that is **known-bad**. It carries at least one deliberate violation of every
rule R01–R12 and a cell set that trips R13 (a required cell with 1 line, the rest empty), so a
validator that reports "clean" on it is broken. Never treat it as content.
