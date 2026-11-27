# OrchFx.ps1 - the daily USD to AUD reference rate and the page/CLI AUD formatter.
# Windows PowerShell 5.1 only. No key and no request headers are sent.

. (Join-Path $PSScriptRoot 'OrchBalance.ps1')

$script:OrchFxUrl = 'https://api.frankfurter.app/latest?from=USD&to=AUD'
$script:OrchFxTestMode = $false

function Test-OrchFxField {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $false }
    if ($Object -is [System.Collections.IDictionary]) { return $Object.Contains($Name) }
    return ($null -ne $Object.PSObject.Properties[$Name])
}

function Get-OrchFxField {
    param($Object, [string] $Name)
    if (-not (Test-OrchFxField $Object $Name)) { return $null }
    if ($Object -is [System.Collections.IDictionary]) { return $Object[$Name] }
    return $Object.$Name
}

function ConvertTo-OrchFxRateValue {
    param($Value)
    if ($null -eq $Value -or [string]::IsNullOrWhiteSpace([string]$Value)) { return $null }
    $rate = 0.0
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$rate) -or $rate -le 0) { return $null }
    return [math]::Round($rate, 6)
}

function Test-OrchFxRateInRange {
    param($Rate)
    if ($null -eq $Rate) { return $false }
    $value = 0.0
    if (-not [double]::TryParse([string]$Rate, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$value)) { return $false }
    return ($value -ge 0.8 -and $value -le 3.0)
}

function Get-OrchFxSafeError {
    param($Message)
    $text = ([string]$Message).Trim()
    if ($text -match '^HTTP\s+(\d{3})$') { return ('HTTP ' + $matches[1]) }
    if ($text -in @('timeout', 'network error', 'request failed', 'bad response', 'rate out of range', 'test mode: no network')) {
        return $text
    }
    return 'request failed'
}

function Invoke-OrchFxFetch {
    try {
        if ($script:OrchFxTestMode) { return [pscustomobject]@{ ok = $false; error = 'test mode: no network' } }
        $body = Invoke-RestMethod -Uri $script:OrchFxUrl -Method Get -TimeoutSec 10 -ErrorAction Stop
        $date = ''
        if (Test-OrchFxField $body 'date') { $date = [string](Get-OrchFxField $body 'date') }
        $rates = Get-OrchFxField $body 'rates'
        $rate = ConvertTo-OrchFxRateValue (Get-OrchFxField $rates 'AUD')
        if ($null -eq $rate) { return [pscustomobject]@{ ok = $false; error = 'bad response' } }
        return [pscustomobject]@{ ok = $true; date = $date; rate = $rate }
    } catch {
        $status = 0
        try {
            $response = $_.Exception.Response
            if ($null -ne $response -and $null -ne $response.StatusCode) { $status = [int]$response.StatusCode }
        } catch { }
        if ($status -gt 0) { return [pscustomobject]@{ ok = $false; error = ('HTTP ' + $status) } }
        if ($_.Exception -is [Net.WebException] -and $_.Exception.Status -eq [Net.WebExceptionStatus]::Timeout) {
            return [pscustomobject]@{ ok = $false; error = 'timeout' }
        }
        return [pscustomobject]@{ ok = $false; error = 'network error' }
    }
}

function ConvertTo-OrchFxUtc {
    param($Value)
    if ([string]::IsNullOrWhiteSpace([string]$Value)) { return [DateTime]::MinValue }
    try {
        return [DateTime]::Parse([string]$Value, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return [DateTime]::MinValue }
}

function Read-OrchFxFile {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'fx-usd-aud.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop) } catch { return $null }
}

function Write-OrchFxFile {
    param([string] $Root, $Fx)
    $dir = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $path = Join-Path $dir 'fx-usd-aud.json'
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $Fx -Depth 6) + "`n")
}

function Get-OrchFxOverride {
    param([string] $Root)
    $config = Read-OrchBalanceConfig $Root
    $value = $config.audRateOverride
    $rate = ConvertTo-OrchFxRateValue $value
    if ($null -eq $rate) { return $null }
    return $rate
}

