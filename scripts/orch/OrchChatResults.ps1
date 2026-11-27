# OrchChatResults.ps1 - one dot-source entry point for the result-card and search helpers.
# Root wires GET /api/chat-jobs and GET /api/chat-search to the two functions below.
# Read-only: no writes, launches, network or model calls. Windows PowerShell 5.1 only.
if (-not (Test-Path function:Get-OrchChatJobsData)) {
    . (Join-Path $PSScriptRoot 'OrchChatJobs.ps1')
}
if (-not (Test-Path function:Search-OrchChatData)) {
    . (Join-Path $PSScriptRoot 'OrchChatSearch.ps1')
}
