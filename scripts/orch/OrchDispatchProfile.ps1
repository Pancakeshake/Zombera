# OrchDispatchProfile.ps1 - read-only chat profiles and settings for the T18 dispatcher.
# Facts come from handoff markdown and bridge run dirs only: no writes, no launches,
# no git and no network. Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchChatWords)) {
    $chats = Join-Path $PSScriptRoot 'OrchChats.ps1'
    if ([IO.File]::Exists($chats)) { . $chats }
}
$runsPath = Join-Path $PSScriptRoot 'OrchDispatchRuns.ps1'
if (-not (Test-Path function:Get-OrchDispatchRunFacts) -and [IO.File]::Exists($runsPath)) { . $runsPath }
function Get-OrchDispatchFullPath {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    try { return [IO.Path]::GetFullPath($Path) } catch { return $Path }
}
function Get-OrchDispatchPaths {
    param([string] $Root)
    $root = Get-OrchDispatchFullPath $Root
    $orch = Join-Path (Join-Path $root 'artifacts') 'orch'
    $dispatch = Join-Path $orch 'dispatch'
    return [pscustomobject]@{
        Root = $root; DispatchDir = $dispatch; RecordsDir = (Join-Path $dispatch 'records')
        QueueDir = (Join-Path $dispatch 'queue'); BriefsDir = (Join-Path $dispatch 'briefs')
        HandoffRoot = (Get-OrchDispatchHandoffRoot $root); AttributionPath = (Join-Path $dispatch 'attribution.json')
    }
}
function Get-OrchDispatchHandoffRoot {
    param([string] $Root)
    $root = Get-OrchDispatchFullPath $Root
    $rootHandoff = Join-Path $root 'handoff'
    if ([IO.Directory]::Exists($rootHandoff)) { return $rootHandoff }
    $lab = ''
    try {
        if (-not [string]::IsNullOrWhiteSpace($PSScriptRoot)) { $lab = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..')) }
    } catch { $lab = '' }
    if ([string]::IsNullOrWhiteSpace($lab)) { $lab = $root }
    $stateDir = Join-Path $lab 'test-state'
    $copy = Join-Path $stateDir 'handoff-copy'
    if ([IO.Directory]::Exists($copy)) { return $copy }
    return $rootHandoff
}
function Add-OrchDispatchSection {
    param($Sections, [string] $Name, $Lines)
    if ([string]::IsNullOrWhiteSpace($Name)) { return }
    $body = ''
    try { $body = (@($Lines.ToArray()) -join "`n").Trim() } catch { $body = '' }
    if ($Sections.ContainsKey($Name)) { $Sections[$Name] = (([string]$Sections[$Name] + "`n" + $body).Trim()) }
    else { $Sections[$Name] = $body }
}
function Get-OrchDispatchIdentityValue {
    param($Identity, [string[]] $Keys)
    if ($null -eq $Identity) { return '' }
    foreach ($key in @($Keys)) {
        if (-not $Identity.ContainsKey($key)) { continue }
        $value = ([string]$Identity[$key]).Trim()
        if (-not [string]::IsNullOrWhiteSpace($value)) { return $value }
    }
    return ''
}
function ConvertTo-OrchDispatchStateWord {
    param([string] $Value)
    $text = ([string]$Value).ToLowerInvariant()
    if ($text -match '(?i)\barchived\b') { return 'archived' }
    if ($text -match '(?i)\b(running|working|busy|active)\b') { return 'running' }
    if ($text -match '(?i)\b(waiting|blocked|held|paused)\b') { return 'waiting' }
    return 'idle'
}
function ConvertTo-OrchDispatchCarrier {
    param([string] $Value)
    $text = ([string]$Value).ToLowerInvariant()
    if ($text -match '(?i)\bcodex\b') { return 'codex' }
    if ($text -match '(?i)\bdeepseek\b') { return 'deepseek' }
    return 'claude'
}
function Get-OrchDispatchLabs {
    param([string] $Text)
    $out = New-Object 'System.Collections.Generic.List[string]'
    $seen = @{}
    $trimChars = [char[]]@('\', '/', '.', ',', ';', ':', ')', ']', '}', '"', [char]39, [char]96)
    foreach ($m in [regex]::Matches([string]$Text, '(?i)\bA:[\\/]ZomberaTemp(?:[\\/][^\s"''<>|,;\)\]\}]+)+')) {
        $p = ([string]$m.Value).TrimEnd($trimChars)
        if ([string]::IsNullOrWhiteSpace($p)) { continue }
        $key = $p.ToLowerInvariant()
        if (-not $seen.ContainsKey($key)) { $seen[$key] = $true; $out.Add($p) }
    }
    foreach ($m in [regex]::Matches([string]$Text, '`([^`\r\n]{1,300})`')) {
        $p = ([string]$m.Groups[1].Value).Trim().TrimEnd($trimChars)
        if ($p -notmatch '^(?i)A:[\\/]ZomberaTemp([\\/]|$)' -or $p -match '[<>"|]') { continue }
        $key = $p.ToLowerInvariant()
        if (-not $seen.ContainsKey($key)) { $seen[$key] = $true; $out.Add($p) }
    }
    return @($out.ToArray())
}
function Get-OrchDispatchFilePaths {
    param([string] $Text)
    $files = New-Object 'System.Collections.Generic.List[string]'
    $folders = New-Object 'System.Collections.Generic.List[string]'
    $seen = @{}
    $known = @('scripts', 'artifacts', 'test-state', 'tests', 'tools', 'assets', 'docs', 'src', 'handoff',
        'usage', 'code', 'lab', 'labs', 'slot', 'slots', 'data', 'packages', 'projectsettings',
        'library', 'services', '.git', 'agent-bridge')
    $trimChars = [char[]]@('\', '/', '.', ',', ';', ':', ')', ']', '}', '"', [char]39, [char]96)
    $candidates = New-Object 'System.Collections.Generic.List[string]'
    $body = [string]$Text
    foreach ($m in [regex]::Matches($body, '`([^`\r\n]{1,300})`')) {
        $span = ([string]$m.Groups[1].Value).Trim()
        if ($span -match '^(?i)[A-Za-z]:[\\/]' -or $span -notmatch '\s') { $candidates.Add($span) }
    }
    $patterns = @(
        '(?i)(?<![A-Za-z0-9])[A-Za-z]:[\\/][^\s"''<>|,;\)\]\}]+',
        '(?i)(?<![A-Za-z0-9_.\-\\/])(?:\.{1,2}[\\/])?(?:[A-Za-z0-9_.\-]+[\\/]){1,}[A-Za-z0-9_.\-]+',
        '(?i)(?<![A-Za-z0-9_.\-\\/])[A-Za-z0-9_][A-Za-z0-9_.\-]*\.(?:ps1|psm1|json|jsonl|md|txt|cs|js|ts|yml|yaml|png|jpg|jpeg|log|exe|dll|asset|prefab|mat|shader|csproj|sln|patch|diff|xml|html|css)\b'
    )
    foreach ($pattern in $patterns) {
        foreach ($m in [regex]::Matches($body, $pattern)) { $candidates.Add([string]$m.Value) }
    }
    foreach ($raw in @($candidates.ToArray())) {
        $v = ([string]$raw).Trim().TrimEnd($trimChars)
        if ([string]::IsNullOrWhiteSpace($v) -or $v.Length -gt 300) { continue }
        if ($v -match '[<>"|*?]' -or $v -match '\r|\n' -or $v -match '://') { continue }
        if ($v -match '\s' -and $v -notmatch '^(?i)[A-Za-z]:[\\/]') { continue }
        $norm = (($v -replace '\\', '/') -replace '/{2,}', '/').TrimEnd('/')
        if ($norm.StartsWith('./')) { $norm = $norm.Substring(2) }
        if ([string]::IsNullOrWhiteSpace($norm) -or $norm -match '^[A-Za-z]:$') { continue }
        $leaf = (($norm -split '/')[-1])
        $hasExt = ($leaf -match '^[^./]+\.[A-Za-z0-9][A-Za-z0-9._-]{0,12}$')
        if ($norm -notmatch '^(?i)[A-Za-z]:/') {
            $first = (($norm -split '/')[0]).ToLowerInvariant()
            $dotted = ($v.StartsWith('.\') -or $v.StartsWith('..\'))
            if (($known -notcontains $first) -and -not $hasExt -and -not $dotted) { continue }
        }
        $isFile = $hasExt -and -not ($v.EndsWith('/') -or $v.EndsWith('\'))
        $norm = $norm.ToLowerInvariant()
        if ($seen.ContainsKey($norm)) { continue }
        $seen[$norm] = $true
        if ($isFile) { $files.Add($norm) } else { $folders.Add($norm) }
    }
    return [pscustomobject]@{ Files = @($files.ToArray()); Folders = @($folders.ToArray()) }
}
function Get-OrchDispatchCommits {
    param([string] $Text)
    $out = New-Object 'System.Collections.Generic.List[string]'
    $seen = @{}
    $idKey = '(?i)^\s*-\s*(session\s*id|sessionid|cli\s*session\s*id|clisessionid|deepseek\s*session\s*id|deepseeksessionid|lab\s*base|base\s*sha|basesha|source\s*head|sourcehead|session\s*bytes|sessionbytes|size)\s*:'
    foreach ($line in [regex]::Split([string]$Text, '\r?\n')) {
        if ($line -match $idKey) { continue }
        foreach ($m in [regex]::Matches($line, '(?<![0-9A-Za-z_.\-\\/])[0-9A-Fa-f]{7,40}(?![0-9A-Za-z_\\/\-])')) {
            $sha = ([string]$m.Value).ToLowerInvariant()
            if (-not $seen.ContainsKey($sha)) { $seen[$sha] = $true; $out.Add($sha) }
        }
    }
    return @($out.ToArray())
}
function Read-OrchDispatchHandoff {
    param([string] $Path)
    $full = Get-OrchDispatchFullPath $Path
    $text = ''
    if (-not [string]::IsNullOrWhiteSpace($full) -and [IO.File]::Exists($full)) {
        try { $text = [IO.File]::ReadAllText($full, [Text.Encoding]::UTF8) } catch { $text = '' }
    }
    $name = ''
    if (-not [string]::IsNullOrWhiteSpace($full)) { $name = [IO.Path]::GetFileNameWithoutExtension($full) }
    $title = ''
    $tm = [regex]::Match($text, '(?m)^#(?!#)\s+(.+?)\s*$')
    if ($tm.Success) { $title = $tm.Groups[1].Value.Trim() }
    $sections = @{}
    $current = $null
    $buffer = New-Object 'System.Collections.Generic.List[string]'
    foreach ($line in [regex]::Split($text, '\r?\n')) {
        $h2 = [regex]::Match($line, '^##(?!#)\s+(.+?)\s*$')
        if ($h2.Success) {
            Add-OrchDispatchSection $sections $current $buffer
            $current = $h2.Groups[1].Value.Trim().ToLowerInvariant(); $buffer.Clear(); continue
        }
        if ($line -match '^#(?!#)\s+') {
            Add-OrchDispatchSection $sections $current $buffer
            $current = $null; $buffer.Clear(); continue
        }
        if ($null -ne $current) { $buffer.Add([string]$line) }
    }
    Add-OrchDispatchSection $sections $current $buffer
    $identity = @{}
    $hasIdentity = $sections.ContainsKey('identity')
    $identityText = $text
    if ($hasIdentity) { $identityText = [string]$sections['identity'] }
    $known = @('name', 'title', 'sessionid', 'session id', 'clisessionid', 'cli session id', 'cwd (recorded)',
        'cwd', 'workdir', 'carrier', 'provider', 'type', 'last activity', 'last activity utc', 'lastactivity',
        'draft state', 'state', 'status', 'lab base', 'base sha', 'basesha', 'sourcehead', 'source head',
        'deepseeksessionid', 'deepseek session id', 'sessionbytes', 'session bytes', 'session size', 'size')
    foreach ($line in [regex]::Split($identityText, '\r?\n')) {
        $m = [regex]::Match($line, '^\s*-\s*([^:]+?)\s*:\s*(.*?)\s*$')
        if (-not $m.Success) { continue }
        $key = [regex]::Replace(([string]$m.Groups[1].Value).Trim().ToLowerInvariant(), '\s+', ' ')
        if ([string]::IsNullOrWhiteSpace($key)) { continue }
        if (-not $hasIdentity -and ($known -notcontains $key)) { continue }
        if (-not $identity.ContainsKey($key)) { $identity[$key] = ([string]$m.Groups[2].Value).Trim() }
    }
    $goal = ''
    if ($sections.ContainsKey('goal')) { $goal = [string]$sections['goal'] }
    if ([string]::IsNullOrWhiteSpace($title)) { $title = (Get-OrchDispatchIdentityValue $identity @('title')) }
    $status = Get-OrchDispatchIdentityValue $identity @('status')
    if ([string]::IsNullOrWhiteSpace($status)) {
        foreach ($sectionName in @('state now', 'current state', 'current status')) {
            if (-not $sections.ContainsKey($sectionName)) { continue }
            foreach ($line in [regex]::Split([string]$sections[$sectionName], '\r?\n')) {
                $sm = [regex]::Match($line, '(?i)^\s*-\s*status\s*:\s*(.*?)\s*$')
                if ($sm.Success) { $status = $sm.Groups[1].Value.Trim(); break }
            }
            if (-not [string]::IsNullOrWhiteSpace($status)) { break }
        }
    }
    $stateRaw = Get-OrchDispatchIdentityValue $identity @('draft state', 'state', 'status')
    if ([string]::IsNullOrWhiteSpace($stateRaw)) { $stateRaw = $status }
    $state = ConvertTo-OrchDispatchStateWord $stateRaw
    $carrier = ConvertTo-OrchDispatchCarrier (Get-OrchDispatchIdentityValue $identity @('carrier', 'provider', 'type'))
    $paths = Get-OrchDispatchFilePaths $text
    $labsText = $text
    foreach ($sectionName in @('labs and paths', 'labs', 'lab')) {
        if ($sections.ContainsKey($sectionName)) { $labsText = [string]$sections[$sectionName]; break }
    }
    return [pscustomobject]@{
        Name = $name; Title = $title; Text = $text; Path = $full; Sections = $sections; Identity = $identity
        Goal = $goal; Labs = @(Get-OrchDispatchLabs $labsText); Files = @($paths.Files); Folders = @($paths.Folders)
        Commits = @(Get-OrchDispatchCommits $text); Carrier = $carrier; State = $state
        LastActivity = (Get-OrchDispatchIdentityValue $identity @('last activity', 'last activity utc', 'lastactivity'))
        SessionId = (Get-OrchDispatchIdentityValue $identity @('sessionid', 'session id'))
        DeepseekSessionId = (Get-OrchDispatchIdentityValue $identity @('deepseeksessionid', 'deepseek session id'))
        CliSessionId = (Get-OrchDispatchIdentityValue $identity @('clisessionid', 'cli session id'))
        Cwd = (Get-OrchDispatchIdentityValue $identity @('cwd (recorded)', 'cwd', 'workdir'))
        BaseSha = (Get-OrchDispatchIdentityValue $identity @('lab base', 'base sha', 'basesha', 'sourcehead', 'source head'))
        Status = $status
    }
}
function Get-OrchDispatchConfig {
    param([string] $Root)
    $root = Get-OrchDispatchFullPath $Root
    $path = Join-Path (Join-Path $root 'usage') 'dispatch.json'
    $cfg = [ordered]@{
        ranker = 'qwen'; maxResumeBytes = [long]2097152; minScore = [double]2.0
        rankerTimeoutSec = 30; targetBaseSha = ''; maxProfiles = 5; path = $path
    }
    if (-not [IO.File]::Exists($path)) { return [pscustomobject]$cfg }
    try { $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
    catch { return [pscustomobject]$cfg }
    if ($null -eq $obj) { return [pscustomobject]$cfg }
    $inv = [Globalization.CultureInfo]::InvariantCulture
    $ranker = ([string]$obj.ranker).Trim().ToLowerInvariant()
    if ($ranker -eq 'qwen' -or $ranker -eq 'flash') { $cfg.ranker = $ranker }
    $n64 = [long]0; $n32 = 0; $d = [double]0
    if ($null -ne $obj.PSObject.Properties['maxResumeBytes'] -and [long]::TryParse([string]$obj.maxResumeBytes, [Globalization.NumberStyles]::Integer, $inv, [ref]$n64) -and $n64 -ge 0) { $cfg.maxResumeBytes = $n64 }
    if ($null -ne $obj.PSObject.Properties['rankerTimeoutSec'] -and [int]::TryParse([string]$obj.rankerTimeoutSec, [Globalization.NumberStyles]::Integer, $inv, [ref]$n32) -and $n32 -ge 0) { $cfg.rankerTimeoutSec = $n32 }
    if ($null -ne $obj.PSObject.Properties['maxProfiles'] -and [int]::TryParse([string]$obj.maxProfiles, [Globalization.NumberStyles]::Integer, $inv, [ref]$n32) -and $n32 -gt 0) { $cfg.maxProfiles = $n32 }
    if ($null -ne $obj.PSObject.Properties['minScore'] -and [double]::TryParse([string]$obj.minScore, [Globalization.NumberStyles]::Float, $inv, [ref]$d) -and -not [double]::IsNaN($d) -and -not [double]::IsInfinity($d)) { $cfg.minScore = $d }
    if ($null -ne $obj.PSObject.Properties['targetBaseSha']) { $cfg.targetBaseSha = ([string]$obj.targetBaseSha).Trim() }
    return [pscustomobject]$cfg
}
function Read-OrchDispatchRouterModel {
    param([string] $Root)
    $root = Get-OrchDispatchFullPath $Root
    $path = Join-Path (Join-Path $root 'usage') 'inference-routes.json'
    if (-not [IO.File]::Exists($path)) { return '' }
    try { $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
    catch { return '' }
    if ($null -eq $obj -or $null -eq $obj.PSObject.Properties['deepseek']) { return '' }
    $deep = $obj.deepseek
    if ($null -eq $deep -or $null -eq $deep.PSObject.Properties['model']) { return '' }
    return ([string]$deep.model).Trim()
}
function Get-OrchDispatchProfiles {
    param([string] $Root, [string] $HandoffRoot = '')
    $root = Get-OrchDispatchFullPath $Root
    if ([string]::IsNullOrWhiteSpace($HandoffRoot)) { $HandoffRoot = Get-OrchDispatchHandoffRoot $root }
    $HandoffRoot = Get-OrchDispatchFullPath $HandoffRoot
    if (-not [IO.Directory]::Exists($HandoffRoot)) { return @() }
    $files = @()
    try { $files = @([IO.Directory]::GetFiles($HandoffRoot, '*.md') | Sort-Object) } catch { return @() }
    $profiles = New-Object 'System.Collections.Generic.List[object]'
    foreach ($file in $files) {
        if ([IO.Path]::GetFileName($file) -ieq 'INDEX.md') { continue }
        $h = Read-OrchDispatchHandoff $file
        $title = [string]$h.Title
        $goal = [string]$h.Goal
        $systems = New-Object 'System.Collections.Generic.List[string]'
        $wordSeen = @{}
        foreach ($word in @((Get-OrchChatWords $title) + (Get-OrchChatWords $goal))) {
            $w = ([string]$word).ToLowerInvariant()
            if ([string]::IsNullOrWhiteSpace($w) -or $wordSeen.ContainsKey($w)) { continue }
            $wordSeen[$w] = $true; $systems.Add($w)
        }
        $lab = ''
        foreach ($candidate in @($h.Labs)) {
            $leaf = [IO.Path]::GetFileName(([string]$candidate).TrimEnd('\', '/'))
            if ($leaf -match '^\d{8}-\d{6}-\d+$') { continue }
            if ($leaf -match '\.(ps1|psm1|json|jsonl|md|txt|cs|js|ts|yml|yaml|png|jpe?g|log|exe|dll|asset|prefab|mat|shader|csproj|sln|patch|diff|xml|html|css)$') { continue }
            $lab = [string]$candidate; break
        }
        if ([string]::IsNullOrWhiteSpace($lab)) {
            foreach ($candidate in @($h.Labs)) { if ([IO.Directory]::Exists([string]$candidate)) { $lab = [string]$candidate; break } }
        }
        if ([string]::IsNullOrWhiteSpace($lab)) { $lab = [string]$h.Cwd }
        $name = [string]$h.Name
        if ([string]::IsNullOrWhiteSpace($name)) { $name = (Get-OrchDispatchIdentityValue $h.Identity @('name')) }
        $profiles.Add([pscustomobject]@{
            name = $name; title = $title; handoffPath = [string]$h.Path; handoffText = [string]$h.Text
            carrier = [string]$h.Carrier; systems = @($systems.ToArray()); files = @($h.Files); folders = @($h.Folders)
            labs = @($h.Labs); commits = @($h.Commits); sessionId = ''; sessionBytes = [long]0
            sessionRunDir = ''; deepseekSessionId = ''; lab = $lab; baseSha = [string]$h.BaseSha
            state = [string]$h.State; lastActivityUtc = [string]$h.LastActivity; status = [string]$h.Status
            cwd = [string]$h.Cwd; cliSessionId = [string]$h.CliSessionId; goal = $goal; identity = $h.Identity
        })
    }
    $all = @($profiles.ToArray())
    $leafMap = @{}
    foreach ($p in $all) {
        $set = @{}
        foreach ($m in [regex]::Matches([string]$p.handoffText, '\d{8}-\d{6}-\d+')) { $set[$m.Value] = $true }
        $leafMap[[string]$p.name] = $set
    }
    $runs = @(Get-OrchDispatchRunDirs -Root $root -Profiles $all)
    $facts = New-Object 'System.Collections.Generic.List[object]'
    foreach ($dir in $runs) {
        $f = Get-OrchDispatchRunMeta $dir
        $facts.Add([pscustomobject]@{ Facts = $f; Dir = $dir; Key = (Get-OrchDispatchRunSortKey $dir ([string]$f.start)) })
    }
    foreach ($profile in $all) {
        $winner = $null
        foreach ($run in @($facts.ToArray())) {
            if ([string]::IsNullOrWhiteSpace([string]$run.Facts.sessionId)) { continue }
            if (-not (Test-OrchDispatchRunMatchesProfile $profile $run.Facts $run.Dir $leafMap[[string]$profile.name])) { continue }
            if ($null -eq $winner -or [string]::CompareOrdinal([string]$run.Key, [string]$winner.Key) -gt 0) { $winner = $run }
        }
        if ($null -ne $winner) {
            $winner.Facts.bytes = Measure-OrchDispatchDirBytes $winner.Dir
            $null = Set-OrchDispatchProfileRun $profile $winner.Facts $winner.Dir
            continue
        }
        $deep = Get-OrchDispatchIdentityValue $profile.identity @('deepseeksessionid', 'deepseek session id')
        if (-not [string]::IsNullOrWhiteSpace($deep)) {
            $profile.sessionId = $deep
            $profile.deepseekSessionId = $deep
            $sizeText = Get-OrchDispatchIdentityValue $profile.identity @('sessionbytes', 'session bytes', 'session size', 'size', 'bytes')
            $size = [long]0
            if (-not [string]::IsNullOrWhiteSpace($sizeText) -and [long]::TryParse($sizeText, [ref]$size) -and $size -ge 0) { $profile.sessionBytes = $size }
        }
    }
    return @($all)
}
function Get-OrchDispatchProfileByName {
    param($Profiles, [string] $Name)
    if ([string]::IsNullOrWhiteSpace($Name)) { return $null }
    foreach ($p in @($Profiles)) {
        if ($null -ne $p -and [string]::Equals([string]$p.name, $Name, [StringComparison]::OrdinalIgnoreCase)) { return $p }
    }
    return $null
}
function Test-OrchDispatchLabBehind {
    param($Profile, $Config)
    if ($null -eq $Profile -or $null -eq $Config) { return $false }
    $baseSha = ([string]$Profile.baseSha).Trim()
    $target = ([string]$Config.targetBaseSha).Trim()
    if ([string]::IsNullOrWhiteSpace($baseSha) -or [string]::IsNullOrWhiteSpace($target)) { return $false }
    return (-not [string]::Equals($baseSha, $target, [StringComparison]::OrdinalIgnoreCase))
}
