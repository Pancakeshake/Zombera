# OrchBalance.ps1 - DeepSeek's free balance endpoint, a local cache and spend from history.
# Windows PowerShell 5.1 only. The key is read only here and is never written anywhere.

. (Join-Path $PSScriptRoot 'OrchStore.ps1')
. (Join-Path $PSScriptRoot 'OrchBalanceRefresh.ps1')

$script:OrchBalanceUrl = 'https://api.deepseek.com/user/balance'

function Get-OrchDeepSeekKey {
    param([string] $CredentialsPath = '')
    $fromEnv = [Environment]::GetEnvironmentVariable('DEEPSEEK_API_KEY')
    if (-not [string]::IsNullOrWhiteSpace($fromEnv)) { return $fromEnv.Trim() }
    if ([string]::IsNullOrWhiteSpace($CredentialsPath)) {
        $profile = $env:USERPROFILE
        if ([string]::IsNullOrWhiteSpace($profile)) { return $null }
        $CredentialsPath = Join-Path $profile '.dsh\.credentials.yaml'
    }
    if (-not [IO.File]::Exists($CredentialsPath)) { return $null }
    try { $lines = [IO.File]::ReadAllLines($CredentialsPath, [Text.Encoding]::UTF8) } catch { return $null }
    $inRefs = $false
    foreach ($line in @($lines)) {
        $raw = [string]$line
        if ($raw -match '^\s*refs\s*:\s*(#.*)?$') { $inRefs = $true; continue }
        if (-not $inRefs) { continue }
        if ([string]::IsNullOrWhiteSpace($raw)) { continue }
        if ($raw -match '^\S') { break }
        if ($raw -match '^\s+DEEPSEEK_API_KEY\s*:\s*(.*)$') {
            $value = $matches[1].Trim()
            $value = [regex]::Replace($value, '\s+#.*$', '').Trim()
            if ($value.Length -ge 2) {
                $first = $value.Substring(0, 1); $last = $value.Substring($value.Length - 1, 1)
                if (($first -eq '"' -and $last -eq '"') -or ($first -eq "'" -and $last -eq "'")) {
                    $value = $value.Substring(1, $value.Length - 2)
                }
            }
            if (-not [string]::IsNullOrWhiteSpace($value)) { return $value }
        }
    }
    return $null
}

function Invoke-OrchBalanceFetch {
    param([string] $Key)
    try {
        # A synthetic root must never reach the real endpoint. A unit suite may replace this
        # whole function; that remains the explicit fake seam documented by Test-Balance.
        $test = Get-OrchBalanceTestFetch -Root $script:OrchBalanceRefreshRoot
        if ($null -ne $test) { return $test }
        $headers = @{ Authorization = ('Bearer ' + [string]$Key); Accept = 'application/json' }
        try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch { }
        return (Invoke-RestMethod -Uri $script:OrchBalanceUrl -Method Get -Headers $headers -TimeoutSec 10 -ErrorAction Stop)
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

function Read-OrchBalanceConfig {
    param([string] $Root)
    $config = [ordered]@{ enabled = $true; intervalSeconds = 300; toppedUpTotalUsd = $null; audRateOverride = $null }
    $path = Join-Path (Join-Path $Root 'usage') 'balance-config.json'
    if (-not [IO.File]::Exists($path)) { return [pscustomobject]$config }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -ne $obj) {
            if ($null -ne $obj.PSObject.Properties['enabled']) { $config.enabled = [bool]$obj.enabled }
            if ($null -ne $obj.PSObject.Properties['intervalSeconds']) {
                $seconds = 0
                if ([int]::TryParse([string]$obj.intervalSeconds, [ref]$seconds)) { $config.intervalSeconds = $seconds }
            }
            if ($null -ne $obj.PSObject.Properties['toppedUpTotalUsd'] -and
                -not [string]::IsNullOrWhiteSpace([string]$obj.toppedUpTotalUsd)) {
                $topups = 0.0
                if ([double]::TryParse([string]$obj.toppedUpTotalUsd, [Globalization.NumberStyles]::Float,
                    [Globalization.CultureInfo]::InvariantCulture, [ref]$topups)) { $config.toppedUpTotalUsd = $topups }
            }
            if ($null -ne $obj.PSObject.Properties['audRateOverride'] -and
                -not [string]::IsNullOrWhiteSpace([string]$obj.audRateOverride)) {
                $audRate = 0.0
                if ([double]::TryParse([string]$obj.audRateOverride, [Globalization.NumberStyles]::Float,
                    [Globalization.CultureInfo]::InvariantCulture, [ref]$audRate)) { $config.audRateOverride = $audRate }
            }
        }
    } catch { }
    if ([int]$config.intervalSeconds -lt 60) { $config.intervalSeconds = 60 }
    return [pscustomobject]$config
}

