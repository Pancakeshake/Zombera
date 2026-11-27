# OrchOwners.ps1 - area -> path globs, and the check a finished worker diff runs.
# Windows PowerShell 5.1 only.

function Get-OrchOwnersPath {
    param([string] $Root)
    return (Join-Path $Root 'owners.json')
}

function Read-OrchOwners {
    param([string] $Root)
    $owners = [ordered]@{}
    $path = Get-OrchOwnersPath $Root
    if (-not [IO.File]::Exists($path)) { return $owners }
    try { $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop }
    catch { Throw-Orch 5 "owners: owners.json is invalid: $($_.Exception.Message)" }
    if ($null -eq $raw) { return $owners }
    foreach ($p in $raw.PSObject.Properties) {
        $owners[[string]$p.Name] = @($p.Value | ForEach-Object { [string]$_ })
    }
    return $owners
}

function Write-OrchOwners {
    param([string] $Root, $Owners)
    $path = Get-OrchOwnersPath $Root
    if (-not [IO.Directory]::Exists($Root)) { $null = [IO.Directory]::CreateDirectory($Root) }
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $Owners -Depth 8) + "`n")
}

function Get-OrchAreaGlobs {
    param([string] $Root, [string] $Area)
    $owners = Read-OrchOwners $Root
    if (-not $owners.Contains($Area)) { return @() }
    return @($owners[$Area])
}

function Test-OrchOwnership {
    param([string] $Root, [string] $Area, [string[]] $Paths, $Owners = $null)
    $owners = $Owners
    if ($null -eq $owners) { $owners = Read-OrchOwners $Root }
    $globs = @()
    if ($owners.Contains($Area)) { $globs = @($owners[$Area]) }
    $violations = @()
    foreach ($raw in @($Paths)) {
        $path = ConvertTo-OrchPathKey $raw
        if ([string]::IsNullOrWhiteSpace($path)) { continue }
        $own = $false
        foreach ($g in $globs) { if (Test-OrchGlobMatch $g $path) { $own = $true; break } }
        $otherHit = ''
        foreach ($other in @($owners.Keys)) {
            if ([string]$other -eq $Area) { continue }
            foreach ($g in @($owners[$other])) { if (Test-OrchGlobMatch $g $path) { $otherHit = [string]$other; break } }
            if ($otherHit) { break }
        }
        if ($otherHit) { $violations += [ordered]@{ path = $path; reason = "owned by $otherHit" }; continue }
        if (-not $own) { $violations += [ordered]@{ path = $path; reason = "not owned by $Area" } }
    }
    return [pscustomobject]@{ ok = (@($violations).Count -eq 0); globs = @($globs); violations = @($violations) }
}

function Get-OrchDefaultOwnerGlobs {
    param([string[]] $Paths)
    $globs = @()
    foreach ($raw in @($Paths)) {
        $p = (ConvertTo-OrchPathKey $raw).TrimEnd('/')
        if ([string]::IsNullOrWhiteSpace($p)) { continue }
        if ($p -match '[*?]') { $globs += $p; continue }
        $globs += $p
        $globs += ($p + '/**')
    }
    return @($globs | Select-Object -Unique)
}

