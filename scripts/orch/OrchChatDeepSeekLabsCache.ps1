# OrchChatDeepSeekLabsCache.ps1 - read-only lab run folders with a small per-root cache.
# Windows PowerShell 5.1 only. .NET paths are absolute under the caller's $Root.
$script:OrchChatDeepSeekLabCacheVersion = 1
$script:OrchChatDeepSeekLabCacheSeconds = 120
$script:OrchChatDeepSeekRunPattern = '^\d{8}-\d{6}-\d+$'

function Get-OrchChatDeepSeekLabCachePath {
    param([string] $Root)
    $full = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $override = [string]$env:ORCH_TEST_DEEPSEEK_CACHE_ROOT
    $underTest = $false
    if (Test-Path function:Test-OrchUnderTestState) {
        try { $underTest = [bool](Test-OrchUnderTestState $full) } catch { $underTest = $false }
    } else {
        $underTest = [bool]($full -match '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]*\\test-state(\\|$)')
    }
    if ($underTest -and -not [string]::IsNullOrWhiteSpace($override)) {
        return (Join-Path ([IO.Path]::GetFullPath($override).TrimEnd('\')) 'deepseek-runs-cache.json')
    }
    return (Join-Path (Join-Path $full 'usage') 'deepseek-runs-cache.json')
}

function Get-OrchChatDeepSeekLabRootSetting {
    param([string] $Root)
    $values = @()
    if (Test-Path function:Test-OrchUnderTestState) {
        try {
            if ((Test-OrchUnderTestState $Root) -and -not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_DEEPSEEK_RUN_ROOTS)) {
                $values += [string]$env:ORCH_TEST_DEEPSEEK_RUN_ROOTS
            }
        } catch { }
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_DEEPSEEK_RUN_ROOTS)) { $values += [string]$env:ORCH_DEEPSEEK_RUN_ROOTS }
    foreach ($rel in @('config.json', 'usage\deepseek-runs-config.json')) {
        $path = Join-Path $Root $rel
        if (-not [IO.File]::Exists($path)) { continue }
        try {
            $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
            if ($null -ne $obj -and $null -ne $obj.PSObject.Properties['deepSeekRunRoots']) {
                $value = $obj.deepSeekRunRoots
                if ($value -is [System.Collections.IEnumerable] -and -not ($value -is [string])) {
                    foreach ($item in @($value)) { $values += [string]$item }
                } else { $values += [string]$value }
            }
        } catch { }
    }
    if ($values.Count -eq 0) {
        if (Test-Path function:Test-OrchUnderTestState) {
            try { if (Test-OrchUnderTestState $Root) { return @() } } catch { }
        }
        $values += 'A:\ZomberaTemp\*\artifacts\agent-bridge'
    }
    $out = @()
    foreach ($value in @($values)) {
        foreach ($part in @(([string]$value) -split '[;\r\n]+')) {
            $text = $part.Trim()
            if (-not [string]::IsNullOrWhiteSpace($text)) { $out += $text }
        }
    }
    return @($out)
}

function Expand-OrchChatDeepSeekGlob {
    param([string] $Pattern)
    if ([string]::IsNullOrWhiteSpace($Pattern)) { return @() }
    # GetFullPath rejects '*' on .NET Framework, so only normalise the fixed prefix.
    $path = ([string]$Pattern).Trim()
    $star = $path.IndexOf('*')
    if ($star -lt 0) {
        try { $path = [IO.Path]::GetFullPath($path) } catch { }
        if ([IO.Directory]::Exists($path)) { return @($path) }
        return @()
    }
    $slash = $path.LastIndexOf('\', $star)
    if ($slash -lt 0) { return @() }
    $base = $path.Substring(0, $slash)
    if ($base -match '^[A-Za-z]:$') { $base += '\' }
    if ([string]::IsNullOrWhiteSpace($base)) { $base = '.' }
    try { $base = [IO.Path]::GetFullPath($base) } catch { return @() }
    $rest = $path.Substring($slash + 1)
    $nextSlash = $rest.IndexOf('\')
    if ($nextSlash -ge 0) { $segment = $rest.Substring(0, $nextSlash); $suffix = $rest.Substring($nextSlash + 1) }
    else { $segment = $rest; $suffix = '' }
    if (-not [IO.Directory]::Exists($base)) { return @() }
    $out = @()
    foreach ($dir in @([IO.Directory]::GetDirectories($base))) {
        $leaf = [IO.Path]::GetFileName($dir)
        if ($leaf -notlike $segment) { continue }
        if ([string]::IsNullOrWhiteSpace($suffix)) { $out += $dir; continue }
        $out += @(Expand-OrchChatDeepSeekGlob (Join-Path $dir $suffix))
    }
    return @($out)
}

function Get-OrchChatDeepSeekRunRoots {
    param([string] $Root)
    $roots = @()
    foreach ($pattern in @(Get-OrchChatDeepSeekLabRootSetting $Root)) {
        foreach ($dir in @(Expand-OrchChatDeepSeekGlob $pattern)) {
            try { $full = [IO.Path]::GetFullPath($dir).TrimEnd('\') } catch { continue }
            if (-not [IO.Directory]::Exists($full)) { continue }
            $roots += [pscustomobject]@{
                Path = $full
                MtimeUtc = ([IO.Directory]::GetLastWriteTimeUtc($full)).Ticks
            }
        }
    }
    $seen = @{}
    $unique = @()
    foreach ($rootInfo in @($roots)) {
        $key = ([string]$rootInfo.Path).ToLowerInvariant()
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        $unique += $rootInfo
    }
    return @($unique)
}

function Read-OrchChatDeepSeekLabPeek {
    param([string] $Path, [int] $MaxLines, [int] $MaxChars)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return '' }
    $reader = $null
    try {
        $reader = New-Object IO.StreamReader($Path, [Text.Encoding]::UTF8, $true)
        $sb = New-Object Text.StringBuilder
        $lineCount = 0
        while ($lineCount -lt $MaxLines -and $sb.Length -lt $MaxChars) {
            $line = $reader.ReadLine()
            if ($null -eq $line) { break }
            $take = [Math]::Min($line.Length, [Math]::Max(0, $MaxChars - $sb.Length))
            if ($take -gt 0) { $null = $sb.AppendLine($line.Substring(0, $take)) }
            $lineCount++
        }
        return $sb.ToString().Trim()
    } catch { return '' }
    finally { if ($null -ne $reader) { $reader.Dispose() } }
}

function Get-OrchChatDeepSeekLabBriefTitle {
    param([string] $Path)
    $text = Read-OrchChatDeepSeekLabPeek -Path $Path -MaxLines 20 -MaxChars 4096
    foreach ($line in @($text -split "`r?`n")) {
        if ($line -match '^#\s+(.+)$') { return ([string]$Matches[1]).Trim() }
    }
    return ([IO.Path]::GetFileNameWithoutExtension($Path))
}

function Get-OrchChatDeepSeekLabRootInfo {
    param([string] $RunRoot)
    $root = [IO.Path]::GetFullPath($RunRoot).TrimEnd('\')
    $leaf = [IO.Path]::GetFileName($root)
    $labPath = $root
    if ($leaf -ieq 'agent-bridge') {
        $artifacts = [IO.Path]::GetDirectoryName($root)
        if ([IO.Path]::GetFileName($artifacts) -ieq 'artifacts') { $labPath = [IO.Path]::GetDirectoryName($artifacts) }
    }
    $labName = [IO.Path]::GetFileName($labPath)
    $briefs = @()
    foreach ($file in @([IO.Directory]::GetFiles($labPath, 'brief-*.md'))) {
        $briefs += [pscustomobject]@{
            Path = $file
            Name = [IO.Path]::GetFileName($file)
            MtimeUtc = ([IO.File]::GetLastWriteTimeUtc($file)).Ticks
            Title = (Get-OrchChatDeepSeekLabBriefTitle $file)
        }
    }
    $lastSession = ''
    $sessionPath = Join-Path $labPath 'last-session.txt'
    if ([IO.File]::Exists($sessionPath)) {
        try { $lastSession = ([IO.File]::ReadAllText($sessionPath, [Text.Encoding]::UTF8)).Trim() } catch { $lastSession = '' }
    }
    return [pscustomobject]@{ LabName = $labName; LabPath = $labPath; Briefs = @($briefs); LastSession = $lastSession }
}

function ConvertTo-OrchChatDeepSeekCachedRun {
    param([string] $Path, [string] $Lab, [string] $LabPath, [string] $BriefFile, [string] $BriefTitle, [string] $LastSession, [long] $DirMtimeUtc = 0)
    $name = [IO.Path]::GetFileName($Path)
    $task = Read-OrchChatDeepSeekLabPeek -Path (Join-Path $Path 'task.txt') -MaxLines 45 -MaxChars 4096
    $summary = Read-OrchChatDeepSeekLabPeek -Path (Join-Path $Path 'summary.txt') -MaxLines 6 -MaxChars 512
    $addressPath = Join-Path $Path 'address.txt'
    $address = ''
    if ([IO.File]::Exists($addressPath)) {
        try { $address = ([IO.File]::ReadAllText($addressPath, [Text.Encoding]::UTF8)).Trim() } catch { $address = '' }
    }
    $provider = 'deepseek'
    $providerPath = Join-Path $Path 'provider.txt'
    if ([IO.File]::Exists($providerPath)) {
        try { $provider = ([IO.File]::ReadAllText($providerPath, [Text.Encoding]::UTF8)).Trim().ToLowerInvariant() } catch { $provider = 'deepseek' }
    }
    if ($provider -notin @('deepseek', 'codex')) { $provider = 'deepseek' }
    $start = [DateTime]::MinValue
    if ($name -match '^(\d{8})-(\d{6})-') {
        try {
            $start = [DateTime]::ParseExact(($Matches[1] + $Matches[2]), 'yyyyMMddHHmmss',
                [Globalization.CultureInfo]::InvariantCulture).ToUniversalTime()
        } catch { $start = [DateTime]::MinValue }
    }
    if ($start -eq [DateTime]::MinValue) {
        try { $start = [IO.Directory]::GetLastWriteTimeUtc($Path) } catch { $start = [DateTime]::UtcNow }
    }
    $finalPath = Join-Path $Path 'final.txt'
    $ended = ([IO.File]::Exists($finalPath) -or [IO.File]::Exists((Join-Path $Path 'run.json')) -or
        [IO.File]::Exists((Join-Path $Path 'summary.txt')))
    $last = $start
    if ($ended) {
        try { $last = [IO.File]::GetLastWriteTimeUtc($finalPath) } catch { $last = $start }
    } else {
        try { $last = [IO.Directory]::GetLastWriteTimeUtc($Path) } catch { $last = $start }
    }
    $head = ''
    foreach ($line in @($task -split "`r?`n")) {
        $trimmed = $line.Trim()
        if (-not [string]::IsNullOrWhiteSpace($trimmed)) { $head = $trimmed; break }
    }
    return [ordered]@{
        Name = $name; Path = $Path; Lab = $Lab; LabPath = $LabPath
        StartUtc = $start.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
        LastUtc = $last.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
        Ended = [bool]$ended; Address = $address; TaskHead = $head; TaskPeek = ($task + "`n" + $summary).Trim()
        Provider = $provider
        BriefFile = $BriefFile; BriefTitle = $BriefTitle; LastSession = $LastSession
        # A finished run only changes by a new directory entry, which bumps DirMtimeUtc.
        # shortcut: an in-place edit of sealed text is not seen; seal on file mtime if runs ever rewrite task/summary after final.
        DirMtimeUtc = [long]$DirMtimeUtc
    }
}

function Read-OrchChatDeepSeekLabRoot {
    param([string] $RunRoot, $Previous = $null)
    $info = Get-OrchChatDeepSeekLabRootInfo $RunRoot
    $runDirs = @()
    try { $runDirs = @([IO.Directory]::GetDirectories($RunRoot)) } catch { $runDirs = @() }
    # Sealed runs keep their parsed record; only an unfinished run is read again.
    $sealed = @{}
    foreach ($run in @($Previous.runs)) {
        if ($null -eq $run -or -not [bool]$run.Ended) { continue }
        $key = ([string]$run.Name).ToLowerInvariant()
        if (-not [string]::IsNullOrWhiteSpace($key)) { $sealed[$key] = $run }
    }
    $runs = @()
    $readCount = 0
    foreach ($dir in @($runDirs)) {
        $name = [IO.Path]::GetFileName($dir)
        if ($name -notmatch $script:OrchChatDeepSeekRunPattern) { continue }
        $dirMtime = ([IO.Directory]::GetLastWriteTimeUtc($dir)).Ticks
        $old = $null
        $key = $name.ToLowerInvariant()
        if ($sealed.ContainsKey($key)) { $old = $sealed[$key] }
        if ($null -ne $old -and [long]$old.DirMtimeUtc -eq $dirMtime) { $runs += ,$old; continue }
        $readCount++
        $runs += (ConvertTo-OrchChatDeepSeekCachedRun -Path $dir -Lab $info.LabName -LabPath $info.LabPath `
            -BriefFile '' -BriefTitle '' -LastSession $info.LastSession -DirMtimeUtc $dirMtime)
    }
    $chosen = $null
    foreach ($brief in @($info.Briefs)) {
        $hit = $false
        foreach ($run in @($runs)) {
            if ([string]$run.TaskPeek -match [regex]::Escape([string]$brief.Name) -or
                [string]$run.TaskPeek -match [regex]::Escape([string]$brief.Title)) { $hit = $true; break }
        }
        if ($hit) { $chosen = $brief; break }
    }
    if ($null -eq $chosen -and @($info.Briefs).Count -gt 0) {
        $chosen = @($info.Briefs | Sort-Object MtimeUtc -Descending)[0]
    }
    $briefFile = ''
    $briefTitle = ''
    if ($null -ne $chosen) { $briefFile = [string]$chosen.Path; $briefTitle = [string]$chosen.Title }
    foreach ($run in @($runs)) { $run.BriefFile = $briefFile; $run.BriefTitle = $briefTitle }
    $runNames = @($runs | ForEach-Object { [string]$_.Name })
    return [ordered]@{
        rootMtimeUtc = ([IO.Directory]::GetLastWriteTimeUtc($RunRoot)).Ticks
        labName = [string]$info.LabName; labPath = [string]$info.LabPath
        briefFile = $briefFile; briefTitle = $briefTitle; lastSession = [string]$info.LastSession
        runs = @($runs); runCount = @($runs).Count; runNames = @($runNames); runFoldersRead = $readCount
    }
}

function Read-OrchChatDeepSeekLabCacheFile {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $null }
    try {
        $cache = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $cache -or [int]$cache.version -ne $script:OrchChatDeepSeekLabCacheVersion) { return $null }
        return $cache
    } catch { return $null }
}

function Write-OrchChatDeepSeekLabCacheFile {
    param([string] $Path, $Cache)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $temp = $Path + '.' + $PID + '.tmp'
    try {
        $json = ConvertTo-Json -InputObject $Cache -Depth 8 -Compress
        [IO.File]::WriteAllText($temp, $json, (New-Object Text.UTF8Encoding($false)))
        Move-Item -LiteralPath $temp -Destination $Path -Force
    } catch {
        if ([IO.File]::Exists($temp)) { try { [IO.File]::Delete($temp) } catch { } }
    }
}

function Get-OrchChatDeepSeekThreadBridgeRootForCache {
    param([string] $Root)
    if (Test-Path function:Get-OrchThreadBridgeRoot) {
        try { return [string](Get-OrchThreadBridgeRoot $Root) } catch { }
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_THREAD_BRIDGE_ROOT)) { return [string]$env:ORCH_TEST_THREAD_BRIDGE_ROOT }
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_CHATS_BRIDGE_ROOT)) { return [string]$env:ORCH_TEST_CHATS_BRIDGE_ROOT }
    return 'A:\Zombera\artifacts\agent-bridge'
}

function Get-OrchChatDeepSeekLabData {
    param([string] $Root, [switch] $NoCache)
    $fullRoot = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $cachePath = Get-OrchChatDeepSeekLabCachePath $fullRoot
    $cache = $null
    if (-not $NoCache) { $cache = Read-OrchChatDeepSeekLabCacheFile $cachePath }
    $cacheUsable = $false
    if ($null -ne $cache) {
        try {
            $age = ([DateTime]::UtcNow - ([DateTime]$cache.generatedUtc).ToUniversalTime()).TotalSeconds
            $cacheUsable = ($age -ge 0 -and $age -lt $script:OrchChatDeepSeekLabCacheSeconds)
        } catch { $cacheUsable = $false }
    }
    $rootEntries = @{}
    if ($null -ne $cache -and $null -ne $cache.roots) {
        # Previous entries still feed sealed runs; their root mtime only counts while fresh.
        foreach ($property in @($cache.roots.PSObject.Properties)) { $rootEntries[$property.Name.ToLowerInvariant()] = $property.Value }
    }
    $roots = @(Get-OrchChatDeepSeekRunRoots $fullRoot)
    $runFoldersRead = 0
    $rootsRead = 0
    $labs = @()
    $runs = @()
    $rootsOut = [ordered]@{}
    $hit = $true
    foreach ($rootInfo in @($roots)) {
        $key = ([string]$rootInfo.Path).ToLowerInvariant()
        $entry = $null
        if ($rootEntries.ContainsKey($key)) { $entry = $rootEntries[$key] }
        if ($cacheUsable -and $null -ne $entry -and [long]$entry.rootMtimeUtc -eq [long]$rootInfo.MtimeUtc) {
            # Cache hit for this root.
        } else {
            $hit = $false
            $rootsRead++
            $entry = Read-OrchChatDeepSeekLabRoot $rootInfo.Path -Previous $entry
            $runFoldersRead += [int]$entry.runFoldersRead
        }
        if ($null -eq $entry) { continue }
        $rootsOut[$key] = $entry
        $labRuns = @()
        foreach ($run in @($entry.runs)) {
            $runs += ,$run
            $labRuns += ,([string]$run.Name)
        }
        $labs += [pscustomobject]@{
            Name = [string]$entry.labName; Path = [string]$entry.labPath
            BriefFile = [string]$entry.briefFile; BriefTitle = [string]$entry.briefTitle
            LastSession = [string]$entry.lastSession; Runs = @($labRuns)
        }
    }

    $bridgeRoot = Get-OrchChatDeepSeekThreadBridgeRootForCache $fullRoot
    $bridgeEntry = $null
    if (-not [string]::IsNullOrWhiteSpace($bridgeRoot) -and [IO.Directory]::Exists($bridgeRoot)) {
        $bridgeRoot = [IO.Path]::GetFullPath($bridgeRoot).TrimEnd('\')
        $bridgeKey = 'bridge:' + $bridgeRoot.ToLowerInvariant()
        $bridgeMtime = ([IO.Directory]::GetLastWriteTimeUtc($bridgeRoot)).Ticks
        if ($cacheUsable -and $null -ne $cache.bridge -and [long]$cache.bridge.rootMtimeUtc -eq [long]$bridgeMtime) {
            $bridgeEntry = $cache.bridge
        } else {
            $hit = $false
            $bridgeEntry = Read-OrchChatDeepSeekLabRoot $bridgeRoot -Previous $cache.bridge
            $bridgeEntry.labName = ''
            $bridgeEntry.labPath = ''
            $bridgeEntry.briefFile = ''
            $bridgeEntry.briefTitle = ''
            $bridgeEntry.lastSession = ''
            $runFoldersRead += [int]$bridgeEntry.runFoldersRead
            $rootsRead++
        }
    }
    $bridgeRuns = @()
    if ($null -ne $bridgeEntry) {
        foreach ($run in @($bridgeEntry.runs)) {
            $taskFile = ''
            $m = [regex]::Match([string]$run.TaskPeek, '(?i)([A-Z]:\\[^\s`"''<>|]+\.md)')
            if ($m.Success) { $taskFile = $m.Groups[1].Value }
            $start = [DateTime]::MinValue
            try { $start = [DateTime]::Parse([string]$run.StartUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() } catch { }
            $bridgeRuns += [pscustomobject]@{
                Name = [string]$run.Name; Path = [string]$run.Path; Start = $start
                Task = [string]$run.TaskPeek; Summary = ''; TaskFile = $taskFile
                Address = [string]$run.Address; Ended = [bool]$run.Ended
                Provider = $(if ([string]::IsNullOrWhiteSpace([string]$run.Provider)) { 'deepseek' } else { [string]$run.Provider })
            }
        }
    }

    if (-not $hit) {
        $cacheOut = [ordered]@{
            version = $script:OrchChatDeepSeekLabCacheVersion
            generatedUtc = [DateTime]::UtcNow.ToString('o')
            roots = $rootsOut
            bridge = $bridgeEntry
        }
        Write-OrchChatDeepSeekLabCacheFile -Path $cachePath -Cache $cacheOut
    }
    return [pscustomobject]@{
        Labs = @($labs); Runs = @($runs); BridgeRuns = @($bridgeRuns)
        CacheHit = [bool]$hit; RunFoldersRead = [int]$runFoldersRead; RootsRead = [int]$rootsRead
        CachePath = $cachePath; GeneratedUtc = [DateTime]::UtcNow
    }
}