function Write-OrchBalanceConfig {
    param([string] $Root, $Config)
    $payload = [ordered]@{
        enabled = [bool]$Config.enabled; intervalSeconds = [int]$Config.intervalSeconds
        toppedUpTotalUsd = $Config.toppedUpTotalUsd; audRateOverride = $Config.audRateOverride
    }
    $path = Join-Path (Join-Path $Root 'usage') 'balance-config.json'
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $payload -Depth 5) + "`n")
}

function Read-OrchBalanceFile {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'deepseek-balance.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop) } catch { return $null }
}

function Read-OrchBalanceHistory {
    param([string] $Root)
    $list = New-Object 'System.Collections.Generic.List[object]'
    $path = Join-Path (Join-Path $Root 'usage') 'deepseek-balance-history.jsonl'
    if (-not [IO.File]::Exists($path)) { return @() }
    try { $lines = [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8) } catch { return @() }
    foreach ($line in @($lines)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $obj = ConvertFrom-Json -InputObject $line -ErrorAction Stop; if ($null -ne $obj) { $list.Add($obj) } } catch { }
    }
    return @($list.ToArray())
}

function ConvertTo-OrchBalanceNumber {
    param($Value)
    if ($null -eq $Value -or [string]::IsNullOrWhiteSpace([string]$Value)) { return $null }
    $number = 0.0
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) { return $null }
    return [math]::Round($number, 6)
}

