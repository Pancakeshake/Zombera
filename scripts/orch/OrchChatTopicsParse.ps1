# OrchChatTopicsParse.ps1 - strict validation for one chat-topic model reply.
# Windows PowerShell 5.1 only. Pure parsing: no file, network or model calls.
function Get-OrchChatTopicParseCanonicalLabels {
    return @(
        'HUD & icons'
        'Inventory & storage'
        'Crafting, farming & trade'
        'Combat & weapons'
        'Characters, garments & UMA'
        'Animation & hands'
        'World gen, roads & terrain'
        'Buildings & base building'
        'Vehicles & riding'
        'NPCs, factions & population'
        'Wildlife'
        'VFX, sound & weather'
        'Saves, loading & performance'
        'Orchestration & tooling'
        'Other'
    )
}
function Get-OrchChatTopicParseNormalizedText {
    param([string] $Text)
    $lower = ([string]$Text).ToLowerInvariant()
    return ([regex]::Replace($lower, '[^a-z0-9]+', ' ')).Trim()
}
function Get-OrchChatTopicParseWords {
    param([string] $Text)
    $normalized = Get-OrchChatTopicParseNormalizedText $Text
    if ([string]::IsNullOrWhiteSpace($normalized)) { return @() }
    $stop = @('a', 'an', 'and', 'for', 'in', 'of', 'on', 'the', 'to', 'with')
    $words = @()
    foreach ($word in @($normalized -split ' ')) {
        if ([string]::IsNullOrWhiteSpace($word) -or $stop -contains $word) { continue }
        if ($word.Length -gt 4 -and $word.EndsWith('ies')) {
            $word = $word.Substring(0, $word.Length - 3) + 'y'
        } elseif ($word.Length -gt 3 -and $word.EndsWith('s') -and -not $word.EndsWith('ss')) {
            $word = $word.Substring(0, $word.Length - 1)
        }
        $words += $word
    }
    return @($words)
}
function Test-OrchChatTopicParseSingleObject {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $false }
    if (-not $Text.StartsWith('{') -or -not $Text.EndsWith('}')) { return $false }
    if ($Text.IndexOf('`') -ge 0) { return $false }
    $depth = 0
    $inString = $false
    $escaped = $false
    for ($i = 0; $i -lt $Text.Length; $i++) {
        $ch = [string]$Text[$i]
        if ($inString) {
            if ($escaped) { $escaped = $false }
            elseif ($ch -eq '\') { $escaped = $true }
            elseif ($ch -eq '"') { $inString = $false }
            continue
        }
        if ($ch -eq '"') { $inString = $true; continue }
        if ($ch -eq '{') { $depth++; continue }
        if ($ch -eq '}') {
            $depth--
            if ($depth -lt 0) { return $false }
            if ($depth -eq 0 -and $i -ne ($Text.Length - 1)) { return $false }
        }
    }
    if ($inString -or $depth -ne 0) { return $false }
    return $true
}
function Get-OrchChatTopicParseStems {
    param([string] $Word)
    $stems = @($Word)
    $suffixes = @('ings', 'ing', 'ions', 'ion', 'ers', 'er', 'ors', 'or', 'age', 'ed', 'es', 's', 'e')
    foreach ($suffix in $suffixes) {
        if ($Word.Length -le ($suffix.Length + 3)) { continue }
        if (-not $Word.EndsWith($suffix, [StringComparison]::Ordinal)) { continue }
        $stems += $Word.Substring(0, $Word.Length - $suffix.Length)
    }
    return @($stems)
}
function Get-OrchChatTopicParseNewLabelError {
    param([string] $Topic, [string[]] $Labels)
    if ($Topic.Length -gt 24) { return 'new topic label is longer than 24 characters' }
    if ($Topic -notmatch '^[A-Za-z]') { return 'new topic label must start with a letter' }
    if ($Topic -notmatch '^[A-Za-z0-9 &''-]+$') { return 'new topic label has invalid characters' }
    if (@($Topic -split '\s+').Count -gt 3) { return 'new topic label has more than 3 words' }
    $topicWords = @(Get-OrchChatTopicParseWords $Topic)
    if ($topicWords.Count -eq 0) { return 'new topic label is too generic' }
    $topicText = Get-OrchChatTopicParseNormalizedText $Topic
    foreach ($label in @($Labels)) {
        $seedWords = @(Get-OrchChatTopicParseWords $label)
        if ($seedWords.Count -eq 0) { continue }
        $seedText = Get-OrchChatTopicParseNormalizedText $label
        if ($topicText -eq $seedText) { return 'new topic label is too close to a seed label' }
        if ($topicText.StartsWith($seedText + ' ', [StringComparison]::Ordinal) -or
            $seedText.StartsWith($topicText + ' ', [StringComparison]::Ordinal)) {
            return 'new topic label is too close to a seed label'
        }
        if ($topicWords[0] -eq $seedWords[0]) { return 'new topic label is too close to a seed label' }
        foreach ($word in $topicWords) {
            $topicStems = @(Get-OrchChatTopicParseStems $word)
            foreach ($seedWord in $seedWords) {
                if ($word.Length -lt 4 -or $seedWord.Length -lt 4 -or $word -eq $seedWord) { continue }
                if ($seedWord.StartsWith($word, [StringComparison]::Ordinal) -or
                    $word.StartsWith($seedWord, [StringComparison]::Ordinal)) {
                    return 'new topic label is too close to a seed label'
                }
                $seedStems = @(Get-OrchChatTopicParseStems $seedWord)
                foreach ($topicStem in $topicStems) {
                    if ($topicStem.Length -lt 4) { continue }
                    if ($seedStems -contains $topicStem) { return 'new topic label is too close to a seed label' }
                }
            }
        }
        $allTopicInSeed = $true
        foreach ($word in $topicWords) {
            if ($seedWords -notcontains $word) { $allTopicInSeed = $false; break }
        }
        if ($allTopicInSeed) { return 'new topic label is too close to a seed label' }
        $allSeedInTopic = $true
        foreach ($word in $seedWords) {
            if ($topicWords -notcontains $word) { $allSeedInTopic = $false; break }
        }
        if ($allSeedInTopic) { return 'new topic label is too close to a seed label' }
    }
    return ''
}
function ConvertFrom-OrchChatTopicModelReply {
    param([string] $Reply, [string[]] $Labels = @())
    $replyText = [string]$Reply
    if ([string]::IsNullOrWhiteSpace($replyText)) {
        return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'reply is empty' }
    }
    $text = $replyText.Trim()
    if (-not (Test-OrchChatTopicParseSingleObject $text)) {
        return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'reply is not one JSON object' }
    }
    $parsed = $null
    try { $parsed = ConvertFrom-Json -InputObject $text -ErrorAction Stop }
    catch {
        return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'reply is not valid JSON' }
    }
    if ($null -eq $parsed -or $parsed -is [System.Array] -or
        $parsed -isnot [System.Management.Automation.PSCustomObject]) {
        return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'reply is not a JSON object' }
    }
    $properties = @($parsed.PSObject.Properties)
    $hasTopic = $false; $hasRelated = $false; $hasOther = $false
    foreach ($property in $properties) {
        if ($property.Name -ceq 'topic') { $hasTopic = $true }
        elseif ($property.Name -ceq 'related') { $hasRelated = $true }
        else { $hasOther = $true }
    }
    if ($properties.Count -ne 2 -or -not $hasTopic -or -not $hasRelated -or $hasOther) {
        return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'reply must have exactly topic and related' }
    }
    if ($parsed.topic -isnot [string]) {
        return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'topic must be a string' }
    }
    $rawTopic = [string]$parsed.topic
    foreach ($character in $rawTopic.ToCharArray()) {
        if ([char]::IsControl($character)) {
            return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'topic contains a control character' }
        }
    }
    $topic = $rawTopic.Trim()
    if ([string]::IsNullOrWhiteSpace($topic)) {
        return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'topic is empty' }
    }
    if ($topic.Length -gt 60) {
        return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'topic is longer than 60 characters' }
    }
    $labelList = @()
    foreach ($label in @($Labels)) {
        $value = ([string]$label).Trim()
        if ([string]::IsNullOrWhiteSpace($value)) { continue }
        $labelList += $value
    }
    if ($labelList.Count -eq 0) { $labelList = @(Get-OrchChatTopicParseCanonicalLabels) }
    $labelMap = @{}
    foreach ($label in $labelList) {
        $key = $label.ToLowerInvariant()
        if (-not $labelMap.ContainsKey($key)) { $labelMap[$key] = $label }
    }
    $key = $topic.ToLowerInvariant()
    if ($labelMap.ContainsKey($key)) {
        $topic = [string]$labelMap[$key]
    } else {
        $labelError = Get-OrchChatTopicParseNewLabelError $topic $labelList
        if (-not [string]::IsNullOrEmpty($labelError)) {
            return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = $labelError }
        }
    }
    $relatedNode = $parsed.PSObject.Properties['related'].Value
    if ($relatedNode -isnot [System.Array]) {
        return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'related must be an array' }
    }
    $rawRelated = @($relatedNode)
    if ($rawRelated.Count -gt 8) {
        return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'related has more than 8 items' }
    }
    $related = @()
    $seen = @{}
    foreach ($item in $rawRelated) {
        if ($item -isnot [string]) {
            return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'related items must be strings' }
        }
        $rawItem = [string]$item
        if ($rawItem.Contains("`n") -or $rawItem.Contains("`r")) {
            return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'related item contains a newline' }
        }
        $value = $rawItem.Trim()
        if ([string]::IsNullOrWhiteSpace($value)) {
            return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'related items must not be empty' }
        }
        if ($value.Length -gt 80) {
            return [pscustomobject]@{ ok = $false; topic = ''; related = @(); error = 'related item is longer than 80 characters' }
        }
        $dedupeKey = $value.ToLowerInvariant()
        if ($seen.ContainsKey($dedupeKey)) { continue }
        $seen[$dedupeKey] = $true
        $related += $value
    }
    return [pscustomobject]@{ ok = $true; topic = $topic; related = @($related); error = '' }
}
