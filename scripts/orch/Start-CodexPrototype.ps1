<#
.SYNOPSIS
    Send a screenshot + description to Codex to generate a prototype and wait for the Codex result.
.DESCRIPTION
    Submits to the running Grand Orchestrator Hub (POST /api/prototypes) so the prototype appears
    live in the Chat Flow for all LAN teammates, then waits cleanly for Codex to finish and emits JSON.
    Falls back to invoking codex.exe directly in A:\ZomberaTemp\orch-hub-runtime\prototypes\ if Hub is offline.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $Description,
    [string] $ImagePath = '',
    [string] $Title = '',
    [ValidateSet('html-ui', 'three-3d', 'unity-csharp')]
    [string] $Kind = 'html-ui',
    [string] $Area = 'all',
    [ValidateSet('medium', 'high')]
    [string] $Effort = 'high',
    [string] $HubUrl = 'http://127.0.0.1:8790',
    [int] $TimeoutSec = 900
)
$ErrorActionPreference = 'Stop'

$imgB64 = $null; $imgName = $null; $imgMime = $null
if (-not [string]::IsNullOrWhiteSpace($ImagePath)) {
    if (-not (Test-Path -LiteralPath $ImagePath)) { throw "Screenshot not found: $ImagePath" }
    $bytes = [IO.File]::ReadAllBytes($ImagePath)
    $imgB64 = [Convert]::ToBase64String($bytes)
    $imgName = [IO.Path]::GetFileName($ImagePath)
    $ext = [IO.Path]::GetExtension($ImagePath).ToLowerInvariant()
    $imgMime = switch ($ext) { '.jpg' { 'image/jpeg' } '.jpeg' { 'image/jpeg' } '.webp' { 'image/webp' } default { 'image/png' } }
}

function Try-RunViaHub {
    $sess = New-Object Microsoft.PowerShell.Commands.WebRequestSession
    $health = Invoke-RestMethod -Uri ($HubUrl.TrimEnd('/') + '/hub/health') -TimeoutSec 3 -ErrorAction Stop
    if (-not $health -or -not $health.ok) { return $null }

    $page = (Invoke-WebRequest -Uri ($HubUrl.TrimEnd('/') + '/') -WebSession $sess -UseBasicParsing -TimeoutSec 10).Content
    $m = [regex]::Match($page, '"token"\s*:\s*"([^"]+)"')
    if (-not $m.Success) { throw 'Could not read Hub CSRF token from localhost.' }
    $hdrs = @{ 'X-Orch-Token' = $m.Groups[1].Value; 'Origin' = $HubUrl.TrimEnd('/') }

    $payload = [ordered]@{
        title = $Title
        description = $Description
        kind = $Kind
        area = $Area
        effort = $Effort
        imageData = $imgB64
        imageName = $imgName
        imageMime = $imgMime
    } | ConvertTo-Json -Depth 4

    $start = Invoke-RestMethod -Uri ($HubUrl.TrimEnd('/') + '/api/prototypes') -Method Post -WebSession $sess -Headers $hdrs -ContentType 'application/json' -Body $payload -TimeoutSec 30
    $id = [string]$start.item.id
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSec)
    while ([DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Seconds 2
        $cur = Invoke-RestMethod -Uri ($HubUrl.TrimEnd('/') + '/api/prototypes/' + $id) -WebSession $sess -TimeoutSec 10
        if ($cur.item.status -ne 'running' -and $cur.item.status -ne 'queued') {
            $previewFull = if ($cur.item.hasPreviewHtml) { $HubUrl.TrimEnd('/') + [string]$cur.item.previewUrl } else { '' }
            return [ordered]@{
                ok = ($cur.item.status -eq 'completed')
                via = 'hub'
                id = $id
                status = $cur.item.status
                elapsedSec = $cur.item.elapsedSec
                previewUrl = $previewFull
                outDir = $cur.item.outDir
                outputFiles = @($cur.item.outputFiles)
                codexResult = $cur.item.codexResult
                error = $cur.item.error
            }
        }
    }
    throw "Timed out waiting for Codex prototype $id after ${TimeoutSec}s."
}

function Find-CodexExe {
    if ($env:ORCH_CODEX_ENTRY -and (Test-Path $env:ORCH_CODEX_ENTRY)) { return $env:ORCH_CODEX_ENTRY }
    $cmd = Get-Command codex -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($root in @("$env:USERPROFILE\.cursor\extensions", "$env:USERPROFILE\.vscode\extensions", "$env:USERPROFILE\.antigravity\extensions")) {
        if (-not (Test-Path $root)) { continue }
        $hit = Get-ChildItem $root -Directory -Filter 'openai.chatgpt-*' -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending | ForEach-Object { Join-Path $_.FullName 'bin\windows-x86_64\codex.exe' } |
            Where-Object { Test-Path $_ } | Select-Object -First 1
        if ($hit) { return $hit }
    }
    return ''
}

try {
    $hubRes = Try-RunViaHub
    if ($null -ne $hubRes) {
        $hubRes | ConvertTo-Json -Depth 6
        if (-not $hubRes.ok) { exit 1 }
        exit 0
    }
} catch {
    [Console]::Error.WriteLine("[codex-prototype] Hub unavailable ($($_.Exception.Message)); falling back to direct codex.exe...")
}

$codexExe = Find-CodexExe
if (-not $codexExe) { throw 'Codex CLI (codex.exe) was not found.' }
$id = 'proto-cli-' + ([guid]::NewGuid().ToString('N').Substring(0, 8))
$jobDir = Join-Path 'A:\ZomberaTemp\orch-hub-runtime\prototypes' $id
$outDir = Join-Path $jobDir 'out'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$resFile = Join-Path $jobDir 'result.md'
$brief = "# Codex Prototype Request`n`nKind: $Kind | Area: $Area`n`n$Description`n`nWrite self-contained output files (including index.html when visual) in $outDir and summarize what you built."

$argsList = @('exec', '--skip-git-repo-check', '-C', $outDir, '--sandbox', 'workspace-write', '-c', 'approval_policy=never', '-m', 'gpt-6.2-astra', '-c', "model_reasoning_effort=$Effort", '-o', $resFile)
if (-not [string]::IsNullOrWhiteSpace($ImagePath)) { $argsList += @('-i', $ImagePath) }
$argsList += '-'

$sw = [Diagnostics.Stopwatch]::StartNew()
$brief | & $codexExe @argsList | Out-Null
$ec = $LASTEXITCODE
$sw.Stop()
$reply = if (Test-Path $resFile) { [IO.File]::ReadAllText($resFile, [Text.Encoding]::UTF8).Trim() } else { '' }
$files = @(Get-ChildItem $outDir -File -Recurse -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName.Substring($outDir.Length + 1).Replace('\', '/') })
[ordered]@{
    ok = ($ec -eq 0)
    via = 'direct-cli'
    id = $id
    status = $(if ($ec -eq 0) { 'completed' } else { 'failed' })
    elapsedSec = [int][Math]::Round($sw.Elapsed.TotalSeconds)
    previewUrl = ''
    outDir = $outDir
    outputFiles = $files
    codexResult = $reply
    error = $(if ($ec -ne 0) { "codex exited with $ec" } else { '' })
} | ConvertTo-Json -Depth 6
if ($ec -ne 0) { exit 1 }
