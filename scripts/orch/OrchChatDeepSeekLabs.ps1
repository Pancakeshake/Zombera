# OrchChatDeepSeekLabs.ps1 - one read-only DeepSeek row per lab, with its runs as children.
# Windows PowerShell 5.1 only. Never launches, writes a run or calls a provider.
if (-not (Test-Path function:Get-OrchChatDeepSeekLabData)) {
    . (Join-Path $PSScriptRoot 'OrchChatDeepSeekLabsCache.ps1')
}
if (-not (Test-Path function:Limit-OrchChatDeepSeekLabText)) {
    . (Join-Path $PSScriptRoot 'OrchChatDeepSeekLabsText.ps1')
}
if (-not (Test-Path function:Select-OrchChatDeepSeekLabGroups)) {
    . (Join-Path $PSScriptRoot 'OrchChatDeepSeekLabBound.ps1')
}
# T22c r2: the page embeds at most this many lab runs (0 = unbounded, newest first) and
# caps every embedded lab text field at this length with an ellipsis.
$script:OrchChatDeepSeekLabRunLimit = 60
$script:OrchChatDeepSeekLabTextLimit = 160

function Get-OrchChatDeepSeekLabValue {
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

function Get-OrchChatDeepSeekLabSlug {
    param([string] $Text)
    return [regex]::Replace(([string]$Text).ToLowerInvariant(), '[^a-z0-9]+', '-').Trim('-')
}

function Get-OrchChatDeepSeekLabDate {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    try {
        return ([DateTime]::Parse($Text, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind)).ToUniversalTime()
    } catch { return $null }
}

function New-OrchChatDeepSeekChatIndex {
    param($Rows)
    $byKey = @{}
    $nameByKey = @{}
    $ambiguous = @{}
    $slugMap = @{}
    $tokenMap = @{}
    $tokenAmbiguous = @{}
    $textKeys = @()
    foreach ($row in @($Rows)) {
        if ($null -eq $row) { continue }
        $rowName = [string](Get-OrchChatDeepSeekLabValue $row 'name' '')
        if ([string]::IsNullOrWhiteSpace($rowName)) { continue }
        foreach ($field in @('name', 'title', 'sessionId', 'cliSessionId', 'address')) {
            $value = [string](Get-OrchChatDeepSeekLabValue $row $field '')
            if ([string]::IsNullOrWhiteSpace($value)) { continue }
            $key = $value.ToLowerInvariant()
            if ($byKey.ContainsKey($key) -and [string]$byKey[$key] -ine $rowName) { $ambiguous[$key] = $true }
            if (-not $byKey.ContainsKey($key)) { $byKey[$key] = $rowName; $nameByKey[$key] = $rowName }
            if ($value.Length -ge 4) { $textKeys += $value }
        }
        foreach ($field in @('name', 'title')) {
            $value = [string](Get-OrchChatDeepSeekLabValue $row $field '')
            $slug = Get-OrchChatDeepSeekLabSlug $value
            if ([string]::IsNullOrWhiteSpace($slug)) { continue }
            if ($slugMap.ContainsKey($slug) -and [string]$slugMap[$slug] -ine $rowName) { $ambiguous['slug:' + $slug] = $true }
            if (-not $slugMap.ContainsKey($slug)) { $slugMap[$slug] = $rowName }
            $tokens = @($slug -split '-')
            for ($n = 1; $n -le 4 -and $n -le $tokens.Count; $n++) {
                for ($start = 0; $start -le ($tokens.Count - $n); $start++) {
                    $phrase = (@($tokens[$start..($start + $n - 1)]) -join '-')
                    if ($phrase.Length -lt 3) { continue }
                    if ($tokenMap.ContainsKey($phrase) -and [string]$tokenMap[$phrase] -ine $rowName) { $tokenAmbiguous[$phrase] = $true }
                    if (-not $tokenMap.ContainsKey($phrase)) { $tokenMap[$phrase] = $rowName }
                }
            }
        }
    }
    foreach ($key in @($ambiguous.Keys)) {
        if ($byKey.ContainsKey($key)) { $byKey.Remove($key) }
        if ($key.StartsWith('slug:', [StringComparison]::Ordinal)) {
            $slug = $key.Substring(5)
            if ($slugMap.ContainsKey($slug)) { $slugMap.Remove($slug) }
        }
    }
    foreach ($key in @($tokenAmbiguous.Keys)) { if ($tokenMap.ContainsKey($key)) { $tokenMap.Remove($key) } }
    $pattern = ''
    $textMap = @{}
    $regexObject = $null
    if ($textKeys.Count -gt 0) {
        $unique = @($textKeys | Sort-Object -Property @{ Expression = { $_.Length }; Descending = $true } -Unique)
        $escaped = @($unique | ForEach-Object { [regex]::Escape($_) })
        $pattern = '(?i)(' + ($escaped -join '|') + ')'
        foreach ($value in @($unique)) {
            $key = $value.ToLowerInvariant()
            if ($byKey.ContainsKey($key)) { $textMap[$key] = [string]$byKey[$key] }
        }
        try { $regexObject = [regex]::new($pattern, [Text.RegularExpressions.RegexOptions]::IgnoreCase) } catch { $regexObject = $null }
    }
    return [pscustomobject]@{
        Rows = @($Rows); ByKey = $byKey; SlugMap = $slugMap; TokenMap = $tokenMap
        TextRegex = $pattern; TextRegexObject = $regexObject; TextMap = $textMap
    }
}

function Find-OrchChatDeepSeekIndexedParent {
    param($Index, $Value, [switch] $AllowToken)
    if ($null -eq $Index -or [string]::IsNullOrWhiteSpace([string]$Value)) { return '' }
    $text = ([string]$Value).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { return '' }
    $key = $text.ToLowerInvariant()
    if ($Index.ByKey.ContainsKey($key)) { return [string]$Index.ByKey[$key] }
    if (-not $AllowToken) { return '' }
    $slug = Get-OrchChatDeepSeekLabSlug $text
    if ([string]::IsNullOrWhiteSpace($slug) -or $slug.Length -lt 3) { return '' }
    if ($Index.SlugMap.ContainsKey($slug)) { return [string]$Index.SlugMap[$slug] }
    if ($null -ne $Index.TokenMap -and $Index.TokenMap.ContainsKey($slug)) { return [string]$Index.TokenMap[$slug] }
    foreach ($suffix in @('-lab', '-research', '-tests', '-test')) {
        if (-not $slug.EndsWith($suffix, [StringComparison]::Ordinal)) { continue }
        $base = $slug.Substring(0, $slug.Length - $suffix.Length).TrimEnd('-')
        if ([string]::IsNullOrWhiteSpace($base) -or $base.Length -lt 3) { continue }
        if ($Index.SlugMap.ContainsKey($base)) { return [string]$Index.SlugMap[$base] }
        if ($null -ne $Index.TokenMap -and $Index.TokenMap.ContainsKey($base)) { return [string]$Index.TokenMap[$base] }
    }
    return ''
}

function Find-OrchChatDeepSeekIndexedTextParent {
    param($Index, [string] $Text)
    if ($null -eq $Index -or [string]::IsNullOrWhiteSpace([string]$Index.TextRegex) -or [string]::IsNullOrWhiteSpace($Text)) { return '' }
    try {
        if ($null -ne $Index.TextRegexObject) { $match = $Index.TextRegexObject.Match($Text) }
        else { $match = [regex]::Match($Text, [string]$Index.TextRegex) }
        if (-not $match.Success) { return '' }
        $key = $match.Value.ToLowerInvariant()
        if ($Index.TextMap.ContainsKey($key)) { return [string]$Index.TextMap[$key] }
    } catch { }
    return ''
}

function Get-OrchChatDeepSeekRunAttribution {
    param($Run, $Lab, $Index, $Attributions)
    $empty = [pscustomobject]@{ Parent = ''; Field = 'none' }
    if ($null -eq $Run) { return $empty }
    $address = [string](Get-OrchChatDeepSeekLabValue $Run 'Address' '')
    $hit = Find-OrchChatDeepSeekIndexedParent -Index $Index -Value $address -AllowToken
    if ($hit -ne '') { return [pscustomobject]@{ Parent = $hit; Field = 'address' } }
    $path = [string](Get-OrchChatDeepSeekLabValue $Run 'Path' '')
    $name = [string](Get-OrchChatDeepSeekLabValue $Run 'Name' '')
    $taskFile = Join-Path $path 'task.txt'
    foreach ($key in @($path, $name, $taskFile)) {
        if ([string]::IsNullOrWhiteSpace($key) -or $null -eq $Attributions) { continue }
        if (-not $Attributions.ContainsKey([string]$key)) { continue }
        $hit = Find-OrchChatDeepSeekIndexedParent -Index $Index -Value ([string]$Attributions[[string]$key])
        if ($hit -ne '') { return [pscustomobject]@{ Parent = $hit; Field = 'cursor' } }
    }
    $session = [string](Get-OrchChatDeepSeekLabValue $Run 'LastSession' '')
    $hit = Find-OrchChatDeepSeekIndexedParent -Index $Index -Value $session
    if ($hit -ne '') { return [pscustomobject]@{ Parent = $hit; Field = 'session' } }
    $labName = ''
    if ($null -ne $Lab) { $labName = [string](Get-OrchChatDeepSeekLabValue $Lab 'Name' '') }
    $hit = Find-OrchChatDeepSeekIndexedParent -Index $Index -Value $labName -AllowToken
    if ($hit -ne '') { return [pscustomobject]@{ Parent = $hit; Field = 'lab' } }
    $briefTitle = [string](Get-OrchChatDeepSeekLabValue $Run 'BriefTitle' '')
    $hit = Find-OrchChatDeepSeekIndexedParent -Index $Index -Value $briefTitle -AllowToken
    if ($hit -ne '') { return [pscustomobject]@{ Parent = $hit; Field = 'brief' } }
    $briefFile = [string](Get-OrchChatDeepSeekLabValue $Run 'BriefFile' '')
    if (-not [string]::IsNullOrWhiteSpace($briefFile)) {
        $briefStem = [IO.Path]::GetFileNameWithoutExtension($briefFile) -replace '^brief-', ''
        $hit = Find-OrchChatDeepSeekIndexedParent -Index $Index -Value $briefStem -AllowToken
        if ($hit -ne '') { return [pscustomobject]@{ Parent = $hit; Field = 'brief' } }
    }
    $textHit = Find-OrchChatDeepSeekIndexedTextParent -Index $Index -Text ([string](Get-OrchChatDeepSeekLabValue $Run 'TaskPeek' ''))
    if ($textHit -ne '') { return [pscustomobject]@{ Parent = $textHit; Field = 'text' } }
    return $empty
}

function New-OrchChatDeepSeekLabRow {
    param(
        [string] $Name, [string] $Title, [string] $State, [string] $LastUtc, [string] $Parent,
        [string] $Kind, [bool] $ReadOnly, [bool] $Older, [string] $Run = '', [string] $Thread = '', [string] $Carrier = 'deepseek'
    )
    return [ordered]@{
        name = $Name; title = $Title; state = $State; carrier = $Carrier; driver = $Carrier
        lastUtc = $LastUtc; status = ''; parent = $Parent; depth = 1
        spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''; sessionId = ''; cliSessionId = ''
        model = ''; isArchived = $false; isOlder = [bool]$Older; readOnly = [bool]$ReadOnly
        kind = $Kind; thread = $Thread; run = $Run; cwd = ''; pending = $false
    }
}

function Get-OrchChatDeepSeekLabRows {
    param(
        [string] $Root, $Rows = @(), [datetime] $Now = [DateTime]::UtcNow,
        [switch] $IncludeOlder, [int] $Max = 0, [switch] $NoCache,
        [int] $RunLimit = -1, [int] $TextLimit = -1, $Data = $null,
        [int] $LabDays = -1, [int] $LabLimit = -1
    )
    if ([string]::IsNullOrWhiteSpace($Root)) { return [pscustomobject]@{ rows = @(); omitted = 0; total = 0; labs = 0; stats = $null } }
    $fullRoot = [IO.Path]::GetFullPath($Root)
    if ($null -ne $Data) { $data = $Data } else { $data = Get-OrchChatDeepSeekLabData -Root $fullRoot -NoCache:$NoCache }
    $infos = @()
    foreach ($row in @($Rows)) { if ($null -ne $row) { $infos += ,$row } }
    $index = New-OrchChatDeepSeekChatIndex -Rows $infos
    $attributions = @{}
    $cursorPath = Join-Path $fullRoot 'threads\delegation-cursor.json'
    if ([IO.File]::Exists($cursorPath)) {
        try {
            $cursor = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($cursorPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
            if ($null -ne $cursor -and $null -ne $cursor.PSObject.Properties['attributions'] -and $null -ne $cursor.attributions) {
                foreach ($property in @($cursor.attributions.PSObject.Properties)) { $attributions[[string]$property.Name] = [string]$property.Value }
            }
        } catch { }
    }
    $taken = @{}
    foreach ($info in @($infos)) {
        $n = ([string](Get-OrchChatDeepSeekLabValue $info 'name' '')).ToLowerInvariant()
        if (-not [string]::IsNullOrWhiteSpace($n)) { $taken[$n] = $true }
    }
    $runLimit = $RunLimit
    if ($runLimit -lt 0) { $runLimit = $script:OrchChatDeepSeekLabRunLimit }
    $textLimit = $TextLimit
    if ($textLimit -lt 0) { $textLimit = $script:OrchChatDeepSeekLabTextLimit }
    $olderOmitted = 0
    $cutoff = $Now.ToUniversalTime().AddHours(-24)
    $runsByLab = @{}
    foreach ($run in @($data.Runs)) {
        $key = ([string]$run.Lab).ToLowerInvariant()
        if (-not $runsByLab.ContainsKey($key)) { $runsByLab[$key] = @() }
        $runsByLab[$key] += ,$run
    }
    $labGroups = @()
    $candidates = @()
    $groupIndex = 0
    foreach ($lab in @($data.Labs)) {
        $labKey = ([string]$lab.Name).ToLowerInvariant()
        $labRuns = @()
        if ($runsByLab.ContainsKey($labKey)) { $labRuns = @($runsByLab[$labKey]) }
        if ($labRuns.Count -eq 0) { continue }
        $eligible = @()
        $anyRunning = $false
        foreach ($run in @($labRuns)) {
            $ended = [bool](Get-OrchChatDeepSeekLabValue $run 'Ended' $false)
            if (-not $ended) { $anyRunning = $true }
            $date = Get-OrchChatDeepSeekLabDate ([string](Get-OrchChatDeepSeekLabValue $run 'LastUtc' ''))
            $old = $false
            if ($ended -and $null -ne $date) { $old = ($date -lt $cutoff) }
            if ($ended -and $old -and -not $IncludeOlder) { $olderOmitted++; continue }
            $eligible += ,[pscustomobject]@{ Run = $run; Old = [bool]$old; Ended = [bool]$ended; Date = $date }
        }
        if ($eligible.Count -eq 0) { continue }

        $labParent = ''
        foreach ($item in @($eligible)) {
            $address = [string](Get-OrchChatDeepSeekLabValue $item.Run 'Address' '')
            if ([string]::IsNullOrWhiteSpace($address)) { continue }
            $hit = Find-OrchChatDeepSeekIndexedParent -Index $index -Value $address -AllowToken
            if ($hit -ne '') { $labParent = $hit; break }
        }
        if ([string]::IsNullOrWhiteSpace($labParent)) {
            $tries = 0
            foreach ($item in @($eligible)) {
                if ($tries -ge 2) { break }
                $tries++
                $attribution = Get-OrchChatDeepSeekRunAttribution -Run $item.Run -Lab $lab -Index $index -Attributions $attributions
                if (-not [string]::IsNullOrWhiteSpace([string]$attribution.Parent)) { $labParent = [string]$attribution.Parent; break }
            }
        }

        $labSlug = Get-OrchChatDeepSeekLabSlug ([string]$lab.Name)
        if ([string]::IsNullOrWhiteSpace($labSlug)) { $labSlug = 'lab' }
        $labRowName = ('lab-' + $labSlug)
        if ($labRowName.Length -gt 40) { $labRowName = $labRowName.Substring(0, 40).TrimEnd('-') }
        $baseLabName = $labRowName
        $n = 1
        while ($taken.ContainsKey($labRowName.ToLowerInvariant())) { $n++; $labRowName = $baseLabName + '-' + $n }
        $taken[$labRowName.ToLowerInvariant()] = $true

        $readOnly = $true
        foreach ($info in @($infos)) {
            if ([string](Get-OrchChatDeepSeekLabValue $info 'kind' '') -ne 'thread') { continue }
            if ([string](Get-OrchChatDeepSeekLabValue $info 'name' '') -ieq $labRowName -or
                [string](Get-OrchChatDeepSeekLabValue $info 'thread' '') -ieq [string]$lab.Name) { $readOnly = $false; break }
        }

        $sorted = @($eligible | Sort-Object @{ Expression = { if ($_.Ended) { 1 } else { 0 } } },
            @{ Expression = { if ($null -eq $_.Date) { [long]0 } else { $_.Date.Ticks } }; Descending = $true },
            @{ Expression = { [string]$_.Run.Name } })
        if ($Max -gt 0 -and $sorted.Count -gt $Max) { $sorted = @($sorted[0..($Max - 1)]) }
        if ($sorted.Count -eq 0) { continue }
        $labGroups += ,([pscustomobject]@{
            Index = [int]$groupIndex; Lab = $lab; LabSlug = $labSlug; LabRowName = $labRowName; ReadOnly = $readOnly
            LabParent = $labParent; AnyRunning = [bool]$anyRunning; Sorted = @($sorted)
            EligibleCount = [int]$eligible.Count
        })
        for ($i = 0; $i -lt $sorted.Count; $i++) {
            $date = $sorted[$i].Date
            $ticks = [long]0
            if ($null -ne $date) { $ticks = $date.Ticks }
            $candidates += ,([pscustomobject]@{
                GroupIndex = $groupIndex; RunIndex = $i; Ended = [bool]$sorted[$i].Ended
                Ticks = $ticks; Name = [string]$sorted[$i].Run.Name
            })
        }
        $groupIndex++
    }

    # T22c r3: bind the lab list to recent/running labs, cap it newest-first, and collapse
    # every lab that gets no row (old by the day window or beyond the cap) into one summary.
    $bound = Select-OrchChatDeepSeekLabGroups -Groups $labGroups -Candidates $candidates -LabDays $LabDays -LabLimit $LabLimit -Now $Now
    $labGroups = @($bound.Groups)
    $candidates = @($bound.Candidates)
    $hiddenLabs = [int]$bound.HiddenLabs

    # Newest first, running before ended. Every lab's newest run is embedded first so the
    # sidebar can show the group; the remaining slots take the newest of the other runs.
    # The total stays at most max($runLimit, labs), and the rest collapse into the lab row's
    # "N older runs" text.
    $keep = @{}
    if ($runLimit -gt 0) {
        for ($g = 0; $g -lt $labGroups.Count; $g++) { $keep[([string]$g + '|0')] = $true }
        $limit = [Math]::Max([int]$runLimit, [int]$labGroups.Count)
        $takenRuns = [int]$labGroups.Count
        if ($takenRuns -lt $limit) {
            $remaining = @()
            foreach ($candidate in @($candidates)) { if ($candidate.RunIndex -ne 0) { $remaining += ,$candidate } }
            $ordered = @($remaining | Sort-Object @{ Expression = { if ($_.Ended) { 1 } else { 0 } } },
                @{ Expression = { [long]$_.Ticks }; Descending = $true },
                @{ Expression = { [string]$_.Name } })
            foreach ($candidate in @($ordered)) {
                if ($takenRuns -ge $limit) { break }
                $keep[([string]$candidate.GroupIndex + '|' + [string]$candidate.RunIndex)] = $true
                $takenRuns++
            }
        }
    } else {
        foreach ($candidate in @($candidates)) {
            $keep[([string]$candidate.GroupIndex + '|' + [string]$candidate.RunIndex)] = $true
        }
    }

    $labRows = @()
    $runRows = @()
    $total = 0
    $omitted = 0
    for ($g = 0; $g -lt $labGroups.Count; $g++) {
        $group = $labGroups[$g]
        $lab = $group.Lab
        $kept = @()
        for ($i = 0; $i -lt $group.Sorted.Count; $i++) {
            if ($keep.ContainsKey([string]$g + '|' + [string]$i)) { $kept += ,$group.Sorted[$i] }
        }
        if ($kept.Count -eq 0) { continue }
        $olderCount = [Math]::Max(0, [int]$group.EligibleCount - $kept.Count)
        $omitted += $olderCount
        $labOlder = (-not $group.AnyRunning)
        $newest = [long]0
        $lastUtc = ''
        foreach ($item in @($kept)) {
            $date = Get-OrchChatDeepSeekLabDate ([string](Get-OrchChatDeepSeekLabValue $item.Run 'LastUtc' ''))
            if ($null -ne $date -and $date.Ticks -gt $newest) { $newest = $date.Ticks; $lastUtc = [string](Get-OrchChatDeepSeekLabValue $item.Run 'LastUtc' '') }
            if (-not $item.Old) { $labOlder = $false }
        }
        $labState = 'idle'
        if ($group.AnyRunning) { $labState = 'running' }
        $labTitle = Format-OrchChatDeepSeekLabTitle $lab.Name $lab.BriefTitle $textLimit
        if ($olderCount -gt 0) { $labTitle = Add-OrchChatDeepSeekLabOlderNote -Title $labTitle -Older $olderCount -Limit $textLimit }
        $labRow = New-OrchChatDeepSeekLabRow -Name $group.LabRowName -Title $labTitle `
            -State $labState -LastUtc $lastUtc -Parent $group.LabParent -Kind 'lab' -ReadOnly $group.ReadOnly -Older $labOlder
        $labRows += ,$labRow
        $total++
        foreach ($item in @($kept)) {
            $run = $item.Run
            $runName = ('lab-' + $group.LabSlug + '-run-' + [string]$run.Name)
            if ($runName.Length -gt 40) { $runName = $runName.Substring(0, 40).TrimEnd('-') }
            $baseRunName = $runName
            $cn = 1
            while ($taken.ContainsKey($runName.ToLowerInvariant())) { $cn++; $runName = $baseRunName + '-' + $cn }
            $taken[$runName.ToLowerInvariant()] = $true
            $runState = 'idle'
            if (-not $item.Ended) { $runState = 'running' }
            $runRows += ,(New-OrchChatDeepSeekLabRow -Name $runName -Title (Format-OrchChatDeepSeekLabRunTitle $run $textLimit) `
                -State $runState -LastUtc ([string]$run.LastUtc) -Parent $group.LabRowName -Kind 'lab-run' `
                -ReadOnly $true -Older ([bool]$item.Old) -Run ([string]$run.Path) `
                -Carrier $(if ([string]$run.Provider -eq 'codex') { 'codex' } else { 'deepseek' }))
            $total++
        }
    }
    if ($hiddenLabs -gt 0) { $labRows += ,(New-OrchChatDeepSeekLabSummaryRow -Count $hiddenLabs) }

    $stats = [pscustomobject]@{
        CacheHit = [bool]$data.CacheHit; RunFoldersRead = [int]$data.RunFoldersRead; RootsRead = [int]$data.RootsRead
        CachePath = [string]$data.CachePath; Labs = @($data.Labs).Count; Runs = @($data.Runs).Count
        OlderOmitted = [int]$olderOmitted; LabsEligible = [int]$bound.EligibleLabs
        LabsKept = [int]$bound.KeptLabs; LabsOlder = [int]$hiddenLabs
        LabDays = [int]$bound.LabDays; LabLimit = [int]$bound.LabLimit
    }
    return [pscustomobject]@{ rows = @(@($labRows) + @($runRows)); omitted = [int]$omitted; total = [int]$total; labs = @($labRows).Count; stats = $stats }
}

