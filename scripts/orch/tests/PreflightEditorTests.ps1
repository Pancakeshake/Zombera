# PreflightEditorTests.ps1 - fake editor CLI and editor-section tests for Test-Preflight.ps1.
# Dot-sourced by Test-Preflight.ps1; every path is under that suite's test-state root.

function New-EditorPayload([string] $Kind) {
    $p = [ordered]@{
        isPlaying = $false; isCompiling = $false; isUpdating = $false
        activeScene = [ordered]@{ name = 'Boot'; path = 'Assets/00_Scenes/00_Game/Boot.unity'; isDirty = $false; isLoaded = $true }
        scenes = @([ordered]@{ name = 'Boot'; path = 'Assets/00_Scenes/00_Game/Boot.unity'; isDirty = $false; isLoaded = $true })
        tildeRoots = @(); hiddenRoots = @()
        dirtyAssets = [ordered]@{ count = 0; sample = @(); budgetExhausted = $false }
    }
    switch ($Kind) {
        'playing' { $p.isPlaying = $true }
        'compiling' { $p.isCompiling = $true }
        'updating' { $p.isUpdating = $true }
        'dirty-boot' { $p.activeScene = [ordered]@{ name = 'Boot'; path = 'Assets/00_Scenes/00_Game/Boot.unity'; isDirty = $true; isLoaded = $true } }
        'world' { $p.scenes = @($p.scenes[0], [ordered]@{ name = 'World'; path = 'Assets/00_Scenes/00_Game/World.unity'; isDirty = $false; isLoaded = $true }) }
        'tilde' { $p.tildeRoots = @('~Probe') }
        'hidden' { $p.hiddenRoots = @('Secret') }
        'dirty-assets' { $p.dirtyAssets = [ordered]@{ count = 2; sample = @('Assets/a.mat', 'Assets/b.mat'); budgetExhausted = $false } }
    }
    return (ConvertTo-Json -InputObject $p -Compress -Depth 6)
}

# A .cmd stub: type the canned CLI JSON, write a marker and the exact argument tail.
# It is never an editor and never needs a child PowerShell argument round trip.
function New-EditorStub([string] $Dir, [string] $Inner) {
    $stub = Join-Path $Dir 'stub.cmd'
    $payload = Join-Path $Dir 'payload.json'
    $body = "@echo off`r`n> `"%~dp0ran.txt`" echo ran`r`n> `"%~dp0args.txt`" echo %*`r`ntype `"%~dp0payload.json`"`r`nexit /b 0`r`n"
    Write-Text $stub $body
    $obj = [pscustomobject]@{ exe = $stub; marker = (Join-Path $Dir 'ran.txt'); args = (Join-Path $Dir 'args.txt'); payload = $payload }
    Set-EditorPayload $obj $Inner
    return $obj
}

function Set-EditorPayload($Stub, [string] $Inner) {
    $outer = ConvertTo-Json -InputObject ([ordered]@{ result = $Inner }) -Compress
    Write-Text $Stub.payload $outer
    Remove-Item -LiteralPath $Stub.marker -Force -ErrorAction SilentlyContinue
}

function Set-EditorText($Stub, [string] $Text, [switch] $Bom) {
    $enc = New-Object System.Text.UTF8Encoding -ArgumentList ([bool]$Bom)
    [IO.File]::WriteAllText($Stub.payload, $Text, $enc)
    Remove-Item -LiteralPath $Stub.marker -Force -ErrorAction SilentlyContinue
}

function New-RealEditorReply {
    param(
        [string] $Inner,
        [bool] $CompileOk = $true,
        [string[]] $Diagnostics = @(),
        [bool] $TopOk = $true,
        [string[]] $Errors = @()
    )
    $diag = @()
    foreach ($text in $Diagnostics) { $diag += [ordered]@{ message = $text; type = 'error' } }
    $entry = [ordered]@{
        diagnostics = @($diag); compileMs = 12; executeMs = 3
        assemblyName = 'EditorPreflightBuild'; success = $CompileOk; result = $Inner
    }
    return [ordered]@{
        success = $TopOk; command = 'command run_script'
        data = [ordered]@{
            command = 'run_script'; parameters = [ordered]@{ file = 'EditorPreflight.cs'; entry = 'EditorPreflight.Run' }
            result = $entry; target = [ordered]@{ host = '127.0.0.1'; port = 7801 }
        }
        errors = @($Errors); warnings = @()
    }
}

