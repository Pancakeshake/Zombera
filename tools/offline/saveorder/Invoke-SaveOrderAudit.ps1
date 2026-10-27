# Static audit: OutbreakGate vs save/load order and latched state.
# One command:
#   powershell -NoProfile -ExecutionPolicy Bypass -File A:\Zombera-grandplan\tools\offline\saveorder\Invoke-SaveOrderAudit.ps1
# Read-only: opens source files, writes nothing.
param(
    [string]$Repo = 'A:\Zombera-grandplan'
)

$ErrorActionPreference = 'Stop'

$script:cache = @{}
$script:results = New-Object System.Collections.Generic.List[object]

function Get-Lines([string]$rel) {
    if (-not $script:cache.ContainsKey($rel)) {
        $path = Join-Path $Repo $rel
        if (-not (Test-Path -LiteralPath $path)) { throw "missing source: $rel" }
        $script:cache[$rel] = @(Get-Content -LiteralPath $path -Encoding UTF8)
    }
    return $script:cache[$rel]
}

function Find-Line([string]$rel, [string]$needle) {
    $lines = Get-Lines $rel
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i].IndexOf($needle, [System.StringComparison]::Ordinal) -ge 0) { return ($i + 1) }
    }
    return 0
}

function Find-LineRegex([string]$rel, [string]$pattern) {
    $lines = Get-Lines $rel
    $re = New-Object System.Text.RegularExpressions.Regex $pattern
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($re.IsMatch($lines[$i])) { return ($i + 1) }
    }
    return 0
}

function Find-LineAfter([string]$rel, [string]$needle, [int]$startLine) {
    $lines = Get-Lines $rel
    for ($i = $startLine; $i -lt $lines.Count; $i++) {
        if ($lines[$i].IndexOf($needle, [System.StringComparison]::Ordinal) -ge 0) { return ($i + 1) }
    }
    return 0
}

function Quote([string]$rel, [int]$lineNumber) {
    if ($lineNumber -le 0) { return '(not found)' }
    $text = (Get-Lines $rel)[$lineNumber - 1].Trim()
    if ($text.Length -gt 104) { $text = $text.Substring(0, 101) + '...' }
    return $text
}

function Add-Check([string]$id, [string]$claim, [bool]$ok, $location, $evidence, [string]$why) {
    $status = 'PASS'
    if (-not $ok) { $status = 'FAIL' }
    $script:results.Add([pscustomobject]@{
        Id       = $id
        Status   = $status
        Claim    = $claim
        Location = $location
        Evidence = $evidence
        Why      = $why
    })
}

$saveManager      = 'Assets/01_Game/02_World/SaveIntegration/SaveManager.cs'
$worldSave        = 'Assets/01_Game/02_World/SaveIntegration/WorldSaveProvider.cs'
$zombieSave       = 'Assets/01_Game/02_World/SaveIntegration/ZombieSaveProvider.cs'
$gate             = 'Assets/01_Game/01_Core/Outbreak/OutbreakGate.cs'
$outbreakRegions  = 'Assets/01_Game/01_Core/Outbreak/OutbreakGate.Regions.cs'
$dayNight         = 'Assets/01_Game/01_Core/Environment/DayNightController.cs'
$worldSession     = 'Assets/01_Game/02_World/Orchestration/GameManager.WorldSession.cs'
$zombieManager    = 'Assets/01_Game/02_World/Spawning/ZombieManager.cs'
$zombiePrewarm    = 'Assets/01_Game/02_World/Spawning/ZombieManager.Prewarm.cs'
$outbreakPartial  = 'Assets/01_Game/01_Core/Outbreak/OutbreakGate.cs'
$spawnPolicy      = 'Assets/01_Game/02_World/Spawning/ZombieManager.SpawnPolicy.cs'
$registry         = 'Assets/01_Game/02_World/Spawning/ZombieManager.RegistryCorpses.cs'
$runtimeGateway   = 'Assets/01_Game/02_World/Spawning/ZombieManager.RuntimeGateway.cs'
$waveSpreading    = 'Assets/01_Game/02_World/Spawning/ZombieManager.WaveSpreading.cs'
$aiSpawner        = 'Assets/01_Game/00_Framework/AI/Scripts/ZombieSpawner.cs'
$regionManager    = 'Assets/01_Game/02_World/Regions/RegionManager.cs'
$materializer     = 'Assets/01_Game/02_World/Spawning/RegionZombieMaterializer.cs'
$worldEvents      = 'Assets/01_Game/02_World/Events/WorldEventSystem.cs'
$playerSpawner    = 'Assets/01_Game/02_World/Bootstrap/PlayerSpawner.Utility.cs'
$worldManagerSim  = 'Assets/01_Game/02_World/Streaming/WorldManager.Simulation.cs'
$gameLifecycle    = 'Assets/01_Game/02_World/Orchestration/GameManager.Lifecycle.cs'
$provisioner      = 'Assets/01_Game/02_World/Orchestration/WorldRuntimeProvisioner.cs'

