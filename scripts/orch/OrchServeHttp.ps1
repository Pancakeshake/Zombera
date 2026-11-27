# OrchServeHttp.ps1 - HttpListener request validation and the tiny read-only API.
# SAFETY 2: token, Host and Origin checks live here. GET routes expose read-only page/state data.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Read-OrchChatMediaBlob)) { . (Join-Path $PSScriptRoot 'OrchChatMedia.ps1') }
if (-not (Test-Path function:Invoke-OrchChatUploadRequest)) { . (Join-Path $PSScriptRoot 'OrchChatUploads.ps1') }
if (-not (Test-Path function:Invoke-OrchPromptCleanRequest)) { . (Join-Path $PSScriptRoot 'OrchPromptRefinement.ps1') }
if (-not (Test-Path function:Get-OrchServeProgressPayload)) { . (Join-Path $PSScriptRoot 'OrchChatProgress.ps1') }
if (-not (Test-Path function:Invoke-OrchServeCliHistory)) { . (Join-Path $PSScriptRoot 'OrchServeCliHistory.ps1') }
if (-not (Test-Path function:Get-OrchHighlightsPayload)) { . (Join-Path $PSScriptRoot 'OrchHighlights.ps1') }
if (-not (Test-Path function:Invoke-OrchServeControlGet)) { . (Join-Path $PSScriptRoot 'OrchServeControlActions.ps1') }
if (-not (Test-Path function:Write-OrchServeCompressedBytes)) { . (Join-Path $PSScriptRoot 'OrchServeGzip.ps1') }

function Test-OrchServeSkipHost {
    param([string] $Root)
    # Test-only switch, honoured only for a root under the lab test-state. Outside it
    # the switch is ignored, so a stray environment variable cannot disable production.
    return ($env:ORCH_TEST_SERVE_SKIP_HOST -eq '1' -and (Test-OrchUnderTestState $Root))
}

function Test-OrchServeHost {
    param([string] $HostHeader, [int] $Port, [string] $Root)
    if (Test-OrchServeSkipHost $Root) { return $true }
    $h = ([string]$HostHeader).Trim()
    # DNS rebinding: only the loopback names for this exact port are accepted.
    return ($h -ieq "127.0.0.1:$Port" -or $h -ieq "localhost:$Port")
}

function Test-OrchServeOrigin {
    param([string] $Origin, [int] $Port)
    # HttpListener/PowerShell hands an absent header over as an empty string.
    if ([string]::IsNullOrWhiteSpace($Origin)) { return $true }
    $o = ([string]$Origin).Trim().TrimEnd('/')
    return ($o -ieq "http://127.0.0.1:$Port" -or $o -ieq "http://localhost:$Port")
}

function Test-OrchServeToken {
    param([string] $Token, [string] $Expected)
    if ([string]::IsNullOrEmpty($Token) -or [string]::IsNullOrEmpty($Expected)) { return $false }
    if ($Token.Length -ne $Expected.Length) { return $false }
    $diff = 0
    for ($i = 0; $i -lt $Token.Length; $i++) { $diff = $diff -bor ([int]$Token[$i] -bxor [int]$Expected[$i]) }
    return ($diff -eq 0)
}

