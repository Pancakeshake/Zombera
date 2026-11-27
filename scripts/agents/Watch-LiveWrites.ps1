<#
.SYNOPSIS
    Writes every change under some folders to an NDJSON file, at idle priority. Reports only; it stops nothing.

.DESCRIPTION
    Started by LiveGuard.ps1 for a lab-only bridge run, which reads the file and decides. A file
    change event says nothing about who made it, so this script cannot and does not attribute.
    -Root is a ';'-separated list; -MaxEvents applies to each root, so a flood in artifacts cannot
    blind the watch on Assets. Exits by itself when the parent process has gone.
#>
param(
    [Parameter(Mandatory = $true)] [string] $Root,
    [Parameter(Mandatory = $true)] [string] $OutFile,
    [Parameter(Mandatory = $true)] [int] $ParentPid,
    [int] $MaxEvents = 2000
)

$ErrorActionPreference = 'Stop'

function Write-Line($record) {
    $text = ($record | ConvertTo-Json -Compress) + "`r`n"
    for ($try = 0; $try -lt 40; $try++) {
        try { [System.IO.File]::AppendAllText($OutFile, $text); return }
        catch { Start-Sleep -Milliseconds 50 }
    }
}

function Write-Change([int] $Index, $sourceArgs) {
    $path = $sourceArgs.FullPath
    $change = [string]$sourceArgs.ChangeType
    # A folder's Changed only repeats the news about a file inside it.
    if ($change -eq 'Changed' -and [System.IO.Directory]::Exists($path)) { return }
    $key = "$change|$path"
    $now = Get-Date
    if ($key -eq $script:lastKey -and ($now - $script:lastTime).TotalSeconds -lt 1) { return }
    $script:lastKey = $key
    $script:lastTime = $now
    $script:written[$Index]++
    if ($script:written[$Index] -gt $MaxEvents) {
        if ($script:written[$Index] -eq $MaxEvents + 1) { Write-Line ([ordered]@{ type = 'capped'; time = $now.ToString('o'); max = $MaxEvents; root = $roots[$Index] }) }
        return
    }
    Write-Line ([ordered]@{ type = 'write'; time = $now.ToString('o'); change = $change; path = $path })
}

$roots = @($Root -split ';' | Where-Object { $_.Trim() })
$script:lastKey = ''
$script:lastTime = Get-Date
$script:written = New-Object 'int[]' $roots.Count

$watchers = for ($i = 0; $i -lt $roots.Count; $i++) {
    $watcher = New-Object System.IO.FileSystemWatcher($roots[$i])
    $watcher.IncludeSubdirectories = $true
    $watcher.InternalBufferSize = 65536
    $watcher.NotifyFilter = [System.IO.NotifyFilters]'FileName, DirectoryName, LastWrite, Size'
    foreach ($name in 'Changed', 'Created', 'Deleted', 'Renamed', 'Error') {
        $null = Register-ObjectEvent -InputObject $watcher -EventName $name -SourceIdentifier "live-$i-$name"
    }
    $watcher.EnableRaisingEvents = $true
    $watcher
}
Write-Line ([ordered]@{ type = 'ready'; time = (Get-Date).ToString('o'); root = $Root; pid = $PID })

# Lowered only now, so a busy machine cannot hold back the ready line. The kernel keeps
# changes for us while starved; only a buffer overflow loses any, and that is reported.
(Get-Process -Id $PID).PriorityClass = 'Idle'

try { $parent = [Diagnostics.Process]::GetProcessById($ParentPid) }
catch [ArgumentException] { exit 0 }
while (-not $parent.HasExited) {
    $null = Wait-Event -Timeout 1
    foreach ($e in @(Get-Event)) {
        $id = [regex]::Match($e.SourceIdentifier, '^live-(\d+)-(\w+)$')
        if (-not $id.Success) { }
        elseif ($id.Groups[2].Value -eq 'Error') {
            Write-Line ([ordered]@{ type = 'overflow'; time = (Get-Date).ToString('o'); message = "$($e.SourceEventArgs.GetException().Message)" })
        }
        else { Write-Change ([int]$id.Groups[1].Value) $e.SourceEventArgs }
        Remove-Event -EventIdentifier $e.EventIdentifier
    }
}
