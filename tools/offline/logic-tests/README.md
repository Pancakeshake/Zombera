# Offline logic tests

No-Unity NUnit harness for gameplay logic. Suites link the real `.cs` files from `Assets/`
read-only — never copy game code into this folder.

## Layout

```
logic-tests/
  Directory.Build.props     shared net10.0/NUnit settings
  Directory.Build.targets   -p:MutantOriginal / -p:MutantFile overlay
  Run-All.ps1               run every suite, print LOGIC-TESTS
  Run-Mutations.ps1        run every mutations.json, print MUTATIONS
  <suite>/
    <suite>.csproj          lists its own Compile items
    Tests/                  suite test files
    mutations.json          optional mutation list
    out/                    ignored build/test output
```

Unit output goes to `logic-tests/out/<suite>/`. Mutation builds and copies go to
`<suite>/out/mutant/`, so mutant binaries cannot poison normal builds.

## Add a suite

1. Create `logic-tests/<name>/<name>.csproj` (SDK `Microsoft.NET.Sdk`).
2. Add only the sources the suite needs:
   `<Compile Include="$(AssetsDir)01_Game\...\Thing.cs" Link="Linked\Thing.cs" />`
   and `<Compile Include="Tests\**\*.cs" />`. Add `Shims\**\*.cs` only if Unity types are unavoidable.
3. Add tests under `Tests/`. Keep one suite = one csproj.
4. Run `Run-All.ps1` (PowerShell 5.1).

## KnownBug convention

Tag a test that documents a real, unfixed bug:

```csharp
[Test]
[Category("KnownBug")]
public void KnownBug_Repro() { ... }
```

A failing `KnownBug` test is counted in `knownBug`, not `fail`, and does not fail the gate.
A `KnownBug` test that passes is shown as `fixed=<test name>` on the suite line.

## Commands

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline\logic-tests\Run-All.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline\logic-tests\Run-All.ps1 -Suite firearm

powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline\logic-tests\Run-Mutations.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline\logic-tests\Run-Mutations.ps1 -Suite firearm
```

`Run-All.ps1` writes `artifacts/offline-tests/last-run.json`; `Run-Mutations.ps1` writes
`artifacts/offline-tests/mutations.json`. Both exit non-zero on a failed verdict.

`mutations.json` is an array of exact-text replacements:

```json
[
  {
    "id": "falloff-zero-past-max",
    "file": "01_Game/05_Combat/.../FirearmDamageFalloff.cs",
    "find": "if (distance > maxRange)",
    "replace": "if (distance > maxRange + 100f)"
  }
]
```

`find` must occur exactly once in the real file, or the result is `invalid`. The real file is
hashed before and after the build; any change aborts the run.
