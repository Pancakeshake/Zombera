# OrchUsageFleet.ps1 - read-only Fleet card data for the ORCH / LAB page.
# Windows PowerShell 5.1 only. No scheduler action is taken from the page.

if (-not (Get-Command Get-OrchFleetSummary -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
if (-not (Get-Command Read-OrchOwners -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchOwners.ps1') }
if (-not (Get-Command ConvertTo-OrchUsageHtmlText -ErrorAction SilentlyContinue)) {
    function ConvertTo-OrchUsageHtmlText { param($Value) if ($null -eq $Value) { return '' }; return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;') }
}

function Get-OrchUsageFleet {
    param([string] $Root)
    try { return (Get-OrchFleetSummary $Root) }
    catch {
        return [ordered]@{
            queued = 0; running = 0; booking = 0; refused = 0; latestReason = ''
            limits = [ordered]@{ maxWorkers = 10; maxHeavy = 3; minFreeGB = 8; maxCpuPct = 85 }
        }
    }
}

function Get-OrchUsageFleetHtml {
    param($Fleet)
    if ($null -eq $Fleet) { $Fleet = Get-OrchUsageFleet '' }
    $reason = [string]$Fleet.latestReason
    if ([string]::IsNullOrWhiteSpace($reason)) { $reason = 'none' }
    $html = '<section class="card" id="fleet-card"><div class="card-head"><span>Fleet</span><span>worker scheduler</span></div>'
    $html += '<div class="fleet-counts">'
    $html += '<div class="fleet-count"><span>queued</span><b id="fleet-queued">' + [string][int]$Fleet.queued + '</b></div>'
    $html += '<div class="fleet-count"><span>running</span><b id="fleet-running">' + [string][int]$Fleet.running + '</b></div>'
    $html += '<div class="fleet-count"><span>refused</span><b id="fleet-refused">' + [string][int]$Fleet.refused + '</b></div>'
    $html += '</div>'
    $html += '<div class="res-row"><span class="k">latest refusal</span><b>' + (ConvertTo-OrchUsageHtmlText $reason) + '</b></div>'
    $html += '<div class="res-row"><span class="k">limits</span><b>workers ' + [string][int]$Fleet.limits.maxWorkers +
        ' · heavy ' + [string][int]$Fleet.limits.maxHeavy + ' · free RAM ' + [string][int]$Fleet.limits.minFreeGB +
        ' GB · CPU ' + [string][int]$Fleet.limits.maxCpuPct + '%</b></div>'
    $html += '<p class="note">' + [string][int]$Fleet.booking + ' editor booking request(s). Runs are started by orch fleet tick.</p></section>'
    return $html
}
