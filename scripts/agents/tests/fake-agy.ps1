# Fake Antigravity CLI (`agy.exe`) fixture for offline bridge contract tests.
# Windows PowerShell 5.1 only. Reads stdin, records argv/stdin, emits stream-json NDJSON.
$ErrorActionPreference = 'Stop'
$utf8 = New-Object Text.UTF8Encoding($false)
$stdinText = ''
try { $stdinText = [Console]::In.ReadToEnd() } catch { $stdinText = '' }

$cliArgs = @($args | ForEach-Object { [string]$_ })
$model = 'gemini-4-hydrogen-high'
$resume = ''
for ($i = 0; $i -lt $cliArgs.Count; $i++) {
    if ($cliArgs[$i] -eq '--model' -and ($i + 1) -lt $cliArgs.Count) { $model = $cliArgs[$i + 1]; $i++ }
    elseif ($cliArgs[$i] -eq '--resume' -and ($i + 1) -lt $cliArgs.Count) { $resume = $cliArgs[$i + 1]; $i++ }
}
$convId = if (-not [string]::IsNullOrWhiteSpace($resume)) { $resume } else { 'fake-agy-conv-001' }

if (-not [string]::IsNullOrWhiteSpace($env:FAKE_AGY_RECORD)) {
    $rec = [ordered]@{
        args = @($cliArgs)
        stdin = $stdinText
        cwd = (Get-Location).Path
        hasParentConv = -not [string]::IsNullOrWhiteSpace($env:ANTIGRAVITY_CONVERSATION_ID)
        bridgeFlag = [string]$env:ORCH_BRIDGE_PROCESS
    }
    [IO.File]::WriteAllText($env:FAKE_AGY_RECORD, (ConvertTo-Json -InputObject $rec -Depth 6), $utf8)
}

function Emit-Line($Obj) {
    [Console]::Out.WriteLine((ConvertTo-Json -InputObject $Obj -Compress -Depth 8))
    [Console]::Out.Flush()
}

$mode = if ([string]::IsNullOrWhiteSpace($env:FAKE_AGY_MODE)) { 'healthy' } else { $env:FAKE_AGY_MODE }
$reply = if ([string]::IsNullOrWhiteSpace($env:FAKE_AGY_REPLY)) { 'REPLY: fake antigravity ok' } else { $env:FAKE_AGY_REPLY }

Emit-Line ([ordered]@{
    event = 'init'
    conversation_id = $convId
    init = [ordered]@{ model = $model; cwd = (Get-Location).Path; permission_mode = 'always-proceed' }
})
Emit-Line ([ordered]@{
    event = 'step_update'
    step_update = [ordered]@{ conversation_id = $convId; step_index = 1; state = 'DONE'; step_type = 'user_input' }
})

switch ($mode) {
    'tool-write' {
        $target = Join-Path (Get-Location).Path 'created.txt'
        Emit-Line ([ordered]@{
            event = 'step_update'
            step_update = [ordered]@{
                conversation_id = $convId; step_index = 2; state = 'ACTIVE'; step_type = 'tool'
                tool_name = 'write_file'
                tool_info = [ordered]@{ name = 'write_file'; parameters = [ordered]@{ Path = $target } }
            }
        })
        [IO.File]::WriteAllText($target, 'hello from fake agy', $utf8)
        Emit-Line ([ordered]@{
            event = 'step_update'
            step_update = [ordered]@{
                conversation_id = $convId; step_index = 2; state = 'DONE'; step_type = 'tool'
                tool_name = 'write_file'
                tool_info = [ordered]@{ name = 'write_file'; parameters = [ordered]@{ Path = $target }; output = 'ok' }
            }
        })
        Emit-Line ([ordered]@{
            event = 'result'
            result = [ordered]@{
                conversation_id = $convId; status = 'SUCCESS'; response = $reply; num_turns = 1
                usage = [ordered]@{ input_tokens = 120; output_tokens = 30; cache_read_tokens = 10; thinking_tokens = 5; total_tokens = 150 }
            }
        })
        exit 0
    }
    'guard-protected-write' {
        $badPath = [string]$env:FAKE_AGY_PROTECTED_TARGET
        Emit-Line ([ordered]@{
            event = 'step_update'
            step_update = [ordered]@{
                conversation_id = $convId; step_index = 2; state = 'ACTIVE'; step_type = 'tool'
                tool_name = 'write_file'
                tool_info = [ordered]@{ name = 'write_file'; parameters = [ordered]@{ Path = $badPath } }
            }
        })
        Start-Sleep -Seconds 3
        exit 0
    }
    'guard-unity-cmd' {
        Emit-Line ([ordered]@{
            event = 'step_update'
            step_update = [ordered]@{
                conversation_id = $convId; step_index = 2; state = 'ACTIVE'; step_type = 'tool'
                tool_name = 'run_command'
                tool_info = [ordered]@{ name = 'run_command'; parameters = [ordered]@{ CommandLine = 'unity command status' } }
            }
        })
        Start-Sleep -Seconds 3
        exit 0
    }
    'error' {
        Emit-Line ([ordered]@{
            event = 'result'
            result = [ordered]@{
                conversation_id = $convId; status = 'ERROR'; error = 'simulated upstream failure'; response = ''
            }
        })
        exit 0
    }
    'incomplete-turn' {
        Emit-Line ([ordered]@{
            event = 'step_update'
            step_update = [ordered]@{
                conversation_id = $convId; step_index = 2; state = 'ACTIVE'; step_type = 'agent_response'
                text_delta = 'partial unfinished reply'
            }
        })
        exit 0
    }
    default {
        Emit-Line ([ordered]@{
            event = 'step_update'
            step_update = [ordered]@{
                conversation_id = $convId; step_index = 2; state = 'ACTIVE'; step_type = 'agent_response'
                text_delta = $reply
            }
        })
        Emit-Line ([ordered]@{
            event = 'step_update'
            step_update = [ordered]@{
                conversation_id = $convId; step_index = 2; state = 'DONE'; step_type = 'agent_response'
                usage = [ordered]@{ input_tokens = 100; output_tokens = 25; cache_read_tokens = 20; thinking_tokens = 8; total_tokens = 125 }
            }
        })
        Emit-Line ([ordered]@{
            event = 'result'
            result = [ordered]@{
                conversation_id = $convId; status = 'SUCCESS'; response = $reply; num_turns = 1
                usage = [ordered]@{ input_tokens = 100; output_tokens = 25; cache_read_tokens = 20; thinking_tokens = 8; total_tokens = 125 }
            }
        })
        exit 0
    }
}
