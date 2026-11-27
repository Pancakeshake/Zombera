# OrchServeQueueActions.ps1 - Safe dashboard queue-cancel and queue-clear-old actions.
# Windows PowerShell 5.1 only. Uses Invoke-QueueCancel (never cancels an active holding slot).

function Invoke-OrchServeQueueCancel {
    param($Body, [string] $Root)
    $id = [string]$Body.id
    if ([string]::IsNullOrWhiteSpace($id)) { Throw-Orch 3 'queue-cancel: id is required' }
    $note = [string]$Body.note
    if ([string]::IsNullOrWhiteSpace($note)) { $note = 'cancelled from dashboard' }
    if ($note.Length -gt 240) { $note = $note.Substring(0, 240) }
    $parsed = New-OrchServeParsed @($id) @{ note = $note }
    $out = Invoke-QueueCancel -Parsed $parsed -Root $Root -Actor 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'queue-cancel'; id = $id
        cancelled = @($id); count = 1; message = [string]$out.Text
    }
}

function Invoke-OrchServeQueueClearOld {
    param($Body, [string] $Root)
    $hours = 24.0
    if ($null -ne $Body -and (Test-OrchProp $Body 'olderThanHours')) {
        $parsedHrs = 0.0
        if ([double]::TryParse([string]$Body.olderThanHours, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref]$parsedHrs) -and $parsedHrs -ge 0) {
            $hours = $parsedHrs
        }
    }
    $store = Read-OrchStore $Root
    $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
    $bookUtc = @{}
    foreach ($evt in @($store.Events)) {
        if ([string]$evt.cmd -eq 'queue.book' -and -not [string]::IsNullOrWhiteSpace([string]$evt.id)) {
            $bookUtc[[string]$evt.id] = [string]$evt.utc
        }
    }
    $cutoff = [DateTime]::UtcNow.AddHours(-$hours)
    $cancelled = @()
    $kept = 0
    foreach ($b in @($state.bookings)) {
        if ([string]$b.state -ne 'booked') { continue }
        $id = [string]$b.id
        $isOld = ($hours -le 0)
        if (-not $isOld -and $bookUtc.ContainsKey($id)) {
            try {
                $dt = [DateTime]::Parse($bookUtc[$id], [Globalization.CultureInfo]::InvariantCulture,
                    [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
                if ($dt -le $cutoff) { $isOld = $true }
            } catch { $isOld = $true }
        } elseif (-not $isOld) {
            $isOld = $true
        }
        if (-not $isOld) { $kept++; continue }
        $note = if ($hours -le 0) { 'cleared queued booking from dashboard' } else { ('cleared stale booking (>' + [string][math]::Round($hours, 1) + 'h old)') }
        $parsed = New-OrchServeParsed @($id) @{ note = $note }
        $null = Invoke-QueueCancel -Parsed $parsed -Root $Root -Actor 'user-dashboard'
        $cancelled += $id
    }
    return [ordered]@{
        ok = $true; action = 'queue-clear-old'; olderThanHours = $hours
        cancelled = @($cancelled); count = $cancelled.Count; kept = $kept
        message = ('cleared ' + [string]$cancelled.Count + ' booking(s); ' + [string]$kept + ' kept')
    }
}
