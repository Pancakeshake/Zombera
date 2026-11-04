# OrchPreflightEditor.ps1 - editor-JSON parsing and editor checks for orch preflight.
# Split out of OrchPreflight.ps1 so every file stays under 500 lines.

function Get-OrchPreflightEditorArgs {
    param([string] $Repo)
    # Live failure 2026-11-04: without these the CLI printed human text and every editor check failed.
    return @('command', 'run_script', '--file', (Join-Path $Repo 'scripts\orch\preflight\EditorPreflight.cs'),
        '--entry', 'EditorPreflight.Run', '--project-path', $Repo,
        '--format', 'json', '--no-banner', '--no-pager')
}

function Get-OrchPreflightTextHead {
    param([string] $Text, [int] $Max = 120)
    if ($null -eq $Text) { return '' }
    $flat = (($Text -replace "`r`n", ' ') -replace "`n", ' ') -replace "`r", ' '
    $flat = $flat.Trim()
    if ($flat.Length -le $Max) { return $flat }
    return $flat.Substring(0, $Max)
}

function Get-OrchPreflightFirstText {
    param($Items)
    foreach ($item in @($Items)) {
        if ($null -eq $item) { continue }
        if ($item -is [string]) {
            if (-not [string]::IsNullOrWhiteSpace($item)) { return [string]$item }
            continue
        }
        foreach ($name in @('message', 'error', 'text', 'description')) {
            if (Test-OrchProp $item $name) {
                $text = [string]$item.$name
                if (-not [string]::IsNullOrWhiteSpace($text)) { return $text }
            }
        }
        $text = [string]$item
        if (-not [string]::IsNullOrWhiteSpace($text)) { return $text }
    }
    return 'no errors[] entry'
}

function Test-OrchPreflightDiagnosticError {
    param($Item)
    if ($null -eq $Item) { return $false }
    if ($Item -is [string]) { return ($Item -match '(?i)^\s*(error|fatal|exception)\b') }
    if ((Get-OrchPreflightBool $Item 'isError') -eq $true) { return $true }
    foreach ($name in @('severity', 'level', 'type')) {
        if (-not (Test-OrchProp $Item $name)) { continue }
        if ([string]$Item.$name -match '(?i)^\s*(error|fatal|exception)\b') { return $true }
    }
    return $false
}

function Get-OrchPreflightCompileError {
    param($Data)
    if (-not (Test-OrchProp $Data 'result')) { return $null }
    $result = $Data.result
    if ($null -eq $result) { return $null }
    $diagnostics = @()
    if (Test-OrchProp $result 'diagnostics') { $diagnostics = @($result.diagnostics) }
    foreach ($diagnostic in $diagnostics) {
        if (Test-OrchPreflightDiagnosticError $diagnostic) {
            return (Get-OrchPreflightFirstText -Items @($diagnostic))
        }
    }
    if ((Get-OrchPreflightBool $result 'success') -eq $false) {
        if ($diagnostics.Count -gt 0) { return (Get-OrchPreflightFirstText -Items $diagnostics) }
        return 'success=false'
    }
    return $null
}

