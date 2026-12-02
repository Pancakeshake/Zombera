<#
.SYNOPSIS
  One-command integrated Red-Pen playtest updater (EXP-045).
  Merges Track B (godot/agy-sim-gameplay) + Track A (godot/claude-world-gfx) inside the dedicated
  playtest worktree, deterministically resolves the 2 standard Gate-3 files (ZomberaWorldLocator.cs
  and terrain_splat.gdshader), applies all 3 fast world caches (-WorktreeDir -NoCommit) for ~4s boot,
  builds ZomberaGodotSpike.csproj, and optionally relaunches Launch-GodotRedPenPlaytest.ps1 -Detached.
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [string]$PlaytestWorktree = 'A:\ZomberaTemp\wt-godot-playtest',
    [string]$AgyBranch = 'godot/agy-sim-gameplay',
    [string]$ClaudeBranch = 'godot/claude-world-gfx',
    [switch]$StartInMenu,
    [int]$Port = 8794,
    [switch]$DryRun,
    [switch]$BuildOnly
)

$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$commonPsParams = @('Verbose', 'Debug', 'ErrorAction', 'WarningAction', 'InformationAction', 'ErrorVariable', 'WarningVariable', 'InformationVariable', 'OutVariable', 'OutBuffer', 'PipelineVariable')
$repoFallback = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))

function Invoke-FastGit([string]$RepoDir, [string[]]$GitArgs) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { return (& git -c core.autocrlf=false -c core.fscache=true -C $RepoDir @GitArgs 2>&1) }
    finally { $ErrorActionPreference = $prev }
}

function Get-ScriptOwnParams([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return @() }
    return @((Get-Command -Name $Path).Parameters.Keys | Where-Object { $commonPsParams -notcontains $_ })
}

function Resolve-RefShort([string]$RepoDir, [string]$Ref) {
    $out = Invoke-FastGit $RepoDir @('rev-parse', '--short', $Ref)
    if ($LASTEXITCODE -ne 0) { return '' }
    return ([string]($out | Select-Object -First 1)).Trim()
}

$wtExists = Test-Path -LiteralPath $PlaytestWorktree
$gitInspectDir = if ($wtExists) { $PlaytestWorktree } else { $repoFallback }
$agySha = Resolve-RefShort $gitInspectDir $AgyBranch
$claudeSha = Resolve-RefShort $gitInspectDir $ClaudeBranch

$cacheFiles = @('Ensure-Gate3StreetCache.ps1', 'Ensure-Gate3TerrainFast.ps1', 'Ensure-Gate3RoadCache.ps1')
$cacheMeta = New-Object System.Collections.ArrayList
foreach ($cf in $cacheFiles) {
    $cp = Join-Path $PSScriptRoot $cf
    $ps = Get-ScriptOwnParams $cp
    $wtParam = if ($ps -contains 'WorktreeDir') { 'WorktreeDir' } elseif ($ps -contains 'Worktree') { 'Worktree' } else { '' }
    [void]$cacheMeta.Add([ordered]@{
        script = $cf; path = $cp; exists = (Test-Path -LiteralPath $cp -PathType Leaf)
        params = $ps; worktreeParam = $wtParam; supportsNoCommit = ($ps -contains 'NoCommit')
    })
}
$launchScript = Join-Path $PSScriptRoot 'Launch-GodotRedPenPlaytest.ps1'
$launchParams = Get-ScriptOwnParams $launchScript

if ($DryRun) {
    [ordered]@{
        ok = $true; dryRun = $true; playtestWorktree = $PlaytestWorktree; worktreeExists = $wtExists
        agyBranch = $AgyBranch; agySha = $agySha; claudeBranch = $ClaudeBranch; claudeSha = $claudeSha
        port = $Port; startInMenu = [bool]$StartInMenu; buildOnly = [bool]$BuildOnly
        wouldBuild = $true; wouldLaunch = (-not $BuildOnly)
        cacheScripts = @($cacheMeta.ToArray())
        launchScript = $launchScript; launchScriptExists = (Test-Path -LiteralPath $launchScript -PathType Leaf)
        launchParams = $launchParams
    } | ConvertTo-Json -Depth 5 -Compress
    exit 0
}

