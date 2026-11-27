# OrchServeCliHistory.ps1 - authenticated, bounded HTTP adapter for retained CLI history.
# This adapter reads only the configured state root and never starts actions or collectors.
if (-not (Test-Path function:Get-OrchCliHistoryDataset)) { . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1') }
if (-not (Test-Path function:Get-OrchCliHistoryCached)) { . (Join-Path $PSScriptRoot 'OrchCliHistorySnapshot.ps1') }

function Get-OrchServeCliHistoryQueryValue {
    param($Query, [string] $Name)
    $values = $Query.GetValues($Name)
    if ($null -eq $values) { return [pscustomobject]@{ Present=$false; Value='' } }
    if ($values.Count -ne 1) { throw ('duplicate ' + $Name + ' query parameter') }
    return [pscustomobject]@{ Present=$true; Value=[string]$values[0] }
}

function New-OrchServeCliHistoryError {
    param([int] $Code, [string] $Message, [int] $Offset = 0)
    return [pscustomobject]@{
        Code = $Code
        Body = [ordered]@{
            ok=$false; rows=@(); total=0; offset=$Offset; nextOffset=$null; frequent=@()
            scope='retained CLI telemetry'; notice=$Message
        }
    }
}

function Invoke-OrchServeCliHistory {
    param($Request, [string] $Root, [int] $Port)
    if (-not (Test-OrchServeOrigin -Origin $Request.Headers['Origin'] -Port $Port) -or
        -not (Test-OrchServeToken -Token $Request.Headers['X-Orch-Token'] -Expected $script:OrchServeToken)) {
        return (New-OrchServeCliHistoryError 403 'forbidden token or origin')
    }
    if ([string]$Request.Url.Query.Length -gt 512) { return (New-OrchServeCliHistoryError 400 'CLI history query is too long.') }
    $query = $Request.QueryString
    foreach ($key in @($query.AllKeys)) {
        if ($key -notin @('offset','limit','q','tool')) { return (New-OrchServeCliHistoryError 400 'CLI history query contains an unsupported parameter.') }
    }
    try {
        $offsetItem = Get-OrchServeCliHistoryQueryValue $query 'offset'
        $limitItem = Get-OrchServeCliHistoryQueryValue $query 'limit'
        $queryItem = Get-OrchServeCliHistoryQueryValue $query 'q'
        $toolItem = Get-OrchServeCliHistoryQueryValue $query 'tool'
    } catch { return (New-OrchServeCliHistoryError 400 'CLI history query parameters must not be repeated.') }
    $offset = 0
    if ($offsetItem.Present -and (-not [regex]::IsMatch($offsetItem.Value, '^\d{1,10}$') -or
        -not [int]::TryParse($offsetItem.Value, [ref]$offset) -or $offset -lt 0)) {
        return (New-OrchServeCliHistoryError 400 'offset must be a non-negative integer.')
    }
    $limit = 50
    if ($limitItem.Present -and (-not [regex]::IsMatch($limitItem.Value, '^\d{1,3}$') -or
        -not [int]::TryParse($limitItem.Value, [ref]$limit) -or $limit -lt 1 -or $limit -gt 100)) {
        return (New-OrchServeCliHistoryError 400 'limit must be 1..100.')
    }
    $q = [string]$queryItem.Value
    if ($q.Length -gt 80 -or $q -match '[\x00-\x1F\x7F]') {
        return (New-OrchServeCliHistoryError 400 'q must be at most 80 characters without controls.' $offset)
    }
    $tool = ([string]$toolItem.Value).Trim().ToLowerInvariant()
    if ($tool -and $tool -notmatch '^[a-z0-9][a-z0-9_.+-]{0,39}$') {
        return (New-OrchServeCliHistoryError 400 'tool filter is invalid.' $offset)
    }
    try {
        if (-not (Test-Path function:Get-OrchCliHistory)) {
            . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1')
        }
        $payload = Get-OrchCliHistoryCached -Root $Root -Offset $offset -Limit $limit -Query $q -Tool $tool
        $code = if ([bool]$payload.ok) { 200 } else { 503 }
        return [pscustomobject]@{ Code=$code; Body=$payload }
    } catch {
        return (New-OrchServeCliHistoryError 500 'CLI history is unavailable.' $offset)
    }
}
