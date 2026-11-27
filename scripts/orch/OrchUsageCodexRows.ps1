# Desktop Codex task projection from the already-read raw chat rows.
function Get-OrchUsageCodexField {
    param($Row, [string] $Name, $Default = $null)
    if ($null -eq $Row) { return $Default }
    if ($Row -is [System.Collections.IDictionary]) { if ($Row.Contains($Name)) { return $Row[$Name] }; return $Default }
    $property = $Row.PSObject.Properties[$Name]
    if ($null -eq $property) { return $Default }
    return $property.Value
}
function Get-OrchUsageCodexRows {
    param($Rows, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $out = New-Object System.Collections.Generic.List[object]; $seen = @{}; $now = $NowUtc.ToUniversalTime()
    foreach ($row in @($Rows)) {
        if ($null -eq $row -or [string](Get-OrchUsageCodexField $row 'carrier' '') -ne 'codex' -or
            [string](Get-OrchUsageCodexField $row 'state' '') -ne 'working' -or
            [bool](Get-OrchUsageCodexField $row 'isArchived' $false)) { continue }
        $id = [string](Get-OrchUsageCodexField $row 'sessionId' '')
        $title = [string](Get-OrchUsageCodexField $row 'title' '')
        if (-not $id -or -not $title -or $seen.ContainsKey($id)) { continue }
        $activity = [DateTime]::MinValue
        if (-not [DateTime]::TryParse([string](Get-OrchUsageCodexField $row 'lastActivityUtc' ''),
            [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$activity)) { continue }
        $activity = $activity.ToUniversalTime(); $ageSeconds = ($now - $activity).TotalSeconds
        if ($ageSeconds -lt 0 -or $ageSeconds -gt 600) { continue }
        $lastEvent = $activity.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
        $note = 'Open-turn log activity · last log activity ' + (Format-OrchUsageAge $ageSeconds) + ' ago · process unverified'
        $parent = [string](Get-OrchUsageCodexField $row 'spawnedFromTitle' '')
        $sub = 'desktop Codex task · activity log'
        if ($parent) { $sub += ' · parent ' + $parent }
        $item = New-OrchUsageProcessRow $title '' $sub $id 'codex' 'Working (activity)' $true $null $null $note 'Codex desktop' `
            ([string](Get-OrchUsageCodexField $row 'cwd' '')) $lastEvent '' `
            ([string](Get-OrchUsageCodexField $row 'branch' '')) '' @('codex')
        $item['verifiedRunning'] = $false; $item['sourceState'] = 'working'; $item['statusSource'] = 'desktop Codex task log'
        $out.Add($item); $seen[$id] = $true
    }
    return @($out.ToArray())
}
function Merge-OrchUsageCodexRows {
    param($Processes, $CodexRows)
    $activeIds = @{}
    foreach ($row in @($CodexRows)) { $id = [string](Get-OrchUsageCodexField $row 'id' ''); if ($id) { $activeIds[$id] = $true } }
    $running = New-Object System.Collections.Generic.List[object]
    $ended = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    foreach ($row in @($Processes)) {
        if ($null -eq $row) { continue }
        $id = [string](Get-OrchUsageCodexField $row 'id' '')
        $isCodex = [string](Get-OrchUsageCodexField $row 'kind' '') -eq 'codex'
        if ($isCodex -and $id -and $activeIds.ContainsKey($id)) {
            if (-not [bool](Get-OrchUsageCodexField $row 'running' $false) -or $seen.ContainsKey($id)) { continue }
            $seen[$id] = $true
        }
        if ([bool](Get-OrchUsageCodexField $row 'running' $false)) { $running.Add($row) } else { $ended.Add($row) }
    }
    foreach ($row in @($CodexRows)) {
        $id = [string](Get-OrchUsageCodexField $row 'id' '')
        if (-not $id -or $seen.ContainsKey($id)) { continue }
        $running.Add($row); $seen[$id] = $true
    }
    return @($running.ToArray() + $ended.ToArray())
}