# ---- a. ordering -----------------------------------------------------------
$restoreMethod = Find-Line $saveManager 'private void RestoreRuntimeState(GameSaveData saveData)'
$sortLine  = Find-LineAfter $saveManager 'OrderByDescending(p => p.Priority)' $restoreMethod
$worldPri   = Find-LineRegex $worldSave 'Priority\s*=>\s*1000'
$zombiePri  = Find-LineRegex $zombieSave 'Priority\s*=>\s*50'
$envRestore = Find-Line $worldSave 'RestoreEnvironmentData(saveData);'
$setDay     = Find-Line $worldSave 'dayNight.SetDayNumber('
$zGate      = Find-Line $zombieSave 'if (!OutbreakGate.AllowsSpawning)'

Add-Check 'A1' 'OnLoad runs providers in descending Priority' ($sortLine -gt 0 -and $worldPri -gt 0 -and $zombiePri -gt 0) `
    ("$saveManager`:$sortLine") (Quote $saveManager $sortLine) `
    'Higher Priority first, so WorldSaveProvider (1000) precedes ZombieSaveProvider (50).'

Add-Check 'A2' 'Day is restored before zombie restore' ($worldPri -gt 0 -and $zombiePri -gt 0 -and $setDay -gt 0 -and $zGate -gt 0) `
    ("$worldSave`:$setDay / $zombieSave`:$zGate") (Quote $worldSave $setDay) `
    'SetDayNumber runs in the 1000-priority provider; the gate is read by the 50-priority one afterwards.'

$envNull = Find-Line $worldSave 'if (saveData.environment == null)'
$metaRead = Find-Line $worldSave 'SetDayNumber(saveData.metadata.dayNumber)'
Add-Check 'A3' 'Day restore is independent of the environment payload' ($envNull -gt 0 -and $metaRead -gt 0) `
    ("$worldSave`:$envNull -> :$metaRead") (Quote $worldSave $metaRead) `
    'A null environment now restores the day from metadata.dayNumber instead of returning to day 1.'

$clamp = Find-Line $dayNight 'DayNumber = Mathf.Max(1, dayNumber);'
Add-Check 'A4' 'metadata.dayNumber can substitute for a missing environment day' ($metaRead -gt 0) `
    ("$worldSave`:$metaRead") (Quote $worldSave $metaRead) `
    ('metadata.dayNumber is written on save and now read on load, so an absent/legacy environment block no ' +
     'longer loads dormant (DayNightController.cs:' + $clamp + ' clamps a missing 0 to day 1).')