function Get-OrchFxView {
    param([string] $Root)
    $file = Read-OrchFxFile $Root
    $override = Get-OrchFxOverride $Root
    $rate = $null; $rateDate = ''; $source = ''; $errorText = ''; $fetchedUtc = ''
    $ok = $false
    if ($null -ne $file) {
        $fetchedUtc = [string](Get-OrchFxField $file 'fetchedUtc')
        $stored = ConvertTo-OrchFxRateValue (Get-OrchFxField $file 'rate')
        if (Test-OrchFxRateInRange $stored) { $rate = $stored }
        $rateDate = [string](Get-OrchFxField $file 'rateDate')
        $source = [string](Get-OrchFxField $file 'source')
        $ok = [bool](Get-OrchFxField $file 'ok')
        $errorText = [string](Get-OrchFxField $file 'error')
    }
    if ($null -ne $override) {
        $rate = $override; $rateDate = 'override'; $source = 'override'; $ok = $true; $errorText = ''
    }
    $available = ($null -ne $rate -and $rate -gt 0)
    $fetchedLocalDay = ''
    $when = ConvertTo-OrchFxUtc $fetchedUtc
    if ($when -ne [DateTime]::MinValue) {
        $fetchedLocalDay = $when.ToLocalTime().ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    }
    return [ordered]@{
        available = $available; ok = ($available -and $ok); rate = $rate; rateDate = $rateDate
        source = $source; fetchedUtc = $fetchedUtc; fetchedLocalDay = $fetchedLocalDay
        error = $errorText
        todayLocal = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    }
}

function Copy-OrchFxLastGood {
    param($From, $To)
    if ($null -eq $From) { return $To }
    $rate = ConvertTo-OrchFxRateValue (Get-OrchFxField $From 'rate')
    if ($null -ne $rate -and (Test-OrchFxRateInRange $rate)) {
        $To.rate = $rate
        $To.rateDate = [string](Get-OrchFxField $From 'rateDate')
        $To.source = [string](Get-OrchFxField $From 'source')
    }
    return $To
}

function Update-OrchFxRate {
    param([string] $Root, [switch] $Force)
    try {
        $override = Get-OrchFxOverride $Root
        if ($null -ne $override) { return [pscustomobject]@{ fetched = $false; status = 'override'; fx = (Get-OrchFxView $Root) } }
        $previous = Read-OrchFxFile $Root
        $now = [DateTime]::UtcNow
        if (-not $Force -and $null -ne $previous) {
            $attempt = ConvertTo-OrchFxUtc (Get-OrchFxField $previous 'fetchedUtc')
            if ($attempt -ne [DateTime]::MinValue) {
                $previousOk = $true
                if (Test-OrchFxField $previous 'ok') { $previousOk = [bool](Get-OrchFxField $previous 'ok') }
                if ($previousOk) {
                    if ($attempt.ToLocalTime().Date -ge (Get-Date).Date) {
                        return [pscustomobject]@{ fetched = $false; status = 'not-due'; fx = (Get-OrchFxView $Root) }
                    }
                } elseif (($now - $attempt).TotalHours -lt 1) {
                    return [pscustomobject]@{ fetched = $false; status = 'not-due'; fx = (Get-OrchFxView $Root) }
                }
            }
        }
        $fetchedUtc = Get-OrchUtc
        $script:OrchFxTestMode = Test-OrchUnderTestState $Root
        $fetch = $null; $fetchError = ''
        try { $fetch = Invoke-OrchFxFetch }
        catch {
            $message = [string]$_.Exception.Message
            if ($message -match '^HTTP\s+(\d{3})$') { $fetchError = 'HTTP ' + $matches[1] }
            else { $fetchError = 'request failed' }
        }
        $rate = $null; $rateDate = ''
        if ($null -eq $fetch) {
            if ([string]::IsNullOrWhiteSpace($fetchError)) { $fetchError = 'request failed' }
        } elseif ((Test-OrchFxField $fetch 'ok') -and -not [bool](Get-OrchFxField $fetch 'ok')) {
            $fetchError = Get-OrchFxSafeError (Get-OrchFxField $fetch 'error')
        } else {
            $rate = ConvertTo-OrchFxRateValue (Get-OrchFxField $fetch 'rate')
            $rateDate = [string](Get-OrchFxField $fetch 'date')
            if ($null -eq $rate) {
                $rawRates = Get-OrchFxField $fetch 'rates'
                $rate = ConvertTo-OrchFxRateValue (Get-OrchFxField $rawRates 'AUD')
                if ([string]::IsNullOrWhiteSpace($rateDate) -and (Test-OrchFxField $fetch 'date')) {
                    $rateDate = [string](Get-OrchFxField $fetch 'date')
                }
            }
            if ($null -eq $rate) { $fetchError = 'bad response' }
            elseif (-not (Test-OrchFxRateInRange $rate)) { $rate = $null; $fetchError = 'rate out of range' }
        }
        if ($null -ne $rate) {
            if ([string]::IsNullOrWhiteSpace($rateDate)) {
                $rateDate = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
            }
            $good = [ordered]@{
                fetchedUtc = $fetchedUtc; rateDate = $rateDate; rate = $rate; source = 'frankfurter (ECB)'
                ok = $true; error = ''
            }
            Write-OrchFxFile $Root $good
            return [pscustomobject]@{ fetched = $true; status = 'ok'; fx = (Get-OrchFxView $Root) }
        }
        $failed = [ordered]@{
            fetchedUtc = $fetchedUtc; rateDate = ''; rate = $null; source = ''; ok = $false
            error = (Get-OrchFxSafeError $fetchError)
        }
        $failed = Copy-OrchFxLastGood $previous $failed
        Write-OrchFxFile $Root $failed
        return [pscustomobject]@{ fetched = $true; status = 'error'; fx = (Get-OrchFxView $Root) }
    } catch {
        return [pscustomobject]@{ fetched = $false; status = 'error'; fx = (Get-OrchFxView $Root) }
    }
}

