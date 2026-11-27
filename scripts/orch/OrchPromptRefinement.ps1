# OrchPromptRefinement.ps1 - manual, local-only prompt draft jobs.
# Original text remains authoritative; generated text is preview-only metadata.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Test-OrchChatMediaSafeDirectory)) { . (Join-Path $PSScriptRoot 'OrchChatMedia.ps1') }

$script:OrchPromptCleanMaxInput = 8000
$script:OrchPromptCleanMaxOutput = 12000
$script:OrchPromptCleanTtlMinutes = 20
$script:OrchPromptCleanBaseUrl = 'http://127.0.0.1:11434'
$script:OrchPromptCleanModel = 'qwen2.5-coder:7b'

function Get-OrchPromptCleanDirectory {
    param([string] $Root)
    return (Join-Path $Root 'usage\prompt-clean')
}

function Test-OrchPromptCleanId {
    param([string] $Id)
    return ([string]$Id -cmatch '^[a-f0-9]{32}$')
}

function Get-OrchPromptCleanPath {
    param([string] $Root, [string] $Id)
    if (-not (Test-OrchPromptCleanId $Id)) { throw 'prompt draft id is invalid' }
    $fullRoot = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $dir = [IO.Path]::GetFullPath((Get-OrchPromptCleanDirectory $Root))
    if (-not $dir.StartsWith($fullRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'prompt draft root is invalid' }
    $path = [IO.Path]::GetFullPath((Join-Path $dir ($Id + '.json')))
    if (-not $path.StartsWith($dir + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'prompt draft path is invalid' }
    return $path
}

function Get-OrchPromptCleanIdentityPath {
    param([string] $Root, [string] $Id)
    $recordPath = Get-OrchPromptCleanPath $Root $Id
    return ($recordPath + '.worker.json')
}

function Test-OrchPromptCleanFilePath {
    param([string] $Root, [string] $Path)
    if (-not (Test-OrchChatMediaSafeDirectory -Path (Get-OrchPromptCleanDirectory $Root) -Root $Root)) { return $false }
    if ([IO.File]::Exists($Path)) { return (Test-OrchChatMediaRealPath -Path $Path -Root $Root) }
    return $true
}

function Write-OrchPromptCleanRecord {
    param([string] $Root, [string] $Id, $Record)
    $dir = Get-OrchPromptCleanDirectory $Root
    if (-not (Test-OrchChatMediaSafeDirectory -Path $dir -Root $Root)) { throw 'prompt-clean state directory is redirected or outside the trusted root' }
    if (-not [IO.Directory]::Exists($dir)) { [void][IO.Directory]::CreateDirectory($dir) }
    $path = Get-OrchPromptCleanPath $Root $Id
    if (-not (Test-OrchPromptCleanFilePath -Root $Root -Path $path)) { throw 'prompt-clean record path is redirected or outside the trusted root' }
    $json = ConvertTo-Json -InputObject $Record -Depth 6 -Compress
    [IO.File]::WriteAllText($path, $json, (New-Object Text.UTF8Encoding($false)))
}

function Read-OrchPromptCleanRecord {
    param([string] $Root, [string] $Id)
    try {
        $path = Get-OrchPromptCleanPath $Root $Id
        if (-not [IO.File]::Exists($path)) { return $null }
        if (-not (Test-OrchPromptCleanFilePath -Root $Root -Path $path)) { return $null }
        $item = Get-Item -LiteralPath $path -Force
        if ($item.Length -gt 30000) { return $null }
        $record = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ([string]$record.id -cne $Id -or [string]$record.status -notin @('pending','ready','failed')) { return $null }
        if ([string]$record.originalHash -cnotmatch '^[a-f0-9]{64}$' -or ([string]$record.original).Length -gt 8000) { return $null }
        if ((Get-OrchPromptOriginalHash ([string]$record.original)) -cne [string]$record.originalHash) { return $null }
        if ([string]$record.status -eq 'ready' -and ([string]::IsNullOrWhiteSpace([string]$record.draft) -or ([string]$record.draft).Length -gt [Math]::Min(12000, ([string]$record.original).Length * 2))) { return $null }
        return $record
    } catch { return $null }
}

function Get-OrchPromptOriginalHash {
    param([string] $Text)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash((New-Object Text.UTF8Encoding($false)).GetBytes([string]$Text)))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function ConvertTo-OrchPromptUtc {
    param($Value)
    if ($Value -is [DateTime]) { return $Value.ToUniversalTime() }
    try { return [DateTime]::Parse([string]$Value, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() }
    catch { return [DateTime]::MinValue }
}

function Get-OrchPromptCleanPublicStatus {
    param([string] $Root, [string] $Id)
    $record = Read-OrchPromptCleanRecord $Root $Id
    if ($null -eq $record) { return [ordered]@{ ok=$false; error='prompt-clean job not found' } }
    $created = [DateTime]::MinValue
    $created = ConvertTo-OrchPromptUtc $record.createdUtc
    if ($created -eq [DateTime]::MinValue -or ([DateTime]::UtcNow - $created).TotalMinutes -gt $script:OrchPromptCleanTtlMinutes) {
        return [ordered]@{ ok=$true; status='failed'; draftId=''; draft=''; originalHash=[string]$record.originalHash; error='prompt-clean preview expired' }
    }
    $out = [ordered]@{ ok=$true; status=[string]$record.status; draftId=''; draft=''; originalHash=[string]$record.originalHash; error=[string]$record.error }
    if ([string]$record.status -eq 'ready') {
        $out.draftId = [string]$record.id; $out.draft = [string]$record.draft
        $out.draftMetadata = [ordered]@{ source='qwen'; derived=$true; canAuthorize=$false }
    }
    return $out
}

function Read-OrchPromptCleanIdentity {
    param([string] $Root, [string] $Id)
    try {
        $path = Get-OrchPromptCleanIdentityPath $Root $Id
        if (-not [IO.File]::Exists($path) -or -not (Test-OrchPromptCleanFilePath -Root $Root -Path $path)) { return $null }
        $item = Get-Item -LiteralPath $path -Force
        if ($item.Length -gt 4096) { return $null }
        return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop)
    } catch { return $null }
}

function Get-OrchPromptCleanProcessRecord {
    param([string] $Root, [int] $ProcId)
    if ((Test-OrchUnderTestState $Root) -and -not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_PROMPT_CLEAN_PROCESS_RECORD)) {
        try {
            if (-not (Test-OrchUnderTestState $env:ORCH_TEST_PROMPT_CLEAN_PROCESS_RECORD)) { return $null }
            return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($env:ORCH_TEST_PROMPT_CLEAN_PROCESS_RECORD, [Text.Encoding]::UTF8)) -ErrorAction Stop)
        } catch { return $null }
    }
    try { return (Get-CimInstance Win32_Process -Filter "ProcessId=$ProcId" -ErrorAction SilentlyContinue) } catch { return $null }
}

