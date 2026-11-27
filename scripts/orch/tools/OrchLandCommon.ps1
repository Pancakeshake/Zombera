# OrchLandCommon.ps1 - shared helpers for binary-safe landing.
# Dot-source this file (no side effects; it never writes a file):
#   . (Join-Path $PSScriptRoot 'OrchLandCommon.ps1')
# Used by tools\Land-OrchToLive.ps1 and OrchFleetLand.ps1. Windows PowerShell 5.1.
#
# A file is treated as binary when its name has a known binary extension or its
# source blob has a NUL byte in the first 8000 bytes. Binary files are compared
# and written as bytes; text files keep the old landing rules (UTF-8 no BOM, CR
# ignored on compare, target line-ending style kept on write, new files CRLF).

$script:OrchLandBinaryExtensions = @(
    'png', 'jpg', 'gif', 'ico', 'webp', 'dll', 'exe', 'zip', 'fbx', 'blend'
)

function Test-OrchLandBinaryName {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    $ext = [IO.Path]::GetExtension($Path)
    if ([string]::IsNullOrEmpty($ext) -or $ext.Length -lt 2) { return $false }
    $name = $ext.Substring(1).ToLowerInvariant()
    return ($script:OrchLandBinaryExtensions -contains $name)
}

function Test-OrchLandBinaryBytes {
    param($Bytes)
    if ($null -eq $Bytes) { return $false }
    $b = [byte[]]$Bytes
    $limit = [Math]::Min(8000, $b.Length)
    for ($i = 0; $i -lt $limit; $i++) {
        if ($b[$i] -eq 0) { return $true }
    }
    return $false
}

function Test-OrchLandBinary {
    param([string] $Rel, $Bytes)
    if (Test-OrchLandBinaryName $Rel) { return $true }
    return (Test-OrchLandBinaryBytes $Bytes)
}

function ConvertTo-OrchLandLf {
    param([string] $Text)
    if ($null -eq $Text) { return '' }
    return ([string]$Text -replace "`r`n", "`n" -replace "`r", "`n")
}

function Test-OrchLandTextEqual {
    param([string] $A, [string] $B)
    $left = ConvertTo-OrchLandLf $A
    $right = ConvertTo-OrchLandLf $B
    # UTF-8 BOMs are not content: a ReadAllText/StreamReader round trip drops them.
    if ($left.Length -gt 0 -and [int]$left[0] -eq 0xFEFF) { $left = $left.Substring(1) }
    if ($right.Length -gt 0 -and [int]$right[0] -eq 0xFEFF) { $right = $right.Substring(1) }
    return ($left -ceq $right)
}

function Get-OrchLandEolStyle {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return 'crlf' }
    $text = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    $i = $text.IndexOf("`n")
    if ($i -gt 0 -and $text[$i - 1] -eq "`r") { return 'crlf' }
    if ($i -ge 0) { return 'lf' }
    return 'crlf'
}

function ConvertTo-OrchLandEol {
    param([string] $Text, [string] $Style)
    $lf = ConvertTo-OrchLandLf $Text
    if ($Style -eq 'crlf') { return ($lf -replace "`n", "`r`n") }
    return $lf
}

function Write-OrchLandText {
    param([string] $Path, [string] $Text)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [string]::IsNullOrEmpty($dir) -and -not [IO.Directory]::Exists($dir)) {
        $null = [IO.Directory]::CreateDirectory($dir)
    }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

function Write-OrchLandBytes {
    param([string] $Path, [byte[]] $Bytes)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [string]::IsNullOrEmpty($dir) -and -not [IO.Directory]::Exists($dir)) {
        $null = [IO.Directory]::CreateDirectory($dir)
    }
    [IO.File]::WriteAllBytes($Path, $Bytes)
}

function Get-OrchLandSha256 {
    param($Bytes)
    if ($null -eq $Bytes) { return $null }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $hash = $sha.ComputeHash([byte[]]$Bytes)
        return ([BitConverter]::ToString($hash)).Replace('-', '')
    } finally {
        $sha.Dispose()
    }
}

function Test-OrchLandWritten {
    param([string] $Path, $ExpectedBytes, [bool] $IsBinary, [string] $ExpectedText)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    if (-not [IO.File]::Exists($Path)) { return $false }
    if ($IsBinary) {
        if ($null -eq $ExpectedBytes) { return $false }
        $actual = [IO.File]::ReadAllBytes($Path)
        $want = Get-OrchLandSha256 $ExpectedBytes
        $got = Get-OrchLandSha256 $actual
        return ($null -ne $want -and $want -ceq $got)
    }
    $actualText = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    return (Test-OrchLandTextEqual $actualText $ExpectedText)
}

function Backup-OrchLandFile {
    param([string] $SourcePath, [string] $BackupPath)
    if (-not [IO.File]::Exists($SourcePath)) { throw "backup source does not exist: $SourcePath" }
    $dir = [IO.Path]::GetDirectoryName($BackupPath)
    if (-not [string]::IsNullOrEmpty($dir) -and -not [IO.Directory]::Exists($dir)) {
        $null = [IO.Directory]::CreateDirectory($dir)
    }
    [IO.File]::Copy($SourcePath, $BackupPath, $true)
}

function Get-OrchLandGitBlobBytes {
    param([string] $Repo, [string] $RevPath)
    if ([string]::IsNullOrWhiteSpace($Repo) -or [string]::IsNullOrWhiteSpace($RevPath)) { return $null }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.Arguments = '-C "' + $Repo.Replace('"', '\"') + '" show "' + $RevPath.Replace('"', '\"') + '"'
    $psi.WorkingDirectory = $Repo
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    # Drain stderr while the blob bytes go stdout BaseStream -> MemoryStream, so
    # neither pipe can fill and a binary blob is never decoded as text.
    $errTask = $p.StandardError.ReadToEndAsync()
    $ms = New-Object System.IO.MemoryStream
    try {
        $p.StandardOutput.BaseStream.CopyTo($ms)
        $p.WaitForExit()
        $null = $errTask.Result
        if ($p.ExitCode -ne 0) { return $null }
        return ,$ms.ToArray()
    } finally {
        $ms.Dispose()
        $p.Dispose()
    }
}
