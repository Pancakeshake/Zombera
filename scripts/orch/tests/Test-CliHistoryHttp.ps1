# Test-CliHistoryHttp.ps1 - authenticated bounded CLI history route; test-state only.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$lab = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = Join-Path $lab 'test-state'
$root = Join-Path $testBase ('cli-history-http-' + [guid]::NewGuid().ToString('N'))
$missingRoot = Join-Path $testBase ('cli-history-http-missing-' + [guid]::NewGuid().ToString('N'))
$badRoot = Join-Path $testBase ('cli-history-http-bad-' + [guid]::NewGuid().ToString('N'))
$cacheBadRoot = Join-Path $testBase ('cli-history-http-cache-bad-' + [guid]::NewGuid().ToString('N'))
$bigRoot = Join-Path $testBase ('cli-history-http-big-' + [guid]::NewGuid().ToString('N'))
foreach ($dir in @($root, $missingRoot, $badRoot, $cacheBadRoot, $bigRoot)) { $null = New-Item -ItemType Directory -Path (Join-Path $dir 'usage') -Force }
$historyPath = Join-Path $root 'usage\cli.json'
$records = @(
    [ordered]@{ source='orch'; sourceId='fixture-a'; file='private-file'; tool='git'; command='git diff -- C:\private\secret.cs --token abcdef0123456789'; startUtc='2026-11-07T09:00:00Z'; durationMs=120; exit=0; seenUtc='2026-11-07T09:00:01Z' },
    [ordered]@{ source='deepseek'; sourceId='fixture-b'; file='private-other'; tool='unity'; command='unity command eval "private text"'; startUtc='2026-11-07T08:00:00Z'; durationMs=$null; exit=$null; seenUtc='2026-11-07T08:00:02Z' }
)
$utf8 = New-Object Text.UTF8Encoding($false)
[IO.File]::WriteAllText($historyPath, (ConvertTo-Json -InputObject ([ordered]@{ version=1; records=$records }) -Depth 8 -Compress), $utf8)
[IO.File]::WriteAllText((Join-Path $badRoot 'usage\cli.json'), '{bad json', $utf8)
[IO.File]::WriteAllText((Join-Path $cacheBadRoot 'usage\cli-history-cache.json'), '{bad cache', $utf8)
$script:passes = 0; $script:failures = 0; $script:actionCalls = 0; $script:providerCalls = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name $Detail" }
}
function New-CliHttpContext([string] $Url, [string] $Method='GET', [string] $Token='cli-http-token',
    [string] $Origin='http://127.0.0.1:12345', [string] $HostHeader='127.0.0.1:12345') {
    Add-Type -AssemblyName System.Web -ErrorAction SilentlyContinue
    $uri = [uri]('http://127.0.0.1:12345' + $Url)
    $request = [pscustomobject]@{ HttpMethod=$Method; Headers=@{Host=$HostHeader;Origin=$Origin;'X-Orch-Token'=$Token}; Url=$uri; QueryString=[System.Web.HttpUtility]::ParseQueryString($uri.Query) }
    $output = New-Object IO.MemoryStream
    $response = [pscustomobject]@{ Headers=@{}; OutputStream=$output; StatusCode=0; ContentType=''; ContentLength64=[long]0 }
    return [pscustomobject]@{ Request=$request; Response=$response; Output=$output }
}
. (Join-Path $lab 'scripts\orch\OrchServeHttp.ps1')
. (Join-Path $lab 'scripts\orch\OrchServeSnapshot.ps1')
. (Join-Path $lab 'scripts\orch\OrchServeActions.ps1')
$script:OrchServeToken = 'cli-http-token'
function Start-OrchThreadGrandPlanTurn { $script:providerCalls++; throw 'must not launch' }
function Invoke-OrchServeAction { $script:actionCalls++; throw 'must not act' }
function Call-CliHttp([string] $Root, [string] $Url, [string] $Method='GET', [string] $Token='cli-http-token',
    [string] $Origin='http://127.0.0.1:12345', [string] $HostHeader='127.0.0.1:12345') {
    $ctx = New-CliHttpContext $Url $Method $Token $Origin $HostHeader
    Invoke-OrchServeRequest -Context $ctx -Root $Root -Port 12345
    $body = $null
    try { $body = ConvertFrom-Json ((New-Object Text.UTF8Encoding($false)).GetString($ctx.Output.ToArray())) } catch { }
    return [pscustomobject]@{ Code=[int]$ctx.Response.StatusCode; Body=$body; Headers=$ctx.Response.Headers }
}
function Get-CliStateStamp([string] $Root) {
    return (@(Get-ChildItem -LiteralPath $Root -File -Recurse -Force | ForEach-Object { $_.FullName + '|' + $_.Length + '|' + $_.LastWriteTimeUtc.Ticks } | Sort-Object) -join "`n")
}
$missClock = [Diagnostics.Stopwatch]::StartNew()
$cacheMiss = Call-CliHttp $root '/api/cli-history'
$missClock.Stop()
Check 'cache miss is honest and returns quickly without deriving the 3.8 MiB source in GET' ($cacheMiss.Code -eq 503 -and -not $cacheMiss.Body.ok -and $missClock.ElapsedMilliseconds -lt 1000) "status=$($cacheMiss.Code) ms=$($missClock.ElapsedMilliseconds)"
$prepared = Update-OrchCliHistorySnapshot -Root $root
$cacheText = [IO.File]::ReadAllText((Join-Path $root 'usage\cli-history-cache.json'), [Text.Encoding]::UTF8)
Check 'background preparation writes only sanitized projected rows' ($prepared.ok -and $prepared.rows -eq 2 -and -not $cacheText.Contains('secret.cs') -and -not $cacheText.Contains('abcdef0123456789') -and -not $cacheText.Contains('private-file')) "notice=$($prepared.notice)"
$before = Get-CliStateStamp $root
$valid = Call-CliHttp $root '/api/cli-history?offset=0&limit=1'
Check 'authenticated route returns bounded cached rows and complete pagination contract' ($valid.Code -eq 200 -and $valid.Body.ok -and @($valid.Body.rows).Count -eq 1 -and $valid.Body.total -eq 2 -and $valid.Body.nextOffset -eq 1 -and $valid.Body.isStale -eq $false -and $null -ne $valid.Body.frequent -and $valid.Body.scope -and $valid.Body.notice) "status=$($valid.Code)"
Check 'cached UTC stamps remain ISO UTC text after JSON round-trip' ($valid.Body.rows[0].startUtc -match '^2026-11-07T09:00:00(\.0+)?Z$' -and $valid.Body.rows[0].seenUtc -match '^2026-11-07T09:00:01(\.0+)?Z$') "start=$($valid.Body.rows[0].startUtc) seen=$($valid.Body.rows[0].seenUtc)"
$filtered = Call-CliHttp $root '/api/cli-history?offset=0&limit=50&q=diff&tool=GIT'
$serialized = ConvertTo-Json -InputObject $filtered.Body -Depth 10 -Compress
Check 'filters are bounded and command payload omits private args, paths and IDs' ($filtered.Code -eq 200 -and $filtered.Body.total -eq 1 -and $filtered.Body.rows[0].command -eq 'git diff' -and -not $serialized.Contains('secret.cs') -and -not $serialized.Contains('abcdef0123456789') -and -not $serialized.Contains('private-file')) "status=$($filtered.Code) body=$serialized"
$missing = Call-CliHttp $missingRoot '/api/cli-history'
$missingBuild = Update-OrchCliHistorySnapshot -Root $missingRoot
$missing = Call-CliHttp $missingRoot '/api/cli-history'
Check 'background refresh snapshots an absent store as honest empty retained history' ($missingBuild.ok -and $missing.Code -eq 200 -and $missing.Body.ok -and $missing.Body.total -eq 0 -and $missing.Body.notice -match 'No retained CLI history') "status=$($missing.Code) notice=$($missing.Body.notice)"
$badBuild = Update-OrchCliHistorySnapshot -Root $badRoot
$badStore = Call-CliHttp $badRoot '/api/cli-history'
Check 'malformed source keeps history unavailable without leaking its path' (-not $badBuild.ok -and $badStore.Code -eq 503 -and -not $badStore.Body.ok -and $badStore.Body.notice -notmatch [regex]::Escape($badRoot) -and $badStore.Body.notice -match 'snapshot is not ready') "status=$($badStore.Code) notice=$($badStore.Body.notice)"
$cacheMalformed = Call-CliHttp $cacheBadRoot '/api/cli-history'
Check 'malformed cache fails closed with a safe readiness notice' ($cacheMalformed.Code -eq 503 -and -not $cacheMalformed.Body.ok -and $cacheMalformed.Body.notice -notmatch [regex]::Escape($cacheBadRoot)) "status=$($cacheMalformed.Code)"
$longCache = [ordered]@{ version=1; sourceExists=$true; sourceLength=1; sourceTicks=1; rows=@([ordered]@{ id=('a' * 24); source='orch'; tool='git'; command=('git ' + ('x' * 79)); startUtc=''; endUtc=''; seenUtc=''; durationMs=$null; timed=$false; exit=$null; status='finished'; count=1 }); frequent=@() }
[IO.File]::WriteAllText((Join-Path $cacheBadRoot 'usage\cli-history-cache.json'), (ConvertTo-Json -InputObject $longCache -Depth 8 -Compress), $utf8)
$longCommandCache = Call-CliHttp $cacheBadRoot '/api/cli-history'
Check 'cache rejects overlong projected command labels' ($longCommandCache.Code -eq 503 -and -not $longCommandCache.Body.ok) "status=$($longCommandCache.Code)"
$goodCacheText = [IO.File]::ReadAllText((Join-Path $root 'usage\cli-history-cache.json'), [Text.Encoding]::UTF8)
[IO.File]::WriteAllText($historyPath, '{partial', $utf8)
$partialBuild = Update-OrchCliHistorySnapshot -Root $root
$preservedCacheText = [IO.File]::ReadAllText((Join-Path $root 'usage\cli-history-cache.json'), [Text.Encoding]::UTF8)
$before = Get-CliStateStamp $root
$beforeStaleGet = Get-CliStateStamp $root
$stale = Call-CliHttp $root '/api/cli-history?offset=0&limit=2'
$afterStaleGet = Get-CliStateStamp $root
Check 'partial source preserves last-good cache and API labels it stale without GET writes' (-not $partialBuild.ok -and $preservedCacheText -eq $goodCacheText -and $stale.Code -eq 200 -and $stale.Body.ok -and $stale.Body.isStale -and $stale.Body.total -eq 2 -and $stale.Body.notice -match 'stale' -and $beforeStaleGet -eq $afterStaleGet) "status=$($stale.Code) stale=$($stale.Body.isStale)"
$noToken = Call-CliHttp $root '/api/cli-history' 'GET' ''
$foreignOrigin = Call-CliHttp $root '/api/cli-history' 'GET' 'cli-http-token' 'http://evil.example'
$foreignHost = Call-CliHttp $root '/api/cli-history' 'GET' 'cli-http-token' 'http://127.0.0.1:12345' 'evil.example:12345'
Check 'missing token and foreign Origin or Host are rejected' ($noToken.Code -eq 403 -and $foreignOrigin.Code -eq 403 -and $foreignHost.Code -eq 403) "token=$($noToken.Code) origin=$($foreignOrigin.Code) host=$($foreignHost.Code)"
$badParams = @(
    (Call-CliHttp $root '/api/cli-history?offset=-1'),
    (Call-CliHttp $root '/api/cli-history?offset=2147483648'),
    (Call-CliHttp $root '/api/cli-history?limit=101'),
    (Call-CliHttp $root '/api/cli-history?limit=0'),
    (Call-CliHttp $root '/api/cli-history?q=%01'),
    (Call-CliHttp $root ('/api/cli-history?q=' + ('x' * 81))),
    (Call-CliHttp $root '/api/cli-history?tool=bad%2Ftool'),
    (Call-CliHttp $root '/api/cli-history?offset=0&offset=1'),
    (Call-CliHttp $root '/api/cli-history?root=C%3A%5Cprivate')
)
Check 'negative, overflow, over-limit, control, long, invalid, duplicate and root query params return 400' (@($badParams | Where-Object Code -ne 400).Count -eq 0) "statuses=$(@($badParams | ForEach-Object Code) -join ',')"
$post = Call-CliHttp $root '/api/cli-history' 'POST'
Check 'POST is rejected with GET-only Allow header' ($post.Code -eq 405 -and $post.Headers['Allow'] -eq 'GET') "status=$($post.Code) allow=$($post.Headers['Allow'])"
$largeRows = New-Object 'System.Collections.Generic.List[object]'
$baseStamp = [DateTime]::Parse('2026-11-07T00:00:00Z')
for ($i = 0; $i -lt 5000; $i++) {
    $stamp = $baseStamp.AddSeconds($i).ToString('o')
    $verb = @('git diff','git fetch','git status')[$i % 3]
    $rawCommand = $verb + ' C:\synthetic\source\file-' + $i.ToString('00000') + '.cs --literal=' + ('x' * 515)
    $largeRows.Add([ordered]@{ source='orch'; sourceId=('large-' + $i); file=('large-file-' + $i); tool='git'; command=$rawCommand; startUtc=$stamp; durationMs=5; timed=$true; exit=0; seenUtc=$stamp })
}
$bigFile = Join-Path $bigRoot 'usage\cli.json'
[IO.File]::WriteAllText($bigFile, (ConvertTo-Json -InputObject ([ordered]@{ version=1; records=$largeRows.ToArray() }) -Depth 8 -Compress), $utf8)
$sourceBytes = (Get-Item -LiteralPath $bigFile).Length
$bigMissClock = [Diagnostics.Stopwatch]::StartNew()
$bigMiss = Call-CliHttp $bigRoot '/api/cli-history'
$bigMissClock.Stop()
Check '3.8 MiB uncached source returns readiness quickly without full derivation in GET' ($sourceBytes -gt 3670016 -and $bigMiss.Code -eq 503 -and $bigMissClock.ElapsedMilliseconds -lt 1000) "bytes=$sourceBytes status=$($bigMiss.Code) ms=$($bigMissClock.ElapsedMilliseconds)"
$bigBuild = Update-OrchCliHistorySnapshot -Root $bigRoot
$bigCachePath = Join-Path $bigRoot 'usage\cli-history-cache.json'
$bigCacheText = [IO.File]::ReadAllText($bigCachePath, [Text.Encoding]::UTF8)
$bigPrime = Call-CliHttp $bigRoot '/api/cli-history?offset=0&limit=100'
$bigClock = [Diagnostics.Stopwatch]::StartNew()
$bigPage = Call-CliHttp $bigRoot '/api/cli-history?offset=0&limit=100'
$bigClock.Stop()
$bigPage2 = Call-CliHttp $bigRoot '/api/cli-history?offset=100&limit=100'
Check 'warm 5,000-row snapshot is paged under one second and keeps continuation stable' ($bigBuild.ok -and $bigPrime.Code -eq 200 -and $bigPage.Code -eq 200 -and $bigPage.Body.total -eq 5000 -and @($bigPage.Body.rows).Count -eq 100 -and $bigPage.Body.nextOffset -eq 100 -and $bigPage.Body.isStale -eq $false -and $bigClock.ElapsedMilliseconds -lt 1000 -and $bigPage2.Body.offset -eq 100 -and $bigPage2.Body.nextOffset -eq 200) "build=$($bigBuild.ok) status=$($bigPage.Code) ms=$($bigClock.ElapsedMilliseconds) total=$($bigPage.Body.total)"
Check 'cache accepts valid 8-, 9- and 10-character projected command labels' (@($bigPage.Body.rows.command | Select-Object -Unique).Count -eq 3 -and @($bigPage.Body.rows.command | Where-Object { $_ -eq 'git diff' }).Count -gt 0 -and @($bigPage.Body.rows.command | Where-Object { $_ -eq 'git fetch' }).Count -gt 0 -and @($bigPage.Body.rows.command | Where-Object { $_ -eq 'git status' }).Count -gt 0) "commands=$(@($bigPage.Body.rows.command | Select-Object -Unique) -join ',')"
Write-Host ("fixture telemetry bytes={0}; snapshot rows={1}; warm GET={2}ms" -f $sourceBytes,$bigPage.Body.total,$bigClock.ElapsedMilliseconds)
Check '5,000-row cache contains no raw command arguments or source paths' (-not $bigCacheText.Contains('synthetic\source') -and -not $bigCacheText.Contains('--literal=')) ''
$after = Get-CliStateStamp $root
Check 'history GET remains read-only and never calls actions or a provider' ($before -eq $after -and $script:actionCalls -eq 0 -and $script:providerCalls -eq 0) "actions=$script:actionCalls providers=$script:providerCalls"
Write-Host ("CLI history HTTP: passes={0} failures={1}" -f $script:passes,$script:failures)
if ($script:failures -gt 0) { exit 1 }
