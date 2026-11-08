# OrchRecipeLongJobsReport.ps1 - bounded extraction of the play-test fields the long recipe reports.

function ConvertTo-OrchRecipeNullableDouble {
    param($Value)
    if ($null -eq $Value) { return $null }
    return [double]$Value
}

function Get-OrchRecipePropertyDouble {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $null }
    if ($null -eq $Object.PSObject.Properties[$Name]) { return $null }
    return (ConvertTo-OrchRecipeNullableDouble $Object.$Name)
}

function Get-OrchRecipePlaytestFields {
    param($Document)
    $fields = [ordered]@{
        Ok = $false; Outcome = $null; JoinedMs = $null; FpsMedian = $null
        SettleSeconds = $null; SettleFrames = $null
        MainThreadMsP50 = $null; MainThreadMsMean = $null; OutcomeOk = $false
    }
    if ($null -eq $Document) { return [pscustomobject]$fields }
    $fields.Ok = $true
    if ($null -ne $Document.PSObject.Properties['outcome']) { $fields.Outcome = [string]$Document.outcome }
    $fields.JoinedMs = Get-OrchRecipePropertyDouble $Document 'joinedMs'
    $settle = $null
    if ($null -ne $Document.PSObject.Properties['settlePhase']) { $settle = $Document.settlePhase }
    $fields.FpsMedian = Get-OrchRecipePropertyDouble $settle 'fpsMedian'
    if ($null -ne $settle -and $null -ne $settle.PSObject.Properties['frames']) {
        $fields.SettleFrames = [int]$settle.frames
    }
    if ($null -ne $Document.PSObject.Properties['options'] -and
        $null -ne $Document.options.PSObject.Properties['settleSeconds']) {
        $fields.SettleSeconds = [double]$Document.options.settleSeconds
    }
    $counter = Get-OrchRecipeMainThreadCounter $Document
    if ($null -ne $counter -and [bool]$counter.available) {
        $fields.MainThreadMsP50 = Get-OrchRecipePropertyDouble $counter 'p50'
        $fields.MainThreadMsMean = Get-OrchRecipePropertyDouble $counter 'mean'
    }
    $fields.OutcomeOk = ([string]$fields.Outcome -ceq 'joined+settled')
    return [pscustomobject]$fields
}