function Set-EditorReply($Stub, $Reply, [switch] $Bom) {
    $text = ConvertTo-Json -InputObject $Reply -Depth 8
    Set-EditorText $Stub $text -Bom:$Bom
}

function Test-SevenEditorPasses($Run) {
    if ($Run.exit -ne 0) { return $false }
    foreach ($name in @('editor-not-playing', 'editor-not-compiling', 'boot-open-clean', 'world-unloaded',
            'no-tilde-roots', 'no-hidden-roots', 'dirty-assets')) {
        if ($Run.out -notmatch "(?m)^PASS $([regex]::Escape($name))\b") { return $false }
    }
    return $true
}

function Test-EditorChecks {
    Write-Host 'editor: one canned JSON per failure, then a clean PASS set'
    $d = New-Case 'editor'
    $dirs = New-EmptyDirs $d
    $repo = New-GitRepo $d
    $stub = New-EditorStub $d (New-EditorPayload 'clean')
    $args = Get-BaseArgs $repo $dirs.saves $dirs.jobs -Editor -Exe $stub.exe
    $r = Invoke-Preflight $d $args
    Check 'clean editor: exit 0 and every check PASS' ($r.exit -eq 0 -and $r.out -match 'PASS editor-not-playing' -and $r.out -match 'PASS editor-not-compiling' -and $r.out -match 'PASS boot-open-clean' -and $r.out -match 'PASS world-unloaded' -and $r.out -match 'PASS no-tilde-roots' -and $r.out -match 'PASS no-hidden-roots') "exit=$($r.exit) $($r.out)"
    Check 'the stub was called' (Test-Path -LiteralPath $stub.marker)
    $callArgs = ''
    if (Test-Path -LiteralPath $stub.args) { $callArgs = [IO.File]::ReadAllText($stub.args) }
    Check 'the CLI got run_script, the source file, the entry and the project path' ($callArgs -match 'run_script' -and $callArgs -match 'EditorPreflight\.cs' -and $callArgs -match 'EditorPreflight\.Run' -and $callArgs -match '--project-path') $callArgs
    Check 'the CLI got --format json --no-banner --no-pager' ($callArgs -match '--format\s+json\b' -and $callArgs -match '--no-banner\b' -and $callArgs -match '--no-pager\b') $callArgs

    $clean = New-EditorPayload 'clean'
    $healthy = New-RealEditorReply $clean
    Set-EditorReply $stub $healthy -Bom
    $r = Invoke-Preflight $d ($args + @('-NoDirtyAssets'))
    Check 'real shape with a BOM: all 7 editor checks PASS' (Test-SevenEditorPasses $r) "exit=$($r.exit) $($r.out)"
    Set-EditorReply $stub $healthy
    $r = Invoke-Preflight $d ($args + @('-NoDirtyAssets'))
    Check 'real shape without a BOM: all 7 editor checks PASS' (Test-SevenEditorPasses $r) "exit=$($r.exit) $($r.out)"

    $compileBad = New-RealEditorReply $clean -CompileOk $false -Diagnostics @('Assets/Foo.cs(1,1): error CS1002: ; expected')
    Set-EditorReply $stub $compileBad
    $r = Invoke-Preflight $d $args
    Check 'compile failed with the first diagnostic' ($r.exit -eq 2 -and $r.out -match 'compile failed: Assets/Foo\.cs.*CS1002') "exit=$($r.exit) $($r.out)"

    $cliBad = New-RealEditorReply $clean -TopOk $false -Errors @('editor bridge unavailable')
    Set-EditorReply $stub $cliBad
    $r = Invoke-Preflight $d $args
    Check 'cli success=false with the first errors[] text' ($r.exit -eq 2 -and $r.out -match 'cli success=false: editor bridge unavailable') "exit=$($r.exit) $($r.out)"

    $entryBad = New-RealEditorReply 'not-json-at-all'
    Set-EditorReply $stub $entryBad
    $r = Invoke-Preflight $d $args
    Check 'entry returned non-JSON with the entry head' ($r.exit -eq 2 -and $r.out -match 'entry returned non-JSON: not-json-at-all') "exit=$($r.exit) $($r.out)"

    Set-EditorText $stub "human text from the CLI`r`nnot json"
    $r = Invoke-Preflight $d $args
    Check 'plain text output shows the raw head' ($r.exit -eq 2 -and $r.out -match 'could not parse the CLI JSON: human text from the CLI') "exit=$($r.exit) $($r.out)"

    Set-EditorReply $stub $healthy
    $control = Invoke-Preflight $d ($args + @('-NoDirtyAssets')) @{ ORCH_TEST_PREFLIGHT_EDITOR_SKIP_RESULT = '1' }
    Write-Host '  must-detect: under test-state the control drops the data.result.result lookup'
    Check 'must-detect control detected: the real-shape healthy case now FAILs' ($control.exit -eq 2 -and $control.out -match 'FAIL editor-not-playing') "control=$($control.exit) $($control.out)"

    $cases = @(
        @('playing', 'FAIL editor-not-playing'),
        @('compiling', 'FAIL editor-not-compiling'),
        @('updating', 'FAIL editor-not-compiling'),
        @('dirty-boot', 'FAIL boot-open-clean'),
        @('world', 'FAIL world-unloaded'),
        @('tilde', 'FAIL no-tilde-roots'),
        @('hidden', 'FAIL no-hidden-roots')
    )
    foreach ($case in $cases) {
        Set-EditorPayload $stub (New-EditorPayload $case[0])
        $r = Invoke-Preflight $d $args
        Check "$($case[0]):$($case[1]), exit 2" ($r.exit -eq 2 -and $r.out -match ([regex]::Escape($case[1]))) "exit=$($r.exit) $($r.out)"
    }

    Set-EditorPayload $stub (New-EditorPayload 'dirty-assets')
    $r = Invoke-Preflight $d $args
    Check 'dirty assets without -NoDirtyAssets: INFO with count and sample' ($r.exit -eq 0 -and $r.out -match 'INFO dirty-assets count=2' -and $r.out -match 'Assets/a\.mat') "exit=$($r.exit) $($r.out)"
    $r = Invoke-Preflight $d ($args + @('-NoDirtyAssets'))
    Check 'dirty assets with -NoDirtyAssets: FAIL, exit 2' ($r.exit -eq 2 -and $r.out -match 'FAIL dirty-assets') "exit=$($r.exit) $($r.out)"
    Set-EditorPayload $stub (New-EditorPayload 'clean')
    $r = Invoke-Preflight $d ($args + @('-NoDirtyAssets'))
    Check 'clean assets with -NoDirtyAssets: PASS' ($r.exit -eq 0 -and $r.out -match 'PASS dirty-assets') "exit=$($r.exit) $($r.out)"

    Set-EditorPayload $stub (New-EditorPayload 'clean')
    Remove-Item -LiteralPath $stub.marker -Force -ErrorAction SilentlyContinue
    $offline = Get-BaseArgs $repo $dirs.saves $dirs.jobs -Exe $stub.exe
    $r = Invoke-Preflight $d $offline
    Check '-Offline skips the editor and reports INFO editor skipped' ($r.exit -eq 0 -and $r.out -match 'INFO editor skipped') "exit=$($r.exit) $($r.out)"
    Check '-Offline never calls the stub' (-not (Test-Path -LiteralPath $stub.marker))
}
