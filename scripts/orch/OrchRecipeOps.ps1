# OrchRecipeOps.ps1 - add-only recipe operations: fixed argv, output paths, console delta,
# EditMode tests and the no-process image diff glue. The catalog still cannot hold argv.
# Windows PowerShell 5.1. No caller supplies a script or executable path.

if ([string]::IsNullOrWhiteSpace($script:OrchRecipeCodeRoot)) {
    $script:OrchRecipeCodeRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
}
if (-not (Test-Path function:ConvertFrom-OrchUnityCliOutput)) { . (Join-Path $PSScriptRoot 'OrchUnityCliOutput.ps1') }

function Write-OrchRecipeTextArtifact {
    param([string] $Path, [string] $Text)
    if ([IO.File]::Exists($Path)) { throw "artifact already exists: $Path" }
    $enc = New-Object System.Text.UTF8Encoding($false)
    $bytes = $enc.GetBytes([string]$Text)
    $fs = New-Object IO.FileStream($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $fs.Write($bytes, 0, $bytes.Length); $fs.Flush($true) }
    finally { $fs.Dispose() }
}

function ConvertFrom-OrchRecipeJsonText {
    param([string] $Text)
    $trimmed = ([string]$Text).Trim()
    if ([string]::IsNullOrWhiteSpace($trimmed)) { return $null }
    $output = ConvertFrom-OrchUnityCliOutput -Text $trimmed
    if ($output.Format -eq 'table') { $document = $output.Json } else { $document = $output.Document }
    if ($null -ne $document) { return $document }
    $lines = @($trimmed -split "`r?`n")
    for ($i = $lines.Count - 1; $i -ge 0 -and $i -ge ($lines.Count - 1000); $i--) {
        $line = $lines[$i].Trim()
        if (-not ($line.StartsWith('{') -and $line.EndsWith('}'))) { continue }
        try { return ($line | ConvertFrom-Json) } catch { }
    }
    return $null
}

function Get-OrchRecipeEnvelopeResult {
    param($Document)
    if ($null -eq $Document) { return $null }
    if ($null -ne $Document.PSObject.Properties['data'] -and $null -ne $Document.data -and
        $null -ne $Document.data.PSObject.Properties['result']) {
        return $Document.data.result
    }
    if ($null -ne $Document.PSObject.Properties['result']) { return $Document.result }
    return $Document
}

function Get-OrchRecipeConsoleCursor {
    param([string] $ProjectRoot)
    if ([string]::IsNullOrWhiteSpace($ProjectRoot)) { return '0' }
    try { $root = [IO.Path]::GetFullPath($ProjectRoot) } catch { return '0' }
    $path = Join-Path $root 'artifacts\jobs\console-cursor.txt'
    if (-not [IO.File]::Exists($path)) { return '0' }
    try {
        $item = Get-Item -LiteralPath $path -Force -ErrorAction Stop
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or $item.Length -le 0 -or $item.Length -gt 256) { return '0' }
        $text = ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)).Trim()
        if ($text -match '^\d{1,10}$') { return $text }
    } catch { }
    return '0'
}

function Get-OrchRecipeEvalClearArgv {
    param([string] $Phase, [string] $ProjectPath)
    $safe = [string]$Phase
    if ($safe -notmatch '^[a-z ]{1,40}$') { $safe = 'editmode tests' }
    $code = 'return Zombera.Editor.SceneDirtiness.ClearForTests("' + $safe + '");'
    return @('command', 'eval', $code, '--project-path', $ProjectPath)
}

