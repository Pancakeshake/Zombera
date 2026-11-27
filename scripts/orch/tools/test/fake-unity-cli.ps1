# Test-only fake CLI. It never contacts Unity. It simulates the enable call and then
# sleeps on the read so the adapter's OrchProcessTree timeout path can be exercised.
$ErrorActionPreference = 'Stop'
$callLog = $env:FAKE_CLI_CALL_LOG
if (-not [string]::IsNullOrWhiteSpace($callLog)) {
    [IO.File]::AppendAllText($callLog, "called`n", (New-Object System.Text.UTF8Encoding($false)))
}
$tool = ''
if ($args.Count -ge 2 -and $args[0] -eq 'run-tool') { $tool = [string]$args[1] }

if ($tool -eq 'tool-set-enabled-state') {
    [Console]::Out.Write('{"result":{"Success":{"editor-application-get-state":true}}}')
    exit 0
}

if ($tool -eq 'editor-application-get-state') {
    $current = [System.Diagnostics.Process]::GetCurrentProcess()
    $powershell = $current.MainModule.FileName
    $sleeper = Start-Process -FilePath $powershell `
        -ArgumentList '-NoProfile', '-NonInteractive', '-Command', 'Start-Sleep -Seconds 30' `
        -PassThru -WindowStyle Hidden
    $marker = $env:FAKE_CLI_CHILD_FILE
    if (-not [string]::IsNullOrWhiteSpace($marker)) {
        $selfStart = [datetime]::MinValue
        try {
            $row = Get-CimInstance Win32_Process -Filter "ProcessId = $($current.Id)" -ErrorAction Stop
            if ($null -ne $row) { $selfStart = [datetime]$row.CreationDate }
        }
        catch { }
        $payload = [ordered]@{
            self      = $current.Id
            selfStart = $selfStart.ToString('o')
            child     = $sleeper.Id
        }
        [IO.File]::WriteAllText($marker, ($payload | ConvertTo-Json -Compress), (New-Object System.Text.UTF8Encoding($false)))
    }
    Start-Sleep -Seconds 30
    exit 0
}

[Console]::Out.Write('{"result":{}}')
exit 0