function Format-OrchFxMoney {
    param($Value, $Fx, [string] $Format = '0.00')
    if ($null -eq $Value -or [string]::IsNullOrWhiteSpace([string]$Value)) { return '-' }
    $number = 0.0
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) { return '-' }
    $usd = '$' + $number.ToString($Format, [Globalization.CultureInfo]::InvariantCulture)
    if ($null -eq $Fx) { return $usd }
    $rate = ConvertTo-OrchFxRateValue (Get-OrchFxField $Fx 'rate')
    if (-not [bool](Get-OrchFxField $Fx 'available') -or $null -eq $rate) { return $usd }
    $aud = $number * $rate
    return $usd + ' USD · A$' + $aud.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
}

function Format-OrchFxRateLine {
    param($Fx)
    if ($null -eq $Fx -or -not [bool](Get-OrchFxField $Fx 'available')) { return '' }
    $rate = ConvertTo-OrchFxRateValue (Get-OrchFxField $Fx 'rate')
    if ($null -eq $rate) { return '' }
    $source = [string](Get-OrchFxField $Fx 'source')
    $date = [string](Get-OrchFxField $Fx 'rateDate')
    $line = '1 USD = ' + $rate.ToString('0.0000', [Globalization.CultureInfo]::InvariantCulture) + ' AUD'
    if ($source -like '*ECB*') { $line += ', ECB' }
    elseif (-not [string]::IsNullOrWhiteSpace($source)) { $line += ', ' + $source }
    if (-not [string]::IsNullOrWhiteSpace($date) -and $date -ne 'override') { $line += ' ' + $date }
    return $line
}

function Get-OrchFxText {
    param($Fx)
    if ($null -eq $Fx -or -not [bool]$Fx.available) {
        return @('fx USD->AUD: no rate yet (run orch usage fx -Refresh)')
    }
    $lines = @("fx USD->AUD=$([double]$Fx.rate) date=$($Fx.rateDate) source=$($Fx.source)")
    if (-not [bool]$Fx.ok -and -not [string]::IsNullOrWhiteSpace([string]$Fx.error)) {
        $lines += "  last fetch failed, using the last good rate: $($Fx.error)"
    }
    return @($lines)
}

function Invoke-OrchUsageFxCommand {
    param($Parsed, [string] $Root)
    if ((Get-OrchOpt $Parsed 'refresh') -eq 'true') { $null = Update-OrchFxRate -Root $Root -Force }
    $view = Get-OrchFxView $Root
    return (New-OrchOutput (Get-OrchFxText $view) $view)
}
