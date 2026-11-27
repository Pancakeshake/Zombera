# OrchHighlights.ps1 - a local model picks the important new orch results.
# Windows PowerShell 5.1 only. Reads thread messages, run outcomes and finished fleet
# jobs, asks local Ollama once with a bounded prompt, writes usage\highlights.json and
# posts each pick into the `highlights` thread with only the source item's images.
# The only network endpoint is the local Ollama seam in OrchOllama.ps1.

if (-not (Test-Path function:Read-OrchThreadMessagesTail)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:Get-OrchOllamaStatus)) { . (Join-Path $PSScriptRoot 'OrchOllama.ps1') }
if (-not (Test-Path function:Add-OrchUsageLog)) { . (Join-Path $PSScriptRoot 'OrchUsage.ps1') }
if (-not (Test-Path function:Write-OrchTextAtomic)) { . (Join-Path $PSScriptRoot 'OrchStoreWrite.ps1') }

$script:OrchHighlightsMaxItems = 30
$script:OrchHighlightsKeep = 20
$script:OrchHighlightsTextMax = 400
$script:OrchHighlightsSentenceMax = 300
$script:OrchHighlightsThread = 'highlights'
$script:OrchHighlightsImagePattern = '^[a-f0-9]{64}$'

function Get-OrchHighlightsNow {
    return [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function Get-OrchHighlightsJsonPath {
    param([string] $Root)
    return (Join-Path $Root 'usage\highlights.json')
}

function Get-OrchHighlightsCursorPath {
    param([string] $Root)
    return (Join-Path $Root 'usage\highlights-cursor.json')
}

function Read-OrchHighlightsJson {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop) }
    catch { return $null }
}

function ConvertTo-OrchHighlightsText {
    param([string] $Text, [int] $Max = 400)
    $t = [regex]::Replace([string]$Text, '[\x00-\x1f\x7f]', ' ')
    $t = ([regex]::Replace($t, '\s+', ' ')).Trim()
    if ($t.Length -gt $Max) { $t = $t.Substring(0, $Max).TrimEnd() }
    return $t
}

# Only a real staged image id from the source item survives. A placeholder, an invented
# id or a remote URL is never turned into a highlight image.
function Get-OrchHighlightsImages {
    param($Media)
    $out = @()
    foreach ($m in @($Media)) {
        if ($null -eq $m) { continue }
        if ([bool]$m.placeholder) { continue }
        $id = [string]$m.id
        if ($id -cnotmatch $script:OrchHighlightsImagePattern) { continue }
        $out += [ordered]@{
            id = $id
            mime = [string]$m.mime
            alt = (ConvertTo-OrchHighlightsText ([string]$m.alt) 200)
            caption = (ConvertTo-OrchHighlightsText ([string]$m.caption) 300)
        }
    }
    return @($out)
}