function Get-OrchJobOwners {
    param([string] $Root, $Job)
    $owners = Read-OrchOwners $Root
    $area = ''
    if ($null -ne $Job) { $area = [string]$Job.area }
    $declared = @()
    if ($owners.Contains($area)) {
        $declared = @($owners[$area] | ForEach-Object { [string]$_ } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }
    if ($declared.Count -gt 0) {
        return [pscustomobject]@{ owners = $owners; area = $area; defaulted = $false; paths = @(); globs = @($declared) }
    }
    # The lab's sparse paths are the area's only declared -Paths; they are not in owners.json.
    if (-not (Test-Path function:Read-OrchLabInfo)) { . (Join-Path $PSScriptRoot 'OrchLab.ps1') }
    if (-not (Test-Path function:Resolve-OrchFleetLabPath)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
    $lab = ''
    if ($null -ne $Job) { $lab = [string]$Job.labRoot }
    if ([string]::IsNullOrWhiteSpace($lab) -or -not [IO.Directory]::Exists($lab)) {
        if (Test-Path function:Resolve-OrchFleetLabPath) { $lab = [string](Resolve-OrchFleetLabPath $Root $Job) }
    }
    $labPaths = @()
    if (-not [string]::IsNullOrWhiteSpace($lab) -and [IO.Directory]::Exists($lab)) {
        $info = Read-OrchLabInfo $lab
        if ($null -ne $info) {
            $labPaths = @($info.paths | ForEach-Object { [string]$_ } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        }
    }
    if ($labPaths.Count -eq 0) {
        return [pscustomobject]@{ owners = $owners; area = $area; defaulted = $false; paths = @(); globs = @() }
    }
    $globs = @(Get-OrchDefaultOwnerGlobs $labPaths)
    $map = [ordered]@{}
    foreach ($name in @($owners.Keys)) { $map[[string]$name] = @($owners[$name]) }
    $map[$area] = @($globs)
    return [pscustomobject]@{ owners = $map; area = $area; defaulted = $true; paths = @($labPaths); globs = @($globs) }
}

function Get-OrchJobOwnership {
    param([string] $Root, $Job, [string[]] $Paths)
    $map = Get-OrchJobOwners $Root $Job
    $check = Test-OrchOwnership -Root $Root -Area ([string]$map.area) -Paths $Paths -Owners $map.owners
    if ([bool]$map.defaulted) {
        $null = Add-OrchFleetEventRaw $Root 'ownership.default' ([ordered]@{
            area = [string]$map.area; paths = @($map.paths); globs = @($map.globs); job = [string]$Job.id
        })
    }
    return $check
}

function Invoke-OrchOwnersSet {
    param($Parsed, [string] $Root)
    $area = Assert-OrchFleetArea (Require-OrchValue (Require-OrchOpt $Parsed 'area') '-Area')
    $raw = Get-OrchOpt $Parsed 'globs'
    if ([string]::IsNullOrWhiteSpace($raw)) { $raw = Get-OrchOpt $Parsed 'paths' }
    $globs = @(Split-OrchFleetList $raw)
    foreach ($extra in @($Parsed.Positionals)) { $globs += @(Split-OrchFleetList ([string]$extra)) }
    if ($globs.Count -eq 0) { Throw-Orch 3 'usage: owners set needs -Globs <glob[,glob]>' }
    foreach ($g in $globs) {
        $key = ConvertTo-OrchPathKey $g
        if ([string]::IsNullOrWhiteSpace($key) -or $key -match '(^|/)\.\.(/|$)' -or $key.StartsWith('!')) {
            Throw-Orch 3 "owners: invalid glob '$g'"
        }
    }
    $lock = Enter-OrchLock $Root
    try {
        $owners = Read-OrchOwners $Root
        $owners[$area] = @($globs)
        Write-OrchOwners $Root $owners
    } finally { Exit-OrchLock $lock }
    return (New-OrchOutput ("owners $area = " + ($globs -join ', ')) ([ordered]@{ area = $area; globs = @($globs) }))
}

function Invoke-OrchOwnersShow {
    param($Parsed, [string] $Root)
    $area = Get-OrchOpt $Parsed 'area'
    $owners = Read-OrchOwners $Root
    if (-not [string]::IsNullOrWhiteSpace($area)) {
        $globs = @()
        if ($owners.Contains($area)) { $globs = @($owners[$area]) }
        return (New-OrchOutput "area=$area globs=$($globs -join ',')" ([ordered]@{ area = $area; globs = @($globs) }))
    }
    $lines = @()
    foreach ($name in @($owners.Keys)) { $lines += "area=$name globs=$(@($owners[$name]) -join ',')" }
    if ($lines.Count -eq 0) { $lines += '(no owners)' }
    return (New-OrchOutput $lines $owners)
}

function Invoke-OrchOwnersCheck {
    param($Parsed, [string] $Root)
    $area = Assert-OrchFleetArea (Require-OrchValue (Require-OrchOpt $Parsed 'area') '-Area')
    $rawPaths = Get-OrchOpt $Parsed 'paths'
    if ([string]::IsNullOrWhiteSpace($rawPaths) -and $Parsed.Positionals.Count -eq 0) { Throw-Orch 3 'usage: -Paths is required' }
    $paths = @(Split-OrchFleetList $rawPaths)
    foreach ($extra in @($Parsed.Positionals)) { $paths += @(Split-OrchFleetList ([string]$extra)) }
    if ($paths.Count -eq 0) { Throw-Orch 3 'usage: owners check needs -Paths <path[,path]>' }
    $r = Test-OrchOwnership $Root $area $paths
    if (-not $r.ok) {
        $text = @($r.violations | ForEach-Object { "$($_.path): $($_.reason)" })
        Throw-Orch 2 ("owners check failed: " + ($text -join '; '))
    }
    return (New-OrchOutput ("ok $area " + ($paths -join ' ')) ([ordered]@{ ok = $true; area = $area; paths = @($paths) }))
}

function Invoke-OrchOwnersCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        'set' { return (Invoke-OrchOwnersSet $parsed $Root) }
        'show' { return (Invoke-OrchOwnersShow $parsed $Root) }
        'check' { return (Invoke-OrchOwnersCheck $parsed $Root) }
        default { Throw-Orch 3 "usage: unknown owners verb '$Verb'" }
    }
}
