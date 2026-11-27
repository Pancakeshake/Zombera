# OrchCodexIdentity.ps1 - stable Codex mailbox identity, independent of the row title.
# The current desktop orchestrator thread keeps the shared coordinating address. Any
# other Codex session gets a unique session-derived address, so a rename cannot move it.
# Windows PowerShell 5.1 only.

$script:OrchCodexOrchestratorSession = '01a1b31e-c9bc-72e3-910d-6b5ba409f798'
$script:OrchCodexOrchestratorAddress = 'codex-orch'

function Get-OrchCodexCurrentSessionId {
    return $script:OrchCodexOrchestratorSession
}

function Get-OrchCodexAddress {
    param([string] $SessionId)
    $id = ([string]$SessionId).Trim().ToLowerInvariant()
    if ([string]::IsNullOrWhiteSpace($id)) { return '' }
    if ($id -eq $script:OrchCodexOrchestratorSession) { return $script:OrchCodexOrchestratorAddress }
    $compact = [regex]::Replace($id, '[^a-z0-9]', '')
    if ([string]::IsNullOrWhiteSpace($compact)) { return '' }
    $address = 'codex-' + $compact
    if ($address.Length -gt 40) { $address = $address.Substring(0, 40).TrimEnd('-') }
    return $address
}

function Test-OrchCodexAddress {
    param([string] $Address)
    if ([string]::IsNullOrWhiteSpace($Address)) { return $false }
    return ($Address -cmatch '^codex-[a-z0-9-]{1,34}$')
}
