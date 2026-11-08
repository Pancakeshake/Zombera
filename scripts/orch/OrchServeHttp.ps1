# OrchServeHttp.ps1 - HttpListener request validation and the tiny read-only API.
# SAFETY 2: token, Host and Origin checks live here. GET serves only the page and /api/state.
# Windows PowerShell 5.1 only.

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
    param([string] $Root)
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
    return [ordered]@{
        generatedUtc = (Get-OrchUtc); store = [string]$read.Store.Health
        holds = @($holds); paused = ($pausedNames.Count -gt 0); pausedNames = @($pausedNames)
        inboxNew = $new.Count; inbox = @($rows)
    }
}

function Get-OrchServePageHtml {
    param([string] $Root, [string] $Token, [int] $Port)
    $path = Join-Path (Join-Path $Root 'usage') 'index.html'
    if (-not [IO.File]::Exists($path)) { $null = Update-OrchServePage $Root }
    if (-not [IO.File]::Exists($path)) { Throw-Orch 4 'serve: usage page is missing' }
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
    }
    return $html
}

function Write-OrchServeBytes {
    param($Context, [int] $Code, [byte[]] $Bytes, [string] $ContentType)
    $res = $Context.Response
    $res.StatusCode = $Code
    $res.ContentType = $ContentType
    $res.Headers['Cache-Control'] = 'no-store'
    $res.ContentLength64 = $Bytes.Length
    if ($Bytes.Length -gt 0) { $res.OutputStream.Write($Bytes, 0, $Bytes.Length) }
}

function Write-OrchServeText {
    param($Context, [int] $Code, [string] $Text, [string] $ContentType = 'text/plain; charset=utf-8')
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes([string]$Text)
    Write-OrchServeBytes $Context $Code $bytes $ContentType
}

function Write-OrchServeJson {
    param($Context, [int] $Code, $Object)
    $json = ConvertTo-Json -InputObject $Object -Depth 10 -Compress
    Write-OrchServeText $Context $Code $json 'application/json; charset=utf-8'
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
        # GET serves exactly two things, never a path from the URL.
        if ($path -eq '/' -or $path -eq '/index.html') {
            try {
                $html = Get-OrchServePageHtml -Root $Root -Token $script:OrchServeToken -Port $Port
                Write-OrchServeText $Context 200 $html 'text/html; charset=utf-8'
            } catch {
                Write-OrchServeJson $Context 500 ([ordered]@{ ok = $false; error = $_.Exception.Message })
            }
            return
        }
        if ($path -eq '/api/state') {
            try {
                Write-OrchServeJson $Context 200 (Get-OrchServeState $Root)
            } catch {
                Write-OrchServeJson $Context 500 ([ordered]@{ ok = $false; error = $_.Exception.Message })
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
    if ($action -notin @('pause', 'resume', 'dispatch', 'retry', 'refresh', 'decide-answer', 'chat-ask-answer')) {
        Write-OrchServeJson $Context 400 ([ordered]@{ ok = $false; error = "unknown action '$action'" })
        return
    }
    try {
        $reply = Invoke-OrchServeAction -Action $action -Body $body -Root $Root
        Write-OrchServeJson $Context 200 $reply
    } catch {
        $code = 1
        $ex = $_.Exception
        while ($null -ne $ex) {
            if ($ex.Data.Contains('OrchExit')) { $code = [int]$ex.Data['OrchExit']; break }
            $ex = $ex.InnerException
        }
        $status = 500
        if ($code -in @(2, 3)) { $status = 400 }
        Write-OrchServeJson $Context $status ([ordered]@{ ok = $false; error = $_.Exception.Message })
    }
}
