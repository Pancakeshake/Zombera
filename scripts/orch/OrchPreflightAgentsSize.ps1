# OrchPreflightAgentsSize.ps1 - one read-only `orch preflight` check for AGENTS.md size.
# Codex reads only the first 32,768 bytes of AGENTS.md (project_doc_max_bytes), so a
# file close to that cut silently loses its last sections. PASS at or below 31,000
# bytes, WARN above it, FAIL at 32,768 and name the section past the cut.
# Windows PowerShell 5.1 only. Nothing here writes.

$script:OrchAgentsSizeWarnBytes = 31000
$script:OrchAgentsSizeCutBytes = 32768

# Returns the first section heading at or after the cut, else the heading whose
# section the cut falls inside. Byte offsets are UTF-8 file offsets.
function Get-OrchAgentsSizeCutSection {
    param([string] $Path, [long] $Cut = 32768)
    $text = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    $offset = 0L
    $current = $null
    $firstPast = $null
    foreach ($rawLine in ($text -split "`n")) {
        $line = $rawLine.TrimEnd("`r")
        if ($line -match '^(#{1,6})\s+(.+?)\s*$') {
            $heading = $line.TrimEnd()
            $section = [pscustomobject]@{ Heading = $heading; StartByte = $offset }
            if ($offset -ge $Cut -and $null -eq $firstPast) { $firstPast = $section }
            $current = $section
        }
        $offset += [Text.Encoding]::UTF8.GetByteCount($rawLine) + 1
    }
    if ($null -ne $firstPast) { return $firstPast }
    if ($null -ne $current) { return $current }
    return [pscustomobject]@{ Heading = '(no section heading)'; StartByte = 0L }
}

function Add-OrchPreflightAgentsSizeCheck {
    param($Checks, [string] $Repo)
    try {
        if ([string]::IsNullOrWhiteSpace($Repo)) { Add-OrchPreflightCheck $Checks 'agents-md-size' 'INFO' 'no repo given'; return }
        $path = Join-Path $Repo 'AGENTS.md'
        if (-not [IO.File]::Exists($path)) {
            Add-OrchPreflightCheck $Checks 'agents-md-size' 'INFO' "missing ($path)"
            return
        }
        $size = [long](New-Object IO.FileInfo($path)).Length
        $headroom = $script:OrchAgentsSizeCutBytes - $size
        if ($size -ge $script:OrchAgentsSizeCutBytes) {
            $section = Get-OrchAgentsSizeCutSection $path $script:OrchAgentsSizeCutBytes
            $detail = "bytes=$size cut=$($script:OrchAgentsSizeCutBytes) section='$($section.Heading)' startsAtByte=$($section.StartByte)"
            Add-OrchPreflightCheck $Checks 'agents-md-size' 'FAIL' $detail
        } elseif ($size -gt $script:OrchAgentsSizeWarnBytes) {
            Add-OrchPreflightCheck $Checks 'agents-md-size' 'WARN' "bytes=$size headroom=$headroom (warn above $($script:OrchAgentsSizeWarnBytes))"
        } else {
            Add-OrchPreflightCheck $Checks 'agents-md-size' 'PASS' "bytes=$size headroom=$headroom"
        }
    } catch {
        Add-OrchPreflightCheck $Checks 'agents-md-size' 'INFO' "unavailable ($($_.Exception.Message))"
    }
}
