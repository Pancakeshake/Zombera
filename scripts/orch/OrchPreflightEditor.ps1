# OrchPreflightEditor.ps1 - editor-JSON parsing and editor checks for orch preflight.
# Split out of OrchPreflight.ps1 so every file stays under 500 lines.

function Get-OrchPreflightEditorArgs {
    param([string] $Repo)
    return @('command', 'run_script', '--file', (Join-Path $Repo 'scripts\orch\preflight\EditorPreflight.cs'),
        '--entry', 'EditorPreflight.Run', '--project-path', $Repo)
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
    $outer = $null
    $text = ((@($out) | ForEach-Object { [string]$_ }) -join "`n").Trim()
    if ($text.StartsWith('{')) {
        try { $outer = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { }
    }
    if ($null -eq $outer) {
        $lines = @($out | ForEach-Object { [string]$_ })
        for ($i = $lines.Count - 1; $i -ge 0; $i--) {
            $line = $lines[$i].Trim()
            if (-not $line.StartsWith('{')) { continue }
            try { $outer = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { }
            if ($null -ne $outer) { break }
        }
    }
    if ($code -ne 0) {
        return [pscustomobject]@{ Ok = $false; Error = "cli exit $code" }
    }
    if ($null -eq $outer) {
        return [pscustomobject]@{ Ok = $false; Error = 'could not parse the CLI JSON' }
    }
    $editor = $outer
    if (Test-OrchProp $outer 'result') {
        if ($outer.result -is [string]) {
            try { $editor = ConvertFrom-Json -InputObject ([string]$outer.result) -ErrorAction Stop }
            catch { return [pscustomobject]@{ Ok = $false; Error = 'result is not JSON' } }
        } else {
            $editor = $outer.result
        }
    }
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

