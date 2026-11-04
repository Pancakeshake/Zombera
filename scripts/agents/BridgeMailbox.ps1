# BridgeMailbox.ps1 - bind a bridge run to a mailbox address and deliver at run end.
# Dot-sourced by Invoke-DeepSeek.ps1. The store and resume logic stay in scripts\orch.

. (Join-Path (Split-Path $PSScriptRoot -Parent) 'orch\OrchMailCommand.ps1')

function Get-BridgeMailStateRoot {
    param([string] $StateRoot)
    return (Resolve-OrchRootInfo -StateRoot $StateRoot).Root
}

function Register-BridgeMailboxRun {
    param([string] $StateRoot, [string] $Address, [string] $RunDir)
    Assert-OrchMailAddress $Address -AllowOrchestrator | Out-Null
    $root = Get-BridgeMailStateRoot $StateRoot
    $null = Initialize-OrchMailAddress $root $Address
    [IO.File]::WriteAllText((Join-Path $RunDir 'address.txt'), $Address, (New-Object Text.UTF8Encoding($false)))
    $lock = Enter-OrchLock $root
    try { Set-OrchMailActive $root $Address $PID $RunDir }
    finally { Exit-OrchLock $lock }
    return $root
}

function Complete-BridgeMailboxRun {
    param([string] $Root, [string] $Address, [string] $RunDir, [string] $SessionId,
        [string] $LabRoot, [string] $WorkDir, [string] $TaskFile, [int] $ExitCode)
    $null = Initialize-OrchMailAddress $Root $Address
    $lock = Enter-OrchLock $Root
    try {
        if (-not [string]::IsNullOrWhiteSpace($SessionId)) {
            $session = [ordered]@{
                sessionId = $SessionId; labRoot = $LabRoot; workDir = $WorkDir; taskFile = $TaskFile
                lastRunDir = $RunDir; lastExit = $ExitCode; utc = (Get-OrchMailUtc)
            }
            Set-OrchMailSession $Root $Address $session
        }
        Clear-OrchMailActive $Root $Address $PID
    }
    finally { Exit-OrchLock $lock }
    if ($Address -ceq 'orchestrator') { return }
    try {
        $result = Invoke-OrchMailDeliver $Root $Address $RunDir $env:ORCH_MAIL_DSH_ENTRY
        foreach ($line in @($result.Text)) { if ($line -and $line -ne 'mail: nothing to deliver') { Write-Trace "[mail] $line" } }
    } catch {
        Write-Trace "[mail] WARNING run-end delivery failed: $($_.Exception.Message)"
    }
}