# Test-only control: drop the real data.result.result lookup. It is honoured only
# when the repo is under a lab test-state, so a stray environment variable is inert.
function Test-OrchPreflightEditorSkipResult {
    param([string] $Repo)
    if ($env:ORCH_TEST_PREFLIGHT_EDITOR_SKIP_RESULT -ne '1') { return $false }
    $full = [IO.Path]::GetFullPath($Repo)
    foreach ($lab in @('A:\ZomberaTemp\orch-lab\test-state')) {
        $prefix = [IO.Path]::GetFullPath($lab).TrimEnd('\') + '\'
        if ($full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

function Resolve-OrchPreflightEditor {
    param($Outer, [bool] $SkipEntryResult)
    $data = $null
    if (Test-OrchProp $Outer 'data') { $data = $Outer.data }
    # Live failure 2026-11-04: the real reply puts the entry's JSON string under data.result.result.
    if (-not $SkipEntryResult -and $null -ne $data -and (Test-OrchProp $data 'result')) {
        $entry = $data.result
        if ($null -ne $entry -and (Test-OrchProp $entry 'result')) {
            $raw = $entry.result
            if ($raw -is [string]) {
                $parsed = $null
                try { $parsed = ConvertFrom-Json -InputObject ([string]$raw) -ErrorAction Stop } catch { }
                if ($null -eq $parsed) {
                    return [pscustomobject]@{ Ok = $false; Error = "entry returned non-JSON: $(Get-OrchPreflightTextHead $raw)" }
                }
                return [pscustomobject]@{ Ok = $true; Data = $parsed }
            }
            if ($null -ne $raw) { return [pscustomobject]@{ Ok = $true; Data = $raw } }
        }
    }
    if (Test-OrchProp $Outer 'result') {
        $raw = $Outer.result
        if ($raw -is [string]) {
            $parsed = $null
            try { $parsed = ConvertFrom-Json -InputObject ([string]$raw) -ErrorAction Stop } catch { }
            if ($null -eq $parsed) {
                return [pscustomobject]@{ Ok = $false; Error = "entry returned non-JSON: $(Get-OrchPreflightTextHead $raw)" }
            }
            return [pscustomobject]@{ Ok = $true; Data = $parsed }
        }
        return [pscustomobject]@{ Ok = $true; Data = $raw }
    }
    return [pscustomobject]@{ Ok = $true; Data = $null }
}

function Get-OrchPreflightEditorData {
    param([string] $Exe, [string] $Repo)
    $callArgs = Get-OrchPreflightEditorArgs $Repo
    $out = @()
    $code = 0
    if ($Exe -match '(?i)\.ps1$') {
        $out = @(& (Join-Path $PSHOME 'powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $Exe @callArgs 2>&1)
        $code = $LASTEXITCODE
    } elseif ($Exe -match '(?i)\.(cmd|bat)$') {
        $out = @(& cmd.exe /c $Exe @callArgs 2>&1)
        $code = $LASTEXITCODE
    } else {
        $out = @(& $Exe @callArgs 2>&1)
        $code = $LASTEXITCODE
    }
    if ($null -eq $code) { $code = 0 }
    $text = ((@($out) | ForEach-Object { [string]$_ }) -join "`n").Trim()
    if ($text.Length -gt 0 -and [int]$text[0] -eq 0xFEFF) { $text = $text.Substring(1) }
    $start = $text.IndexOf('{')
    $end = $text.LastIndexOf('}')
    $outer = $null
    if ($start -ge 0 -and $end -gt $start) {
        try { $outer = ConvertFrom-Json -InputObject $text.Substring($start, $end - $start + 1) -ErrorAction Stop } catch { }
    }
    if ($null -eq $outer) {
        return [pscustomobject]@{ Ok = $false; Error = "could not parse the CLI JSON: $(Get-OrchPreflightTextHead $text)" }
    }
    if ((Get-OrchPreflightBool $outer 'success') -eq $false) {
        $first = Get-OrchPreflightFirstText -Items $outer.errors
        return [pscustomobject]@{ Ok = $false; Error = "cli success=false: $first" }
    }
    $data = $null
    if (Test-OrchProp $outer 'data') { $data = $outer.data }
    $compileError = Get-OrchPreflightCompileError $data
    if ($null -ne $compileError) {
        return [pscustomobject]@{ Ok = $false; Error = "compile failed: $(Get-OrchPreflightTextHead $compileError 200)" }
    }
    if ($code -ne 0) {
        return [pscustomobject]@{ Ok = $false; Error = "cli exit $code" }
    }
    $resolved = Resolve-OrchPreflightEditor $outer (Test-OrchPreflightEditorSkipResult $Repo)
    if (-not $resolved.Ok) { return $resolved }
    $editor = $resolved.Data
    if ($null -eq $editor -or -not (Test-OrchProp $editor 'isPlaying')) {
        return [pscustomobject]@{ Ok = $false; Error = 'result lacks editor fields' }
    }
    return [pscustomobject]@{ Ok = $true; Data = $editor }
}

function Get-OrchPreflightBool {
    param($Object, [string] $Name)
    if (-not (Test-OrchProp $Object $Name)) { return $null }
    $value = $Object.$Name
    if ($value -is [bool]) { return $value }
    if ([string]$value -ieq 'true') { return $true }
    if ([string]$value -ieq 'false') { return $false }
    return $null
}

function Format-OrchPreflightBool {
    param($Value)
    if ($Value -eq $true) { return 'true' }
    if ($Value -eq $false) { return 'false' }
    return 'missing'
}

function Get-OrchPreflightRootName {
    param($Item)
    if ($Item -is [string]) { return [string]$Item }
    if (Test-OrchProp $Item 'name') { return [string]$Item.name }
    return [string]$Item
}

function Add-OrchPreflightEditorChecks {
    param($Checks, $Editor, [bool] $NoDirtyAssets)
    $playing = Get-OrchPreflightBool $Editor 'isPlaying'
    if ($null -eq $playing) { Add-OrchPreflightCheck $Checks 'editor-not-playing' 'FAIL' 'isPlaying missing' }
    elseif ($playing) { Add-OrchPreflightCheck $Checks 'editor-not-playing' 'FAIL' 'isPlaying=true' }
    else { Add-OrchPreflightCheck $Checks 'editor-not-playing' 'PASS' 'isPlaying=false' }

    $compiling = Get-OrchPreflightBool $Editor 'isCompiling'
    $updating = Get-OrchPreflightBool $Editor 'isUpdating'
    if ($null -eq $compiling -or $null -eq $updating) {
        Add-OrchPreflightCheck $Checks 'editor-not-compiling' 'FAIL' 'isCompiling/isUpdating missing'
    } elseif ($compiling -or $updating) {
        Add-OrchPreflightCheck $Checks 'editor-not-compiling' 'FAIL' "isCompiling=$(Format-OrchPreflightBool $compiling) isUpdating=$(Format-OrchPreflightBool $updating)"
    } else {
        Add-OrchPreflightCheck $Checks 'editor-not-compiling' 'PASS' 'isCompiling=false isUpdating=false'
    }

    $active = $Editor.activeScene
    if ($null -eq $active) {
        Add-OrchPreflightCheck $Checks 'boot-open-clean' 'FAIL' 'no active scene'
    } else {
        $activeName = ''; $activeDirty = $null
        if ($active -is [string]) { $activeName = [string]$active }
        else {
            if (Test-OrchProp $active 'name') { $activeName = [string]$active.name }
            $activeDirty = Get-OrchPreflightBool $active 'isDirty'
        }
        if ($activeName -cne 'Boot') {
            Add-OrchPreflightCheck $Checks 'boot-open-clean' 'FAIL' "active=$activeName"
        } elseif ($null -eq $activeDirty) {
            Add-OrchPreflightCheck $Checks 'boot-open-clean' 'FAIL' 'active scene dirty flag missing'
        } elseif ($activeDirty) {
            Add-OrchPreflightCheck $Checks 'boot-open-clean' 'FAIL' 'Boot is dirty'
        } else {
            Add-OrchPreflightCheck $Checks 'boot-open-clean' 'PASS' 'Boot clean'
        }
    }

    if (-not (Test-OrchProp $Editor 'scenes')) {
        Add-OrchPreflightCheck $Checks 'world-unloaded' 'FAIL' 'scenes missing'
    } else {
        $loadedWorld = @()
        foreach ($scene in @($Editor.scenes)) {
            if ($null -eq $scene) { continue }
            $sceneName = ''
            if (Test-OrchProp $scene 'name') { $sceneName = [string]$scene.name }
            $loaded = Get-OrchPreflightBool $scene 'isLoaded'
            if ($sceneName -ceq 'World' -and $loaded -eq $true) { $loadedWorld += $sceneName }
        }
        if ($loadedWorld.Count -gt 0) {
            Add-OrchPreflightCheck $Checks 'world-unloaded' 'FAIL' 'World is loaded'
        } else {
            Add-OrchPreflightCheck $Checks 'world-unloaded' 'PASS' 'World not loaded'
        }
    }

    foreach ($pair in @(@('no-tilde-roots', 'tildeRoots', 'tilde roots'), @('no-hidden-roots', 'hiddenRoots', 'hidden roots'))) {
        $checkName = $pair[0]; $property = $pair[1]; $label = $pair[2]
        if (-not (Test-OrchProp $Editor $property)) {
            Add-OrchPreflightCheck $Checks $checkName 'FAIL' "$property missing"
            continue
        }
        $names = @(@($Editor.$property) | Where-Object { $null -ne $_ } | ForEach-Object { Get-OrchPreflightRootName $_ })
        if ($names.Count -gt 0) {
            Add-OrchPreflightCheck $Checks $checkName 'FAIL' "count=$($names.Count) [$(Format-OrchPreflightList $names)]"
        } else {
            Add-OrchPreflightCheck $Checks $checkName 'PASS' "no $label"
        }
    }

    $count = 0; $sample = @(); $budget = $false
    if (Test-OrchProp $Editor 'dirtyAssets') {
        $dirty = $Editor.dirtyAssets
        if (Test-OrchProp $dirty 'count') { $count = [int]$dirty.count }
        if (Test-OrchProp $dirty 'sample') { $sample = @($dirty.sample | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ }) }
        $budget = Get-OrchPreflightBool $dirty 'budgetExhausted'
    }
    $sample = @($sample | Select-Object -First 20)
    $detail = "count=$count"
    if ($sample.Count -gt 0) { $detail += " sample=[$(Format-OrchPreflightList $sample 20)]" }
    if ($budget -eq $true) { $detail += ' budgetExhausted=true' }
    if ($NoDirtyAssets) {
        if ($budget -eq $true) { Add-OrchPreflightCheck $Checks 'dirty-assets' 'FAIL' "$detail; cannot prove clean" }
        elseif ($count -gt 0) { Add-OrchPreflightCheck $Checks 'dirty-assets' 'FAIL' $detail }
        else { Add-OrchPreflightCheck $Checks 'dirty-assets' 'PASS' $detail }
    } else {
        Add-OrchPreflightCheck $Checks 'dirty-assets' 'INFO' $detail
    }
}

