# Shared fail-closed boundaries for the workflow acceptance suite.

function Get-WorkflowAcceptanceFullPath {
    param([Parameter(Mandatory=$true)][string] $Path)
    try { return [IO.Path]::GetFullPath($Path).TrimEnd('\') }
    catch { throw "acceptance boundary: invalid path '$Path'" }
}

function Assert-WorkflowAcceptancePath {
    param([Parameter(Mandatory=$true)][string] $Path)
    $full = Get-WorkflowAcceptanceFullPath $Path
    $driveRoot = [IO.Path]::GetPathRoot($full)
    if ([string]::IsNullOrWhiteSpace($driveRoot) -or $full -notmatch '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]*(\\|$)') {
        throw "acceptance boundary: path is outside an A:\ZomberaTemp\orch-lab*: $full"
    }
    $current = $driveRoot.TrimEnd('\')
    foreach ($part in $full.Substring($driveRoot.Length).Split('\', [StringSplitOptions]::RemoveEmptyEntries)) {
        $current = Join-Path $current $part
        if (-not (Test-Path -LiteralPath $current)) { continue }
        $item = Get-Item -LiteralPath $current -Force -ErrorAction Stop
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "acceptance boundary: reparse point in trusted path: $current"
        }
    }
    return $full
}

function Assert-WorkflowAcceptanceRoots {
    param([Parameter(Mandatory=$true)][string] $SourceRoot,
          [Parameter(Mandatory=$true)][string] $CaseRoot)
    . (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
    Assert-OrchLabSuite $PSScriptRoot
    $source = Assert-WorkflowAcceptancePath $SourceRoot
    $case = Assert-WorkflowAcceptancePath $CaseRoot
    $testRoot = (Join-Path $source 'test-state').TrimEnd('\') + '\'
    if (-not $case.StartsWith($testRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw "acceptance boundary: case root must be under source test-state: $case"
    }
    return [pscustomobject]@{ SourceRoot=$source; CaseRoot=$case }
}

function Get-WorkflowAcceptanceSourceIdentity {
    param([Parameter(Mandatory=$true)][string] $SourceRoot,
          [Parameter(Mandatory=$true)][System.Collections.IDictionary] $ExpectedSourceHashes)
    $source = Assert-WorkflowAcceptancePath $SourceRoot
    if ($ExpectedSourceHashes.Count -eq 0) { throw 'acceptance boundary: expected source hashes are required' }
    $rows = New-Object 'System.Collections.Generic.List[string]'
    foreach ($relative in @($ExpectedSourceHashes.Keys | Sort-Object)) {
        $rel = [string]$relative
        if ([string]::IsNullOrWhiteSpace($rel) -or [IO.Path]::IsPathRooted($rel) -or $rel -match '(^|[\\/])\.\.([\\/]|$)') {
            throw "acceptance boundary: invalid relative source path '$rel'"
        }
        $path = Assert-WorkflowAcceptancePath (Join-Path $source $rel)
        if (-not $path.StartsWith(($source + '\'), [StringComparison]::OrdinalIgnoreCase) -or
            -not [IO.File]::Exists($path)) { throw "acceptance boundary: expected source missing/outside root: $rel" }
        $actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant()
        $expected = ([string]$ExpectedSourceHashes[$relative]).ToLowerInvariant()
        if ($expected -notmatch '^[0-9a-f]{64}$' -or $actual -cne $expected) {
            throw "acceptance boundary: source hash mismatch: $rel"
        }
        $rows.Add("$actual  $rel")
    }
    return [pscustomobject]@{ SourceRoot=$source; Hashes=$ExpectedSourceHashes; Fingerprint=($rows -join "`n") }
}

function Assert-WorkflowAcceptanceSourcesUnchanged {
    param([Parameter(Mandatory=$true)] $Before)
    $after = Get-WorkflowAcceptanceSourceIdentity -SourceRoot $Before.SourceRoot -ExpectedSourceHashes $Before.Hashes
    if ([string]$Before.Fingerprint -cne [string]$after.Fingerprint) {
        throw 'acceptance boundary: source changed during production imports'
    }
    return $after
}

function Assert-WorkflowAcceptanceExecutors {
    param([Parameter(Mandatory=$true)][string] $CaseRoot,
          [Parameter(Mandatory=$true)][System.Collections.IDictionary] $FakeExecutors)
    $case = Assert-WorkflowAcceptancePath $CaseRoot
    if ($FakeExecutors.Count -eq 0) { throw 'acceptance boundary: at least one explicit fake executor is required' }
    $resolvers = @{
        codex = 'Get-OrchThreadCodexBridgePath'
        deepseek = 'Get-OrchThreadBridgePath'
    }
    $resolverFiles = @{
        codex = (Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchThreadsCodex.ps1')
        deepseek = (Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchThreadsTurns.ps1')
    }
    $resolved = [ordered]@{}
    foreach ($id in @($FakeExecutors.Keys | Sort-Object)) {
        $key = ([string]$id).ToLowerInvariant()
        if (-not $resolvers.ContainsKey($key)) { throw "acceptance boundary: unsupported executor '$key'" }
        $expected = Assert-WorkflowAcceptancePath ([string]$FakeExecutors[$id])
        $testAssets = Assert-WorkflowAcceptancePath (Join-Path (Split-Path $PSScriptRoot -Parent) 'tests')
        $isCaseFake = $expected.StartsWith(($case + '\'), [StringComparison]::OrdinalIgnoreCase)
        $isSuiteFake = $expected.StartsWith(($testAssets + '\'), [StringComparison]::OrdinalIgnoreCase) -and
            [IO.Path]::GetFileName($expected) -ceq 'WorkflowAcceptance.fake-worker.ps1'
        if (-not ($isCaseFake -or $isSuiteFake) -or
            -not [IO.File]::Exists($expected)) { throw "acceptance boundary: fake executor is missing or outside case root: $expected" }
        $command = Get-Command $resolvers[$key] -ErrorAction SilentlyContinue
        if ($null -eq $command -or $command.CommandType -ne 'Function') { throw "acceptance boundary: production resolver not imported: $($resolvers[$key])" }
        $expectedResolverFile = Assert-WorkflowAcceptancePath $resolverFiles[$key]
        $actualResolverFile = Assert-WorkflowAcceptancePath ([string]$command.ScriptBlock.File)
        if (-not $actualResolverFile.Equals($expectedResolverFile, [StringComparison]::OrdinalIgnoreCase)) {
            throw "acceptance boundary: resolver was replaced or mock-imported: $($resolvers[$key]) from '$actualResolverFile'"
        }
        $actual = Assert-WorkflowAcceptancePath (& $command -Root $case)
        if (-not $actual.StartsWith(($case + '\'), [StringComparison]::OrdinalIgnoreCase) -or
            -not [IO.File]::Exists($actual) -or
            -not $actual.Equals($expected, [StringComparison]::OrdinalIgnoreCase)) {
            throw "acceptance boundary: $key resolver escaped its explicit fake allowlist (resolved '$actual')"
        }
        $resolved[$key] = $actual
    }
    return [pscustomobject]@{ CaseRoot=$case; Executors=$resolved }
}

function Assert-WorkflowAcceptanceHttpBaseUri {
    param([Parameter(Mandatory=$true)][string] $BaseUri)
    $uri = $null
    if (-not [Uri]::TryCreate($BaseUri, [UriKind]::Absolute, [ref]$uri) -or
        $uri.Scheme -cne 'http' -or $uri.Host -cne '127.0.0.1' -or
        $uri.Port -lt 49152 -or $uri.Port -gt 65535 -or $uri.Port -eq 8790 -or
        -not [string]::IsNullOrEmpty($uri.UserInfo)) {
        throw "acceptance boundary: server URL must be a private ephemeral 127.0.0.1 origin, not port 8790: $BaseUri"
    }
    return $uri
}

function Assert-WorkflowAcceptanceHttpTarget {
    param([Parameter(Mandatory=$true)][string] $BaseUri,
          [Parameter(Mandatory=$true)][string] $Target)
    $base = Assert-WorkflowAcceptanceHttpBaseUri $BaseUri
    $uri = $null
    if (-not [Uri]::TryCreate($base, $Target, [ref]$uri) -or
        $uri.Scheme -cne $base.Scheme -or $uri.Host -cne $base.Host -or $uri.Port -ne $base.Port -or
        -not [string]::IsNullOrEmpty($uri.UserInfo)) {
        throw "acceptance boundary: client request escaped its private server origin: $Target"
    }
    return $uri
}