function Resolve-OrchRecipeDeclaredOutputPath {
    param($Recipe, $Parameters, [string] $Name, [string] $RunDir, [string] $LabRoot)
    $declared = @(Get-OrchRecipeOutputContract ([string]$Recipe.id) | Where-Object { [string]$_.Name -ceq $Name })
    if ($declared.Count -ne 1) { throw "recipe $($Recipe.id) has no declared output: $Name" }
    $relative = [string]$declared[0].Path
    if (([string]$Recipe.operation -eq 'screenshot-camera' -or [string]$Recipe.operation -eq 'screenshot-sceneview') -and $Name -eq 'png') {
        $requested = [string]$Parameters['output']
        if (-not [string]::IsNullOrWhiteSpace($requested)) {
            $full = ConvertTo-OrchRecipeAbsolutePath $requested 'output'
            if ($full -match '(?i)^A:\\Zombera\\Assets(\\|$)') { throw 'output must not be under A:\Zombera\Assets' }
            if ($full -notmatch '(?i)\.png$') { throw 'output must be a .png file' }
            if (-not [string]::IsNullOrWhiteSpace($RunDir)) {
                $run = [IO.Path]::GetFullPath($RunDir).TrimEnd('\')
                if (-not (Test-OrchRecipeUnder $full $run) -or $full.Equals($run, [StringComparison]::OrdinalIgnoreCase)) {
                    throw 'output must be inside the recipe run directory'
                }
                Assert-OrchRecipeNoReparse ([IO.Path]::GetDirectoryName($full))
            } else {
                if ([string]::IsNullOrWhiteSpace($LabRoot)) { throw 'LabRoot is required when an explicit screenshot output is planned' }
                $artifactRoot = Join-Path $LabRoot 'artifacts\orch-recipes'
                if (-not (Test-OrchRecipeUnder $full $artifactRoot)) { throw 'output must be inside the recipe run directory' }
            }
            return $full
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($RunDir)) { return (Join-Path $RunDir $relative) }
    return ('<artifact-dir>\' + $relative)
}

function Get-OrchRecipeOpsArgv {
    param($Catalog, $Recipe, $Parameters, [string] $RunDir, [string] $ProjectRoot, [string] $LabRoot)
    $project = [string]$Catalog.ProjectPath
    $op = [string]$Recipe.operation
    $repo = [string]$script:OrchRecipeCodeRoot
    if ([string]::IsNullOrWhiteSpace($repo)) { $repo = Get-OrchRecipeRepoRoot }
    if ($op -eq 'status') { return @('status', '--project-path', $project) }
    if ($op -eq 'eval-ping') { return @('command', 'eval', 'return 1;', '--project-path', $project) }
    if ($op -eq 'editor-state') {
        $code = 'return "isCompiling=" + UnityEditor.EditorApplication.isCompiling + " isPlaying=" + UnityEditor.EditorApplication.isPlaying + " isPaused=" + UnityEditor.EditorApplication.isPaused + " dirtyOpenScenes=" + System.Linq.Enumerable.Count(UnityEngine.SceneManagement.SceneManager.GetAllScenes(), s => s.isLoaded && s.isDirty);'
        return @('command', 'eval', $code, '--project-path', $project)
    }
    if ($op -eq 'compile-check') {
        $file = Join-Path $repo 'scripts\orch\recipes\unity\RecipeNoop.cs'
        return @('command', 'run_script', '--project-path', $project, '--file', $file, '--dry_run', 'true')
    }
    if ($op -eq 'console-delta') {
        $root = $ProjectRoot
        if ([string]::IsNullOrWhiteSpace($root)) { $root = $project }
        $cursor = Get-OrchRecipeConsoleCursor $root
        return @('command', 'console', '--project-path', $project, '--format', 'json', '--no-banner', '--no-pager',
            '--', '--since', $cursor, '--tail', '300', '--level', 'log')
    }
    if ($op -eq 'editmode-tests') {
        $filter = [string]$Parameters['filter']
        # filterType is optional and defaults to testName, which is the CLI's own default and
        # therefore emits no extra argument, so existing callers plan exactly as before.
        $filterType = 'testName'
        if ($Parameters.Contains('filterType')) { $filterType = [string]$Parameters['filterType'] }
        $argv = @('command', 'run_tests', '--project-path', $project, '--timeout', [string][int]$Recipe.limits.timeoutSeconds, '--', '--mode', 'editor', '--filter', $filter)
        if ($filterType -cne 'testName') { $argv += @('--filter_type', $filterType) }
        return $argv
    }
    if ($op -eq 'recompile') { return @('recompile', '--project-path', $project) }
    if ($op -eq 'screenshot-camera' -or $op -eq 'screenshot-sceneview') {
        $width = 1280; $height = 720
        if ($Parameters.Contains('width')) { $width = [int]$Parameters['width'] }
        if ($Parameters.Contains('height')) { $height = [int]$Parameters['height'] }
        $output = Resolve-OrchRecipeDeclaredOutputPath -Recipe $Recipe -Parameters $Parameters -Name 'png' -RunDir $RunDir -LabRoot $LabRoot
        if ($op -eq 'screenshot-camera') {
            $file = Join-Path $repo 'scripts\orch\recipes\unity\RecipeCameraShot.cs'
            $entry = 'RecipeCameraShot.Run'
            $camera = ''
            if ($Parameters.Contains('camera')) { $camera = [string]$Parameters['camera'] }
            $items = @($camera, [int]$width, [int]$height, [string]$output)
        } else {
            $file = Join-Path $repo 'scripts\orch\recipes\unity\RecipeSceneViewShot.cs'
            $entry = 'RecipeSceneViewShot.Run'
            $items = @([int]$width, [int]$height, [string]$output)
        }
        $argsJson = ConvertTo-Json -InputObject $items -Compress
        return @('command', 'run_script', '--project-path', $project, '--file', $file, '--entry', $entry, '--args', $argsJson)
    }
    if ($op -eq 'startup-ping') {
        return @('--background', '--factory-startup', '--disable-autoexec', '--python-expr', "import sys; print('RECIPE_OK')")
    }
    if ($op -eq 'dev-build') {
        return @('command', 'eval', 'return Zombera.Editor.Build.DevelopmentBuild.Queue();', '--project-path', $project)
    }
    if ($op -eq 'playtest-baseline') {
        return @('command', 'zombera_playtest_arm', '--project-path', $project, '--', '--mode', 'baseline')
    }
    if ($op -eq 'offline-lab') {
        if ((Test-Path function:Get-OrchRecipeOfflineLabRoots) -and (Test-Path function:Get-OrchRecipeOfflineLabCompileArgv)) {
            $roots = Get-OrchRecipeOfflineLabRoots -ProjectRoot $ProjectRoot
            return @(Get-OrchRecipeOfflineLabCompileArgv -TreeRoot $roots.TreeRoot)
        }
        return @()
    }
    if ($op -eq 'player-drive') {
        $source = $project
        if (-not [string]::IsNullOrWhiteSpace($ProjectRoot)) { $source = [IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\') }
        $buildDir = Join-Path $source 'artifacts\build\player'
        $code = 'return Zombera.Core.GameManager.Instance != null ? Zombera.Core.GameManager.Instance.CurrentState.ToString() : string.Empty;'
        return @(
            ('command runtime_status --runtime-path ' + $buildDir),
            ('command eval "' + $code + '" --runtime-path ' + $buildDir),
            ('command quit --runtime-path ' + $buildDir)
        )
    }
    if ($op -eq 'image-diff') { return @() }
    throw "unsupported recipe operation: $($Recipe.operation)"
}

function Get-OrchRecipeConsoleDelta {
    param([string] $Stdout)
    $document = ConvertFrom-OrchRecipeJsonText $Stdout
    $result = Get-OrchRecipeEnvelopeResult $document
    if ($null -eq $result -or $null -eq $result.PSObject.Properties['entries']) { return $null }
    $entries = @($result.entries)
    $lines = New-Object System.Collections.ArrayList
    $errors = 0; $warnings = 0
    foreach ($entry in $entries) {
        $level = [string]$entry.level
        $message = [string]$entry.message
        if ($level -match '(?i)^(error|exception|assert)') { $errors++ } elseif ($level -match '(?i)^warn') { $warnings++ }
        if ($message.Length -gt 4000) { $message = $message.Substring(0, 4000) + '...' }
        [void]$lines.Add(('[' + $level + '] ' + ($message -replace "`r?`n", ' ')))
    }
    return [pscustomobject]@{
        Entries = @($entries); Lines = @($lines); Errors = $errors; Warnings = $warnings
        Cursor = [string]$result.cursor; Dropped = [bool]$result.dropped; Reset = [bool]$result.reset
    }
}

function Test-OrchRecipeConsoleDelta {
    param([string] $Stdout, [string] $RunDir)
    $checks = New-Object System.Collections.ArrayList
    $data = Get-OrchRecipeConsoleDelta $Stdout
    if ($null -eq $data) {
        [void]$checks.Add((New-OrchRecipeCheck 'console.json' $false 'console delta is not a JSON result with entries'))
        return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'console-format'; Data = $null }
    }
    [void]$checks.Add((New-OrchRecipeCheck 'console.entries' $true "returned=$(@($data.Entries).Count)"))
    [void]$checks.Add((New-OrchRecipeCheck 'console.counts' $true "errors=$($data.Errors) warnings=$($data.Warnings)"))
    $cursorOk = ([string]$data.Cursor -match '^\d{1,10}$')
    [void]$checks.Add((New-OrchRecipeCheck 'console.cursor' $cursorOk $(if ($cursorOk) { '' } else { 'cursor is missing or malformed' })))
    if (-not [string]::IsNullOrWhiteSpace($RunDir)) {
        $ok = $true
        try {
            $json = [ordered]@{
                schema = 'orch.recipe.console-delta/1'
                errors = [int]$data.Errors; warnings = [int]$data.Warnings
                errorCount = [int]$data.Errors; warningCount = [int]$data.Warnings
                returned = @($data.Entries).Count; cursor = [string]$data.Cursor
                dropped = [bool]$data.Dropped; reset = [bool]$data.Reset
                entries = @($data.Entries)
            }
            Write-OrchRecipeTextArtifact (Join-Path $RunDir 'console-delta.json') ($json | ConvertTo-Json -Depth 8)
            Write-OrchRecipeTextArtifact (Join-Path $RunDir 'console-delta.txt') ((@($data.Lines) -join [Environment]::NewLine) + [Environment]::NewLine)
        } catch { $ok = $false }
        [void]$checks.Add((New-OrchRecipeCheck 'console.artifacts' $ok $(if ($ok) { '' } else { 'console delta files could not be written' })))
        if (-not $ok) { return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'console-artifact'; Data = $data } }
    }
    return [pscustomobject]@{ Ok = $cursorOk; Checks = @($checks); ErrorCode = $(if ($cursorOk) { '' } else { 'console-format' }); Data = $data }
}

function Get-OrchRecipeIntProperty {
    param($Object, [string[]] $Names)
    if ($null -eq $Object) { return $null }
    foreach ($name in $Names) {
        $prop = $Object.PSObject.Properties[$name]
        if ($null -eq $prop) { continue }
        $n = 0
        if ([int]::TryParse([string]$prop.Value, [ref]$n) -and $n -ge 0) { return $n }
    }
    return $null
}

function Find-OrchRecipeCountsObject {
    param($Object, [int] $Depth = 0)
    if ($null -eq $Object -or $Depth -gt 6) { return $null }
    if ($Object -is [System.Collections.IEnumerable] -and $Object -isnot [string]) {
        foreach ($item in $Object) { $found = Find-OrchRecipeCountsObject $item ($Depth + 1); if ($null -ne $found) { return $found } }
        return $null
    }
    if ($Object -isnot [pscustomobject]) { return $null }
    $names = @($Object.PSObject.Properties.Name)
    $hasPassed = ($names -contains 'passed') -or ($names -contains 'passCount') -or ($names -contains 'passedCount')
    $hasFailed = ($names -contains 'failed') -or ($names -contains 'failCount') -or ($names -contains 'failedCount')
    if ($hasPassed -and $hasFailed) { return $Object }
    foreach ($name in $names) { $found = Find-OrchRecipeCountsObject $Object.$name ($Depth + 1); if ($null -ne $found) { return $found } }
    return $null
}

function Get-OrchRecipeTestCounts {
    param([string] $Stdout)
    $document = ConvertFrom-OrchRecipeJsonText $Stdout
    $node = Find-OrchRecipeCountsObject (Get-OrchRecipeEnvelopeResult $document)
    if ($null -ne $node) {
        $passed = Get-OrchRecipeIntProperty $node @('passed', 'passCount', 'passedCount')
        $failed = Get-OrchRecipeIntProperty $node @('failed', 'failCount', 'failedCount')
        $skipped = Get-OrchRecipeIntProperty $node @('skipped', 'skipCount', 'skippedCount')
        $total = Get-OrchRecipeIntProperty $node @('total', 'totalCount', 'testsRun', 'testCount')
        if ($null -ne $passed -and $null -ne $failed) {
            if ($null -eq $skipped) { $skipped = 0 }
            if ($null -eq $total) { $total = $passed + $failed + $skipped }
            return [pscustomobject]@{ Ok = $true; Passed = [int]$passed; Failed = [int]$failed; Skipped = [int]$skipped; Total = [int]$total; Reason = '' }
        }
    }
    $text = [string]$Stdout
    $passed = $null; $failed = $null; $skipped = $null
    foreach ($pair in @(@('passed', 'passed'), @('failed', 'failed'), @('skipped', 'skipped'))) {
        $m = [regex]::Match($text, '(?i)\b' + $pair[0] + '\s*[=:]\s*(\d+)')
        if ($m.Success) { Set-Variable -Name $pair[1] -Value ([int]$m.Groups[1].Value) }
    }
    if ($null -ne $passed -and $null -ne $failed) {
        if ($null -eq $skipped) { $skipped = 0 }
        return [pscustomobject]@{ Ok = $true; Passed = [int]$passed; Failed = [int]$failed; Skipped = [int]$skipped; Total = [int]$passed + [int]$failed + [int]$skipped; Reason = '' }
    }
    $m = [regex]::Match($text, '(?i)Tests run:\s*(\d+)\s*,\s*Passed:\s*(\d+)\s*,\s*Failed:\s*(\d+)\s*,\s*Skipped:\s*(\d+)')
    if ($m.Success) {
        return [pscustomobject]@{ Ok = $true; Passed = [int]$m.Groups[2].Value; Failed = [int]$m.Groups[3].Value; Skipped = [int]$m.Groups[4].Value; Total = [int]$m.Groups[1].Value; Reason = '' }
    }
    return [pscustomobject]@{ Ok = $false; Passed = 0; Failed = 0; Skipped = 0; Total = 0; Reason = 'no passed/failed/skipped counts in the test result' }
}

function Test-OrchRecipeEditModeResult {
    param([string] $Stdout, [string] $RunDir, [string] $Filter, [int] $ProcessExit)
    $checks = New-Object System.Collections.ArrayList
    if ([string]$Stdout -match 'timed out after \d+ms') {
        $reason = 'unity CLI client timed out; tests may still run in the editor'
        [void]$checks.Add((New-OrchRecipeCheck 'tests.client-timeout' $false $reason))
        Write-OrchRecipeTextArtifact (Join-Path $RunDir 'editmode-tests.json') (([ordered]@{
            schema = 'orch.recipe.editmode-tests/1'; filter = [string]$Filter; ok = $false
            error = $reason; passed = 0; failed = 0; skipped = 0; total = 0
        }) | ConvertTo-Json -Depth 4)
        Write-OrchRecipeTextArtifact (Join-Path $RunDir 'editmode-tests.txt') "passed=0 failed=0 skipped=0`r`n"
        $counts = [pscustomobject]@{ Ok = $false; Passed = 0; Failed = 0; Skipped = 0; Total = 0; Reason = $reason }
        return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'client-timeout'; Counts = $counts }
    }
    $counts = Get-OrchRecipeTestCounts $Stdout
    if (-not $counts.Ok) {
        [void]$checks.Add((New-OrchRecipeCheck 'tests.format' $false $counts.Reason))
        Write-OrchRecipeTextArtifact (Join-Path $RunDir 'editmode-tests.json') (([ordered]@{
            schema = 'orch.recipe.editmode-tests/1'; filter = [string]$Filter; ok = $false
            error = [string]$counts.Reason; passed = 0; failed = 0; skipped = 0; total = 0
        }) | ConvertTo-Json -Depth 4)
        Write-OrchRecipeTextArtifact (Join-Path $RunDir 'editmode-tests.txt') "passed=0 failed=0 skipped=0`r`n"
        return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'tests-format'; Counts = $counts }
    }
    [void]$checks.Add((New-OrchRecipeCheck 'tests.counts' $true "passed=$($counts.Passed) failed=$($counts.Failed) skipped=$($counts.Skipped) total=$($counts.Total)"))
    $nonEmpty = ($counts.Total -gt 0)
    [void]$checks.Add((New-OrchRecipeCheck 'tests.matched' $nonEmpty $(if ($nonEmpty) { '' } else { 'the filter matched no tests' })))
    $noFailures = ($counts.Failed -eq 0)
    [void]$checks.Add((New-OrchRecipeCheck 'tests.failed' $noFailures $(if ($noFailures) { '' } else { "failed=$($counts.Failed)" })))
    $exitOk = ($ProcessExit -eq 0)
    [void]$checks.Add((New-OrchRecipeCheck 'tests.exit' $exitOk "exit=$ProcessExit"))
    try {
        $doc = [ordered]@{
            schema = 'orch.recipe.editmode-tests/1'; filter = [string]$Filter; ok = ($nonEmpty -and $noFailures -and $exitOk)
            passed = [int]$counts.Passed; failed = [int]$counts.Failed; skipped = [int]$counts.Skipped; total = [int]$counts.Total
            processExit = [int]$ProcessExit
        }
        Write-OrchRecipeTextArtifact (Join-Path $RunDir 'editmode-tests.json') ($doc | ConvertTo-Json -Depth 4)
        Write-OrchRecipeTextArtifact (Join-Path $RunDir 'editmode-tests.txt') ("passed=$($counts.Passed) failed=$($counts.Failed) skipped=$($counts.Skipped)`r`n")
    } catch {
        [void]$checks.Add((New-OrchRecipeCheck 'tests.artifacts' $false 'test result files could not be written'))
        return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'tests-artifact'; Counts = $counts }
    }
    if (-not $nonEmpty) { return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'no-tests'; Counts = $counts } }
    if (-not $noFailures) { return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'tests-failed'; Counts = $counts } }
    if (-not $exitOk) { return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'process-exit'; Counts = $counts } }
    return [pscustomobject]@{ Ok = $true; Checks = @($checks); ErrorCode = ''; Counts = $counts }
}

