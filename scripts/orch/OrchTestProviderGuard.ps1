# Independent guard at provider launch boundaries. Windows PowerShell 5.1.
function Test-OrchProviderAbsolutePath {
    param([string] $Path)
    return ($Path -match '^(?:[A-Za-z]:[\\/]|\\\\[^\\/]+[\\/][^\\/]+(?:[\\/]|$))')
}

function Assert-OrchTestProviderExecutor {
    [CmdletBinding()]
    param(
        [string] $Root = '',
        [string] $Provider = '',
        [string] $ExecutorPath = ''
    )

    if ([string]::IsNullOrWhiteSpace($Root) -or [string]::IsNullOrWhiteSpace($Provider)) {
        throw 'provider guard: Root and Provider are required'
    }
    if (-not (Test-OrchProviderAbsolutePath $Root)) { throw 'provider guard: Root must be a fully qualified path' }
    try { $fullRoot = [IO.Path]::GetFullPath($Root) }
    catch { throw 'provider guard: Root is not a valid path' }

    $isTestStore = $false
    foreach ($path in @($Root, $fullRoot)) {
        foreach ($part in ($path -split '[\\/]')) {
            if ($part -match '(?i)^test-state(?:[-_].*)?$') { $isTestStore = $true; break }
        }
        if ($isTestStore) { break }
    }
    if (-not $isTestStore) { return }
    if ([string]::IsNullOrWhiteSpace($ExecutorPath)) {
        throw "provider guard: refusing $Provider launch from isolated test store without an explicit fake executor"
    }

    if (-not (Test-OrchProviderAbsolutePath $ExecutorPath)) { throw 'provider guard: executor path must be fully qualified' }
    try { $fullExecutor = [IO.Path]::GetFullPath($ExecutorPath) }
    catch { throw 'provider guard: executor path is not valid' }
    $name = [IO.Path]::GetFileName($fullExecutor)
    if ($name -match '(?i)Invoke-(?:Codex|DeepSeek|Agy)') {
        throw 'provider guard: production provider bridge cannot be used as a test fake'
    }
    $allowedFake = ($name -match '(?i)^fake-[^\\/]+\.ps1$') -or
        ($Provider -ieq 'DeepSeek' -and $name -match '(?i)^fake-[^\\/]+\.js$')
    if (-not $allowedFake -or -not [IO.File]::Exists($fullExecutor)) {
        throw 'provider guard: test executor must be an existing fake-*.ps1 fixture (DeepSeek also allows fake-*.js)'
    }

    $current = Get-Item -LiteralPath $fullExecutor -ErrorAction Stop
    while ($null -ne $current) {
        if (($current.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw 'provider guard: reparse-point executors and parent paths are not accepted'
        }
        $parent = [IO.Directory]::GetParent($current.FullName)
        if ($null -eq $parent) { break }
        $current = Get-Item -LiteralPath $parent.FullName -ErrorAction Stop
    }
}