if (-not $wtExists) { throw "Playtest worktree not found: $PlaytestWorktree" }

function Resolve-PlaytestConflicts([string]$RepoDir) {
    $conflicts = @(Invoke-FastGit $RepoDir @('diff', '--name-only', '--diff-filter=U') | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ -ne '' })
    $allowed = @('tools/godot-spike/scripts/ZomberaWorldLocator.cs', 'tools/godot-spike/shaders/terrain_splat.gdshader', 'tools/godot-spike/scripts/ZomberaEntityRenderer.cs', 'tools/godot-spike/scripts/ZomberaCameraController.cs', 'tools/godot-spike/scripts/ZomberaSceneBuilder.cs')
    $unknown = @($conflicts | Where-Object { $allowed -notcontains $_ })
    if ($conflicts.Count -eq 0 -or $unknown.Count -gt 0) {
        $null = Invoke-FastGit $RepoDir @('merge', '--abort')
        throw "Unexpected merge conflict(s) in playtest update: $($conflicts -join ', ')"
    }
    foreach ($c in $conflicts) {
        if ($c -eq 'tools/godot-spike/scripts/ZomberaWorldLocator.cs' -or $c -eq 'tools/godot-spike/scripts/ZomberaEntityRenderer.cs' -or $c -eq 'tools/godot-spike/scripts/ZomberaCameraController.cs') {
            $null = Invoke-FastGit $RepoDir @('checkout', '--ours', '--', $c)
            if ($LASTEXITCODE -ne 0) { $null = Invoke-FastGit $RepoDir @('merge', '--abort'); throw "Failed resolving $c" }
            $null = Invoke-FastGit $RepoDir @('add', '--', $c)
        } elseif ($c -eq 'tools/godot-spike/scripts/ZomberaSceneBuilder.cs') {
            $null = Invoke-FastGit $RepoDir @('checkout', '--theirs', '--', $c)
            if ($LASTEXITCODE -ne 0) { $null = Invoke-FastGit $RepoDir @('merge', '--abort'); throw "Failed resolving $c" }
            $null = Invoke-FastGit $RepoDir @('add', '--', $c)
        } elseif ($c -eq 'tools/godot-spike/shaders/terrain_splat.gdshader') {
            $null = Invoke-FastGit $RepoDir @('checkout', '--theirs', '--', $c)
            if ($LASTEXITCODE -ne 0) { $null = Invoke-FastGit $RepoDir @('merge', '--abort'); throw "Failed resolving $c" }
            $full = Join-Path $RepoDir ($c -replace '/', '\')
            $txt = [System.IO.File]::ReadAllText($full)
            if ($txt -notlike '*editable_chunk_rects*') {
                $uniAnchor = 'uniform float wetness : hint_range(0.0, 1.0) = 0.0;'
                $fragAnchor = 'void fragment() {'
                if ($txt -notlike "*$uniAnchor*" -or $txt -notlike "*$fragAnchor*") { $null = Invoke-FastGit $RepoDir @('merge', '--abort'); throw "Missing anchors in $c" }
                $txt = $txt.Replace($uniAnchor, "$uniAnchor`nuniform vec4 editable_chunk_rects[8];`nuniform int editable_chunk_count = 0;")
                $cutout = "$fragAnchor`n`tfor (int i = 0; i < editable_chunk_count; i++) {`n`t`tvec4 r = editable_chunk_rects[i];`n`t`tif (v_world_pos.x >= r.x && v_world_pos.x <= r.z && v_world_pos.z >= r.y && v_world_pos.z <= r.w) { discard; }`n`t}"
                $txt = $txt.Replace($fragAnchor, $cutout)
                [System.IO.File]::WriteAllText($full, $txt, $utf8NoBom)
            }
            $null = Invoke-FastGit $RepoDir @('add', '--', $c)
        }
    }
    $null = Invoke-FastGit $RepoDir @('commit', '--no-edit')
    if ($LASTEXITCODE -ne 0) { $null = Invoke-FastGit $RepoDir @('merge', '--abort'); throw "Failed committing auto-resolved playtest merge" }
}