# ---- a. gate cache ---------------------------------------------------------
# The clock lookup lives in OutbreakGate.Clock.cs since the per-second-scan fix: a live clock is read on every
# call (TryReadLiveClock) before any rescan decision, so a SetDayNumber is seen on the next gate read.
$gateClock = 'Assets/01_Game/01_Core/Outbreak/OutbreakGate.Clock.cs'
$readDay = Find-Line $gateClock '_cachedDay = _clock.DayNumber;'
$liveFirst = Find-Line $gateClock 'if (TryReadLiveClock()) return;'
$rescan = Find-LineRegex $gateClock 'if \(ShouldRescan\('
Add-Check 'A5' 'A SetDayNumber on the cached controller is seen on the next gate read' ($readDay -gt 0 -and $liveFirst -gt 0 -and $rescan -gt 0 -and $liveFirst -lt $rescan) `
    ("$gateClock`:$readDay") (Quote $gateClock $readDay) `
    'A live cached clock is re-read on every call before any rescan decision, so only the instance LOOKUP is cached, not the day.'

$destroyedBranch = Find-LineRegex $gate 'else if \(now < _nextClockResolveAt\)'
$findClock = Find-Line $gate '_clock = Object.FindFirstObjectByType<DayNightController>();'
$hasClockTrue = Find-Line $gate '_hasClock = true;'
$staleWindow = ($destroyedBranch -gt 0 -and $destroyedBranch -lt $findClock -and $hasClockTrue -gt $findClock)
Add-Check 'A6' 'A destroyed clock cannot leave a stale day/clock state' (-not $staleWindow) `
    ("$gate`:$destroyedBranch") (Quote $gate $destroyedBranch) `
    'Early return keeps _hasClock=true and the previous _cachedDay for up to 1 s after the clock is gone.'

# ---- a/c. load sequence ----------------------------------------------------
$playingLine = Find-Line $worldSession 'SetGameState(GameState.Playing);'
$restoreLine = Find-Line $worldSession 'saveManager.ApplyDeferredRestoration();'
Add-Check 'A7' 'Restore happens after the session is Playing' ($playingLine -gt 0 -and $restoreLine -gt $playingLine) `
    ("$worldSession`:$playingLine -> :$restoreLine") (Quote $worldSession $restoreLine) `
    'Everything the loading screen does (prewarm, region materialisation) sees day 1; the saved day arrives only here.'

# ---- b. latch audit --------------------------------------------------------
$loadingMethod = Find-Line $zombiePrewarm 'public bool TryRunLoadingScreenPrewarmStep()'
$prewarmGate = Find-LineAfter $zombiePrewarm 'if (!OutbreakGate.AllowsSpawning)' $loadingMethod
$prewarmGateReturn = Find-LineAfter $zombiePrewarm 'return true;' $prewarmGate
$loadingDone = Find-LineAfter $zombiePrewarm '_loadingScreenPrewarmComplete =' $prewarmGateReturn
$allDoneAnd = Find-Line $worldSession 'allDone &= zombieManager.TryRunLoadingScreenPrewarmStep();'
$openHook = Find-Line $zombiePrewarm 'EnsureRuntimePrewarmAfterOutbreakOpens'
$gatedUnlatched = ($prewarmGate -gt 0 -and $prewarmGateReturn -gt $prewarmGate -and
    $loadingDone -gt $prewarmGateReturn -and $openHook -gt 0)
Add-Check 'A8' 'Gated loading-screen prewarm reports done without latching' $gatedUnlatched `
    ("$zombiePrewarm`:$prewarmGate -> :$loadingDone") (Quote $zombiePrewarm $prewarmGateReturn) `
    ('Returns true ("done") before _loadingScreenPrewarmComplete is assigned; the gate-open hook then queues ' +
     'the bounded runtime prewarm (GameManager.WorldSession.cs:' + $allDoneAnd + ' ends the gated loading loop).')

