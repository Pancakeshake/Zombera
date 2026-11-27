# OrchUsagePageWrite.ps1 - render DATA once and write usage\index.html.
# Split out of OrchUsagePage.ps1 to keep each partial under 500 lines.
# Windows PowerShell 5.1 only. No network and no external asset.
$script:OrchUsagePageFallbackLabRunLimit = 20
$script:OrchUsagePageFallbackTextLimit = 160

function Get-OrchUsagePageValue {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $Default }
    return $property.Value
}

function Set-OrchUsagePageValue {
    param($Object, [string] $Name, $Value)
    if ($null -eq $Object) { return }
    if ($Object -is [System.Collections.IDictionary]) { $Object[$Name] = $Value; return }
    $null = $Object | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force
}

function ConvertTo-OrchUsagePageJson {
    param($View)
    $json = ConvertTo-Json -InputObject $View -Depth 18 -Compress
    $json = $json.Replace('&', '\u0026').Replace('<', '\u003c').Replace('>', '\u003e')
    return $json.Replace(([string][char]0x2028), '\u2028').Replace(([string][char]0x2029), '\u2029')
}

# The page template keeps its __DATA__ marker. Every render inserts into a fresh copy, so a
# fallback insert always replaces the data instead of searching an already-replaced string.
function New-OrchUsagePageHtml {
    param([string] $Template, $View)
    return ([string]$Template).Replace('__DATA__', (ConvertTo-OrchUsagePageJson $View))
}

# T22c r3: the page embeds the chat view once, inside __DATA__. A fallback still rebuilds the
# body from the trimmed view so the single copy is replaced, never an already-replaced string.
function New-OrchUsagePageDocument {
    param($View, [string] $BuildMs)
    $template = Get-OrchUsagePageBody $View
    $template = $template.Replace('__BUILD_MS__', $BuildMs)
    return New-OrchUsagePageHtml -Template $template -View $View
}

