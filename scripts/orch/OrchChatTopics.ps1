# OrchChatTopics.ps1 - local topic groups for chats: store, keyword rules, one model call.
# Windows PowerShell 5.1 only. The only model call goes through Invoke-OrchOllamaChat.
if (-not (Get-Command Write-OrchTextAtomic -ErrorAction SilentlyContinue) -or
    -not (Get-Command Get-OrchUtc -ErrorAction SilentlyContinue)) {
    . (Join-Path $PSScriptRoot 'OrchStore.ps1')
}
foreach ($helperName in @('OrchChatTopicsRules.ps1', 'OrchChatTopicsPrompt.ps1', 'OrchChatTopicsParse.ps1')) {
    $helperPath = Join-Path $PSScriptRoot $helperName
    if (Test-Path -LiteralPath $helperPath) { . $helperPath }
}
$script:OrchChatTopicLabels = @(
    'HUD & icons', 'Inventory & storage', 'Crafting, farming & trade', 'Combat & weapons', 'Characters, garments & UMA'
    'Animation & hands', 'World gen, roads & terrain', 'Buildings & base building', 'Vehicles & riding', 'NPCs, factions & population'
    'Wildlife', 'VFX, sound & weather', 'Saves, loading & performance', 'Orchestration & tooling', 'Other'
)
$script:OrchChatTopicSeedMap = @{}
foreach ($label in $script:OrchChatTopicLabels) { $script:OrchChatTopicSeedMap[$label.ToLowerInvariant()] = $label }
function Get-OrchChatTopicProp {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $null }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $null
    }
    if ($null -ne $Object.PSObject.Properties[$Name]) { return $Object.PSObject.Properties[$Name].Value }
    return $null
}
function ConvertTo-OrchChatTopicSlug {
    param([string] $Label)
    $text = [regex]::Replace(([string]$Label).ToLowerInvariant(), '[^a-z0-9]+', '-').Trim('-')
    if ($text.Length -gt 50) { $text = $text.Substring(0, 50).Trim('-') }
    if ([string]::IsNullOrWhiteSpace($text)) { $text = 'other' }
    return $text
}
function Resolve-OrchChatTopicSeedLabel {
    param([string] $Label)
    $text = ([string]$Label).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { return '' }
    $key = $text.ToLowerInvariant()
    if ($script:OrchChatTopicSeedMap.ContainsKey($key)) { return [string]$script:OrchChatTopicSeedMap[$key] }
    return $text
}
function ConvertTo-OrchChatTopicKeys {
    param($Value)
    if ($null -eq $Value) { return @() }
    if ($Value -is [System.Collections.IDictionary]) { return @($Value.Keys) }
    if ($Value -is [System.Management.Automation.PSCustomObject]) { return @($Value.PSObject.Properties | ForEach-Object { $_.Name }) }
    return @()
}
function ConvertTo-OrchChatTopicTopics {
    param($Value)
    $out = @()
    foreach ($node in @($Value)) {
        if ($null -eq $node) { continue }
        $label = ([string]$node.label).Trim()
        if ([string]::IsNullOrWhiteSpace($label)) { continue }
        $id = ([string]$node.id).Trim()
        if ([string]::IsNullOrWhiteSpace($id)) { $id = ConvertTo-OrchChatTopicSlug $label }
        $chats = @()
        foreach ($chat in @($node.chats)) {
            $name = ([string]$chat).Trim()
            if ([string]::IsNullOrWhiteSpace($name) -or $chats -contains $name) { continue }
            $chats += $name
        }
        $out += [ordered]@{ id = $id; label = $label; chats = @($chats) }
    }
    return @($out)
}
function ConvertTo-OrchChatTopicAssign {
    param($Value)
    $out = [ordered]@{}
    foreach ($key in @(ConvertTo-OrchChatTopicKeys $Value)) {
        $name = [string]$key
        if ([string]::IsNullOrWhiteSpace($name)) { continue }
        $node = Get-OrchChatTopicProp $Value $key
        if ($null -eq $node) { continue }
        $topic = ([string]$node.topic).Trim()
        if ([string]::IsNullOrWhiteSpace($topic)) { continue }
        $by = ([string]$node.by).Trim().ToLowerInvariant()
        if ($by -notin @('model', 'rule', 'user')) { $by = 'rule' }
        $out[$name] = [ordered]@{
            topic = $topic; by = $by; at = [string]$node.at
            titleHash = ([string]$node.titleHash).ToLowerInvariant()
        }
    }
    return $out
}
function ConvertTo-OrchChatTopicRelated {
    param($Value)
    $out = [ordered]@{}
    foreach ($key in @(ConvertTo-OrchChatTopicKeys $Value)) {
        $name = [string]$key
        if ([string]::IsNullOrWhiteSpace($name)) { continue }
        $values = @()
        foreach ($item in @(Get-OrchChatTopicProp $Value $key)) {
            $text = ([string]$item).Trim()
            if ([string]::IsNullOrWhiteSpace($text) -or $values -contains $text) { continue }
            $values += $text
        }
        $out[$name] = @($values)
    }
    return $out
}
function Get-OrchChatTopicModelName {
    param([string] $Root)
    $model = 'qwen2.5-coder:7b'
    if (Get-Command Get-OrchInferenceRouteDefaults -ErrorAction SilentlyContinue) {
        try { $defaults = Get-OrchInferenceRouteDefaults; if (-not [string]::IsNullOrWhiteSpace([string]$defaults.local.model)) { $model = [string]$defaults.local.model } } catch { }
    }
    if (Get-Command Read-OrchInferenceRouteTable -ErrorAction SilentlyContinue) {
        try { $table = Read-OrchInferenceRouteTable $Root; if (-not [string]::IsNullOrWhiteSpace([string]$table.local.model)) { $model = [string]$table.local.model } } catch { }
    }
    return $model
}
function Get-OrchChatTopicsPath {
    param([string] $Root)
    return (Join-Path $Root 'topics\topics.json')
}
function New-OrchChatTopicsStore {
    return [ordered]@{ version = 1; topics = @(); assign = [ordered]@{}; related = [ordered]@{} }
}
function Read-OrchChatTopicsStore {
    param([string] $Root)
    $store = New-OrchChatTopicsStore
    try {
        $path = [IO.Path]::GetFullPath((Get-OrchChatTopicsPath $Root))
        if (-not [IO.File]::Exists($path)) { return $store }
        $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $raw -or $raw -is [System.Array] -or $raw -isnot [System.Management.Automation.PSCustomObject]) { return $store }
        $store.topics = @(ConvertTo-OrchChatTopicTopics $raw.topics)
        $store.assign = ConvertTo-OrchChatTopicAssign $raw.assign
        $store.related = ConvertTo-OrchChatTopicRelated $raw.related
    } catch { return (New-OrchChatTopicsStore) }
    return $store
}
function Write-OrchChatTopicsStore {
    param([string] $Root, $Store)
    $path = [IO.Path]::GetFullPath((Get-OrchChatTopicsPath $Root))
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $version = 1; $parsed = 0
    if ([int]::TryParse([string](Get-OrchChatTopicProp $Store 'version'), [ref]$parsed) -and $parsed -gt 0) { $version = $parsed }
    $out = [ordered]@{
        version = $version
        topics = @(ConvertTo-OrchChatTopicTopics (Get-OrchChatTopicProp $Store 'topics'))
        assign = (ConvertTo-OrchChatTopicAssign (Get-OrchChatTopicProp $Store 'assign'))
        related = (ConvertTo-OrchChatTopicRelated (Get-OrchChatTopicProp $Store 'related'))
    }
    $text = ((ConvertTo-Json -InputObject $out -Depth 12) + "`n")
    if (Get-Command Write-OrchTextAtomic -ErrorAction SilentlyContinue) { Write-OrchTextAtomic -Path $path -Text $text; return }
    $tmp = $path + '.tmp-' + [guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllText($tmp, $text, (New-Object Text.UTF8Encoding($false)))
    if ([IO.File]::Exists($path)) {
        $bak = $path + '.bak'
        try { if ([IO.File]::Exists($bak)) { [IO.File]::Delete($bak) } } catch { }
        [IO.File]::Replace($tmp, $path, $bak)
        try { if ([IO.File]::Exists($bak)) { [IO.File]::Delete($bak) } } catch { }
    } else { [IO.File]::Move($tmp, $path) }
}
function Get-OrchChatTopicTitleHash {
    param([string] $Title)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(([string]$Title).Trim())) } finally { $sha.Dispose() }
    return ((([BitConverter]::ToString($bytes)) -replace '-', '').ToLowerInvariant())
}
function Get-OrchChatTopicRuleLabel {
    param([string] $Title, [string] $Summary = '')
    return (Get-OrchChatTopicRuleLabelEx -Title $Title -Summary $Summary -Labels $script:OrchChatTopicLabels)
}
# Classify free user text with the same rule table as chat titles. Confidence is coarse:
# Other/empty is zero, a single matching label is high, and an ambiguous text scores low
# so a router can keep the message with the grand orchestrator instead of guessing.
function Get-OrchChatTopicTextMatch {
    param([string] $Text)
    $topic = Get-OrchChatTopicRuleLabel $Text ''
    if ([string]::IsNullOrWhiteSpace($topic) -or $topic -eq 'Other') {
        return [pscustomobject]@{ topic = 'Other'; confidence = 0.0; matchedLabels = 0 }
    }
    $hits = 0
    foreach ($candidate in @($script:OrchChatTopicLabels)) {
        if ([string]$candidate -eq 'Other') { continue }
        $probe = Get-OrchChatTopicRuleLabelEx -Title $Text -Summary '' -Labels @([string]$candidate)
        if ([string]$probe -eq [string]$candidate) { $hits++ }
    }
    $confidence = 1.0
    if ($hits -gt 1) { $confidence = 0.6 }
    return [pscustomobject]@{ topic = $topic; confidence = $confidence; matchedLabels = $hits }
}
function New-OrchChatTopicPrompt {
    param([string] $Title, [string] $Summary = '')
    return (New-OrchChatTopicPromptEx -Title $Title -Summary $Summary -Labels $script:OrchChatTopicLabels)
}
function Invoke-OrchChatTopicModel {
    param([string] $Root, [string] $Chat, [string] $Title, [string] $Summary = '', [int] $TimeoutSec = 15)
    $result = [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = '' }
    try {
        if (-not (Get-Command Invoke-OrchOllamaChat -ErrorAction SilentlyContinue)) {
            $result.error = 'ollama client unavailable'
            return $result
        }
        $prompt = New-OrchChatTopicPrompt -Title $Title -Summary $Summary
        $messages = @(
            @{ role = 'system'; content = $prompt.System }
            @{ role = 'user'; content = $prompt.User }
        )
        $response = $null
        try {
            $response = Invoke-OrchOllamaChat -Model (Get-OrchChatTopicModelName $Root) -Messages $messages -Format 'json' -TimeoutSec $TimeoutSec -Root $Root
        } catch {
            $result.error = 'topic model call failed: ' + $_.Exception.Message
            return $result
        }
        if ($null -eq $response) { $result.error = 'topic model returned no response'; return $result }
        if (-not [bool]$response.ok) {
            $result.error = [string]$response.error
            if ([string]::IsNullOrWhiteSpace($result.error)) { $result.error = 'topic model call failed' }
            return $result
        }
        $reply = [string]$response.reply
        if ([string]::IsNullOrWhiteSpace($reply)) { $result.error = 'topic model reply is empty'; return $result }
        $parsed = ConvertFrom-OrchChatTopicModelReply -Reply $reply -Labels $script:OrchChatTopicLabels
        if ($null -eq $parsed -or -not [bool]$parsed.ok) {
            $result.error = [string]$parsed.error
            if ([string]::IsNullOrWhiteSpace($result.error)) { $result.error = 'topic model reply is junk' }
            return $result
        }
        $result.ok = $true; $result.topic = [string]$parsed.topic; $result.related = @($parsed.related); $result.error = ''
    } catch {
        $result.ok = $false; $result.topic = ''; $result.related = @(); $result.error = $_.Exception.Message
    }
    return $result
}
function Get-OrchChatTopicSummaryFacts {
    param([string] $Root, [string] $Name)
    if (-not (Get-Command Read-OrchChatSummaryRecord -ErrorAction SilentlyContinue)) { return '' }
    $record = $null
    try { $record = Read-OrchChatSummaryRecord $Root $Name } catch { return '' }
    if ($null -eq $record) { return '' }
    $lines = @()
    foreach ($fact in @($record.facts)) {
        if ($null -eq $fact -or [string]::IsNullOrWhiteSpace([string]$fact.text)) { continue }
        $lines += ([string]$fact.kind + ': ' + [string]$fact.text)
    }
    if ($lines.Count -eq 0) { return '' }
    $joined = ($lines -join "`n")
    if ($joined.Length -gt 2000) { $joined = $joined.Substring(0, 2000) }
    return $joined
}
function Rebuild-OrchChatTopicGroups {
    param($Store, $Rows)
    if ($null -eq $Store) { return }
    $assign = $Store.assign
    if ($null -eq $assign) { $Store.topics = @(); return }
    $names = @(); $seen = @{}
    foreach ($row in @($Rows)) {
        if ($null -eq $row) { continue }
        $name = [string]$row.name
        if ([string]::IsNullOrWhiteSpace($name) -or $seen.ContainsKey($name)) { continue }
        $seen[$name] = $true; $names += $name
    }
    $assignKeys = @(ConvertTo-OrchChatTopicKeys $assign)
    foreach ($key in $assignKeys) {
        $name = [string]$key
        if ([string]::IsNullOrWhiteSpace($name) -or $seen.ContainsKey($name)) { continue }
        $seen[$name] = $true; $names += $name
    }
    $byLabel = [ordered]@{}
    foreach ($name in $names) {
        $node = Get-OrchChatTopicProp $assign $name
        if ($null -eq $node) { continue }
        $label = Resolve-OrchChatTopicSeedLabel ([string]$node.topic)
        if ([string]::IsNullOrWhiteSpace($label)) { continue }
        if (-not $byLabel.Contains($label)) { $byLabel[$label] = New-Object System.Collections.ArrayList }
        [void]$byLabel[$label].Add($name)
    }
    $extra = @()
    foreach ($key in $assignKeys) {
        $node = Get-OrchChatTopicProp $assign $key
        if ($null -eq $node) { continue }
        $label = Resolve-OrchChatTopicSeedLabel ([string]$node.topic)
        if ([string]::IsNullOrWhiteSpace($label) -or $script:OrchChatTopicSeedMap.ContainsKey($label.ToLowerInvariant())) { continue }
        if ($extra -notcontains $label) { $extra += $label }
    }
    $topics = @()
    foreach ($label in @($script:OrchChatTopicLabels) + $extra) {
        if (-not $byLabel.Contains($label)) { continue }
        $topics += [ordered]@{ id = (ConvertTo-OrchChatTopicSlug $label); label = $label; chats = @($byLabel[$label]) }
    }
    $Store.topics = @($topics)
}
function Update-OrchChatTopics {
    param([string] $Root, $Rows = $null, [int] $MaxModelCalls = 5, [int] $TimeoutSec = 15,
        [datetime] $Now = [DateTime]::UtcNow, [switch] $NoWrite)
    $modelCalls = 0; $modelCount = 0; $ruleCount = 0; $changed = 0; $skipped = 0
    try {
        if ($null -eq $Rows) {
            $Rows = @()
            if (Get-Command Get-OrchChatRows -ErrorAction SilentlyContinue) {
                try { $Rows = @(Get-OrchChatRows -StateRoot $Root -NoWriteCache) } catch { $Rows = @() }
            }
        } else { $Rows = @($Rows) }
        $stamp = Get-OrchUtc
        if ($PSBoundParameters.ContainsKey('Now')) {
            try { $stamp = $Now.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture) } catch { $stamp = Get-OrchUtc }
        }
        $known = @{}
        foreach ($row in $Rows) {
            if ($null -eq $row) { continue }
            $rowName = [string]$row.name
            if ([string]::IsNullOrWhiteSpace($rowName)) { continue }
            foreach ($candidate in @($rowName, [string]$row.title)) {
                if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
                $key = $candidate.Trim().ToLowerInvariant()
                if (-not $known.ContainsKey($key)) { $known[$key] = $rowName }
            }
        }
        $store = Read-OrchChatTopicsStore $Root
        foreach ($row in $Rows) {
            if ($null -eq $row) { continue }
            $name = [string]$row.name
            if ([string]::IsNullOrWhiteSpace($name)) { continue }
            $title = [string]$row.title
            if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
            $hash = Get-OrchChatTopicTitleHash $title
            $existing = $null
            if ($store.assign.Contains($name)) { $existing = $store.assign[$name] }
            if ($null -ne $existing) {
                if ([string]$existing.by -eq 'user') { $skipped++; continue }
                if ([string]$existing.titleHash -ieq $hash -and -not [string]::IsNullOrWhiteSpace([string]$existing.topic)) { $skipped++; continue }
            }
            $summary = Get-OrchChatTopicSummaryFacts $Root $name
            $topic = ''; $by = 'rule'; $related = @(); $modelError = ''
            if ($modelCalls -lt $MaxModelCalls) {
                $modelCalls++
                $reply = $null
                try { $reply = Invoke-OrchChatTopicModel -Root $Root -Chat $name -Title $title -Summary $summary -TimeoutSec $TimeoutSec }
                catch { $reply = [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = $_.Exception.Message } }
                if ($null -ne $reply -and [bool]$reply.ok -and -not [string]::IsNullOrWhiteSpace([string]$reply.topic)) {
                    $topic = [string]$reply.topic; $by = 'model'
                    foreach ($item in @($reply.related)) {
                        $key = ([string]$item).Trim().ToLowerInvariant()
                        if ([string]::IsNullOrWhiteSpace($key) -or -not $known.ContainsKey($key)) { continue }
                        $canonical = [string]$known[$key]
                        if ($canonical -ieq $name -or $related -contains $canonical) { continue }
                        if ($related.Count -lt 8) { $related += $canonical }
                    }
                    $modelCount++
                } else {
                    $modelError = [string]$reply.error
                    if ([string]::IsNullOrWhiteSpace($modelError)) { $modelError = 'topic model failed' }
                }
            }
            if ($by -ne 'model') {
                $topic = Get-OrchChatTopicRuleLabel $title $summary
                $related = @(); $ruleCount++
                if (-not [string]::IsNullOrWhiteSpace($modelError) -and (Get-Command Add-OrchUsageLog -ErrorAction SilentlyContinue)) {
                    try { Add-OrchUsageLog $Root ('chat topics: ' + $name + ': ' + $modelError) } catch { }
                }
            }
            $store.assign[$name] = [ordered]@{ topic = $topic; by = $by; at = $stamp; titleHash = $hash }
            $store.related[$name] = @($related)
            $changed++
        }
        Rebuild-OrchChatTopicGroups $store $Rows
        if (-not $NoWrite) { Write-OrchChatTopicsStore $Root $store }
        $modelName = ''
        if ($modelCalls -gt 0) { $modelName = Get-OrchChatTopicModelName $Root }
        return [pscustomobject]@{
            ok = $true; modelCalls = $modelCalls; model = $modelCount; rule = $ruleCount
            changed = $changed; skipped = $skipped; modelName = $modelName; error = ''
        }
    } catch {
        return [pscustomobject]@{
            ok = $false; modelCalls = $modelCalls; model = $modelCount; rule = $ruleCount
            changed = $changed; skipped = $skipped; modelName = ''; error = $_.Exception.Message
        }
    }
}
function Set-OrchChatTopicOverride {
    param([string] $Root, [string] $Chat, [string] $Topic)
    $chatOut = [string]$Chat; $topicOut = [string]$Topic
    try {
        $chatIn = ([string]$Chat).Trim(); $topicIn = ([string]$Topic).Trim()
        if ([string]::IsNullOrWhiteSpace($chatIn) -or [string]::IsNullOrWhiteSpace($topicIn) -or $topicIn.Length -gt 60) {
            return [pscustomobject]@{ chat = $chatOut; topic = $topicOut; by = '' }
        }
        $rows = @()
        if (Get-Command Get-OrchChatRows -ErrorAction SilentlyContinue) {
            try { $rows = @(Get-OrchChatRows -StateRoot $Root -NoWriteCache) } catch { $rows = @() }
        }
        $found = $null
        foreach ($row in $rows) {
            if ($null -eq $row) { continue }
            if ([string]$row.name -ieq $chatIn -or [string]$row.title -ieq $chatIn -or [string]$row.sessionId -ieq $chatIn) { $found = $row; break }
        }
        if ($null -ne $found) {
            $chatOut = [string]$found.name
            if ([string]::IsNullOrWhiteSpace($chatOut)) { $chatOut = $chatIn }
            $title = [string]$found.title
            if ([string]::IsNullOrWhiteSpace($title)) { $title = $chatOut }
        } else { $chatOut = $chatIn; $title = $chatIn }
        $store = Read-OrchChatTopicsStore $Root
        $store.assign[$chatOut] = [ordered]@{
            topic = $topicIn; by = 'user'; at = (Get-OrchUtc); titleHash = (Get-OrchChatTopicTitleHash $title)
        }
        Rebuild-OrchChatTopicGroups $store $rows
        Write-OrchChatTopicsStore $Root $store
        return [pscustomobject]@{ chat = $chatOut; topic = $topicIn; by = 'user' }
    } catch {
        return [pscustomobject]@{ chat = $chatOut; topic = $topicOut; by = '' }
    }
}
function Get-OrchChatTopicsReport {
    param([string] $Root)
    $store = Read-OrchChatTopicsStore $Root
    if (@($store.topics).Count -eq 0 -and $store.assign.Count -gt 0) {
        $copy = [ordered]@{ version = 1; topics = @(); assign = $store.assign; related = $store.related }
        Rebuild-OrchChatTopicGroups $copy @()
        $store = $copy
    }
    $topics = @()
    foreach ($node in @($store.topics)) {
        $chats = @($node.chats)
        if ($chats.Count -eq 0) { continue }
        $topics += [ordered]@{ id = [string]$node.id; label = [string]$node.label; chats = @($chats); count = $chats.Count }
    }
    return [pscustomobject]@{ topics = @($topics); assign = $store.assign; related = $store.related; labels = @($script:OrchChatTopicLabels) }
}
function Get-OrchChatTopicsPageMap {
    param([string] $Root, $Rows = $null, [switch] $NoWrite)
    $store = Read-OrchChatTopicsStore $Root
    $rowList = @()
    if ($null -ne $Rows) { $rowList = @($Rows) }
    $merged = [ordered]@{}
    foreach ($node in @($store.topics)) {
        $label = Resolve-OrchChatTopicSeedLabel ([string]$node.label)
        if ([string]::IsNullOrWhiteSpace($label)) { continue }
        foreach ($chat in @($node.chats)) {
            $name = [string]$chat
            if ([string]::IsNullOrWhiteSpace($name) -or $merged.Contains($name)) { continue }
            $merged[$name] = [ordered]@{ topic = $label; by = 'rule'; at = ''; titleHash = '' }
            if ($store.assign.Contains($name)) {
                $old = $store.assign[$name]
                $merged[$name].by = [string]$old.by; $merged[$name].at = [string]$old.at; $merged[$name].titleHash = [string]$old.titleHash
            }
        }
    }
    foreach ($key in @($store.assign.Keys)) {
        if (-not $merged.Contains([string]$key)) { $merged[[string]$key] = $store.assign[$key] }
    }
    foreach ($row in $rowList) {
        if ($null -eq $row) { continue }
        $name = [string]$row.name
        if ([string]::IsNullOrWhiteSpace($name) -or $merged.Contains($name)) { continue }
        $title = [string]$row.title
        if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
        $topic = ''
        if ($name -ieq 'grandplan' -or $title -ieq 'Grand Orchestrator') { $topic = 'Orchestration & tooling' }
        else { $topic = Get-OrchChatTopicRuleLabel $title '' }
        $merged[$name] = [ordered]@{ topic = $topic; by = 'rule'; at = ''; titleHash = (Get-OrchChatTopicTitleHash $title) }
    }
    $tmp = [ordered]@{ version = 1; topics = @(); assign = $merged; related = $store.related }
    Rebuild-OrchChatTopicGroups $tmp $rowList
    $topics = @()
    foreach ($node in @($tmp.topics)) {
        $chats = @($node.chats)
        if ($chats.Count -eq 0) { continue }
        $topics += [ordered]@{ id = [string]$node.id; label = [string]$node.label; chats = @($chats); count = $chats.Count }
    }
    $extras = @()
    foreach ($name in @($merged.Keys)) {
        $label = Resolve-OrchChatTopicSeedLabel ([string]$merged[$name].topic)
        if ([string]::IsNullOrWhiteSpace($label) -or $script:OrchChatTopicSeedMap.ContainsKey($label.ToLowerInvariant())) { continue }
        if ($extras -notcontains $label) { $extras += $label }
    }
    return [ordered]@{
        topics = @($topics); assign = $merged; related = $store.related
        labels = @(@($script:OrchChatTopicLabels) + $extras)
    }
}