foreach ($genRel in @(
    'tools\godot-spike\scripts\World\GodotStreetscapeDresser.DiskCache.cs',
    'tools\godot-spike\scripts\World\GodotStreetscapeFastCache.cs',
    'tools\godot-spike\scripts\World\GodotShopfrontFastCache.cs',
    'tools\godot-spike\scripts\World\GodotRoadHairpinDiskCache.cs',
    'tools\godot-spike\scripts\World\GodotTerrainFastBuilder.cs'
)) {
    $genPath = Join-Path $PlaytestWorktree $genRel
    if (Test-Path -LiteralPath $genPath) { Remove-Item -LiteralPath $genPath -Force -ErrorAction SilentlyContinue }
}
$null = Invoke-FastGit $PlaytestWorktree @('checkout', '--', 'tools/godot-spike/scripts/')
$null = Invoke-FastGit $PlaytestWorktree @('checkout', '-B', 'godot/playtest-integrated', $AgyBranch)
if ($LASTEXITCODE -ne 0) { throw "Failed checking out $AgyBranch in $PlaytestWorktree" }
$null = Invoke-FastGit $PlaytestWorktree @('merge', $ClaudeBranch, '--no-edit')
if ($LASTEXITCODE -ne 0) { Resolve-PlaytestConflicts $PlaytestWorktree }

$cachesApplied = New-Object System.Collections.ArrayList
foreach ($cm in $cacheMeta) {
    if (-not $cm.exists -or [string]::IsNullOrEmpty($cm.worktreeParam)) { continue }
    $cArgs = @{}; $cArgs[$cm.worktreeParam] = $PlaytestWorktree
    if ($cm.supportsNoCommit) { $cArgs.NoCommit = $true }
    $cOut = (& $cm.path @cArgs | Out-String).Trim()
    Write-Host "[PLAYTEST_CACHE] $($cm.script): $cOut"
    [void]$cachesApplied.Add($cm.script)
}

$csproj = Join-Path $PlaytestWorktree 'tools\godot-spike\ZomberaGodotSpike.csproj'
$bSw = [System.Diagnostics.Stopwatch]::StartNew()
$bOut = & dotnet build $csproj -c Debug --no-restore -m -p:BuildInParallel=true --verbosity minimal 2>&1
$bExit = $LASTEXITCODE
if ($bExit -ne 0 -and (($bOut -join "`n") -match 'NETSDK1004|project\.assets\.json|NuGet|restore')) {
    Write-Host "[PLAYTEST_BUILD] --no-restore needs restore; running full dotnet build..."
    $bOut = & dotnet build $csproj -c Debug -m -p:BuildInParallel=true --verbosity minimal 2>&1
    $bExit = $LASTEXITCODE
}
$bSw.Stop()
if ($bExit -ne 0) { throw "Playtest dotnet build failed (exit=$bExit): $(($bOut | Select-Object -Last 8) -join ' | ')" }

$launched = $false; $launchOut = ''
if (-not $BuildOnly) {
    if (-not (Test-Path -LiteralPath $launchScript -PathType Leaf)) { throw "Launch script not found: $launchScript" }
    $lArgs = @{ Worktree = $PlaytestWorktree; Port = $Port; Detached = $true }
    if ($StartInMenu) { $lArgs.StartInMenu = $true }
    $launchOut = (& $launchScript @lArgs | Out-String).Trim()
    $launched = $true
}

[ordered]@{
    ok = $true; dryRun = $false; playtestWorktree = $PlaytestWorktree
    agyBranch = $AgyBranch; agySha = $agySha; claudeBranch = $ClaudeBranch; claudeSha = $claudeSha
    cachesApplied = @($cachesApplied.ToArray()); buildMs = [int]$bSw.ElapsedMilliseconds
    buildOnly = [bool]$BuildOnly; launched = $launched; port = $Port; startInMenu = [bool]$StartInMenu
    launchOutput = $launchOut
} | ConvertTo-Json -Depth 4 -Compress
