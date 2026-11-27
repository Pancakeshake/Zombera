# OrchChatDeepSeekRow.ps1 - provider-aware DeepSeek/Codex bridge row factory, extracted
# from OrchChatDeepSeek.ps1 to keep the reader under the repository line limit.
# Windows PowerShell 5.1 only. Pure data; no file or process access.

function New-OrchChatDeepSeekRow {
    param(
        [string] $Name, [string] $Title, [string] $State, [string] $LastUtc,
        [string] $Parent, [string] $Kind, [string] $Thread = '', [string] $Run = '',
        [bool] $Pending = $false, [bool] $ReadOnly = $true, [string] $Carrier = 'deepseek',
        [datetime] $Now = [DateTime]::UtcNow
    )
    $older = $false
    if ($State -ne 'running') {
        $date = ConvertTo-OrchChatDeepSeekDate $LastUtc
        $older = $true
        if ($null -ne $date) { $older = ($date -lt $Now.ToUniversalTime().AddHours(-24)) }
    }
    return [ordered]@{
        name = $Name; title = $(if (Test-Path function:Limit-OrchChatDeepSeekLabText) { Limit-OrchChatDeepSeekLabText -Text $Title -Limit 160 } else { $Title }); state = $State; carrier = $Carrier; driver = $Carrier
        lastUtc = $LastUtc; status = ''; parent = $Parent; depth = 0
        spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''; sessionId = ''; cliSessionId = ''
        model = ''; isArchived = $false; isOlder = [bool]$older; readOnly = [bool]$ReadOnly
        kind = $Kind; thread = $Thread; run = $Run; cwd = ''; pending = [bool]$Pending; provider = $Carrier
    }
}
