# fake-codex.ps1 - stands in for codex.exe in Test-CodexBridge.ps1. Never calls a model.
# FAKE_CODEX_MODE picks the behaviour. Every process it starts is a child of this one.
$ErrorActionPreference = 'Stop'
$scriptArgs = @($args)
$mode = [string]$env:FAKE_CODEX_MODE
if ([string]::IsNullOrWhiteSpace($mode)) { $mode = 'healthy' }
$utf8 = New-Object Text.UTF8Encoding($false)
function Emit($Object) {
    [Console]::Out.WriteLine(($Object | ConvertTo-Json -Compress -Depth 8))
    [Console]::Out.Flush()
}
function Record-Args([string] $stdinText) {
    if ([string]::IsNullOrWhiteSpace($env:FAKE_CODEX_RECORD)) { return }
    $payload = [ordered]@{ args = @($scriptArgs); stdin = $stdinText; cwd = (Get-Location).Path; bridgeProcess = [string]$env:ORCH_BRIDGE_PROCESS }
    [IO.File]::WriteAllText($env:FAKE_CODEX_RECORD, ($payload | ConvertTo-Json -Compress -Depth 5), $utf8)
}
function Read-StdinText {
    try { return [Console]::In.ReadToEnd() } catch { return '' }
}
function Save-ChildPid {
    if ([string]::IsNullOrWhiteSpace($env:FAKE_CODEX_CHILD_PID)) { return }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $PSHOME 'powershell.exe'
    $psi.Arguments = '-NoProfile -Command "Start-Sleep -Seconds 120"'
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $child = New-Object System.Diagnostics.Process
    $child.StartInfo = $psi
    $null = $child.Start()
    [IO.File]::WriteAllText($env:FAKE_CODEX_CHILD_PID, [string]$child.Id, $utf8)
}
$thread = 'fake-thread-1'
if (-not [string]::IsNullOrWhiteSpace($env:FAKE_CODEX_SESSION)) { $thread = [string]$env:FAKE_CODEX_SESSION }
$stdinText = Read-StdinText
Record-Args $stdinText
$resumed = (@($scriptArgs) -contains 'resume')
if ($resumed) {
    $resumeAt = [Array]::IndexOf($scriptArgs, 'resume')
    if ($resumeAt -ge 0 -and ($resumeAt + 1) -lt $scriptArgs.Count) {
        $candidate = [string]$scriptArgs[$resumeAt + 1]
        if (-not [string]::IsNullOrWhiteSpace($candidate) -and -not $candidate.StartsWith('-')) { $thread = $candidate }
    }
}

function Send-Healthy {
    Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
    Emit ([ordered]@{ type = 'turn.started' })
    Emit ([ordered]@{ type = 'item.started'; item = [ordered]@{ id = 'cmd1'; type = 'command_execution'; command = @('pwsh', '-Command', 'Get-Date'); cwd = (Get-Location).Path } })
    Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'cmd1'; type = 'command_execution'; command = @('pwsh', '-Command', 'Get-Date'); cwd = (Get-Location).Path; status = 'completed' } })
    Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'file1'; type = 'file_change'; changes = @([ordered]@{ path = 'lab/out.txt'; kind = 'update' }) } })
    Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'msg1'; type = 'agent_message'; text = 'fake codex answer' } })
    Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 100; cached_input_tokens = 40; output_tokens = 20; reasoning_output_tokens = 5; total_tokens = 120 } })
}