function Get-OrchChatDeepSeekCachedBridgeRuns {
    param([string] $Root, $Data = $null)
    if ([string]::IsNullOrWhiteSpace($Root)) { return @() }
    try {
        if ($null -eq $Data) { $Data = Get-OrchChatDeepSeekLabData -Root ([IO.Path]::GetFullPath($Root)) }
        return @($Data.BridgeRuns)
    } catch { return @() }
}

function Get-OrchChatDeepSeekCopyRow {
    param($Row)
    $copy = [ordered]@{}
    if ($Row -is [System.Collections.IDictionary]) {
        foreach ($key in @($Row.Keys)) { $copy[[string]$key] = $Row[$key] }
    } else {
        foreach ($property in @($Row.PSObject.Properties)) { $copy[[string]$property.Name] = $property.Value }
    }
    return $copy
}

function Merge-OrchChatDeepSeekInfos {
    param($InputInfos, $DeepRows, [int] $Total = 0, [int] $Omitted = 0, $LabStats = $null)
    $infos = @()
    foreach ($info in @($InputInfos)) { if ($null -ne $info) { $infos += ,$info } }
    $seen = @{}
    $depths = @{}
    foreach ($info in @($infos)) {
        $name = [string](Get-OrchChatDeepSeekLabValue $info 'name' '')
        if ([string]::IsNullOrWhiteSpace($name)) { continue }
        $seen[$name.ToLowerInvariant()] = $true
        $depth = 1
        try { $depth = [int](Get-OrchChatDeepSeekLabValue $info 'depth' 1) } catch { $depth = 1 }
        if ($depth -lt 0) { $depth = 0 }
        $depths[$name.ToLowerInvariant()] = $depth
    }
    $depths['grandplan'] = 0
    $deepOut = @()
    $needSynthetic = $false
    foreach ($row in @($DeepRows)) {
        if ($null -eq $row) { continue }
        $copy = Get-OrchChatDeepSeekCopyRow $row
        $name = [string]$copy['name']
        if (-not [string]::IsNullOrWhiteSpace($name) -and $seen.ContainsKey($name.ToLowerInvariant())) { continue }
        $parent = [string]$copy['parent']
        if ([string]::IsNullOrWhiteSpace($parent)) { $parent = 'deepseek-fleet'; $needSynthetic = $true }
        $copy['parent'] = $parent
        $copy['depth'] = 1
        if (-not $copy.Contains('status')) { $copy['status'] = '' }
        $copy['waitingOn'] = ''
        $deepOut += ,$copy
        if (-not [string]::IsNullOrWhiteSpace($name)) { $seen[$name.ToLowerInvariant()] = $true }
    }
    $synthetic = $null
    if ($needSynthetic -and -not $seen.ContainsKey('deepseek-fleet')) {
        $synthetic = [ordered]@{
            name = 'deepseek-fleet'; title = 'DeepSeek fleet'; parent = 'grandplan'; depth = 1
            state = 'idle'; carrier = 'deepseek'; driver = 'deepseek'; lastUtc = ''
            spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''; sessionId = ''; cliSessionId = ''
            model = ''; isArchived = $false; isOlder = $false; readOnly = $true; synthetic = $true
            status = ''; pending = $false; cwd = ''; waitingOn = ''
        }
        $seen['deepseek-fleet'] = $true
    }
    if ($needSynthetic) { $depths['deepseek-fleet'] = 1 }
    for ($pass = 0; $pass -lt 4; $pass++) {
        foreach ($row in @($deepOut)) {
            $name = ([string]$row['name']).ToLowerInvariant()
            $parent = ([string]$row['parent']).ToLowerInvariant()
            $depth = 1
            if ($parent -eq 'grandplan') { $depth = 1 }
            elseif ($parent -eq 'deepseek-fleet') { $depth = 2 }
            elseif ($depths.ContainsKey($parent)) { $depth = [int]$depths[$parent] + 1 }
            else { $depth = 2 }
            $row['depth'] = $depth
            if (-not [string]::IsNullOrWhiteSpace($name)) { $depths[$name] = $depth }
        }
    }
    $out = @()
    foreach ($info in @($infos)) { $out += ,$info }
    if ($null -ne $synthetic) { $out += ,$synthetic }
    foreach ($row in @($deepOut)) { $out += ,$row }
    return [pscustomobject]@{ infos = @($out); omitted = [int]$Omitted; total = [int]$Total; labStats = $LabStats }
}