# Newest source items first. `shortcut: last 80 messages per thread per cycle; raise it
# if a cycle can add more than 80 messages to one thread.`
function Get-OrchHighlightsItems {
    param([string] $Root)
    $items = @()
    $threadsRoot = Join-Path $Root 'threads'
    if ([IO.Directory]::Exists($threadsRoot)) {
        foreach ($dir in @(Get-ChildItem -LiteralPath $threadsRoot -Directory -ErrorAction SilentlyContinue)) {
            $name = [string]$dir.Name
            if ($name -ieq $script:OrchHighlightsThread) { continue }
            if (-not [IO.File]::Exists((Join-Path $dir.FullName 'thread.jsonl'))) { continue }
            $messages = @()
            try { $messages = @(Read-OrchThreadMessagesTail -Root $Root -Name $name -Last 80) } catch { continue }
            foreach ($m in $messages) {
                $utc = [string]$m.utc
                if ($utc -notmatch '^\d{4}-\d{2}-\d{2}T') { continue }
                $images = @(Get-OrchHighlightsImages $m.media)
                $text = ConvertTo-OrchHighlightsText ([string]$m.text) $script:OrchHighlightsTextMax
                if ([string]::IsNullOrWhiteSpace($text) -and $images.Count -eq 0) { continue }
                $prompt = $text
                $captions = @()
                foreach ($img in @($images)) {
                    if (-not [string]::IsNullOrWhiteSpace([string]$img.caption)) { $captions += [string]$img.caption }
                }
                if ($captions.Count -gt 0 -and $text -match '(?i)^posted\b') {
                    # "Posted image" is a label, not a result; its caption is the result.
                    $prompt = ($captions -join ' ')
                } else {
                    foreach ($caption in @($captions)) { $prompt += ' | image: ' + $caption }
                }
                $items += [ordered]@{
                    id = 'thread:' + $name + ':' + [string]$m.id
                    utc = $utc
                    thread = $name
                    kind = ('message/' + [string]$m.route)
                    status = [string]$m.status
                    promptText = (ConvertTo-OrchHighlightsText $prompt $script:OrchHighlightsTextMax)
                    images = @($images)
                }
            }
        }
    }
    $fleetPath = Join-Path $Root 'fleet\state.json'
    if ([IO.File]::Exists($fleetPath)) {
        $fleet = $null
        try { $fleet = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($fleetPath, [Text.Encoding]::UTF8)) -ErrorAction Stop } catch { $fleet = $null }
        if ($null -ne $fleet) {
            foreach ($job in @($fleet.jobs)) {
                if ([string]$job.state -ne 'finished') { continue }
                $utc = [string]$job.finishedUtc
                if ($utc -notmatch '^\d{4}-\d{2}-\d{2}T') { continue }
                $text = 'job ' + [string]$job.id + ' finished result=' + [string]$job.result
                if (-not [string]::IsNullOrWhiteSpace([string]$job.area)) { $text += ' area=' + [string]$job.area }
                if (-not [string]::IsNullOrWhiteSpace([string]$job.firstError)) { $text += ' error=' + [string]$job.firstError }
                $items += [ordered]@{
                    id = 'fleet:' + [string]$job.id
                    utc = $utc
                    thread = 'fleet'
                    kind = 'fleet/finished'
                    status = [string]$job.result
                    promptText = (ConvertTo-OrchHighlightsText $text $script:OrchHighlightsTextMax)
                    images = @()
                }
            }
        }
    }
    return @($items)
}

function Read-OrchHighlightsCursor {
    param([string] $Root)
    $path = Get-OrchHighlightsCursorPath $Root
    if (-not [IO.File]::Exists($path)) { return $null }
    $raw = Read-OrchHighlightsJson $path
    if ($null -eq $raw) { throw 'highlights cursor is not valid JSON' }
    $seen = @()
    if ($null -ne $raw.PSObject.Properties['seen']) { $seen = @($raw.seen | ForEach-Object { [string]$_ }) }
    return [pscustomobject]@{ Utc = [string]$raw.utc; Seen = @($seen) }
}

function Get-OrchHighlightsModel {
    param([string] $Root, $Status)
    $configPath = Join-Path $Root 'usage\ollama-config.json'
    $config = Read-OrchHighlightsJson $configPath
    if ($null -ne $config -and $null -ne $config.PSObject.Properties['model'] -and
        -not [string]::IsNullOrWhiteSpace([string]$config.model)) {
        return [string]$config.model
    }
    $loaded = @($Status.loaded)
    if ($loaded.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace([string]$loaded[0].name)) {
        return [string]$loaded[0].name
    }
    $models = @($Status.models)
    if ($models.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace([string]$models[0].name)) {
        return [string]$models[0].name
    }
    return ''
}

function Write-OrchHighlightsSkip {
    param([string] $Root, [string] $Reason)
    try { Add-OrchUsageLog $Root ('highlights: ' + $Reason) } catch { }
}

function Write-OrchHighlightsText {
    param([string] $Path, [string] $Text)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    Write-OrchTextAtomic -Path $Path -Text $Text
}