function Get-OrchServeState {
    param([string] $Root, [switch] $Fresh)
    if (-not $Fresh -and (Test-Path function:Read-OrchServeStateSnapshot)) {
        if (Test-Path function:Test-OrchUnderTestState) {
            if (Test-OrchUnderTestState $Root -and $env:ORCH_TEST_SERVE_STATE_STALL_MS -match '^\d+$') {
                Start-Sleep -Milliseconds ([int]$env:ORCH_TEST_SERVE_STATE_STALL_MS)
            }
        }
        return (Read-OrchServeStateSnapshot -Root $Root)
    }
    $read = Get-OrchReadState $Root
    $inbox = @(Get-OrchDispatchInbox $Root)
    $new = @($inbox | Where-Object { [string]$_.state -eq 'new' })
    $holds = @($read.State.holds)
    $names = @($holds | ForEach-Object { [string]$_.name })
    $pausedNames = @($names | Where-Object { $_ -in @('bridge-launch', 'blender', 'commits') })
    $rows = @()
    foreach ($d in $new) {
        $rows += [ordered]@{ id = [string]$d.id; agent = [string]$d.agent; text = (Get-OrchDispatchText60 $d.text) }
    }
    $chat = $null
    $threads = $null
    $pageChat = $script:OrchUsageLastChat
    if ($null -ne $pageChat -and $null -ne $pageChat.Chat) {
        try {
            $sameRoot = ([IO.Path]::GetFullPath($Root) -eq [string]$pageChat.Root)
            if ($sameRoot -and ([DateTime]::UtcNow - [DateTime]$pageChat.At).TotalMinutes -lt 5) {
                $chat = $pageChat.Chat
                if ($chat -is [System.Collections.IDictionary]) { $chat['serverMode'] = $true }
                else { $chat | Add-Member -NotePropertyName serverMode -NotePropertyValue $true -Force }
            }
        } catch { $chat = $null }
    }
    if ($null -eq $chat) { try { $chat = Get-OrchChatState -Root $Root -ServerMode } catch { $chat = $null } }
    try { $threads = Get-OrchThreadSummary $Root } catch { $threads = $null }
    return [ordered]@{
        generatedUtc = (Get-OrchUtc); store = [string]$read.Store.Health
        holds = @($holds); paused = ($pausedNames.Count -gt 0); pausedNames = @($pausedNames)
        inboxNew = $new.Count; inbox = @($rows)
        chat = $chat; threads = $threads
    }
}

function Get-OrchServeThreadPayload {
    param([string] $Root, $Query)
    $name = [string]$Query['name']
    Assert-OrchThreadName $name | Out-Null
    $last = 100
    $raw = [string]$Query['last']
    if (-not [string]::IsNullOrWhiteSpace($raw)) {
        if (-not [int]::TryParse($raw, [ref]$last) -or $last -lt 1 -or $last -gt 500) {
            Throw-Orch 3 'thread: last must be 1..500'
        }
    }
    $messages = @(Read-OrchThreadMessagesTail -Root $Root -Name $name -Last $last)
    # grandplan is never a Codex row (Test-OrchServeCodexChatTarget says the same), so asking
    # the adapter for it scans every chat session on every poll for a row that cannot exist.
    if ($name -ne 'grandplan' -and (Test-Path function:Get-OrchCodexThreadMessages)) {
        try {
            $codex = Get-OrchCodexThreadMessages -StateRoot $Root -Name $name
            if ($null -ne $codex -and [bool]$codex.found) {
                $combined = @($codex.messages) + @($messages)
                $messages = @($combined | Sort-Object -Property @{ Expression = { [string]$_.utc } })
                if ($messages.Count -gt $last) { $messages = @($messages[($messages.Count - $last)..($messages.Count - 1)]) }
            }
        } catch { }
    }
    if (Test-Path function:Update-OrchChatMailStatuses) {
        $messages = @(Update-OrchChatMailStatuses -Root $Root -Messages $messages)
    }
    return [ordered]@{ name = $name; messages = @($messages) }
}