function ConvertTo-OrchBalanceUtc {
    param($Value)
    if ($Value -is [DateTime]) { return ([DateTime]$Value).ToUniversalTime() }
    if ([string]::IsNullOrWhiteSpace([string]$Value)) { return [DateTime]::MinValue }
    try {
        return [DateTime]::Parse([string]$Value, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return [DateTime]::MinValue }
}

function Format-OrchBalanceUtc {
    param($Value)
    $when = ConvertTo-OrchBalanceUtc $Value
    if ($when -eq [DateTime]::MinValue) { return '' }
    return $when.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function Test-OrchBalanceField {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $false }
    if ($Object -is [System.Collections.IDictionary]) { return $Object.Contains($Name) }
    return ($null -ne $Object.PSObject.Properties[$Name])
}

function Get-OrchBalanceField {
    param($Object, [string] $Name)
    if (-not (Test-OrchBalanceField $Object $Name)) { return $null }
    if ($Object -is [System.Collections.IDictionary]) { return $Object[$Name] }
    return $Object.$Name
}

function Get-OrchBalanceSafeError {
    param($Message)
    $text = ([string]$Message).Trim()
    if ($text -match '^HTTP\s+(\d{3})(?:\s|$)') { return ('HTTP ' + $matches[1]) }
    if ($text -in @('timeout', 'network error', 'request failed', 'bad response', 'test-state network disabled')) { return $text }
    return 'request failed'
}

function ConvertTo-OrchBalanceSnapshot {
    param($Body)
    if ($null -eq $Body) { return [pscustomobject]@{ ok = $false; error = 'bad response' } }
    if ((Test-OrchBalanceField $Body 'ok') -and -not [bool](Get-OrchBalanceField $Body 'ok')) {
        $message = [string](Get-OrchBalanceField $Body 'error')
        if ([string]::IsNullOrWhiteSpace($message)) { $message = 'request failed' }
        return [pscustomobject]@{ ok = $false; error = $message }
    }
    $available = $false
    if (Test-OrchBalanceField $Body 'is_available') {
        $rawAvailable = Get-OrchBalanceField $Body 'is_available'
        if ($rawAvailable -is [bool]) { $available = [bool]$rawAvailable }
        else { $available = ([string]$rawAvailable -eq 'true') }
    }
    $infos = @(Get-OrchBalanceField $Body 'balance_infos')
    $pick = $null
    foreach ($info in $infos) {
        if ($null -eq $info) { continue }
        if ($null -eq $pick) { $pick = $info }
        if ([string]$info.currency -ieq 'USD') { $pick = $info; break }
    }
    if ($null -eq $pick) { return [pscustomobject]@{ ok = $false; error = 'bad response' } }
    $total = ConvertTo-OrchBalanceNumber $pick.total_balance
    if ($null -eq $total) { return [pscustomobject]@{ ok = $false; error = 'bad response' } }
    return [pscustomobject]@{
        ok = $true; isAvailable = $available; currency = [string]$pick.currency
        total = $total; granted = (ConvertTo-OrchBalanceNumber $pick.granted_balance)
        toppedUp = (ConvertTo-OrchBalanceNumber $pick.topped_up_balance)
    }
}

function Copy-OrchBalanceNumbers {
    param($From, $To)
    if ($null -eq $From) { return $To }
    foreach ($name in @('isAvailable', 'currency', 'total', 'granted', 'toppedUp')) {
        if (Test-OrchBalanceField $From $name) { $To[$name] = (Get-OrchBalanceField $From $name) }
    }
    return $To
}

function Test-OrchBalanceSameNumbers {
    param($A, $B)
    if ($null -eq $A -or $null -eq $B) { return $false }
    foreach ($name in @('total', 'granted', 'toppedUp')) {
        $left = Get-OrchBalanceField $A $name
        $right = Get-OrchBalanceField $B $name
        if ($null -eq $left -and $null -eq $right) { continue }
        if ($null -eq $left -or $null -eq $right) { return $false }
        $ln = 0.0; $rn = 0.0
        if ([double]::TryParse([string]$left, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref]$ln) -and
            [double]::TryParse([string]$right, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref]$rn)) {
            if ($ln -ne $rn) { return $false }
        } elseif ([string]$left -ne [string]$right) { return $false }
    }
    if ([string](Get-OrchBalanceField $A 'currency') -ne [string](Get-OrchBalanceField $B 'currency')) { return $false }
    return ([bool](Get-OrchBalanceField $A 'isAvailable') -eq [bool](Get-OrchBalanceField $B 'isAvailable'))
}

function Write-OrchBalanceFile {
    param([string] $Root, $Balance)
    $path = Join-Path (Join-Path $Root 'usage') 'deepseek-balance.json'
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $Balance -Depth 6) + "`n")
}

function Add-OrchBalanceHistory {
    param([string] $Root, $Balance)
    $records = @(Read-OrchBalanceHistory $Root)
    $last = $null
    if ($records.Count -gt 0) { $last = $records[$records.Count - 1] }
    if (-not (Test-OrchBalanceSameNumbers $Balance $last)) {
        $dir = Join-Path $Root 'usage'
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        $line = [ordered]@{
            utc = [string]$Balance.utc; ok = $true; status = 'ok'; isAvailable = [bool]$Balance.isAvailable
            currency = [string]$Balance.currency; total = $Balance.total; granted = $Balance.granted
            toppedUp = $Balance.toppedUp
        }
        $text = (ConvertTo-Json -InputObject $line -Compress -Depth 5) + "`n"
        [IO.File]::AppendAllText((Join-Path $dir 'deepseek-balance-history.jsonl'), $text,
            (New-Object Text.UTF8Encoding($false)))
    }
}

