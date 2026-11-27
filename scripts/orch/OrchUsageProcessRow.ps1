# OrchUsageProcessRow.ps1 - the normalized process/history row used by the usage page,
# extracted from OrchUsagePage.ps1 to keep the page builder under the line limit.
# Windows PowerShell 5.1 only. Pure data; no I/O.

function New-OrchUsageProcessRow {
    param([string] $Title, [string] $Label, [string] $Sub, [string] $Id, [string] $Kind,
        [string] $Status, [bool] $Running, $StartEpochMs, $ElapsedSeconds, [string] $Note,
        [string] $Owner, [string] $Path, [string] $LastEvent, [string] $Summary,
        [string] $Branch = '', [string] $Folder = '', $Icons = @(), [bool] $Over = $false,
        [double] $OverRatio = 0, [bool] $OverRed = $false, $SuggestionSeconds = $null,
        [string] $Tool = '', [string] $Source = '', [string] $MailAddress = '', [int] $MailWaiting = 0, [int] $MailUrgent = 0)
    return [ordered]@{
        title = $Title; label = $Label; sub = $Sub; id = $Id; kind = $Kind
        status = $Status; running = $Running; startEpochMs = $StartEpochMs
        elapsedSeconds = $ElapsedSeconds; note = $Note; owner = $Owner; path = $Path
        lastEvent = $LastEvent; summary = $Summary; branch = $Branch; folder = $Folder
        icons = @($Icons); over = $Over; overRatio = $OverRatio; overRed = $OverRed
        suggestionSeconds = $SuggestionSeconds; tool = $Tool; source = $Source
        mailAddress = $MailAddress; mailWaiting = $MailWaiting; mailUrgent = $MailUrgent
    }
}