function Get-OrchServePageHtml {
    param([string] $Root, [string] $Token, [int] $Port)
    $path = Join-Path (Join-Path $Root 'usage') 'index.html'
    if (-not [IO.File]::Exists($path)) {
        # A missing page is honest: the background worker is preparing it. Never block
        # the request loop to build a 1.6 MB page.
        return (New-OrchServePlaceholderPage -Token $Token -Port $Port)
    }
    $html = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
    if ($html.IndexOf('window.__ORCH_CTRL__={') -lt 0) {
        # The token is written into the served page only. The file on disk stays the
        # same read-only page, so file:// keeps working with the buttons disabled.
        $cfg = '<script>window.__ORCH_CTRL__={"token":"' + $Token + '","port":' + $Port + '};</script>'
        $at = $html.IndexOf('</head>')
        if ($at -ge 0) { $html = $html.Substring(0, $at) + $cfg + $html.Substring($at) }
        else { $html = $cfg + $html }
        # Served mode: the controls are live. The on-disk page keeps them disabled.
        $html = $html.Replace('<span class="serve-note" id="serve-note">start orch serve to enable actions</span>', '')
        $html = $html.Replace('id="pause-btn" title="stops new runs; running ones finish" disabled', 'id="pause-btn" title="stops new runs; running ones finish"')
        $html = $html.Replace('id="resume-btn" title="lifts only holds set from this dashboard" disabled', 'id="resume-btn" title="lifts only holds set from this dashboard"')
        $html = $html.Replace('id="dispatch-send" title="queued for GrandPlan; nothing starts here" disabled', 'id="dispatch-send" title="queued for GrandPlan; nothing starts here"')
        # T18: the Chat Dispatch box is live in served mode before its JS runs.
        foreach ($id in @('chat-dispatch-suggest', 'chat-dispatch-send', 'chat-dispatch-pick', 'chat-dispatch-fresh')) {
            $html = $html.Replace('id="' + $id + '" disabled', 'id="' + $id + '"')
        }
        # T13c: the served page is live, so the Chat view may use /api/state, /api/thread and Send.
        $html = $html.Replace('"serverMode":false', '"serverMode":true')
        # The initial server HTML must agree with the same controller/token state as Send,
        # not leave a static Copy-command footer until client JS happens to run.
        $html = $html.Replace('data-chat-server="false"', 'data-chat-server="true"')
        $html = $html.Replace('data-chat-mode="static" id="chat-send">Copy command', 'data-chat-mode="server" id="chat-send">Send')
        $html = $html.Replace('data-chat-mode="static">Static page · Copy command copies the orch chat line', 'data-chat-mode="server">Enter sends · Shift+Enter adds a line')
        # T17b: the on-disk page is built as a static page; served mode has actions on.
        $html = $html.Replace('<span class="chat-head-status" id="chat-head-status">', '<span class="chat-head-status" id="chat-head-status" hidden>')
        $html = $html.Replace('<span class="chat-head-offline" id="chat-head-offline">actions off — orch serve not running</span>', '<span class="chat-head-offline" id="chat-head-offline" hidden></span>')
    }
    return $html
}

function Write-OrchServeBytes {
    param($Context, [int] $Code, [byte[]] $Bytes, [string] $ContentType, [string] $ETag = '')
    Write-OrchServeCompressedBytes -Context $Context -Code $Code -Bytes $Bytes -ContentType $ContentType -ETag $ETag
}

function Write-OrchServeText {
    param($Context, [int] $Code, [string] $Text, [string] $ContentType = 'text/plain; charset=utf-8', [string] $ETag = '')
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes([string]$Text)
    Write-OrchServeBytes $Context $Code $bytes $ContentType $ETag
}

function Write-OrchServeJson {
    param($Context, [int] $Code, $Object, [string] $ETag = '')
    $json = ConvertTo-Json -InputObject $Object -Depth 10 -Compress
    Write-OrchServeText $Context $Code $json 'application/json; charset=utf-8' $ETag
}

function Read-OrchServeJsonBody {
    param($Context)
    $req = $Context.Request
    if ($req.ContentLength64 -gt 65536) { Throw-Orch 3 'request body is too large' }
    $reader = $null
    try {
        $reader = New-Object IO.StreamReader($req.InputStream, [Text.Encoding]::UTF8)
        $text = $reader.ReadToEnd()
    } finally { if ($null -ne $reader) { $reader.Dispose() } }
    if ([string]::IsNullOrWhiteSpace($text)) { return $null }
    if ($text.Length -gt 65536) { Throw-Orch 3 'request body is too large' }
    try { return (ConvertFrom-Json -InputObject $text -ErrorAction Stop) } catch { return $null }
}