# T22c r2 fallback: keep the newest lab runs up to a smaller cap and collapse the rest into
# each lab row's "N older runs" text. Returns the number of rows dropped.
function Limit-OrchUsagePageChatLabRuns {
    param($Chat, [int] $LabRunLimit = -1)
    if ($null -eq $Chat) { return 0 }
    $limit = $LabRunLimit
    if ($limit -lt 0) { $limit = $script:OrchUsagePageFallbackLabRunLimit }
    if ($limit -lt 0) { $limit = 20 }
    $groups = @()
    foreach ($group in @(Get-OrchUsagePageValue $Chat 'sidebar' @())) { if ($null -ne $group) { $groups += ,$group } }
    if ($groups.Count -eq 0) { return 0 }
    $candidates = @()
    for ($g = 0; $g -lt $groups.Count; $g++) {
        $rows = @(Get-OrchUsagePageValue $groups[$g] 'rows' @())
        for ($i = 0; $i -lt $rows.Count; $i++) {
            if ([string](Get-OrchUsagePageValue $rows[$i] 'kind' '') -ne 'lab-run') { continue }
            $date = $null
            try {
                $date = [DateTime]::Parse([string](Get-OrchUsagePageValue $rows[$i] 'lastUtc' ''),
                    [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
            } catch { $date = $null }
            $ticks = [long]0
            if ($null -ne $date) { $ticks = $date.Ticks }
            $candidates += ,([pscustomobject]@{ Group = $g; Index = $i; Ticks = $ticks; Name = [string](Get-OrchUsagePageValue $rows[$i] 'name' '') })
        }
    }
    if ($candidates.Count -le $limit) { return 0 }
    $ordered = @($candidates | Sort-Object @{ Expression = { [long]$_.Ticks }; Descending = $true },
        @{ Expression = { [string]$_.Name } })
    $keep = @{}
    $taken = 0
    foreach ($candidate in @($ordered)) {
        if ($taken -ge $limit) { break }
        $keep[([string]$candidate.Group + '|' + [string]$candidate.Index)] = $true
        $taken++
    }
    $removedByParent = @{}
    $removedRunningByParent = @{}
    $removed = 0
    for ($g = 0; $g -lt $groups.Count; $g++) {
        $rows = @(Get-OrchUsagePageValue $groups[$g] 'rows' @())
        if ($rows.Count -eq 0) { continue }
        $newRows = @()
        for ($i = 0; $i -lt $rows.Count; $i++) {
            $row = $rows[$i]
            if ([string](Get-OrchUsagePageValue $row 'kind' '') -eq 'lab-run') {
                if (-not $keep.ContainsKey([string]$g + '|' + [string]$i)) {
                    $parent = [string](Get-OrchUsagePageValue $row 'parent' '')
                    if (-not [string]::IsNullOrWhiteSpace($parent)) {
                        $removedByParent[$parent] = [int]$removedByParent[$parent] + 1
                        if ([string](Get-OrchUsagePageValue $row 'state' '') -eq 'running') {
                            $removedRunningByParent[$parent] = [int]$removedRunningByParent[$parent] + 1
                        }
                    }
                    $removed++
                    continue
                }
            }
            $newRows += ,$row
        }
        Set-OrchUsagePageValue $groups[$g] 'rows' @($newRows)
    }
    if ($removed -le 0) { return 0 }
    Set-OrchUsagePageValue $Chat 'deepSeekOmitted' ([int](Get-OrchUsagePageValue $Chat 'deepSeekOmitted' 0) + $removed)
    foreach ($group in @($groups)) {
        Set-OrchUsagePageValue $group 'deepSeekOmitted' ([int](Get-OrchUsagePageValue $group 'deepSeekOmitted' 0) + $removed)
        foreach ($row in @(Get-OrchUsagePageValue $group 'rows' @())) {
            $name = [string](Get-OrchUsagePageValue $row 'name' '')
            $count = [int]$removedByParent[$name]
            if ($count -gt 0) {
                $childCount = [Math]::Max(0, [int](Get-OrchUsagePageValue $row 'childCount' 0) - $count)
                $runningCount = [Math]::Max(0, [int](Get-OrchUsagePageValue $row 'runningChildCount' 0) - [int]$removedRunningByParent[$name])
                Set-OrchUsagePageValue $row 'childCount' $childCount
                Set-OrchUsagePageValue $row 'runningChildCount' $runningCount
                Set-OrchUsagePageValue $row 'hasChildren' ($childCount -gt 0)
            }
            if ([string](Get-OrchUsagePageValue $row 'kind' '') -ne 'lab') { continue }
            if ($count -le 0) { continue }
            $title = [string](Get-OrchUsagePageValue $row 'title' $name)
            $existing = 0
            $match = [regex]::Match($title, '\s*\((\d+) older runs\)\s*(\.\.\.)?\s*$')
            if ($match.Success) {
                $existing = [int]$match.Groups[1].Value
                $title = $title.Substring(0, $match.Index).TrimEnd()
            }
            $note = ' (' + [string]($existing + $count) + ' older runs)'
            $max = $script:OrchUsagePageFallbackTextLimit
            if ($max -gt 0 -and ($title.Length + $note.Length) -gt $max) {
                $available = [Math]::Max(0, $max - $note.Length - 3)
                $title = $title.Substring(0, [Math]::Min($title.Length, $available)).TrimEnd() + '...'
            }
            Set-OrchUsagePageValue $row 'title' ($title + $note)
        }
    }
    return [int]$removed
}

# Trim the parts the old fallback already trimmed, then the DeepSeek lab rows. The final 2 MB
# throw still catches a view that is genuinely too large after all of it.
function Limit-OrchUsagePageView {
    param($View, [int] $LabRunLimit = -1)
    if ($null -eq $View) { return 0 }
    Set-OrchUsagePageValue $View 'sessions' @(@(Get-OrchUsagePageValue $View 'sessions' @()) | Select-Object -First 20)
    Set-OrchUsagePageValue $View 'runs' @(@(Get-OrchUsagePageValue $View 'runs' @()) | Select-Object -First 50)
    Set-OrchUsagePageValue $View 'bookings' @(@(Get-OrchUsagePageValue $View 'bookings' @()) | Select-Object -First 20)
    Set-OrchUsagePageValue $View 'results' @(@(Get-OrchUsagePageValue $View 'results' @()) | Select-Object -First 50)
    Set-OrchUsagePageValue $View 'processes' @(@(Get-OrchUsagePageValue $View 'processes' @()) | Select-Object -First 20)
    return (Limit-OrchUsagePageChatLabRuns -Chat (Get-OrchUsagePageValue $View 'chat' $null) -LabRunLimit $LabRunLimit)
}

function Write-OrchUsagePage {
    param([string] $Root, $Totals, $Now, [string] $Since, [string] $By)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $view = Get-OrchUsageViewData -Root $Root -Totals $Totals -Now $Now -Since $Since -By $By
    if ($null -eq $view) { Throw-Orch 4 'usage page: view data is unavailable; keeping the last good page' }
    # A null chat is a failed chat build. Reject it before Add-OrchUsageLive writes
    # live.json or this function writes index.html, so the last good page survives.
    if ($null -eq (Get-OrchUsagePageValue $view 'chat' $null)) {
        Throw-Orch 4 'usage page: chat state is unavailable; keeping the last good page'
    }
    $view = Add-OrchUsageLive -Root $Root -View $view
    # T13m: the static page embeds the last 30 messages per thread; live.json keeps only
    # the section hashes/data (no per-thread transcript dump) for the 5 s pass.
    if ($null -ne $view.chat -and (Test-Path function:Get-OrchChatThreadsSnapshot)) {
        $existingThreads = Get-OrchUsagePageValue $view.chat 'threads' $null
        try {
            $snapshot = Get-OrchChatThreadsSnapshot -Root $Root -Last 30
            if ($null -ne $existingThreads) {
                foreach ($key in @($existingThreads.Keys)) {
                    $prior = @($existingThreads[$key])
                    $later = @($snapshot[$key])
                    if ($later.Count -eq 0) { $snapshot[$key] = $prior; continue }
                    if ($prior.Count -eq 0) { continue }
                    $seen = @{}; $unique = @()
                    foreach ($m in @($prior) + @($later)) {
                        $id = [string](Get-OrchUsagePageValue $m 'id' '')
                        if (-not [string]::IsNullOrWhiteSpace($id)) {
                            if ($seen.ContainsKey($id)) { continue }
                            $seen[$id] = $true
                        }
                        $unique += ,$m
                    }
                    $snapshot[$key] = @($unique | Sort-Object -Property @{ Expression = { [string](Get-OrchUsagePageValue $_ 'utc' '') } })
                }
            }
            $view.chat['threads'] = $snapshot
        } catch { }
    }
    $template = Get-OrchUsagePageBody $view
    $clock.Stop()
    $buildMs = [string][math]::Round($clock.Elapsed.TotalMilliseconds, 0)
    $html = New-OrchUsagePageHtml -Template ($template.Replace('__BUILD_MS__', $buildMs)) -View $view
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($html)
    $fallback = $false
    if ($bytes.Length -ge 2 * 1024 * 1024) {
        # A very long history must not make the page unreadable or exceed the 2 MB cap.
        $fallback = $true
        $null = Limit-OrchUsagePageView -View $view
        # Rebuild the body so the single __DATA__ copy is the trimmed view, not the first insert.
        $html = New-OrchUsagePageDocument -View $view -BuildMs $buildMs
        $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($html)
    }
    if ($bytes.Length -ge 2 * 1024 * 1024) { Throw-Orch 4 'usage page would exceed 2 MB' }
    $usageDir = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($usageDir)) { $null = [IO.Directory]::CreateDirectory($usageDir) }
    $path = Join-Path $usageDir 'index.html'
    Write-OrchTextAtomic -Path $path -Text $html
    return [pscustomobject]@{ Path = $path; Bytes = $bytes.Length; BuildMs = [math]::Round($clock.Elapsed.TotalMilliseconds, 0); Fallback = [bool]$fallback }
}