function Get-OrchBalanceSpend {
    param([string] $Root)
    $now = [DateTime]::UtcNow
    $hourStart = $now.AddHours(-1)
    $weekStart = $now.AddDays(-7)
    $today = $now.ToLocalTime().Date
    $points = @()
    foreach ($record in @(Read-OrchBalanceHistory $Root)) {
        $when = ConvertTo-OrchBalanceUtc $record.utc
        $total = ConvertTo-OrchBalanceNumber $record.total
        if ($when -eq [DateTime]::MinValue -or $null -eq $total) { continue }
        $points += [pscustomobject]@{ utc = $when; total = [double]$total }
    }
    $points = @($points | Sort-Object utc)
    $hourSpend = 0.0; $todaySpend = 0.0; $weekSpend = 0.0
    $allTopups = New-Object 'System.Collections.Generic.List[object]'
    $hourTopups = New-Object 'System.Collections.Generic.List[object]'
    $todayTopups = New-Object 'System.Collections.Generic.List[object]'
    $weekTopups = New-Object 'System.Collections.Generic.List[object]'
    for ($i = 1; $i -lt $points.Count; $i++) {
        $previous = $points[$i - 1]; $current = $points[$i]
        $delta = [double]$current.total - [double]$previous.total
        if ($delta -gt 0) {
            $item = [ordered]@{
                utc = $current.utc.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
                local = $current.utc.ToLocalTime().ToString('yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
                amount = [math]::Round($delta, 6)
            }
            $allTopups.Add([pscustomobject]$item)
            if ($current.utc -ge $hourStart) { $hourTopups.Add([pscustomobject]$item) }
            if ($current.utc.ToLocalTime().Date -eq $today) { $todayTopups.Add([pscustomobject]$item) }
            if ($current.utc -ge $weekStart) { $weekTopups.Add([pscustomobject]$item) }
        } elseif ($delta -lt 0) {
            $amount = -$delta
            if ($current.utc -ge $hourStart) { $hourSpend += $amount }
            if ($current.utc.ToLocalTime().Date -eq $today) { $todaySpend += $amount }
            if ($current.utc -ge $weekStart) { $weekSpend += $amount }
        }
    }
    $config = Read-OrchBalanceConfig $Root
    $balance = Read-OrchBalanceFile $Root
    $currentTotal = $null
    if ($null -ne $balance -and $null -ne (ConvertTo-OrchBalanceNumber $balance.total)) {
        $currentTotal = ConvertTo-OrchBalanceNumber $balance.total
    } elseif ($points.Count -gt 0) { $currentTotal = $points[$points.Count - 1].total }
    $totalCost = $null
    if ($null -ne $config.toppedUpTotalUsd -and $null -ne $currentTotal) {
        $totalCost = [math]::Round([double]$config.toppedUpTotalUsd - [double]$currentTotal, 6)
    }
    return [ordered]@{
        lastHour = [math]::Round($hourSpend, 6); today = [math]::Round($todaySpend, 6)
        last7Days = [math]::Round($weekSpend, 6)
        hour = [math]::Round($hourSpend, 6); day = [math]::Round($todaySpend, 6)
        week = [math]::Round($weekSpend, 6)
        topups = @($allTopups.ToArray()); topupsLastHour = @($hourTopups.ToArray())
        topupsToday = @($todayTopups.ToArray()); topupsLast7Days = @($weekTopups.ToArray())
        currentTotal = $currentTotal; toppedUpTotalUsd = $config.toppedUpTotalUsd; totalCost = $totalCost
    }
}

function Get-OrchBalanceView {
    param([string] $Root)
    $balance = Read-OrchBalanceFile $Root
    $config = Read-OrchBalanceConfig $Root
    $spend = Get-OrchBalanceSpend $Root
    $utc = ''
    $utcRaw = $null
    if ($null -ne $balance) { $utcRaw = $balance.utc; $utc = Format-OrchBalanceUtc $utcRaw }
    $ageSeconds = $null
    $when = ConvertTo-OrchBalanceUtc $utcRaw
    if ($when -ne [DateTime]::MinValue) { $ageSeconds = [math]::Round(([DateTime]::UtcNow - $when).TotalSeconds, 0) }
    $ok = ($null -ne $balance -and [bool]$balance.ok)
    $stale = ((-not $ok) -or ($null -ne $ageSeconds -and $ageSeconds -gt 900))
    $lastSuccessRaw = $utcRaw
    $lastAttemptRaw = $utcRaw
    $lastAttemptStatus = ''
    if ($null -ne $balance) {
        if (Test-OrchBalanceField $balance 'lastSuccessUtc') { $lastSuccessRaw = Get-OrchBalanceField $balance 'lastSuccessUtc' }
        if (Test-OrchBalanceField $balance 'lastAttemptUtc') { $lastAttemptRaw = Get-OrchBalanceField $balance 'lastAttemptUtc' }
        if (Test-OrchBalanceField $balance 'lastAttemptStatus') { $lastAttemptStatus = [string](Get-OrchBalanceField $balance 'lastAttemptStatus') }
    }
    if ([string]::IsNullOrWhiteSpace($lastAttemptStatus) -and $null -ne $balance) { $lastAttemptStatus = [string]$balance.status }
    $lastSuccessUtc = Format-OrchBalanceUtc $lastSuccessRaw
    $lastAttemptUtc = Format-OrchBalanceUtc $lastAttemptRaw
    $lastAttemptAge = $null
    $attemptWhen = ConvertTo-OrchBalanceUtc $lastAttemptRaw
    if ($attemptWhen -ne [DateTime]::MinValue) { $lastAttemptAge = [math]::Round(([DateTime]::UtcNow - $attemptWhen).TotalSeconds, 0) }
    return [ordered]@{
        available = ($null -ne $balance); ok = $ok; utc = $utc; ageSeconds = $ageSeconds; stale = $stale
        lastSuccessUtc = $lastSuccessUtc; lastAttemptUtc = $lastAttemptUtc
        lastAttemptAgeSeconds = $lastAttemptAge; lastAttemptStatus = $lastAttemptStatus
        status = $(if ($null -ne $balance) { [string]$balance.status } else { 'no-data' })
        isAvailable = $(if ($null -ne $balance) { $balance.isAvailable } else { $null })
        currency = $(if ($null -ne $balance) { [string]$balance.currency } else { '' })
        total = $(if ($null -ne $balance) { $balance.total } else { $null })
        granted = $(if ($null -ne $balance) { $balance.granted } else { $null })
        toppedUp = $(if ($null -ne $balance) { $balance.toppedUp } else { $null })
        error = $(if ($null -ne $balance) { [string]$balance.error } else { '' })
        spend = $spend; config = $config
    }
}

function Format-OrchBalanceMoney {
    param($Value)
    if ($null -eq $Value -or [string]::IsNullOrWhiteSpace([string]$Value)) { return '-' }
    $number = 0.0
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) { return '-' }
    return '$' + $number.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
}