function Invoke-OrchServeRequest {
    param($Context, [string] $Root, [int] $Port)
    $req = $Context.Request
    $path = [string]$req.Url.AbsolutePath
    if (-not (Test-OrchServeHost -HostHeader $req.Headers['Host'] -Port $Port -Root $Root)) {
        Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden host' })
        return
    }
    if ($req.HttpMethod -eq 'GET') {
        # Only the shipped viewer files are served. Imported assets stay in browser storage.
        if ($path -cmatch '^/asset-viewer/(index\.html|viewer\.css|(?:catalog|viewer|viewport|viewport-engine)\.js)$') {
            $file = Join-Path (Join-Path $PSScriptRoot 'asset-viewer') $Matches[1]
            if (-not [IO.File]::Exists($file)) {
                Write-OrchServeJson $Context 404 ([ordered]@{ ok = $false; error = 'viewer file missing' })
                return
            }
            $etag = Get-OrchServeFileEtag -Path $file
            if (Test-OrchServeNotModified -Context $Context -ETag $etag) { return }
            $mime = switch ([IO.Path]::GetExtension($file)) {
                '.html' { 'text/html; charset=utf-8' }
                '.css' { 'text/css; charset=utf-8' }
                '.js' { 'text/javascript; charset=utf-8' }
            }
            Write-OrchServeBytes $Context 200 ([IO.File]::ReadAllBytes($file)) $mime $etag
            return
        }
        if ($path -eq '/' -or $path -eq '/index.html') {
            try {
                $etag = Get-OrchServeFileEtag -Path (Join-Path (Join-Path $Root 'usage') 'index.html') -Salt $script:OrchServeToken
                if (Test-OrchServeNotModified -Context $Context -ETag $etag) { return }
                $html = Get-OrchServePageHtml -Root $Root -Token $script:OrchServeToken -Port $Port
                Write-OrchServeText $Context 200 $html 'text/html; charset=utf-8' $etag
            } catch {
                Write-OrchServeJson $Context 500 ([ordered]@{ ok = $false; error = $_.Exception.Message })
            }
            return
        }
        # Chat images: one opaque content-hash id. No path, query or extension is read, and
        # only a staged metadata blob under the state root can match. Host is checked above;
        # an explicit foreign Origin is refused too. No token header is needed by <img>.
        $mediaMatch = [regex]::Match($path, '^/media/([a-f0-9]{64})$')
        if ($mediaMatch.Success) {
            if (-not (Test-OrchServeOrigin -Origin $req.Headers['Origin'] -Port $Port)) {
                Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden origin' })
                return
            }
            $blob = Read-OrchChatMediaBlob -Root $Root -Id $mediaMatch.Groups[1].Value
            if (-not $blob.ok) {
                Write-OrchServeJson $Context ([int]$blob.code) ([ordered]@{ ok = $false; error = [string]$blob.error })
                return
            }
            $res = $Context.Response
            $res.StatusCode = 200
            $res.ContentType = [string]$blob.mime
            $res.Headers['Cache-Control'] = 'private, max-age=31536000, immutable'
            $res.Headers['X-Content-Type-Options'] = 'nosniff'
            $res.ContentLength64 = [long]$blob.length
            if ($blob.length -gt 0) { $res.OutputStream.Write($blob.bytes, 0, $blob.bytes.Length) }
            return
        }
        if ($path -eq '/api/live') {
            # Same Host check as every GET, plus the token: live.json is page data, not
            # a public file. The page sends the token it was served with.
            if (-not (Test-OrchServeToken -Token $req.Headers['X-Orch-Token'] -Expected $script:OrchServeToken)) {
                Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden token' })
                return
            }
            try {
                $since = ''
                $m = [regex]::Match([string]$req.Url.Query, '(?:^|[?&])since=([^&]*)')
                if ($m.Success) { $since = [Uri]::UnescapeDataString($m.Groups[1].Value) }
                $codexSince = $null
                $m = [regex]::Match([string]$req.Url.Query, '(?:^|[?&])codexSince=([^&]*)')
                if ($m.Success) { $codexSince = [Uri]::UnescapeDataString($m.Groups[1].Value) }
                $includeCodex = $m.Success
                Write-OrchServeJson $Context 200 (Get-OrchServeLive -Root $Root -Since $since -CodexSince $codexSince -IncludeCodex:$includeCodex)
            } catch {
                Write-OrchServeJson $Context 500 ([ordered]@{ ok = $false; error = $_.Exception.Message })
            }
            return
        }
        if ($path -eq '/api/highlights') {
            # Small read-only poll, same token/origin gate as the other chat polls.
            if (-not (Test-OrchServeOrigin -Origin $req.Headers['Origin'] -Port $Port) -or
                -not (Test-OrchServeToken -Token $req.Headers['X-Orch-Token'] -Expected $script:OrchServeToken)) {
                Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden token or origin' }); return
            }
            try { Write-OrchServeJson $Context 200 (Get-OrchHighlightsPayload -Root $Root) }
            catch { Write-OrchServeJson $Context 500 ([ordered]@{ ok = $false; error = $_.Exception.Message }) }
            return
        }
        if ($path -eq '/api/progress') {
            # Read-only derived activity. Token and explicit Origin are required; the only
            # filesystem selection is validated `name`, never a URL path.
            if (-not (Test-OrchServeOrigin -Origin $req.Headers['Origin'] -Port $Port) -or
                -not (Test-OrchServeToken -Token $req.Headers['X-Orch-Token'] -Expected $script:OrchServeToken)) {
                Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden token or origin' }); return
            }
            $progressName = [string]$req.QueryString['name']
            $progressLast = 40
            $progressRaw = [string]$req.QueryString['last']
            try {
                if (-not [string]::IsNullOrWhiteSpace($progressRaw) -and
                    (-not [int]::TryParse($progressRaw, [ref]$progressLast) -or $progressLast -lt 1 -or $progressLast -gt 80)) {
                    Throw-Orch 3 'progress: last must be 1..80'
                }
                $payload = Get-OrchServeProgressPayload -Root $Root -Name $progressName -Last $progressLast
                Write-OrchServeJson $Context 200 $payload
            } catch {
                $msg = [string]$_.Exception.Message
                if ($msg.Length -gt 200) { $msg = $msg.Substring(0, 200) }
                $status = 500
                $ex = $_.Exception
                while ($null -ne $ex) {
                    if ($ex.Data.Contains('OrchExit') -and [int]$ex.Data['OrchExit'] -eq 3) { $status = 400; break }
                    $ex = $ex.InnerException
                }
                Write-OrchServeJson $Context $status ([ordered]@{
                    ok = $false; name = $progressName; generatedUtc = (Get-OrchUtc)
                    error = $msg; updates = @(); activeRuns = @()
                })
            }
            return
        }
        if ($path -eq '/api/cli-history') {
            $history = Invoke-OrchServeCliHistory -Request $req -Root $Root -Port $Port
            Write-OrchServeJson $Context ([int]$history.Code) $history.Body
            return
        }
        if ($path -in @('/api/chat-jobs', '/api/chat-search')) {
            if (-not (Test-OrchServeOrigin -Origin $req.Headers['Origin'] -Port $Port) -or
                -not (Test-OrchServeToken -Token $req.Headers['X-Orch-Token'] -Expected $script:OrchServeToken)) {
                Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden token or origin' }); return
            }
            $name = [string]$req.QueryString['name']
            if ([string]::IsNullOrWhiteSpace($name) -or $name -cnotmatch '^[a-z0-9][a-z0-9-]{0,39}$') {
                Write-OrchServeJson $Context 400 ([ordered]@{ ok = $false; error = 'name must be 1..40 lowercase letters, digits or hyphens' }); return
            }
            $isSearch = $path -eq '/api/chat-search'
            $last = if ($isSearch) { 40 } else { 20 }
            $lastRaw = [string]$req.QueryString['last']
            if (-not [string]::IsNullOrWhiteSpace($lastRaw) -and
                (-not [int]::TryParse($lastRaw, [ref]$last) -or $last -lt 1 -or $last -gt 50)) {
                $routeName = if ($isSearch) { 'chat-search' } else { 'chat-jobs' }
                Write-OrchServeJson $Context 400 ([ordered]@{ ok = $false; error = ($routeName + ': last must be 1..50') }); return
            }
            $query = ''
            if ($isSearch) {
                $query = [string]$req.QueryString['q']
                if ($query.Length -lt 2 -or $query.Length -gt 120 -or $query -match '[\x00-\x1F\x7F]') {
                    Write-OrchServeJson $Context 400 ([ordered]@{ ok = $false; error = 'chat-search: q must be 2..120 characters without controls' }); return
                }
            }
            try {
                if (-not (Test-Path function:Get-OrchChatJobsData) -or
                    ($isSearch -and -not (Test-Path function:Search-OrchChatData))) {
                    . (Join-Path $PSScriptRoot 'OrchChatResults.ps1')
                }
                if ($isSearch) {
                    $payload = Search-OrchChatData -Root $Root -Name $name -Query $query -Last $last
                } else {
                    $payload = Get-OrchChatJobsData -Root $Root -Name $name -Last $last
                }
                Write-OrchServeJson $Context 200 $payload
            } catch {
                $status = 500
                $ex = $_.Exception
                while ($null -ne $ex) {
                    if ($ex.Data.Contains('OrchExit') -and [int]$ex.Data['OrchExit'] -eq 3) { $status = 400; break }
                    $ex = $ex.InnerException
                }
                $errorText = if ($status -eq 400) { [string]$_.Exception.Message } else { 'chat results unavailable' }
                if ($errorText.Length -gt 180) { $errorText = $errorText.Substring(0, 180) }
                Write-OrchServeJson $Context $status ([ordered]@{ ok = $false; error = $errorText })
            }
            return
        }
        if ($path -eq '/api/prompt-clean') {
            if (-not (Test-OrchServeOrigin -Origin $req.Headers['Origin'] -Port $Port) -or
                -not (Test-OrchServeToken -Token $req.Headers['X-Orch-Token'] -Expected $script:OrchServeToken)) {
                Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden token or origin' }); return
            }
            $status = Get-OrchPromptCleanPublicStatus -Root $Root -Id ([string]$req.QueryString['id'])
            $code = 200
            if (-not $status.ok) { $code = 404 }
            Write-OrchServeJson $Context $code $status
            return
        }
        if ($path -eq '/api/state') {
            try {
                $etag = Get-OrchServeFileEtag -Path (Join-Path (Join-Path $Root 'usage') 'serve-state.json')
                if (Test-OrchServeNotModified -Context $Context -ETag $etag) { return }
                Write-OrchServeJson $Context 200 (Get-OrchServeState $Root) $etag
            } catch {
                Write-OrchServeJson $Context 500 ([ordered]@{ ok = $false; error = $_.Exception.Message })
            }
            return
        }
        if ($path -eq '/api/thread') {
            # The same Host check as /api/state; the query is never used as a path.
            try {
                Write-OrchServeJson $Context 200 (Get-OrchServeThreadPayload -Root $Root -Query $req.QueryString)
            } catch {
                Write-OrchServeJson $Context 400 ([ordered]@{ ok = $false; error = $_.Exception.Message })
            }
            return
        }
        if ($path -eq '/decisions') {
            try {
                $html = Get-OrchServeDecisionsHtml -Root $Root -Token $script:OrchServeToken -Port $Port
                Write-OrchServeText $Context 200 $html 'text/html; charset=utf-8'
            } catch {
                Write-OrchServeJson $Context 500 ([ordered]@{ ok = $false; error = $_.Exception.Message })
            }
            return
        }
        if ($path -eq '/api/decisions') {
            try {
                $read = Get-OrchReadState $Root
                $open = @($read.State.decisions | Where-Object { [string]$_.state -eq 'open' })
                Write-OrchServeJson $Context 200 ([ordered]@{ ok = $true; decisions = @($open) })
            } catch {
                Write-OrchServeJson $Context 500 ([ordered]@{ ok = $false; error = $_.Exception.Message })
            }
            return
        }
        if ($path -in @('/api/control-media', '/api/control-layout', '/api/playground-live')) {
            if (Invoke-OrchServeControlGet -Context $Context -Path $path -Root $Root -Port $Port) { return }
        }
        Write-OrchServeJson $Context 404 ([ordered]@{ ok = $false; error = 'not found' })
        return
    }
    if ($req.HttpMethod -ne 'POST') {
        $Context.Response.Headers['Allow'] = 'GET, POST'
        Write-OrchServeJson $Context 405 ([ordered]@{ ok = $false; error = 'method not allowed' })
        return
    }
    # DNS rebinding and cross-site POSTs: both must be the page's own loopback origin.
    if (-not (Test-OrchServeOrigin -Origin $req.Headers['Origin'] -Port $Port)) {
        Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden origin' })
        return
    }
    # Every POST needs the token, even one aimed at a path this server does not have.
    if (-not (Test-OrchServeToken -Token $req.Headers['X-Orch-Token'] -Expected $script:OrchServeToken)) {
        Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden token' })
        return
    }
    if ($path -eq '/api/cli-history') {
        $Context.Response.Headers['Allow'] = 'GET'
        Write-OrchServeJson $Context 405 ([ordered]@{ ok = $false; error = 'method not allowed' })
        return
    }
    if ($path -eq '/api/chat-media') {
        $upload = Invoke-OrchChatUploadRequest -Context $Context -Root $Root
        Write-OrchServeJson $Context ([int]$upload.Code) $upload.Body
        return
    }
    if ($path -eq '/api/prompt-clean') {
        $job = Invoke-OrchPromptCleanRequest -Context $Context -Root $Root
        Write-OrchServeJson $Context ([int]$job.Code) $job.Body
        return
    }
    if ($path -ne '/api/action') {
        Write-OrchServeJson $Context 404 ([ordered]@{ ok = $false; error = 'not found' })
        return
    }
    $body = $null
    try { $body = Read-OrchServeJsonBody $Context }
    catch { Write-OrchServeJson $Context 400 ([ordered]@{ ok = $false; error = $_.Exception.Message }); return }
    if ($null -eq $body -or -not (Test-OrchProp $body 'action')) {
        Write-OrchServeJson $Context 400 ([ordered]@{ ok = $false; error = 'action is required' })
        return
    }
    # SAFETY 3: only this fixed name is read. Any command/path fields in the body are
    # ignored: they are never inspected, joined, or passed to a shell.
    $action = [string]$body.action
    if ($action -notin @('pause', 'resume', 'dispatch', 'dispatch-suggest', 'dispatch-send', 'retry', 'refresh', 'decide-answer', 'chat-send', 'chat-handoff', 'chat-pause', 'chat-resume', 'chat-ask-answer', 'chat-ask-close', 'control-run-city-layout', 'control-queue-world', 'control-send-seed-digest', 'control-run-sim', 'control-send-digest')) {
        Write-OrchServeJson $Context 400 ([ordered]@{ ok = $false; error = "unknown action '$action'" })
        return
    }
    $actionLock = $null
    try {
        try { $actionLock = Enter-OrchServeActionLock -Root $Root -TimeoutMs 250 }
        catch {
            Write-OrchServeJson $Context 409 ([ordered]@{ ok = $false; error = 'action busy: refresh collector is running'; retry = $true })
            return
        }
        $reply = Invoke-OrchServeAction -Action $action -Body $body -Root $Root
        Write-OrchServeJson $Context 200 $reply
    } catch {
        $code = 1
        $httpStatus = 0
        $errorCode = ''
        $clientSendId = ''
        $ex = $_.Exception
        while ($null -ne $ex) {
            if ($ex.Data.Contains('OrchExit')) { $code = [int]$ex.Data['OrchExit']; break }
            $ex = $ex.InnerException
        }
        $status = 500
        if ($code -in @(2, 3)) { $status = 400 }
        $ex = $_.Exception
        while ($null -ne $ex) {
            if ($ex.Data.Contains('OrchHttpStatus')) { $httpStatus = [int]$ex.Data['OrchHttpStatus'] }
            if ($ex.Data.Contains('OrchErrorCode')) { $errorCode = [string]$ex.Data['OrchErrorCode'] }
            if ($ex.Data.Contains('ClientSendId')) { $clientSendId = [string]$ex.Data['ClientSendId'] }
            if ($httpStatus -gt 0 -or $ex.InnerException -eq $null) { break }
            $ex = $ex.InnerException
        }
        if ($httpStatus -eq 409 -and $errorCode -eq 'clientSendId_conflict') {
            Write-OrchServeJson $Context 409 ([ordered]@{ ok = $false; error = $errorCode; code = $errorCode; clientSendId = $clientSendId })
            return
        }
        $errorText = [string]$_.Exception.Message
        if ($errorText.Length -gt 180) { $errorText = $errorText.Substring(0, 180) }
        Write-OrchServeJson $Context $status ([ordered]@{ ok = $false; error = $errorText })
    } finally { Exit-OrchServeActionLock $actionLock }
}