$prewarmCoroutine = Find-Line $runtimeGateway 'private IEnumerator PrewarmZombieSpawnerPoolDeferred()'
$coroutineGate = Find-LineAfter $runtimeGateway 'if (!OutbreakGate.AllowsSpawning)' $prewarmCoroutine
# Retargeted for the wave-spreading merge (77146148b): the latch assignment now goes through
# TryRunRuntimePrewarmStep instead of calling PrewarmPoolStep directly. Accept either spelling so the
# ordering claim is still checked, and additionally require the wave-spread leaf to refuse to advance
# while gated - otherwise the merged path could report "complete" from a gated step and latch.
$latched = Find-LineRegex $runtimeGateway '_runtimeSpawnerPrewarmed = (?:zombieSpawner\.PrewarmPoolStep\(target, perFrame\)|TryRunRuntimePrewarmStep\(prewarmTarget, perFrame\));'
$waveStep = Find-Line $waveSpreading 'private bool TryStepWavePrewarm('
$waveGate = Find-LineAfter $waveSpreading 'if (!OutbreakGate.AllowsSpawning)' $waveStep
$waveGatedReturn = Find-LineAfter $waveSpreading 'return false;' $waveGate
$waveSpawn = Find-Line $waveSpreading 'spawner.PrewarmPrefabPoolStep('
$waveLeafGuarded = ($waveGate -gt $waveStep -and $waveGatedReturn -gt $waveGate -and $waveSpawn -gt $waveGatedReturn)
$latchGuard = ($coroutineGate -gt 0 -and $coroutineGate -lt $latched -and $waveLeafGuarded)
Add-Check 'A9' 'A gated PrewarmPoolStep is never latched as prewarmed' $latchGuard `
    ("$runtimeGateway`:$coroutineGate -> :$latched / $waveSpreading`:$waveGate") (Quote $runtimeGateway $coroutineGate) `
    ('The deferred coroutine exits before the assignment while the gate is closed; the gate-open hook requeues it. ' +
     'The wave-spread leaf also returns false (not complete) while gated, so it cannot latch either.')

$ensure = Find-Line $regionManager 'private void EnsureRuntimeEntities(Region region)'
$zombieFlag = Find-Line $regionManager '_zombieMaterializedRegions'
$zombieGate = Find-LineAfter $regionManager 'if (!OutbreakGate.AllowsSpawning)' $ensure
$zombieLatch = Find-LineAfter $regionManager '_zombieMaterializedRegions.Add(region);' $zombieGate
$zombieRetry = Find-Line $regionManager 'TryMaterializeZombies(region, targetLayer)'
$separateZombieLatch = ($zombieFlag -gt 0 -and $zombieGate -gt 0 -and $zombieLatch -gt $zombieGate -and
    $zombieRetry -gt 0)
Add-Check 'A10' 'Region materialisation retries after the gate opens' $separateZombieLatch `
    ("$regionManager`:$zombieLatch") (Quote $regionManager $zombieLatch) `
    'A separate per-region zombie flag is set only after the gate allows spawning; the layer-evaluation path re-checks it.'

$populationZero = Find-Line $materializer 'region.zombiePopulation = aliveCount;'
$populationGuard = Find-Line $materializer 'if (!outbreakOpen)'
$keepsPopulation = ($populationGuard -gt 0 -and $populationGuard -lt $populationZero)
Add-Check 'A11' 'A gated region keeps its abstract population' $keepsPopulation `
    ("$materializer`:$populationGuard -> :$populationZero") (Quote $materializer $populationGuard) `
    'The de-materialiser still returns runtime zombies but returns before rewriting population/hordes while gated.'

$oldLatch = Find-Line $gate '_loggedResolvedState'
$transitionState = Find-Line $gate '_loggedGateState'
$openStateConst = Find-Line $gate 'OpenLoggedState'
$openLog = Find-Line $zombiePrewarm 'OutbreakGate.LogResolvedStateOnce(this);'
$transitionLogs = ($oldLatch -eq 0 -and $transitionState -gt 0 -and $openStateConst -gt 0 -and $openLog -gt 0)
Add-Check 'A12' 'The gate logs the state it opens with' $transitionLogs `
    ("$gate`:$transitionState / $zombiePrewarm`:$openLog") (Quote $gate $transitionState) `
    'The one-shot flag is gone: a transition int logs closed once then open once, and the open path calls it.'

