# OrchOllamaWorker.ps1 - one fleet `ollama` job: text in, text out, no tools.
# Windows PowerShell 5.1 only. It calls the one seam and writes the reply + timings
# to -ResultFile, then echoes a bridge-shaped JSON record on stdout for the fleet.

param(
    [Parameter(Mandatory = $true)][string] $Model,
    [Parameter(Mandatory = $true)][string] $PromptFile,
    [Parameter(Mandatory = $true)][string] $ResultFile,
    [string] $Root = '',
    [string] $JobId = '',
    [string] $Backend = '',
    [int] $TimeoutSec = 900,
    [int] $MaxQueueMs = 0
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'OrchOllama.ps1')
. (Join-Path $PSScriptRoot 'OrchOllamaBenchProbe.ps1')

$exitCode = 1
$reply = ''
$errorText = ''
$timings = $null
$wallMs = $null
$queueMs = $null
$overheadMs = $null
$busy = $false
$clock = [Diagnostics.Stopwatch]::StartNew()
try {
    if (-not [IO.File]::Exists($PromptFile)) { throw "prompt file does not exist: $PromptFile" }
    $prompt = [IO.File]::ReadAllText($PromptFile, [Text.Encoding]::UTF8)
    $result = Invoke-OrchOllamaChat -Model $Model -Messages @(@{ role = 'user'; content = $prompt }) -TimeoutSec $TimeoutSec -Root $Root -Backend $Backend
    $clock.Stop()
    $wallMs = [math]::Round($clock.Elapsed.TotalMilliseconds, 1)
    $reply = [string]$result.reply
    $timings = $result.timings
    $queueMs = Get-OrchOllamaQueueMs -WallMs $wallMs -LoadMs $timings.loadMs -PromptEvalMs $timings.promptEvalMs -EvalMs $timings.evalMs
    $overheadMs = Get-OrchOllamaQueueMs -WallMs $wallMs -ServerTotalMs $timings.totalMs
    if ($result.ok) {
        if ($MaxQueueMs -gt 0 -and $null -ne $queueMs -and [double]$queueMs -gt $MaxQueueMs) {
            $busy = $true
            $errorText = "ollama busy: queue $queueMs ms > maxQueueMs $MaxQueueMs ms"
        } else { $exitCode = 0 }
    } else { $errorText = [string]$result.error }
} catch {
    try { $clock.Stop() } catch { }
    $wallMs = [math]::Round($clock.Elapsed.TotalMilliseconds, 1)
    $errorText = $_.Exception.Message
}

$record = [ordered]@{
    jobId = $JobId; kind = 'ollama'; model = $Model; backend = $Backend; ok = ($exitCode -eq 0)
    exitCode = $exitCode; final = $reply; reply = $reply; error = $errorText
    wallMs = $wallMs; queueMs = $queueMs; overheadMs = $overheadMs; busy = $busy
    promptEvalCount = $(if ($null -ne $timings) { [long]$timings.promptEvalCount } else { 0 })
    evalCount = $(if ($null -ne $timings) { [long]$timings.evalCount } else { 0 })
    timings = $timings; resultFile = $ResultFile; finishedUtc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}
try {
    $dir = [IO.Path]::GetDirectoryName($ResultFile)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($ResultFile, ((ConvertTo-Json -InputObject $record -Depth 10) + "`n"), (New-Object Text.UTF8Encoding($false)))
} catch { }
[Console]::Out.WriteLine((ConvertTo-Json -InputObject $record -Depth 10 -Compress))
exit $exitCode
