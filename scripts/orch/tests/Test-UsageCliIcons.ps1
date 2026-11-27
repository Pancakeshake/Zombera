# Test-UsageCliIcons.ps1 - icon order and missing-asset cases, dot-sourced by Test-UsageCli.ps1.


# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
function Test-Icons {
    Write-Host 'icons: provider first then blender; each data URI once; missing asset drops only that icon'
    $d = New-Case 'icons'
    $b = [DateTime]::UtcNow.AddMinutes(-10)
    $blender = '"C:\Program Files\Blender Foundation\Blender\blender.exe" -b'
    $runA = Join-Path $d ('bridge\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-424244')
    $runB = Join-Path $d ('bridge\' + ((Get-Date).AddSeconds(-1).ToString('yyyyMMdd-HHmmss')) + '-424245')
    $null = New-Item -ItemType Directory -Path $runA -Force
    $null = New-Item -ItemType Directory -Path $runB -Force
    Write-Text (Join-Path $runA 'task.txt') "# DeepSeek blender run`nbody`n"
    Write-Text (Join-Path $runB 'task.txt') "# DeepSeek git run`nbody`n"
    Write-JsonLines (Join-Path $runA 'events.ndjson') @(
        [ordered]@{ type = 'tool_call'; callId = 'ia'; utc = (Format-Stamp $b.AddSeconds(-120)); tool = 'Bash'; input = [ordered]@{ command = $blender } },
        [ordered]@{ type = 'tool_result'; callId = 'ia'; utc = (Format-Stamp $b) }
    )
    Write-JsonLines (Join-Path $runB 'events.ndjson') @(
        [ordered]@{ type = 'tool_call'; callId = 'ib'; utc = (Format-Stamp $b.AddSeconds(-45)); tool = 'Bash'; input = [ordered]@{ command = 'git log' } },
        [ordered]@{ type = 'tool_result'; callId = 'ib'; utc = (Format-Stamp $b) }
    )
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\blender.jsonl') @(
        (New-ToolUse 'ic' $blender (Format-Stamp $b.AddSeconds(-120))),
        (New-ToolResult 'ic' (Format-Stamp $b))
    )
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\git.jsonl') @(
        (New-ToolUse 'id' 'git status' (Format-Stamp $b.AddSeconds(-2))),
        (New-ToolResult 'id' (Format-Stamp $b))
    )
    $p = New-Page $d (Get-Vars $d)
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $procs = @($p.data.processes)
    $a = @($procs | Where-Object { [string]$_.kind -eq 'deepseek' -and [string]$_.id -eq ([IO.Path]::GetFileName($runA)) })[0]
    $bRow = @($procs | Where-Object { [string]$_.kind -eq 'deepseek' -and [string]$_.id -eq ([IO.Path]::GetFileName($runB)) })[0]
    $c = @($procs | Where-Object { [string]$_.kind -eq 'claude' -and [string]$_.id -eq 'blender' })[0]
    $e = @($procs | Where-Object { [string]$_.kind -eq 'claude' -and [string]$_.id -eq 'git' })[0]
    Check 'DeepSeek run with Blender has deepseek,blender in order' ($null -ne $a -and ((@($a.icons) -join ',')) -eq 'deepseek,blender') ($a | ConvertTo-Json -Depth 4)
    Check 'DeepSeek run without Blender has only deepseek' ($null -ne $bRow -and ((@($bRow.icons) -join ',')) -eq 'deepseek') ($bRow | ConvertTo-Json -Depth 4)
    Check 'Claude chat with Blender has claude,blender in order' ($null -ne $c -and ((@($c.icons) -join ',')) -eq 'claude,blender') ($c | ConvertTo-Json -Depth 4)
    Check 'Claude chat without Blender has only claude' ($null -ne $e -and ((@($e.icons) -join ',')) -eq 'claude') ($e | ConvertTo-Json -Depth 4)
    $slow = @($p.data.cli.slowest24 | Where-Object { [string]$_.source -eq 'deepseek' -and [string]$_.tool -eq 'blender' })[0]
    Check 'the slowest DeepSeek Blender call carries deepseek,blender' ($null -ne $slow -and ((@($slow.icons) -join ',')) -eq 'deepseek,blender') ($slow | ConvertTo-Json -Depth 4)
    Check 'each provider data URI appears exactly once' (([regex]::Matches($p.text, '\.ico-[a-z]+\{background-image:url\(data:image/png;base64,')).Count -eq 4)
    foreach ($n in @('claude', 'deepseek', 'blender', 'unity')) {
        Check ('.ico-' + $n + ' is defined exactly once') (([regex]::Matches($p.text, [regex]::Escape('.ico-' + $n + '{background-image'))).Count -eq 1)
    }
    $rowMatch = [regex]::Match($p.text, '<div class="cli-row" data-tool="blender">(.*?)</div></div>')
    $rowHtml = $rowMatch.Groups[1].Value
    $di = $rowHtml.IndexOf('ico-deepseek')
    $bi = $rowHtml.IndexOf('ico-blender')
    Check 'the server-rendered row orders deepseek before blender' ($rowMatch.Success -and $di -ge 0 -and $bi -gt $di) $rowHtml
}