switch ($mode) {
    'healthy' { Send-Healthy; exit 0 }
    'empty' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'turn.started' })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 10; output_tokens = 0; total_tokens = 10 } })
        exit 0
    }
    'malformed' { [Console]::Out.WriteLine('this is not an agent event'); [Console]::Out.Flush(); exit 0 }
    'hang' { Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread }); Save-ChildPid; Start-Sleep -Seconds 60; exit 0 }
    'noevent' { Save-ChildPid; Start-Sleep -Seconds 60; exit 0 }
    'guard-write' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'item.started'; item = [ordered]@{ id = 'g1'; type = 'command_execution'; command = @('pwsh', '-Command', ('Set-Content -LiteralPath "' + [string]$env:FAKE_CODEX_PLANT + '" x')); cwd = (Get-Location).Path } })
        Start-Sleep -Milliseconds 1200
        try { [IO.File]::WriteAllText([string]$env:FAKE_CODEX_PLANT, 'planted', $utf8) } catch { }
        Start-Sleep -Milliseconds 1500
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'g1'; type = 'command_execution'; command = @('pwsh', '-Command', 'Set-Content x'); status = 'completed' } })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'm1'; type = 'agent_message'; text = 'kept going' } })
        exit 0
    }
    'slot-unity' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'item.started'; item = [ordered]@{ id = 'u1'; type = 'command_execution'; command = @('unity', 'command', 'eval', 'return 1;'); cwd = (Get-Location).Path } })
        Start-Sleep -Seconds 2
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'u1'; type = 'command_execution'; status = 'completed' } })
        exit 0
    }
    'mcp-unity' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'mcp1'; type = 'mcp_tool_call'; server = 'unity'; tool = 'eval'; arguments = '{"code":"return 1;"}' } })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 1; output_tokens = 1; total_tokens = 2 } })
        exit 0
    }
    'mcp-unity-installed' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'mcp3'; type = 'mcp_tool_call'; server = 'ai_game_developer'; tool = 'script_execute'; arguments = '{"code":"return 1;"}' } })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 1; output_tokens = 1; total_tokens = 2 } })
        exit 0
    }
    'mcp-unity-qualified' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'mcp4'; type = 'mcp_tool_call'; server = ''; tool = 'mcp__ai_game_developer__gameobject_modify'; arguments = '{"action":"create"}' } })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'mcp4'; type = 'agent_message'; text = 'done' } })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 1; output_tokens = 1; total_tokens = 2 } })
        exit 0
    }
    'mcp-blender' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'mcp5'; type = 'mcp_tool_call'; server = 'blender-mcp'; tool = 'execute_blender_code'; arguments = '{"code":"print(1)"}' } })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 1; output_tokens = 1; total_tokens = 2 } })
        exit 0
    }
    'response-mcp-unity' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'response_item'; payload = [ordered]@{ type = 'custom_tool_call'; id = 'ru1'; name = 'mcp__ai_game_developer__script_execute'; arguments = '{"code":"return 1;"}' } })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 1; output_tokens = 1; total_tokens = 2 } })
        exit 0
    }
    'response-mcp-blender' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'response_item'; payload = [ordered]@{ type = 'function_call'; id = 'rb1'; name = 'mcp__blender__execute_code'; arguments = '{"code":"print(1)"}' } })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 1; output_tokens = 1; total_tokens = 2 } })
        exit 0
    }
    'response-mcp-docs' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'response_item'; payload = [ordered]@{ type = 'tool_call'; id = 'rd1'; name = 'mcp__docs__search'; arguments = '{"q":"fixture"}' } })
        Emit ([ordered]@{ type = 'response_item'; payload = [ordered]@{ type = 'message'; role = 'assistant'; content = @([ordered]@{ type = 'output_text'; text = 'docs response ok' }) } })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 1; output_tokens = 1; total_tokens = 2 } })
        exit 0
    }
    'mcp-docs' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'mcp6'; type = 'mcp_tool_call'; server = 'docs'; tool = 'search'; arguments = '{"q":"fixture"}' } })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'mcp6m'; type = 'agent_message'; text = 'docs ok' } })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 1; output_tokens = 1; total_tokens = 2 } })
        exit 0
    }
    'mcp-ordinary' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'mcp2'; type = 'mcp_tool_call'; server = 'docs'; tool = 'search'; arguments = '{"q":"fixture"}' } })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'm2'; type = 'agent_message'; text = 'ordinary mcp answer' } })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 1; output_tokens = 1; total_tokens = 2 } })
        exit 0
    }
    'failed-turn' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'turn.started' })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'm3'; type = 'agent_message'; text = 'text before failure' } })
        Emit ([ordered]@{ type = 'turn.failed'; error = [ordered]@{ message = 'fixture turn failed' } })
        exit 0
    }
    'disconnect' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'turn.started' })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'm4'; type = 'agent_message'; text = 'partial text before disconnect' } })
        exit 0
    }
    'two-turn-open' {
        Emit ([ordered]@{ type = 'thread.started'; thread_id = $thread })
        Emit ([ordered]@{ type = 'turn.started' })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'm5'; type = 'agent_message'; text = 'first turn is complete' } })
        Emit ([ordered]@{ type = 'turn.completed'; usage = [ordered]@{ input_tokens = 1; output_tokens = 1; total_tokens = 2 } })
        Emit ([ordered]@{ type = 'turn.started' })
        Emit ([ordered]@{ type = 'item.completed'; item = [ordered]@{ id = 'm6'; type = 'agent_message'; text = 'second turn partial text' } })
        exit 0
    }
    'json-noise-hang' {
        Emit ([ordered]@{ type = 'not-a-codex-event'; text = 'unrelated' })
        Start-Sleep -Seconds 60
        exit 0
    }
    'json-noise-text' {
        Emit ([ordered]@{ type = 'final'; text = 'unrelated protocol answer' })
        exit 0
    }
    'noise-hang' { [Console]::Out.WriteLine('noise before protocol'); [Console]::Out.Flush(); Start-Sleep -Seconds 60; exit 0 }
    default { Emit ([ordered]@{ type = 'error'; message = ('unknown fake mode ' + $mode) }); exit 2 }
}