# A compact JSON result. Unknown ids and invented fields are ignored; sentences are
# taken from the model, every other field from the source item.
function ConvertFrom-OrchHighlightsReply {
    param([string] $Reply, [hashtable] $ById, [hashtable] $ByKey)
    if ([string]::IsNullOrWhiteSpace($Reply)) { return $null }
    $text = $Reply.Trim()
    if ($text.StartsWith('```')) {
        $first = $text.IndexOf("`n")
        if ($first -ge 0) { $text = $text.Substring($first + 1) }
        $last = $text.LastIndexOf('```')
        if ($last -ge 0) { $text = $text.Substring(0, $last) }
        $text = $text.Trim()
    }
    $parsed = $null
    try { $parsed = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { return $null }
    $entries = @()
    if ($parsed -is [System.Array]) { $entries = @($parsed) }
    elseif ($null -ne $parsed.PSObject.Properties['highlights']) { $entries = @($parsed.highlights) }
    else { return $null }
    $picked = @()
    $seen = @{}
    foreach ($entry in $entries) {
        if ($null -eq $entry) { continue }
        $rawId = [string]$entry.id
        $item = $null
        if ($ByKey.ContainsKey($rawId)) { $item = $ByKey[$rawId] }
        elseif ($ById.ContainsKey($rawId)) { $item = $ById[$rawId] }
        if ($null -eq $item -or $seen.ContainsKey($item.id)) { continue }
        $sentence = ConvertTo-OrchHighlightsText ([string]$entry.sentence) $script:OrchHighlightsSentenceMax
        if ([string]::IsNullOrWhiteSpace($sentence)) { continue }
        $seen[$item.id] = $true
        $picked += [pscustomobject]@{ Item = $item; Sentence = $sentence }
    }
    return [pscustomobject]@{ Empty = ($entries.Count -eq 0); Picked = @($picked) }
}

function Update-OrchHighlights {
    param([string] $Root)
    $wall = [Diagnostics.Stopwatch]::StartNew()
    $result = [pscustomobject]@{ ok = $false; added = 0; posted = 0; model = ''; modelMs = 0; wallMs = 0; error = '' }
    try {
        if ([string]::IsNullOrWhiteSpace($Root)) { throw 'highlights: -Root is required' }
        $cursor = Read-OrchHighlightsCursor $Root
        $items = @(Get-OrchHighlightsItems $Root | Sort-Object -Property @{ Expression = { [string]$_.utc } } -Descending)
        $cursorUtc = ''
        $seen = @{}
        if ($null -ne $cursor) {
            $cursorUtc = [string]$cursor.Utc
            foreach ($id in @($cursor.Seen)) { if (-not [string]::IsNullOrWhiteSpace($id)) { $seen[$id] = $true } }
        }
        $fresh = @($items)
        if ($null -ne $cursor) {
            $fresh = @($items | Where-Object {
                [string]$_.utc -ge $cursorUtc -and -not $seen.ContainsKey([string]$_.id)
            })
        }
        if ($fresh.Count -eq 0) {
            $result.ok = $true
            $wall.Stop(); $result.wallMs = [int]$wall.ElapsedMilliseconds
            return $result
        }
        # First run seeds from the newest items; later runs take the oldest unread items
        # so the cursor advances without leaving a gap behind it.
        if ($null -eq $cursor) { $batch = @($fresh | Select-Object -First $script:OrchHighlightsMaxItems) }
        else { $batch = @($fresh | Select-Object -Last $script:OrchHighlightsMaxItems) }
        $batch = @($batch | Sort-Object -Property @{ Expression = { [string]$_.utc } })
        if ($batch.Count -eq 0) {
            $result.ok = $true
            $wall.Stop(); $result.wallMs = [int]$wall.ElapsedMilliseconds
            return $result
        }

        $status = Get-OrchOllamaStatus -Root $Root
        if ($null -eq $status -or -not [bool]$status.ok) {
            Write-OrchHighlightsSkip $Root ('ollama unavailable ' + [string]$status.error)
            $wall.Stop(); $result.wallMs = [int]$wall.ElapsedMilliseconds; $result.error = 'ollama unavailable'
            return $result
        }
        $model = Get-OrchHighlightsModel $Root $status
        $result.model = $model
        if ([string]::IsNullOrWhiteSpace($model)) {
            Write-OrchHighlightsSkip $Root 'no local model in ollama-config.json or /api/tags'
            $wall.Stop(); $result.wallMs = [int]$wall.ElapsedMilliseconds; $result.error = 'no model'
            return $result
        }

        $byId = @{}; $byKey = @{}
        $lines = @()
        for ($i = 0; $i -lt $batch.Count; $i++) {
            $key = 'h' + [string]($i + 1)
            $item = $batch[$i]
            $byKey[$key] = $item
            $byId[[string]$item.id] = $item
            $line = $key + ' | thread=' + [string]$item.thread + ' | time=' + [string]$item.utc + ' | kind=' + [string]$item.kind
            if (@($item.images).Count -gt 0) { $line += ' | images=' + [string]@($item.images).Count }
            $lines += $line + "`n" + [string]$item.promptText
        }
        $system = 'You pick the 3 most important results from orch chat logs for a busy developer. ' +
            'Reply with JSON only, one object: {"highlights":[{"id":"h1","sentence":"one plain sentence"}]}. ' +
            'Pick the 3 most important items (or all of them when fewer exist). Include only a real result, ' +
            'decision, failure or delivered artifact; skip routine queue, booking and hold chatter. Every ' +
            'entry MUST have both "id" and a plain one-sentence "sentence" of at most 25 words. For an image ' +
            'item, use its caption as the sentence. Copy ids exactly from the list. Never invent an id, ' +
            'image or result.'
        $user = 'Items:' + "`n" + ($lines -join "`n")
        $modelWatch = [Diagnostics.Stopwatch]::StartNew()
        $chat = Invoke-OrchOllamaChat -Model $model -Root $Root -Format 'json' -TimeoutSec 180 `
            -Options ([ordered]@{ temperature = 0.1; num_predict = 2048 }) `
            -Messages @(
                @{ role = 'system'; content = $system },
                @{ role = 'user'; content = $user }
            )
        $modelWatch.Stop()
        $result.modelMs = [int]$modelWatch.ElapsedMilliseconds
        if ($null -eq $chat -or -not [bool]$chat.ok) {
            Write-OrchHighlightsSkip $Root ('ollama chat failed ' + [string]$chat.error)
            $wall.Stop(); $result.wallMs = [int]$wall.ElapsedMilliseconds; $result.error = 'ollama chat failed'
            return $result
        }
        $answer = ConvertFrom-OrchHighlightsReply -Reply ([string]$chat.reply) -ById $byId -ByKey $byKey
        if ($null -eq $answer) {
            Write-OrchHighlightsSkip $Root 'ollama answer was not usable JSON'
            $wall.Stop(); $result.wallMs = [int]$wall.ElapsedMilliseconds; $result.error = 'bad answer'
            return $result
        }
        if (-not [bool]$answer.Empty -and @($answer.Picked).Count -eq 0) {
            Write-OrchHighlightsSkip $Root 'ollama answer matched no source item'
            $wall.Stop(); $result.wallMs = [int]$wall.ElapsedMilliseconds; $result.error = 'bad answer'
            return $result
        }

        $new = @()
        foreach ($pick in @($answer.Picked)) {
            $item = $pick.Item
            $new += [ordered]@{
                id = [string]$item.id
                utc = [string]$item.utc
                thread = [string]$item.thread
                sentence = [string]$pick.Sentence
                images = @($item.images)
            }
        }
        foreach ($h in @($new)) {
            $extra = [ordered]@{ kind = 'highlight'; sourceThread = [string]$h.thread }
            $media = @()
            foreach ($img in @($h.images)) {
                $media += [ordered]@{
                    id = [string]$img.id; kind = 'image'; placeholder = $false; reason = ''
                    mime = [string]$img.mime; bytes = 0; alt = [string]$img.alt
                    caption = [string]$img.caption; source = 'highlight'; sourceKind = 'assistant-artifact'
                }
            }
            if ($media.Count -gt 0) { $extra['media'] = @($media) }
            $post = Add-OrchThreadMessage -Root $Root -Name $script:OrchHighlightsThread -From 'system' `
                -Route 'none' -Status 'done' -SourceId ('highlight:' + [string]$h.id) -Text ([string]$h.sentence) -Extra $extra
            if ([bool]$post.Added) { $result.posted = [int]$result.posted + 1 }
        }

        $current = Read-OrchHighlightsJson (Get-OrchHighlightsJsonPath $Root)
        $merged = [ordered]@{}
        if ($null -ne $current -and $null -ne $current.PSObject.Properties['highlights']) {
            foreach ($old in @($current.highlights)) {
                if ($null -eq $old -or [string]::IsNullOrWhiteSpace([string]$old.id)) { continue }
                $merged[[string]$old.id] = $old
            }
        }
        foreach ($h in @($new)) { $merged[[string]$h.id] = $h }
        $keep = @($merged.Values | Sort-Object -Property @{ Expression = { [string]$_.utc } } -Descending |
            Select-Object -First $script:OrchHighlightsKeep)
        $text = (ConvertTo-Json -InputObject ([ordered]@{ updatedUtc = (Get-OrchHighlightsNow); highlights = @($keep) }) -Depth 10) + "`n"
        Write-OrchHighlightsText -Path (Get-OrchHighlightsJsonPath $Root) -Text $text

        $seenOut = @($seen.Keys)
        foreach ($item in @($batch)) { $seenOut += [string]$item.id }
        $seenOut = @($seenOut | Select-Object -Unique | Select-Object -Last 200)
        $cursorText = (ConvertTo-Json -InputObject ([ordered]@{
            utc = [string]$batch[$batch.Count - 1].utc; seen = @($seenOut)
        }) -Depth 4) + "`n"
        Write-OrchHighlightsText -Path (Get-OrchHighlightsCursorPath $Root) -Text $cursorText

        $result.ok = $true
        $result.added = @($new).Count
        $wall.Stop(); $result.wallMs = [int]$wall.ElapsedMilliseconds
        return $result
    } catch {
        Write-OrchHighlightsSkip $Root ('update failed: ' + $_.Exception.Message)
        $wall.Stop(); $result.wallMs = [int]$wall.ElapsedMilliseconds; $result.error = $_.Exception.Message
        return $result
    }
}

# The page poll reads only these public fields. Anything else in the file stays private.
function Get-OrchHighlightsPayload {
    param([string] $Root)
    $raw = Read-OrchHighlightsJson (Get-OrchHighlightsJsonPath $Root)
    $list = @()
    if ($null -ne $raw -and $null -ne $raw.PSObject.Properties['highlights']) { $list = @($raw.highlights) }
    $safe = @()
    foreach ($h in $list) {
        if ($null -eq $h) { continue }
        $sentence = ConvertTo-OrchHighlightsText ([string]$h.sentence) $script:OrchHighlightsSentenceMax
        if ([string]::IsNullOrWhiteSpace($sentence)) { continue }
        $images = @()
        foreach ($img in @($h.images)) {
            $id = [string]$img.id
            if ($id -cnotmatch $script:OrchHighlightsImagePattern) { continue }
            $images += [ordered]@{ id = $id; alt = (ConvertTo-OrchHighlightsText ([string]$img.alt) 200) }
        }
        $safe += [ordered]@{
            id = [string]$h.id; utc = [string]$h.utc; thread = [string]$h.thread
            sentence = $sentence; images = @($images)
        }
    }
    return [ordered]@{
        ok = $true; generatedUtc = (Get-OrchHighlightsNow)
        highlights = @($safe); count = @($safe).Count
    }
}