$cooldown = Find-Line $worldEvents '_eventLastFiredAt[eventType] = now;'
$hordeCall = Find-Line $worldEvents 'SpawnZombieHorde(playerPosition);'
Add-Check 'A13' 'A gated horde event does not burn its cooldown' ($hordeCall -gt 0 -and $hordeCall -lt $cooldown) `
    ("$worldEvents`:$cooldown") (Quote $worldEvents $cooldown) `
    'Cooldown is written before the gated call, so the horde event is unavailable for samEventCooldownSeconds (60 s). Recovers.'

$coroutineGate = Find-Line $playerSpawner 'if (!OutbreakGate.AllowsSpawning)'
$coroutineBreak = Find-LineAfter $playerSpawner 'yield break;' $coroutineGate
$coroutineDelay = Find-Line $playerSpawner 'if (validationZombieSpawnDelaySeconds > 0f)'
Add-Check 'A14' 'The one-shot validation spawn survives a gated world start' ($coroutineDelay -gt 0 -and $coroutineDelay -lt $coroutineGate) `
    ("$playerSpawner`:$coroutineGate") (Quote $playerSpawner $coroutineBreak) `
    'Gate runs before the delay and yield-breaks the only coroutine instance; the WorldManager retry path does recover.'

$initBootstrap = Find-Line $zombieManager 'BootstrapFromWorldState();'
$sceneZombies = Find-Line $registry 'FindObjectsByType<ZombieController>(FindObjectsSortMode.None)'
Add-Check 'A15' 'Pre-placed scene zombies respect the gate' $false `
    ("$registry`:$sceneZombies") (Quote $registry $sceneZombies) `
    'Initialize registers every scene ZombieController unconditionally, so day 1 can still contain live zombies.'

$budgetPartial = 'Assets/01_Game/01_Core/Outbreak/OutbreakGate.Budget.cs'
$catchupBudget = Find-Line $spawnPolicy 'OutbreakGate.TryConsumeSpawnBudget(nearbySpawnCount, out var granted)'
$waveBudget = Find-Line $spawnPolicy 'OutbreakGate.TryConsumeSpawnBudget(count, out var granted)'
$refillRule = Find-Line $budgetPartial 'public static float ResolveSpawnRefillRate('
$budgetScales = ($catchupBudget -gt 0 -and $waveBudget -gt 0 -and $refillRule -gt 0)
Add-Check 'A16' 'The global spawn budget governs the first spawn after day 1' $budgetScales `
    ("$spawnPolicy`:$catchupBudget -> :$waveBudget") (Quote $spawnPolicy $catchupBudget) `
    'Catch-up and forced/ambient waves request their settings size and spawn only the granted count; the bucket refills from the continuous OutbreakProgress.'

$evalGate = Find-Line $spawnPolicy 'if (!OutbreakGate.AllowsSpawning)'
$evalTimer = Find-Line $spawnPolicy 'if (now < _nextAmbientSpawnEvaluationTime) return false;'
Add-Check 'A17' 'Ambient/horde timers recover on day 2' ($evalGate -gt 0 -and $evalTimer -gt $evalGate) `
    ("$spawnPolicy`:$evalTimer") (Quote $spawnPolicy $evalTimer) `
    'The eval timer is not advanced while gated, so the first day-2 tick passes; horde pulse is likewise overdue by one interval only.'