function Test-OrchRecipeClearResult {
    param($ProcessResult)
    if ($null -eq $ProcessResult) { return $false }
    $text = (Get-OrchRecipeResultText ([string]$ProcessResult.Stdout)).Text.Trim()
    $n = 0
    if (-not [int]::TryParse($text, [ref]$n)) { return $false }
    return ($n -ge 0)
}

function Invoke-OrchRecipeEditModeRun {
    param(
        $Recipe, [string] $Exe, $Plan, [string] $PlanPath, [string] $PlanHashBefore,
        [string] $RunDir, [DateTime] $RunStartUtc, $TotalClock, $GateRecord,
        [string] $TestTimeoutSeconds, [string] $TestIdentity, [string] $StdoutPath,
        [string] $StderrPath, [string] $ResultPath
    )
    $checks = New-Object System.Collections.ArrayList
    [void]$checks.Add((New-OrchRecipeCheck 'gate' $true ''))
    $timeout = if ([int]$TestTimeoutSeconds -gt 0) { [int]$TestTimeoutSeconds } else { [int]$Recipe.limits.timeoutSeconds }
    $clearTimeout = [Math]::Min(60, $timeout)
    $before = Invoke-OrchRecipeProcess -Exe $Exe -Arguments @($Plan.evalBeforeArgv) -WorkingDirectory $RunDir `
        -TimeoutSeconds $clearTimeout -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) `
        -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'eval-before.txt') ([string]$before.Stdout + [string]$before.Stderr)
    $beforeOk = ($before.Started -and -not $before.TimedOut -and -not $before.StdoutOverflow -and -not $before.StderrOverflow `
        -and $null -ne $before.ExitCode -and [int]$before.ExitCode -eq 0 -and (Test-OrchRecipeClearResult $before))
    [void]$checks.Add((New-OrchRecipeCheck 'scene-clear.before' $beforeOk $(if ($beforeOk) { '' } else { 'ClearForTests before did not succeed' })))
    $tests = $null; $validation = $null
    if ($beforeOk) {
        $tests = Invoke-OrchRecipeProcess -Exe $Exe -Arguments @($Plan.argv) -WorkingDirectory $RunDir `
            -TimeoutSeconds $timeout -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) `
            -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
        if ($tests.Started) { Write-OrchRecipeStreamEvidence -RunDir $RunDir -ProcessResult $tests }
        else {
            Write-OrchRecipeTextArtifact $StdoutPath ''
            Write-OrchRecipeTextArtifact $StderrPath ''
        }
        if ($tests.Started -and -not $tests.TimedOut -and -not $tests.StdoutOverflow -and -not $tests.StderrOverflow) {
            $validation = Test-OrchRecipeEditModeResult -Stdout ([string]$tests.Stdout) -RunDir $RunDir `
                -Filter ([string]$Plan.parameters['filter']) -ProcessExit ([int]$tests.ExitCode)
            foreach ($c in @($validation.Checks)) { [void]$checks.Add($c) }
        }
        if (-not $tests.Started) { [void]$checks.Add((New-OrchRecipeCheck 'process.start' $false 'test process did not start')) }
        elseif ($tests.TimedOut) { [void]$checks.Add((New-OrchRecipeCheck 'process.timeout' $false 'test process timed out')) }
        elseif ($tests.StdoutOverflow -or $tests.StderrOverflow) { [void]$checks.Add((New-OrchRecipeCheck 'output.bounded' $false 'test output exceeded the limit')) }
    } else {
        Write-OrchRecipeTextArtifact $StdoutPath ''
        Write-OrchRecipeTextArtifact $StderrPath ''
    }
    $after = Invoke-OrchRecipeProcess -Exe $Exe -Arguments @($Plan.evalAfterArgv) -WorkingDirectory $RunDir `
        -TimeoutSeconds $clearTimeout -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) `
        -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'eval-after.txt') ([string]$after.Stdout + [string]$after.Stderr)
    $afterOk = ($after.Started -and -not $after.TimedOut -and -not $after.StdoutOverflow -and -not $after.StderrOverflow `
        -and $null -ne $after.ExitCode -and [int]$after.ExitCode -eq 0 -and (Test-OrchRecipeClearResult $after))
    [void]$checks.Add((New-OrchRecipeCheck 'scene-clear.after' $afterOk $(if ($afterOk) { '' } else { 'ClearForTests after did not succeed' })))
    $status = 'passed'; $errorCode = ''
    if (-not $beforeOk) { $status = 'failed'; $errorCode = 'scene-clear-before' }
    elseif ($null -eq $tests -or -not $tests.Started) { $status = 'failed'; $errorCode = 'process-start' }
    elseif ($tests.TimedOut) { $status = 'timed-out'; $errorCode = 'timeout' }
    elseif ($tests.StdoutOverflow -or $tests.StderrOverflow) { $status = 'failed'; $errorCode = 'output-overflow' }
    elseif ($null -eq $validation -or -not $validation.Ok) { $status = 'failed'; $errorCode = $(if ($null -ne $validation) { [string]$validation.ErrorCode } else { 'tests-format' }) }
    elseif (-not $afterOk) { $status = 'failed'; $errorCode = 'scene-clear-after' }
    $endUtc = Get-OrchRecipeUtcNow
    $TotalClock.Stop()
    $result = New-OrchRecipeResultRecord -Status $status -ErrorCode $errorCode -Checks @($checks) `
        -Gate $GateRecord -RecipeId $Recipe.id -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore `
        -RunDir $RunDir -Process $tests -TotalMs ([int]$TotalClock.ElapsedMilliseconds) -ValidationMs 0 `
        -StartUtc $RunStartUtc -EndUtc $endUtc -StdoutPath $StdoutPath -StderrPath $StderrPath -ReportPath $null `
        -ResultPath $ResultPath -InputStable $true -ProjectOutput $null -ProjectOutputBackup $null
    $result.editmode = [ordered]@{
        filter = [string]$Plan.parameters['filter']
        clearBefore = $beforeOk; clearAfter = $afterOk
        passed = $(if ($null -ne $validation) { [int]$validation.Counts.Passed } else { 0 })
        failed = $(if ($null -ne $validation) { [int]$validation.Counts.Failed } else { 0 })
        skipped = $(if ($null -ne $validation) { [int]$validation.Counts.Skipped } else { 0 })
    }
    $result.planSha256After = Get-OrchRecipeSha256 $PlanPath
    $result.planUnchanged = ($result.planSha256After -ceq $PlanHashBefore)
    Write-OrchRecipeNewTextFile $ResultPath ($result | ConvertTo-Json -Depth 12)
    return [pscustomobject]@{ Result = $result; ExitCode = (Get-OrchRecipeExitCode $status) }
}

function Invoke-OrchRecipeToolRun {
    param(
        $Recipe, $Parameters, $Plan, [string] $PlanPath, [string] $PlanHashBefore,
        [string] $RunDir, [DateTime] $RunStartUtc, $TotalClock, $GateRecord, [string] $ResultPath
    )
    $checks = New-Object System.Collections.ArrayList
    [void]$checks.Add((New-OrchRecipeCheck 'gate' $true 'no slot needed'))
    $diff = Invoke-OrchRecipeImageDiff -PathA ([string]$Parameters['a']) -PathB ([string]$Parameters['b']) `
        -Threshold ([int]$Parameters['threshold']) -RunDir $RunDir -LabRoot ([string]$Plan.labRoot)
    foreach ($c in @($diff.Checks)) { [void]$checks.Add($c) }
    $status = if ($diff.Ok) { 'passed' } else { 'failed' }
    $errorCode = if ($diff.Ok) { '' } else { [string]$diff.ErrorCode }
    $endUtc = Get-OrchRecipeUtcNow
    $TotalClock.Stop()
    $result = New-OrchRecipeResultRecord -Status $status -ErrorCode $errorCode -Checks @($checks) `
        -Gate $GateRecord -RecipeId $Recipe.id -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore `
        -RunDir $RunDir -Process $null -TotalMs ([int]$TotalClock.ElapsedMilliseconds) -ValidationMs 0 `
        -StartUtc $RunStartUtc -EndUtc $endUtc -StdoutPath $null -StderrPath $null -ReportPath $null `
        -ResultPath $ResultPath -InputStable $true -ProjectOutput $null -ProjectOutputBackup $null
    $result.imageDiff = $diff.Data
    $result.planSha256After = Get-OrchRecipeSha256 $PlanPath
    $result.planUnchanged = ($result.planSha256After -ceq $PlanHashBefore)
    Write-OrchRecipeNewTextFile $ResultPath ($result | ConvertTo-Json -Depth 12)
    return [pscustomobject]@{ Result = $result; ExitCode = (Get-OrchRecipeExitCode $status) }
}

# The image-diff implementation is pure System.Drawing and lives in its own file.
$imageDiffPath = Join-Path $PSScriptRoot 'OrchRecipeImageDiff.ps1'
if ([IO.File]::Exists($imageDiffPath) -and -not (Test-Path function:Invoke-OrchRecipeImageDiff)) {
    . $imageDiffPath
}