function Test-OrchPromptCleanIdentityFields {
    param([string] $Root, [string] $Id, $Record, $Identity)
    if ($null -eq $Record -or $null -eq $Identity -or [string]$Record.id -cne $Id -or [string]$Record.status -cne 'pending') { return $false }
    if ([string]$Identity.jobId -cne $Id) { return $false }
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $workerPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'OrchPromptRefinementWorker.ps1'))
    try {
        if (-not [string]$Identity.root -or -not ([IO.Path]::GetFullPath([string]$Identity.root).TrimEnd('\','/')).Equals($rootPath,[StringComparison]::OrdinalIgnoreCase)) { return $false }
        if (-not [string]$Identity.workerPath -or -not ([IO.Path]::GetFullPath([string]$Identity.workerPath)).Equals($workerPath,[StringComparison]::OrdinalIgnoreCase)) { return $false }
    } catch { return $false }
    $pidValue = 0
    if (-not [int]::TryParse([string]$Identity.pid, [ref]$pidValue) -or $pidValue -le 0) { return $false }
    $started = [DateTime]::MinValue; $created = [DateTime]::MinValue
    $started = ConvertTo-OrchPromptUtc $Identity.startedUtc
    $created = ConvertTo-OrchPromptUtc $Record.createdUtc
    if ($started -eq [DateTime]::MinValue -or $created -eq [DateTime]::MinValue -or $started -lt $created.AddSeconds(-1) -or $started -gt [DateTime]::UtcNow.AddSeconds(2)) { return $false }
    return $true
}

function Test-OrchPromptCleanWorkerIdentity {
    param([string] $Root, [string] $Id, $Record, $Identity, $ProcessRecord)
    if ($null -eq $ProcessRecord -or -not (Test-OrchPromptCleanIdentityFields -Root $Root -Id $Id -Record $Record -Identity $Identity)) { return $false }
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $workerPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'OrchPromptRefinementWorker.ps1'))
    try {
        if (-not [string]$Identity.root -or -not ([IO.Path]::GetFullPath([string]$Identity.root).TrimEnd('\','/')).Equals($rootPath,[StringComparison]::OrdinalIgnoreCase)) { return $false }
        if (-not [string]$Identity.workerPath -or -not ([IO.Path]::GetFullPath([string]$Identity.workerPath)).Equals($workerPath,[StringComparison]::OrdinalIgnoreCase)) { return $false }
    } catch { return $false }
    $pidValue = 0
    if (-not [int]::TryParse([string]$Identity.pid, [ref]$pidValue) -or $pidValue -le 0 -or [int]$ProcessRecord.ProcessId -ne $pidValue) { return $false }
    if ([string]$ProcessRecord.Name -notin @('powershell.exe','pwsh.exe')) { return $false }
    $command = [string]$ProcessRecord.CommandLine
    $expectedCommand = '^\s*"?[^"\r\n]*\\(?:powershell|pwsh)\.exe"?\s+-NoLogo\s+-NoProfile\s+-NonInteractive\s+-ExecutionPolicy\s+Bypass\s+-File\s+"' +
        [regex]::Escape($workerPath) + '"\s+-Root\s+"' + [regex]::Escape($rootPath) + '"\s+-JobId\s+' + [regex]::Escape($Id) + '\s*$'
    if (-not [regex]::IsMatch($command, $expectedCommand, [Text.RegularExpressions.RegexOptions]::IgnoreCase)) { return $false }
    $creation = [DateTime]::MinValue
    try { $creation = ConvertTo-OrchProcessTreeTime $ProcessRecord.CreationDate } catch { }
    $expectedCreation = ConvertTo-OrchPromptUtc $Identity.creationUtc
    if ($creation -eq [DateTime]::MinValue -or $expectedCreation -eq [DateTime]::MinValue -or $creation.ToUniversalTime() -ne $expectedCreation) { return $false }
    return $true
}

function Test-OrchPromptCleanLockForJob {
    param([string] $Root, [string] $Id)
    $path = Join-Path (Get-OrchPromptCleanDirectory $Root) 'active.lock'
    if (-not [IO.File]::Exists($path) -or -not (Test-OrchPromptCleanFilePath -Root $Root -Path $path)) { return $false }
    try { return ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) -ceq $Id) } catch { return $false }
}

function Stop-OrchPromptCleanTimedOutWorker {
    param([string] $Root, [string] $Id)
    $record = Read-OrchPromptCleanRecord $Root $Id
    if ($null -eq $record -or [string]$record.status -cne 'pending') { return $false }
    $created = [DateTime]::MinValue
    $created = ConvertTo-OrchPromptUtc $record.createdUtc
    if ($created -eq [DateTime]::MinValue -or ([DateTime]::UtcNow - $created).TotalSeconds -le 15.5) { return $false }
    $identity = Read-OrchPromptCleanIdentity $Root $Id
    if ($null -eq $identity -or -not (Test-OrchPromptCleanLockForJob $Root $Id)) { return $false }
    if (-not (Test-OrchPromptCleanIdentityFields -Root $Root -Id $Id -Record $record -Identity $identity)) { return $false }
    $pidValue = [int]$identity.pid
    $process = Get-OrchPromptCleanProcessRecord $Root $pidValue
    if ($null -eq $process -or -not (Test-OrchPromptCleanWorkerIdentity -Root $Root -Id $Id -Record $record -Identity $identity -ProcessRecord $process)) { return $false }
    if (-not (Test-Path function:Stop-OrchProcessTree)) { . (Join-Path $PSScriptRoot 'OrchProcessTree.ps1') }
    $startedAt = $created.ToLocalTime()
    $null = Stop-OrchProcessTree -RootId $pidValue -StartedAfter $startedAt
    $reason = 'local Qwen cleanup timed out after 15 seconds'
    $record.status = 'failed'; $record.draft = ''; $record.error = $reason
    Write-OrchPromptCleanRecord $Root $Id $record
    try { [IO.File]::Delete((Join-Path (Get-OrchPromptCleanDirectory $Root) 'active.lock')) } catch { }
    return $true
}

function Invoke-OrchPromptCleanReap {
    param([string] $Root)
    $lock = Join-Path (Get-OrchPromptCleanDirectory $Root) 'active.lock'
    if (-not [IO.File]::Exists($lock) -or -not (Test-OrchPromptCleanFilePath -Root $Root -Path $lock)) { return $false }
    try { $id = [IO.File]::ReadAllText($lock, [Text.Encoding]::UTF8) } catch { return $false }
    if (-not (Test-OrchPromptCleanId $id)) { return $false }
    return (Stop-OrchPromptCleanTimedOutWorker -Root $Root -Id $id)
}

function Resolve-OrchPromptDraft {
    param([string] $Root, [string] $Id, [string] $OriginalText)
    if ([string]::IsNullOrWhiteSpace($Id)) { return '' }
    $record = Read-OrchPromptCleanRecord $Root $Id
    if ($null -eq $record -or [string]$record.status -cne 'ready') { throw 'prompt draft is not ready' }
    $created = [DateTime]::MinValue
    $created = ConvertTo-OrchPromptUtc $record.createdUtc
    if ($created -eq [DateTime]::MinValue -or ([DateTime]::UtcNow - $created).TotalMinutes -gt $script:OrchPromptCleanTtlMinutes) { throw 'prompt draft expired' }
    if ([string]$record.originalHash -cne (Get-OrchPromptOriginalHash $OriginalText)) { throw 'prompt draft does not match the current original text' }
    if ([string]::IsNullOrWhiteSpace([string]$record.draft) -or ([string]$record.draft).Length -gt $script:OrchPromptCleanMaxOutput) { throw 'prompt draft is invalid' }
    return [string]$record.draft
}

function Read-OrchPromptCleanRequest {
    param($Context)
    if ([string]$Context.Request.ContentType -notmatch '(?i)^application/json(?:\s*;|$)') { throw 'prompt-clean content type must be application/json' }
    if ([long]$Context.Request.ContentLength64 -gt 20000) { throw 'prompt-clean request is too large' }
    $buffer = New-Object byte[] 4096
    $memory = New-Object IO.MemoryStream
    try {
        while ($true) {
            $remaining = 20001 - [int]$memory.Length
            if ($remaining -le 0) { throw 'prompt-clean request is too large' }
            $read = $Context.Request.InputStream.Read($buffer, 0, [Math]::Min($buffer.Length, $remaining))
            if ($read -le 0) { break }
            $memory.Write($buffer, 0, $read)
        }
        if ($memory.Length -gt 20000) { throw 'prompt-clean request is too large' }
        $json = (New-Object Text.UTF8Encoding($false, $true)).GetString($memory.ToArray())
    } finally { $memory.Dispose() }
    return (ConvertFrom-Json -InputObject $json -ErrorAction Stop)
}

function Test-OrchPromptCleanWorkerAvailable {
    param([string] $Root)
    if (-not (Test-Path function:Get-OrchLocalWorkerAvailability)) { . (Join-Path $PSScriptRoot 'OrchWorkerRouting.ps1') }
    $status = Get-OrchLocalWorkerAvailability -Root $Root
    if (-not $status.available -or [string]$status.model -cne $script:OrchPromptCleanModel) { return [pscustomobject]@{ ok=$false; error=[string]$status.reason } }
    return [pscustomobject]@{ ok=$true; error='' }
}

function Start-OrchPromptCleanJob {
    param([string] $Root, [string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { throw 'prompt-clean requires non-empty text' }
    if ($Text.Length -gt $script:OrchPromptCleanMaxInput) { throw 'prompt-clean text is limited to 8000 characters' }
    $null = Invoke-OrchPromptCleanReap -Root $Root
    $healthy = Test-OrchPromptCleanWorkerAvailable $Root
    if (-not $healthy.ok) { throw ('local Qwen cleanup unavailable: ' + [string]$healthy.error) }
    $dir = Get-OrchPromptCleanDirectory $Root
    if (-not (Test-OrchChatMediaSafeDirectory -Path $dir -Root $Root)) { throw 'prompt-clean state directory is redirected or outside the trusted root' }
    if (-not [IO.Directory]::Exists($dir)) { [void][IO.Directory]::CreateDirectory($dir) }
    $lock = Join-Path $dir 'active.lock'
    $stream = $null
    try { $stream = New-Object IO.FileStream($lock, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None) }
    catch { throw 'prompt-clean is busy; try again when the current draft finishes' }
    $id = [Guid]::NewGuid().ToString('N')
    $record = [ordered]@{ id=$id; status='pending'; createdUtc=[DateTime]::UtcNow.ToString('o'); original=[string]$Text; originalHash=(Get-OrchPromptOriginalHash $Text); draft=''; error='' }
    try {
        $lockBytes = (New-Object Text.UTF8Encoding($false)).GetBytes($id)
        $stream.Write($lockBytes, 0, $lockBytes.Length); $stream.Flush($true)
        Write-OrchPromptCleanRecord $Root $id $record
        $stream.Dispose(); $stream = $null
        $worker = Join-Path $PSScriptRoot 'OrchPromptRefinementWorker.ps1'
        $powershell = Join-Path $PSHOME 'powershell.exe'
        $started = Get-Date
        $args = @('-NoLogo','-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',('"' + $worker + '"'),'-Root',('"' + [IO.Path]::GetFullPath($Root) + '"'),'-JobId',$id)
        $proc = Start-Process -FilePath $powershell -ArgumentList $args -WindowStyle Hidden -PassThru
        if (-not (Test-Path function:Test-OrchChatRecordedProcess)) { . (Join-Path $PSScriptRoot 'OrchChatOps.ps1') }
        $identity = Get-OrchChatProcessCreationIdentity -ProcId ([int]$proc.Id) -Root $Root
        $identityRecord = [ordered]@{ pid=[int]$proc.Id; creationUtc=[string]$identity.creationUtc; startTicks=[string]$identity.startTicks; startedUtc=$started.ToUniversalTime().ToString('o'); workerPath=$worker; root=[IO.Path]::GetFullPath($Root); jobId=$id }
        $identityPath = Get-OrchPromptCleanIdentityPath $Root $id
        if (-not (Test-OrchPromptCleanFilePath -Root $Root -Path $identityPath)) { throw 'prompt-clean identity path is redirected' }
        [IO.File]::WriteAllText((Get-OrchPromptCleanIdentityPath $Root $id), (ConvertTo-Json $identityRecord -Compress), (New-Object Text.UTF8Encoding($false)))
    } catch {
        try { if ($null -ne $stream) { $stream.Dispose(); $stream = $null }; [IO.File]::Delete($lock) } catch { }
        throw
    }
    if ($null -ne $stream) { $stream.Dispose() }
    return [ordered]@{ ok=$true; jobId=$id }
}

function Invoke-OrchPromptCleanRequest {
    param($Context, [string] $Root)
    try {
        $body = Read-OrchPromptCleanRequest $Context
        if ($null -eq $body -or $null -eq $body.PSObject.Properties['text']) { throw 'prompt-clean text is required' }
        $reply = Start-OrchPromptCleanJob -Root $Root -Text ([string]$body.text)
        return [pscustomobject]@{ Code=200; Body=$reply }
    } catch { return [pscustomobject]@{ Code=400; Body=[ordered]@{ok=$false;error=$_.Exception.Message} } }
}

