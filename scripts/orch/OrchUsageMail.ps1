# OrchUsageMail.ps1 - cheap mailbox counts for the hub. No message text leaves this file.
# Windows PowerShell 5.1 only.

function Get-OrchUsageMailAddressFileCounts {
    param([string] $Root, [string] $Address)
    $dir = Join-Path (Join-Path $Root 'mail') $Address
    $counts = [ordered]@{ address = $Address; waiting = 0; urgent = 0; delivered = 0; failed = 0 }
    $inbox = Join-Path $dir 'inbox'
    if ([IO.Directory]::Exists($inbox)) {
        foreach ($f in @(Get-ChildItem -LiteralPath $inbox -File -Filter '*.json' -ErrorAction SilentlyContinue)) {
            $counts.waiting++
            try {
                $m = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($f.FullName)) -ErrorAction Stop
                if ([bool]$m.urgent) { $counts.urgent++ }
            } catch { }
        }
    }
    foreach ($folder in 'delivered', 'failed') {
        $p = Join-Path $dir $folder
        if (-not [IO.Directory]::Exists($p)) { continue }
        $n = @(Get-ChildItem -LiteralPath $p -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
        $counts[$folder] = $n
    }
    return [pscustomobject]$counts
}

function Get-OrchUsageMail {
    param([string] $Root)
    $mail = Join-Path $Root 'mail'
    $summary = [ordered]@{ totalWaiting = 0; orchestratorWaiting = 0; addresses = @() }
    if (-not [IO.Directory]::Exists($mail)) { return $summary }
    $rows = @()
    foreach ($d in @(Get-ChildItem -LiteralPath $mail -Directory -ErrorAction SilentlyContinue | Sort-Object Name)) {
        $counts = Get-OrchUsageMailAddressFileCounts $Root $d.Name
        $rows += [pscustomobject]$counts
        $summary.totalWaiting += [int]$counts.waiting
        if ($d.Name -eq 'orchestrator') { $summary.orchestratorWaiting = [int]$counts.waiting }
    }
    $summary.addresses = @($rows)
    return $summary
}

function Get-OrchUsageMailForAddress {
    param($Mail, [string] $Address)
    if ($null -eq $Mail -or [string]::IsNullOrWhiteSpace($Address)) {
        return [pscustomobject]@{ address = $Address; waiting = 0; urgent = 0; delivered = 0; failed = 0 }
    }
    foreach ($row in @($Mail.addresses)) { if ([string]$row.address -eq $Address) { return $row } }
    return [pscustomobject]@{ address = $Address; waiting = 0; urgent = 0; delivered = 0; failed = 0 }
}

function Get-OrchUsageMailRunAddress {
    param([string] $RunDir)
    $path = Join-Path $RunDir 'address.txt'
    if (-not [IO.File]::Exists($path)) { return '' }
    try { return ([IO.File]::ReadAllText($path)).Trim() } catch { return '' }
}