function Get-OrchBalanceAgeText {
    param($Seconds)
    if ($null -eq $Seconds) { return 'unknown' }
    $value = [double]$Seconds
    if ($value -lt 0) { $value = 0 }
    if ($value -ge 86400) { return ([long][math]::Floor($value / 86400.0)).ToString() + 'd' }
    if ($value -ge 3600) { return ([long][math]::Floor($value / 3600.0)).ToString() + 'h' }
    if ($value -ge 60) { return ([long][math]::Floor($value / 60.0)).ToString() + 'm' }
    return ([long][math]::Floor($value)).ToString() + 's'
}

function Get-OrchUsageBalanceText {
    param($View, $Fx = $null)
    $b = $View
    $fxMoney = {
        param($Value)
        if ($null -ne $Fx -and (Test-Path function:Format-OrchFxMoney)) {
            return (Format-OrchFxMoney $Value $Fx '0.00')
        }
        return (Format-OrchBalanceMoney $Value)
    }
    $lines = @()
    if (-not [bool]$b.available) {
        $lines += "deepseek balance: no data ($($b.status))"
    } else {
        $state = $(if ([bool]$b.ok) { 'ok' } else { 'stale/failed' })
        $lines += "deepseek balance: $state status=$($b.status) as of $(Get-OrchBalanceAgeText $b.ageSeconds) ago"
        $lines += "  topped-up=$(& $fxMoney $b.toppedUp) total=$(& $fxMoney $b.total) granted=$(& $fxMoney $b.granted)"
        if (-not [string]::IsNullOrWhiteSpace([string]$b.error)) { $lines += "  error=$($b.error)" }
        if (-not [string]::IsNullOrWhiteSpace([string]$b.lastAttemptUtc)) {
            $lines += "  last attempt $(Get-OrchBalanceAgeText $b.lastAttemptAgeSeconds) ago status=$($b.lastAttemptStatus)"
        }
    }
    $spend = $b.spend
    $lines += "spend last hour=$(& $fxMoney $spend.lastHour) today=$(& $fxMoney $spend.today) last 7 days=$(& $fxMoney $spend.last7Days)"
    if ($null -ne $spend.totalCost) { $lines += "total cost=$(& $fxMoney $spend.totalCost) from topped-up total $(& $fxMoney $spend.toppedUpTotalUsd)" }
    else { $lines += 'total cost=not set (use orch usage balance -SetTopups <usd>)' }
    foreach ($topup in @($spend.topups | Select-Object -Last 5)) {
        $lines += "  top-up $($topup.utc) +$(& $fxMoney $topup.amount)"
    }
    if (-not [bool]$b.config.enabled) { $lines += 'balance refresh is disabled' }
    return @($lines)
}