# ---- c. new game ----------------------------------------------------------
$dayInit = Find-Line $dayNight 'public int DayNumber { get; private set; } = 1;'
$writerFiles = @{}
$writers = @()
# Runtime code only: editor windows may set the day while authoring a simulation, but a fresh world
# is started by GameManager, so only Assets/01_Game can write DayNumber for a player session.
$csFiles = Get-ChildItem -LiteralPath (Join-Path $Repo 'Assets\01_Game') -Recurse -Filter *.cs -File
foreach ($file in $csFiles) {
    $hit = Select-String -LiteralPath $file.FullName -Pattern '.SetDayNumber(' -SimpleMatch
    if ($hit) {
        $rel = $file.FullName.Replace($Repo + '\', '')
        $writers += ($rel + ':' + $hit[0].LineNumber)
        $writerFiles[$rel] = $true
    }
}
$autoStart = Find-Line $gameLifecycle 'if (autoStartSessionForTesting) StartNewGame();'
Add-Check 'A18' 'A fresh world always starts on day 1' ($dayInit -gt 0 -and $writerFiles.Count -eq 1 -and $autoStart -gt 0) `
    ("$dayNight`:$dayInit") (Quote $dayNight $dayInit) `
    ('Only one writer file for DayNumber = ' + ($writers -join ', ') + '; Boot/auto-start goes through StartNewGame (GameManager.Lifecycle.cs:' + $autoStart + ').')

# ---- d. burst: region ramp, tracking, one manager, event horde -------------
# a. The region target is a pure ceil(population x multiplier) helper, not the raw population.
$targetHelper = Find-Line $outbreakRegions 'public static int ResolveRegionZombieTarget('
$targetCeil   = Find-Line $outbreakRegions 'Mathf.CeilToInt(population * spawnRateMultiplier)'
$targetUse    = Find-Line $regionManager 'OutbreakGate.ResolveRegionZombieTarget(region.zombiePopulation,'
Add-Check 'B1' 'A region target is ceil(population x SpawnRateMultiplier)' `
    ($targetHelper -gt 0 -and $targetCeil -gt $targetHelper -and $targetUse -gt 0) `
    ("$outbreakRegions`:$targetHelper / $regionManager`:$targetUse") (Quote $outbreakRegions $targetCeil) `
    'The ramp helper is pure in OutbreakGate.Regions.cs and RegionManager feeds it the live multiplier.'

# a. Top-up is budgeted per region per evaluation instead of replaying the whole population.
$budgetField = Find-Line $regionManager 'private int maxRegionZombieSpawnsPerEvaluation = 4;'
$budgetPass  = Find-Line $regionManager 'zombieSpawner.SpawnForRegion(region, target, region.RuntimeZombies, budget);'
$budgetParam = Find-Line $materializer 'int maxSpawnsThisTick'
$budgetLoop  = Find-Line $materializer 'while (runtimeBuffer.Count < targetCount && spawnedThisTick < spawnBudget)'
Add-Check 'B2' 'Region top-up is rate-limited to N spawns per evaluation tick' `
    ($budgetField -gt 0 -and $budgetPass -gt 0 -and $budgetParam -gt 0 -and $budgetLoop -gt 0) `
    ("$regionManager`:$budgetPass / $materializer`:$budgetLoop") (Quote $materializer $budgetLoop) `
    'maxRegionZombieSpawnsPerEvaluation defaults to 4 and the spawn loop stops at spawnedThisTick < spawnBudget.'

# a. The "materialised" latch is written only after the budgeted spawn, i.e. on reachable-target checks.
$targetCompare = Find-Line $regionManager 'if (region.RuntimeZombies.Count >= target)'
$latchAfterBudget = Find-LineAfter $regionManager '_zombieMaterializedRegions.Add(region);' $budgetPass
Add-Check 'B3' 'The region latch is set only once the target count is reached' `
    ($targetCompare -gt $budgetPass -and $latchAfterBudget -gt $budgetPass) `
    ("$regionManager`:$targetCompare -> :$latchAfterBudget") (Quote $regionManager $targetCompare) `
    'The early return latches on Count == target; after a budgeted spawn it latches only when Count >= target.'

# a. De-materialisation keeps storing the observed population; the ramp does not rewrite it.
$storesObserved = Find-Line $materializer 'region.zombiePopulation = aliveCount;'
$rampInMaterializer = Find-Line $materializer 'ResolveRegionZombieTarget'
Add-Check 'B4' 'De-materialisation stores the observed population, not the ramp target' `
    ($storesObserved -gt 0 -and $rampInMaterializer -eq 0) `
    ("$materializer`:$storesObserved") (Quote $materializer $storesObserved) `
    'ConvertRegionRuntimeToData still writes aliveCount; the ramp helper is never consulted on that path.'

# b. Region zombies are tracked: bound to the pooled spawner, and the last-resort path publishes too.
$bindCall       = Find-Line $provisioner 'zombieMaterializer?.BindRuntimeSpawner(zombieSpawner);'
$bindMethod     = Find-Line $materializer 'public void BindRuntimeSpawner(AI.ZombieSpawner spawner)'
$fallbackPublish = Find-Line $materializer 'CoreEventBus.PublishGlobal(new ZombieSpawnedEvent'
$pooledPublish  = Find-Line $aiSpawner 'CoreEventBus.PublishGlobal(new ZombieSpawnedEvent'
Add-Check 'B5' 'Every region zombie is published to ZombieManager (pooled path or fallback)' `
    ($bindCall -gt 0 -and $bindMethod -gt 0 -and $fallbackPublish -gt 0 -and $pooledPublish -gt 0) `
    ("$provisioner`:$bindCall / $materializer`:$fallbackPublish") (Quote $materializer $fallbackPublish) `
    'Provisioning binds the live spawner (the sole pooled publisher); the raw Instantiate fallback now publishes ZombieSpawnedEvent itself.'

# c. One ZombieManager: adopt an existing (preferably initialised) one, create only when none exists.
$findManagers  = Find-Line $provisioner 'FindObjectsByType<ZombieManager>('
$preferInit    = Find-Line $provisioner 'if (manager.IsInitialized) return manager;'
$createManager = Find-Line $provisioner 'runtimeRoot.AddComponent<ZombieManager>();'
$bindLog       = Find-Line $provisioner 'ZombieManager bound:'
$blindAdd      = Find-Line $provisioner 'FindOrCreateWorldComponent<ZombieManager>'
Add-Check 'C1' 'The provisioner reuses the persistent ZombieManager instead of adding a second' `
    ($findManagers -gt 0 -and $preferInit -gt $findManagers -and $createManager -gt $findManagers -and
     $bindLog -gt 0 -and $blindAdd -eq 0) `
    ("$provisioner`:$findManagers -> :$createManager") (Quote $provisioner $bindLog) `
    'An initialised manager wins; AddComponent is the no-candidate fallback; the blind FindOrCreateWorldComponent call is gone and the choice logs once.'

# d. Event hordes obey the same global bucket as ambient waves.
$hordeBudget = Find-Line $worldEvents 'OutbreakGate.TryConsumeSpawnBudget(requestedHordeSize, out var hordeSize)'
$hordeCall   = Find-Line $worldEvents 'zombieManager.SpawnZombieWave(selectedZombieType, spawnCenter, hordeSize,'
Add-Check 'D1' 'World-event horde size is granted by the global spawn budget' `
    ($hordeBudget -gt 0 -and $hordeCall -gt $hordeBudget) `
    ("$worldEvents`:$hordeBudget -> :$hordeCall") (Quote $worldEvents $hordeBudget) `
    'SpawnZombieWave is called directly, so the caller consumes the bucket first and hands it only the granted count.'

# ---- output ---------------------------------------------------------------
Write-Output ''
Write-Output '=== saveorder static audit (OutbreakGate vs load order / latched state) ==='
Write-Output ''
$fmt = '{0,-4} {1,-5} {2,-58} {3}'
Write-Output ($fmt -f 'ID', 'STAT', 'CLAIM', 'LOCATION')
Write-Output ('-' * 150)
foreach ($r in $script:results) {
    Write-Output ($fmt -f $r.Id, $r.Status, $r.Claim, $r.Location)
    Write-Output ('     ev: ' + $r.Evidence)
    Write-Output ('     why: ' + $r.Why)
}
$total = $script:results.Count
$fails = @($script:results | Where-Object { $_.Status -eq 'FAIL' }).Count
Write-Output ''
Write-Output ('RESULT: {0} checks, {1} FAIL, {2} PASS' -f $total, $fails, ($total - $fails))
Write-Output 'NOTE: this tool reads text and reports line numbers; it does not execute Unity or the game.'
