# OrchServeControlActions.ps1 - safe allowlisted Control Centre GET media/layout endpoints
# and background 2D/3D seed triggers + compact AI diagnostic digest dispatch.
# Windows PowerShell 5.1 only. Never runs arbitrary shell strings or blocks Unity's main thread.

if (-not (Test-Path function:Get-OrchControlWorldData)) { . (Join-Path $PSScriptRoot 'OrchControlSeeds.ps1') }
if (-not (Test-Path function:Test-OrchCliHistorySafePath)) { . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1') }
if (-not (Test-Path function:Write-OrchDispatchRequest)) { . (Join-Path $PSScriptRoot 'OrchServeDispatch.ps1') }
if (-not (Test-Path function:Get-OrchPlaygroundLiveSessions)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundSessions.ps1') }

function Read-OrchControlMediaBlob {
    param([string] $ProjectRoot, [string] $Kind, [string] $Id)
    $repo = Get-OrchControlRepoRoot $ProjectRoot
    if ([string]$Kind -cne 'chain-map') {
        return [pscustomobject]@{ ok = $false; code = 400; error = 'control-media: unsupported kind' }
    }
    if ([string]::IsNullOrWhiteSpace($Id) -or $Id -cnotmatch '^seed-\d{1,6}$') {
        return [pscustomobject]@{ ok = $false; code = 400; error = 'control-media: invalid map id' }
    }
    $imgRoot = Join-Path $repo 'artifacts\offline-world\chain\img'
    $filePath = Join-Path $imgRoot ('chain-' + $Id + '.png')
    if (-not (Test-OrchCliHistorySafePath -Root $imgRoot -Path $filePath) -or -not [IO.File]::Exists($filePath)) {
        return [pscustomobject]@{ ok = $false; code = 404; error = 'control-media: map image not found' }
    }
    try {
        $info = New-Object IO.FileInfo($filePath)
        if ($info.Length -le 0 -or $info.Length -gt 8388608) {
            return [pscustomobject]@{ ok = $false; code = 413; error = 'control-media: map image exceeds 8 MiB bound' }
        }
        $bytes = [IO.File]::ReadAllBytes($filePath)
        return [pscustomobject]@{ ok = $true; code = 200; mime = 'image/png'; bytes = $bytes; length = [long]$bytes.Length }
    } catch {
        return [pscustomobject]@{ ok = $false; code = 500; error = 'control-media: could not read image' }
    }
}

function Read-OrchControlBuildingLayout {
    param([string] $ProjectRoot, [string] $Id)
    $repo = Get-OrchControlRepoRoot $ProjectRoot
    if ([string]::IsNullOrWhiteSpace($Id) -or $Id -cnotmatch '^[a-z0-9][a-z0-9-]{0,63}$') {
        return [pscustomobject]@{ ok = $false; code = 400; error = 'control-layout: invalid building id' }
    }
    $layoutsRoot = Join-Path $repo 'artifacts\offline-world\building-library\layouts'
    $filePath = Join-Path $layoutsRoot ($Id + '.json')
    if (-not (Test-OrchCliHistorySafePath -Root $layoutsRoot -Path $filePath) -or -not [IO.File]::Exists($filePath)) {
        return [pscustomobject]@{ ok = $false; code = 404; error = 'control-layout: building layout not found' }
    }
    $data = Read-OrchControlJsonFile -Path $filePath -MaxBytes 262144
    if ($null -eq $data) {
        return [pscustomobject]@{ ok = $false; code = 500; error = 'control-layout: invalid layout JSON' }
    }
    return [pscustomobject]@{ ok = $true; code = 200; body = [ordered]@{ ok = $true; id = $Id; layout = $data } }
}

function Invoke-OrchServeControlGet {
    param($Context, [string] $Path, [string] $Root, [int] $Port, [string] $ProjectRoot = '')
    $req = $Context.Request
    if ($Path -eq '/api/control-media') {
        if (-not (Test-OrchServeOrigin -Origin $req.Headers['Origin'] -Port $Port)) {
            Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden origin' }); return $true
        }
        $blob = Read-OrchControlMediaBlob -ProjectRoot $ProjectRoot -Kind ([string]$req.QueryString['kind']) -Id ([string]$req.QueryString['id'])
        if (-not $blob.ok) {
            Write-OrchServeJson $Context ([int]$blob.code) ([ordered]@{ ok = $false; error = [string]$blob.error }); return $true
        }
        $res = $Context.Response
        $res.StatusCode = 200
        $res.ContentType = [string]$blob.mime
        $res.Headers['Cache-Control'] = 'private, max-age=300'
        $res.Headers['X-Content-Type-Options'] = 'nosniff'
        $res.ContentLength64 = [long]$blob.length
        if ($blob.length -gt 0) { $res.OutputStream.Write($blob.bytes, 0, $blob.bytes.Length) }
        return $true
    }
    if ($Path -eq '/api/control-layout') {
        if (-not (Test-OrchServeOrigin -Origin $req.Headers['Origin'] -Port $Port) -or
            -not (Test-OrchServeToken -Token $req.Headers['X-Orch-Token'] -Expected $script:OrchServeToken)) {
            Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden token or origin' }); return $true
        }
        $resObj = Read-OrchControlBuildingLayout -ProjectRoot $ProjectRoot -Id ([string]$req.QueryString['id'])
        if (-not $resObj.ok) {
            Write-OrchServeJson $Context ([int]$resObj.code) ([ordered]@{ ok = $false; error = [string]$resObj.error }); return $true
        }
        Write-OrchServeJson $Context 200 $resObj.body
        return $true
    }
    if ($Path -eq '/api/playground-live') {
        if (-not (Test-OrchServeOrigin -Origin $req.Headers['Origin'] -Port $Port) -or
            -not (Test-OrchServeToken -Token $req.Headers['X-Orch-Token'] -Expected $script:OrchServeToken)) {
            Write-OrchServeJson $Context 403 ([ordered]@{ ok = $false; error = 'forbidden token or origin' }); return $true
        }
        $sessions = @(Get-OrchPlaygroundLiveSessions -MaxSessions 8 -MaxAgeMinutes 45 -CacheSeconds 5)
        Write-OrchServeJson $Context 200 ([ordered]@{ ok = $true; utc = ([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')); sessions = @($sessions) })
        return $true
    }
    return $false
}

function Invoke-OrchServeControlCityLayout {
    param($Body, [string] $Root, [string] $ProjectRoot = '')
    $scope = 'all'
    if ($null -ne $Body -and $null -ne $Body.PSObject.Properties['scope'] -and -not [string]::IsNullOrWhiteSpace([string]$Body.scope)) {
        $scope = ([string]$Body.scope).Trim()
    }
    $allowedFilters = @{
        'all'     = ''
        'Stage20' = 'class == Zombera.OfflineCityLayout.Tests.Stage20Tests'
        'Stage21' = 'class == Zombera.OfflineCityLayout.Tests.Stage21Tests'
        'Stage32' = 'class == Zombera.OfflineCityLayout.Tests.Stage32Tests'
        'Stage33' = 'class == Zombera.OfflineCityLayout.Tests.Stage33Tests'
    }
    if (-not $allowedFilters.ContainsKey($scope)) {
        Throw-Orch 3 'control-run-city-layout: scope must be all|Stage20|Stage21|Stage32|Stage33'
    }
    $seed = 1
    if ($null -ne $Body -and $null -ne $Body.PSObject.Properties['seed'] -and $null -ne $Body.seed) {
        if (-not [int]::TryParse([string]$Body.seed, [ref]$seed) -or $seed -lt 1 -or $seed -gt 999999) {
            Throw-Orch 3 'control-run-city-layout: seed must be 1..999999'
        }
    }
    $lockDir = Join-Path $Root 'control\locks'
    $runsDir = Join-Path $Root 'control\runs'
    foreach ($d in @($lockDir, $runsDir)) { if (-not [IO.Directory]::Exists($d)) { $null = [IO.Directory]::CreateDirectory($d) } }
    $lockPath = Join-Path $lockDir 'city-layout.lock'
    if ([IO.File]::Exists($lockPath)) {
        try {
            $oldPid = 0
            $rawPid = ([IO.File]::ReadAllText($lockPath, [Text.Encoding]::UTF8)).Trim()
            if ([int]::TryParse($rawPid, [ref]$oldPid) -and $oldPid -gt 0 -and
                $null -ne (Get-Process -Id $oldPid -ErrorAction SilentlyContinue)) {
                return [ordered]@{ ok = $false; action = 'control-run-city-layout'; error = ('city-layout lab is already running (pid ' + $oldPid + ')') }
            }
        } catch { }
    }
    $repo = Get-OrchControlRepoRoot $ProjectRoot
    $isTest = (Test-Path function:Test-OrchUnderTestState) -and (Test-OrchUnderTestState $Root)
    if ($isTest) {
        $runId = 'city-layout-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
        $entry = Add-OrchControlSeedHistory -Root $Root -Mode '2d' -Seed $seed -Preset ('city-layout:' + $scope) -TotalMs 0 -Verdict 'queued-test' -Note 'test-state dry queue'
        return [ordered]@{ ok = $true; action = 'control-run-city-layout'; runId = $runId; scope = $scope; seed = $seed; testMode = $true; history = $entry }
    }
    $runner = Join-Path $repo 'tools\offline-world\city-layout\Run-CityLayout.ps1'
    if (-not [IO.File]::Exists($runner)) { Throw-Orch 2 'control-run-city-layout: Run-CityLayout.ps1 not found' }
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $runId = 'city-layout-' + $stamp
    $outLog = Join-Path $runsDir ($runId + '.log')
    $filterArg = $allowedFilters[$scope]
    $argsList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $runner, '-SkipBuild')
    if (-not [string]::IsNullOrWhiteSpace($filterArg)) { $argsList += @('-Filter', $filterArg) }
    $hostExe = Join-Path $PSHOME 'powershell.exe'
    $p = Start-Process -FilePath $hostExe -ArgumentList $argsList -WorkingDirectory $repo -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput $outLog -RedirectStandardError ($outLog + '.err')
    [IO.File]::WriteAllText($lockPath, [string]$p.Id, (New-Object Text.UTF8Encoding($false)))
    $null = Add-OrchControlSeedHistory -Root $Root -Mode '2d' -Seed $seed -Preset ('city-layout:' + $scope) -TotalMs 0 -Verdict 'started' -Note ('pid ' + $p.Id) -ArtifactPath $outLog
    return [ordered]@{
        ok = $true; action = 'control-run-city-layout'; runId = $runId; pid = [int]$p.Id
        scope = $scope; seed = $seed; log = $outLog; message = ('Started 2D city-layout (' + $scope + ') in background')
    }
}

function Invoke-OrchServeControlQueueWorld {
    param($Body, [string] $Root)
    $mode = 'content'
    if ($null -ne $Body -and $null -ne $Body.PSObject.Properties['mode'] -and -not [string]::IsNullOrWhiteSpace([string]$Body.mode)) {
        $mode = ([string]$Body.mode).Trim().ToLowerInvariant()
    }
    if ($mode -notin @('content', 'full')) { Throw-Orch 3 'control-queue-world: mode must be content|full' }
    $seed = 1
    if ($null -ne $Body -and $null -ne $Body.PSObject.Properties['seed'] -and $null -ne $Body.seed) {
        if (-not [int]::TryParse([string]$Body.seed, [ref]$seed) -or $seed -lt 1 -or $seed -gt 999999) {
            Throw-Orch 3 'control-queue-world: seed must be 1..999999'
        }
    }
    $state = (Get-OrchReadState $Root).State
    if (Test-OrchHoldSet $state 'bridge-launch') {
        return [ordered]@{ ok = $false; action = 'control-queue-world'; error = 'refused: bridge-launch hold is active' }
    }
    $method = if ($mode -eq 'full') { 'WorldPipelineFullRun.QueueFullRun()' } else { 'WorldPipelineFullRun.QueueContentRun()' }
    $text = ('[ControlCentre 3D World Queue] Run ' + $method + ' for seed=' + $seed +
        ' via booked Editor slot + EditorJobQueue (never synchronous eval). Verify artifacts/jobs/last-job.txt and artifacts/world-pipeline/progress.txt.')
    $written = Write-OrchDispatchRequest -Root $Root -Agent 'claude' -Text $text -Actor 'user-dashboard'
    $null = Add-OrchControlSeedHistory -Root $Root -Mode '3d' -Seed $seed -Preset ('world:' + $mode) -TotalMs 0 -Verdict 'queued' -Note ('dispatch ' + $written.Id) -ArtifactPath ([string]$written.Path)
    return [ordered]@{
        ok = $true; action = 'control-queue-world'; mode = $mode; seed = $seed
        id = [string]$written.Id; queued = $true
        message = ('Queued 3D world ' + $mode + ' run for seed ' + $seed + ' via GrandPlan / EditorJobQueue')
    }
}

function Invoke-OrchServeControlSendDigest {
    param($Body, [string] $Root, [string] $ProjectRoot = '')
    $agent = 'deepseek'
    if ($null -ne $Body -and $null -ne $Body.PSObject.Properties['agent'] -and -not [string]::IsNullOrWhiteSpace([string]$Body.agent)) {
        $agent = ([string]$Body.agent).Trim().ToLowerInvariant()
    }
    if ($agent -notin @('deepseek', 'claude')) { Throw-Orch 3 'control-send-seed-digest: agent must be deepseek|claude' }
    $seedId = ''
    if ($null -ne $Body -and $null -ne $Body.PSObject.Properties['seedId']) { $seedId = ([string]$Body.seedId).Trim() }
    if (-not [string]::IsNullOrWhiteSpace($seedId) -and $seedId -cnotmatch '^(seed|small)-\d{1,6}$') {
        Throw-Orch 3 'control-send-seed-digest: invalid seedId'
    }
    $data = Get-OrchControlWorldData -Root $Root -ProjectRoot $ProjectRoot
    $sel = $null
    if (-not [string]::IsNullOrWhiteSpace($seedId)) {
        $sel = @($data.seeds | Where-Object { [string]$_.id -ceq $seedId })[0]
    }
    if ($null -eq $sel -and @($data.seeds).Count -gt 0) { $sel = $data.seeds[0] }
    $topSteps = @()
    if ($null -ne $sel) {
        $topSteps = @($sel.steps | Sort-Object ms -Descending | Select-Object -First 4 |
            ForEach-Object { [string]$_.name + '=' + [string]$_.ms + 'ms' })
    }
    $digestObj = [ordered]@{
        schema = 'orch.control.digest/1'; utc = [DateTime]::UtcNow.ToString('o')
        kind = 'world-seed-diagnostic'
        seedId = $(if ($null -ne $sel) { [string]$sel.id } else { 'pipeline-3d' })
        totalMs = $(if ($null -ne $sel) { [long]$sel.totalMs } else { [long]$data.pipeline3d.totalMs })
        validateClean = $(if ($null -ne $sel) { [bool]$sel.validateClean } else { ($data.pipeline3d.status -eq 'complete') })
        validate = $(if ($null -ne $sel) { [string]$sel.validate } else { [string]$data.pipeline3d.lastStage })
        topStages = @($topSteps)
        pipeline3d = [ordered]@{
            status = [string]$data.pipeline3d.status; totalMs = [long]$data.pipeline3d.totalMs
            lastStage = [string]$data.pipeline3d.lastStage; warnings = [int]$data.pipeline3d.warningCount
        }
        ownerHints = @('docs/world-builder-pipeline.md', 'Assets/01_Game/02_World/CityPipeline/WorldBuilder/Core/WorldBuildStageRegistry.cs')
    }
    $evDir = Join-Path $Root 'evidence'
    if (-not [IO.Directory]::Exists($evDir)) { $null = [IO.Directory]::CreateDirectory($evDir) }
    $evId = 'digest-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + ([guid]::NewGuid().ToString('N').Substring(0, 6))
    $evPath = Join-Path $evDir ($evId + '.json')
    $evJson = ConvertTo-Json -InputObject $digestObj -Compress -Depth 6
    [IO.File]::WriteAllText($evPath, ($evJson + "`n"), (New-Object Text.UTF8Encoding($false)))
    $msg = ('[Compact Seed Digest ' + $evId + '] ' + $evJson)
    if ($msg.Length -gt 1600) { $msg = $msg.Substring(0, 1600) }
    $written = Write-OrchDispatchRequest -Root $Root -Agent $agent -Text $msg -Actor 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'control-send-seed-digest'; id = [string]$written.Id
        digestId = $evId; digestFile = $evPath; agent = $agent; chars = $evJson.Length
        message = ('Queued compact digest (' + $evJson.Length + ' chars) for ' + $agent)
    }
}