function Invoke-OrchUsageBalanceCommand {
    param($Parsed, [string] $Root)
    $refresh = ((Get-OrchOpt $Parsed 'refresh') -eq 'true')
    $disable = ((Get-OrchOpt $Parsed 'disable') -eq 'true')
    $enable = ((Get-OrchOpt $Parsed 'enable') -eq 'true')
    if ($disable -and $enable) { Throw-Orch 3 'usage: -Disable and -Enable cannot be combined' }
    $config = Read-OrchBalanceConfig $Root
    $rawTopups = Get-OrchOpt $Parsed 'settopups'
    if (-not [string]::IsNullOrWhiteSpace($rawTopups)) {
        $topups = 0.0
        if (-not [double]::TryParse($rawTopups, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref]$topups) -or $topups -lt 0) {
            Throw-Orch 3 'usage: -SetTopups must be a non-negative number'
        }
        $config.toppedUpTotalUsd = $topups
        Write-OrchBalanceConfig $Root $config
    }
    if ($disable) { $config.enabled = $false; Write-OrchBalanceConfig $Root $config }
    if ($enable) { $config.enabled = $true; Write-OrchBalanceConfig $Root $config }
    if ($refresh) { $null = Update-OrchDeepSeekBalance -Root $Root -Force }
    $view = Get-OrchBalanceView $Root
    $fx = $null
    if (Test-Path function:Get-OrchFxView) { $fx = Get-OrchFxView $Root }
    if ($null -ne $fx) { $view['fx'] = $fx }
    return (New-OrchOutput (Get-OrchUsageBalanceText $view $fx) $view)
}