function Test-IconsMissingAsset {
    Write-Host 'icons: deleting the Blender asset in a test-state copy drops only that icon'
    $src = Join-Path $labRoot 'scripts'
    $copyRoot = Assert-TestPath (Join-Path $StateRoot 'icons-copy')
    if (Test-Path -LiteralPath $copyRoot) { Remove-Item -LiteralPath $copyRoot -Recurse -Force }
    $null = New-Item -ItemType Directory -Path $copyRoot -Force
    Copy-Item -LiteralPath $src -Destination (Join-Path $copyRoot 'scripts') -Recurse -Force
    $asset = Join-Path $copyRoot 'scripts\orch\assets\blender-logo-64.png'
    Check 'the copied Blender asset exists before deletion' (Test-Path -LiteralPath $asset)
    Remove-Item -LiteralPath $asset -Force
    $copyOrch = Join-Path $copyRoot 'scripts\orch\orch.ps1'
    $d = Join-Path $StateRoot 'icons'
    $hostArgs = @($copyOrch, 'usage', '-Html', '-StateRoot', $d)
    $r = Wait-Host (Start-Host $hostArgs (Get-Vars $d)) 120
    Check 'the copied orch exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $page = Join-Path $d 'usage\index.html'
    if (-not (Test-Path -LiteralPath $page)) { Check 'the copied page exists' $false; return }
    $text = [IO.File]::ReadAllText($page)
    $m = [regex]::Match($text, '<script type="application/json" id="usage-data">(.*?)</script>')
    $data = $null
    try { $data = ConvertFrom-Json -InputObject $m.Groups[1].Value -ErrorAction Stop } catch { }
    Check 'the Blender icon class is gone from the copied page' (-not $text.Contains('.ico-blender{background-image'))
    Check 'the other three provider data URIs are still embedded' (([regex]::Matches($text, '\.ico-[a-z]+\{background-image:url\(data:image/png;base64,')).Count -eq 3)
    $runA = @($data.processes | Where-Object { [string]$_.kind -eq 'deepseek' -and ([string]$_.title).Contains('DeepSeek blender run') })[0]
    if ($null -eq $runA) { $runA = @($data.processes | Where-Object { [string]$_.kind -eq 'deepseek' } | Select-Object -First 1)[0] }
    Check 'a DeepSeek Blender run keeps deepseek and drops blender' ($null -ne $runA -and ((@($runA.icons) -join ',')) -eq 'deepseek') ($runA | ConvertTo-Json -Depth 4)
    Check 'no other icon is lost' ($text.Contains('.ico-claude{background-image') -and $text.Contains('.ico-deepseek{background-image') -and $text.Contains('.ico-unity{background-image'))
}

function Test-UnityIcons {
    Write-Host 'icons: editor job, holder and unity CLI rows carry unity; a DeepSeek row does not'
    $d = New-Case 'unity-icons'
    $now = [DateTime]::UtcNow
    $job = "job=playtest: unity icon`nrunning=false`nok=true`ntotalMs=1200`nstartedUtc=" +
        (Format-Stamp $now.AddMinutes(-3)) + "`nfinishedUtc=" + (Format-Stamp $now.AddMinutes(-2)) + "`n"
    Write-Text (Join-Path $d 'last-job.txt') $job
    Write-JsonLines (Join-Path $d 'events.jsonl') @(
        [ordered]@{ seq = 1; utc = (Format-Stamp $now.AddMinutes(-2)); actor = 'tester'; cmd = 'queue.book'; id = 'u1'; owner = 'agent'; kind = 'editor'; booking = 'playtest: unity icon' },
        [ordered]@{ seq = 2; utc = (Format-Stamp $now.AddMinutes(-2)); actor = 'tester'; cmd = 'queue.go'; id = 'u1' }
    )
    $record = [ordered]@{
        source = 'orch'; sourceId = 'orch'; file = 'events.jsonl'; tool = 'unity'; command = 'command eval'
        startUtc = (Format-Stamp $now.AddMinutes(-1)); durationMs = 1000; exit = 0; timed = $true; seenUtc = (Format-Stamp $now)
    }
    Write-Text (Join-Path $d 'usage\cli.json') (ConvertTo-Json -InputObject ([ordered]@{ version = 1; records = @($record) }) -Depth 6)
    $run = Join-Path (Join-Path $d 'bridge') ((Get-Date).ToString('yyyyMMdd-HHmmss') + '-2600001')
    $null = New-Item -ItemType Directory -Path $run -Force
    Write-Text (Join-Path $run 'task.txt') "# DeepSeek plain run`nbody`n"
    $p = New-Page $d (Get-Vars $d)
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $editor = @($p.data.processes | Where-Object { [string]$_.title -eq 'editor job' })[0]
    $holder = @($p.data.processes | Where-Object { [string]$_.title -eq 'editor slot' })[0]
    $unityRow = @($p.data.cli.top50 | Where-Object { [string]$_.tool -eq 'unity' })[0]
    $deep = @($p.data.processes | Where-Object { [string]$_.kind -eq 'deepseek' })[0]
    Check 'the editor job row carries the unity icon' ($null -ne $editor -and (@($editor.icons) -contains 'unity')) ($editor | ConvertTo-Json -Depth 4)
    Check 'the holder row carries the unity icon' ($null -ne $holder -and (@($holder.icons) -contains 'unity')) ($holder | ConvertTo-Json -Depth 4)
    Check 'a unity-tool CLI row carries the unity icon' ($null -ne $unityRow -and (@($unityRow.icons) -contains 'unity')) ($unityRow | ConvertTo-Json -Depth 4)
    Check 'a DeepSeek row does not carry the unity icon' ($null -ne $deep -and -not (@($deep.icons) -contains 'unity')) ($deep | ConvertTo-Json -Depth 4)
}
