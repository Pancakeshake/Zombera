# CtxPrompt.ps1 - append the pinned ctx reference-guidance block to a prompt.
# Windows PowerShell 5.1. Read-only: this file never runs a command, writes a file,
# touches the store, or mutates PATH/environment. It grants no permissions.
#
# API: Add-CtxPromptGuidance -Text <unaltered original text> -AgentsRoot <absolute scripts/agents root>
# Marker contract: <!-- ctx-guidance:v1:begin --> ... <!-- ctx-guidance:v1:end -->
# The original Text prefix (including all whitespace) is returned unchanged; the block is
# appended after two newlines. A missing, unreadable, oversized (>8192 bytes), empty or
# NUL-containing policy appends nothing. Applying the function twice is a no-op.

$script:CtxPromptBeginMarker = '<!-- ctx-guidance:v1:begin -->'
$script:CtxPromptEndMarker = '<!-- ctx-guidance:v1:end -->'
$script:CtxPromptMaxBytes = 8192

function Test-CtxPromptReparse {
    param([string] $Path)
    try {
        return [bool]([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint)
    }
    catch { return $true }
}

function Test-CtxPromptSafePath {
    param([string] $Path)
    $cur = [IO.Path]::GetFullPath($Path)
    while ($true) {
        if ([IO.File]::Exists($cur) -or [IO.Directory]::Exists($cur)) {
            if (Test-CtxPromptReparse $cur) { return $false }
        }
        $parent = [IO.Path]::GetDirectoryName($cur)
        if ([string]::IsNullOrEmpty($parent) -or $parent -eq $cur) { break }
        $cur = $parent
    }
    return $true
}

function Read-CtxPromptPolicy {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return '' }
    if (-not (Test-CtxPromptSafePath $Path)) { return '' }
    $fs = $null
    try {
        $fs = New-Object System.IO.FileStream($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
        if ($fs.Length -le 0 -or $fs.Length -gt $script:CtxPromptMaxBytes) { return '' }
        $buf = New-Object byte[] ([int]$fs.Length)
        $offset = 0
        while ($offset -lt $buf.Length) {
            $n = $fs.Read($buf, $offset, $buf.Length - $offset)
            if ($n -le 0) { break }
            $offset += $n
        }
        if ($offset -ne $buf.Length) { return '' }
        $utf8 = New-Object System.Text.UTF8Encoding($false, $true)
        try { $text = $utf8.GetString($buf) } catch { return '' }
        if ([string]::IsNullOrWhiteSpace($text)) { return '' }
        if ($text.IndexOf([char]0) -ge 0) { return '' }
        return $text
    }
    catch { return '' }
    finally { if ($null -ne $fs) { $fs.Dispose() } }
}

function Add-CtxPromptGuidance {
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string] $Text,

        [Parameter(Mandatory = $true)]
        [string] $AgentsRoot
    )

    if ($null -eq $Text) { $Text = '' }
    if ([string]::IsNullOrWhiteSpace($AgentsRoot)) { return $Text }
    if (-not [IO.Path]::IsPathRooted($AgentsRoot)) { return $Text }
    if ($Text.Contains($script:CtxPromptBeginMarker) -or $Text.Contains($script:CtxPromptEndMarker)) { return $Text }

    $root = [IO.Path]::GetFullPath($AgentsRoot).TrimEnd('\')
    if ($root -match '^[A-Za-z]:$') { $root = $root + '\' }
    if ([string]::IsNullOrEmpty($root)) { return $Text }
    $policy = [IO.Path]::GetFullPath((Join-Path $root 'prompts\ctx.md'))
    $prefix = $root + '\'
    if (-not $policy.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $Text }

    $policyText = Read-CtxPromptPolicy -Path $policy
    if ([string]::IsNullOrWhiteSpace($policyText)) { return $Text }
    $ctxCmd = [IO.Path]::GetFullPath((Join-Path $root 'ctx\ctx.cmd'))
    if (-not $ctxCmd.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $Text }
    if (-not [IO.File]::Exists($ctxCmd)) { return $Text }
    if (-not (Test-CtxPromptSafePath $ctxCmd)) { return $Text }
    $quoted = $ctxCmd -replace "'", "''"
    $resolved = "Resolved ctx command for this workspace (no PATH install needed):`n" +
        "    & '$quoted' run [-Max <lines>] -- <command>`n" +
        "    & '$quoted' show <id> [-Lines a-b] [-Grep <pattern>]`n" +
        "    & '$quoted' list`n" +
        "    & '$quoted' prune [-Days <n>]   # preview only; never deletes"
    $block = $script:CtxPromptBeginMarker + "`n" + $resolved + "`n`n" +
        $policyText.TrimEnd() + "`n" + $script:CtxPromptEndMarker
    if ([string]::IsNullOrEmpty($Text)) { return $block }
    return $Text + "`n`n" + $block
}
