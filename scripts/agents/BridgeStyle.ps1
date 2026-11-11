# BridgeStyle.ps1 - prompt parts prepended to a DeepSeek brief.
# Windows PowerShell 5.1 only. Read-only: it reads prompts/ponytail.md,
# prompts/batch.md and calls ctx\CtxPrompt.ps1, and never runs a command, writes a
# file or touches the store.
#
# API:
#   Get-BridgeSigmapQuestion -Text <brief>   first non-empty line, leading Markdown # stripped.
#   Format-BridgeBrief -Text <brief> -AgentsRoot <absolute scripts\agents> [-NoStyle]
#       returns [pscustomobject]@{ Text; Style }, Style = ponytail+ctx | ponytail | ctx | none.
# Parts, each under its own ## heading, go after the brief's first "## Scope lock" section,
# else at the top. The brief's own instructions always win over a part; the ponytail part says so.

function Get-BridgeSigmapQuestion {
    param([string] $Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    foreach ($line in ($Text -split "`r?`n")) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        return ($line -replace '^\s*#+\s*', '').Trim()
    }
    return ''
}

# Offset after the first "## Scope lock" section, or -1 when the brief has none.
function Get-BridgeScopeLockEnd {
    param([string] $Text)
    $m = [regex]::Match($Text, '(?im)^##[ \t]*Scope lock\b[^\r\n]*\r?\n')
    if (-not $m.Success) { return -1 }
    $start = $m.Index + $m.Length
    $next = [regex]::Match($Text.Substring($start), '(?m)^##[ \t]')
    if ($next.Success) { return $start + $next.Index }
    return $Text.Length
}

function Read-BridgePromptFile {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return '' }
    try { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) } catch { return '' }
}

# CtxPrompt.ps1 builds the ctx text (absolute ctx.cmd path, then the policy); call it, do not
# read prompts/ctx.md here.
function Get-BridgeCtxBlock {
    param([string] $AgentsRoot)
    $helper = Join-Path $AgentsRoot 'ctx\CtxPrompt.ps1'
    if (-not [IO.File]::Exists($helper)) { return '' }
    if (-not (Get-Command Add-CtxPromptGuidance -ErrorAction SilentlyContinue)) { . $helper }
    if (-not (Get-Command Add-CtxPromptGuidance -ErrorAction SilentlyContinue)) { return '' }
    try { return [string](Add-CtxPromptGuidance -Text '' -AgentsRoot $AgentsRoot) } catch { return '' }
}

# This base's Get-DeepSeekBriefText appends the same block at the end. Drop that copy so the
# part is inserted once, in the right place, and so -NoStyle really removes it.
function Remove-BridgeLegacyCtx {
    param([string] $Text, [string] $CtxBlock)
    if (-not $CtxBlock) { return $Text }
    $suffix = "`n`n" + $CtxBlock
    if ($Text.EndsWith($suffix, [StringComparison]::Ordinal)) { return $Text.Substring(0, $Text.Length - $suffix.Length) }
    return $Text
}

function Format-BridgeBrief {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string] $Text,

        [Parameter(Mandatory = $true)]
        [string] $AgentsRoot,

        [switch] $NoStyle
    )

    if ($null -eq $Text) { $Text = '' }
    if ([string]::IsNullOrWhiteSpace($AgentsRoot) -or -not [IO.Path]::IsPathRooted($AgentsRoot)) {
        return [pscustomobject]@{ Text = $Text; Style = 'none' }
    }
    $ctxBlock = Get-BridgeCtxBlock $AgentsRoot
    $Text = Remove-BridgeLegacyCtx $Text $ctxBlock

    if ($NoStyle -or $env:ORCH_BRIDGE_STYLE -eq 'none') {
        return [pscustomobject]@{ Text = $Text; Style = 'none' }
    }

    $blocks = New-Object System.Collections.Generic.List[string]
    $parts = New-Object System.Collections.Generic.List[string]

    # orch wraps its own ponytail policy into the brief; a second text only competes with it.
    $orchPolicy = $Text.IndexOf('[ponytail-policy:', [StringComparison]::Ordinal) -ge 0
    $ponytail = Read-BridgePromptFile (Join-Path $AgentsRoot 'prompts\ponytail.md')
    if (-not $orchPolicy -and -not [string]::IsNullOrWhiteSpace($ponytail)) {
        $blocks.Add("## Working style (ponytail)`n`n" + $ponytail.Trim() +
            "`n`nYour own instructions in this brief win over this style.")
        $parts.Add('ponytail')
    }
    if (-not [string]::IsNullOrWhiteSpace($ctxBlock)) {
        $blocks.Add("## Context tool (ctx)`n`n" + $ctxBlock.Trim())
        $parts.Add('ctx')
    }
    # The batch rule rides with either part and with orch's own ponytail policy; it is not
    # a style part, so the recorded Style values stay ponytail+ctx | ponytail | ctx | none.
    if (($blocks.Count -gt 0 -or $orchPolicy) -and $Text.IndexOf('## Steps cost tokens', [StringComparison]::Ordinal) -lt 0) {
        $batch = Read-BridgePromptFile (Join-Path $AgentsRoot 'prompts\batch.md')
        if (-not [string]::IsNullOrWhiteSpace($batch)) {
            $runChecks = [IO.Path]::GetFullPath((Join-Path $AgentsRoot 'Run-Checks.ps1'))
            $blocks.Add("## Steps cost tokens`n`n" + $batch.Trim().Replace('{RUN_CHECKS}', $runChecks))
        }
    }
    if ($blocks.Count -eq 0) { return [pscustomobject]@{ Text = $Text; Style = 'none' } }

    $insert = ($blocks -join "`n`n")
    $end = Get-BridgeScopeLockEnd $Text
    if ($end -lt 0) {
        $joined = $insert + "`n`n" + $Text.TrimStart()
    } else {
        $before = $Text.Substring(0, $end).TrimEnd()
        $after = $Text.Substring($end).TrimStart()
        $joined = $before + "`n`n" + $insert
        if ($after) { $joined += "`n`n" + $after }
    }
    $style = if ($parts.Count -eq 0) { 'none' } else { $parts -join '+' }
    return [pscustomobject]@{ Text = $joined; Style = $style }
}

# SigMap is best-effort: a missing or failing lookup changes nothing but the recorded status.
function Add-BridgeSigmapStyle {
    param([string] $Text, [string] $Question, [string] $RunDir, [switch] $NoSigmap)
    if ($NoSigmap) { return [pscustomobject]@{ Text = $Text; Status = 'skipped (NoSigmap)' } }
    if ([string]::IsNullOrWhiteSpace($Question)) { return [pscustomobject]@{ Text = $Text; Status = 'skipped (no question)' } }
    try {
        $run = Add-SigmapContextToBrief -BriefText $Text -Question $Question -RunDir $RunDir
        if ($run.Query.ok) {
            return [pscustomobject]@{ Text = [string]$run.BriefText
                Status = "ok files=$(@($run.Query.results).Count) secs=$($run.Query.secs)" }
        }
        return [pscustomobject]@{ Text = $Text; Status = "skipped ($($run.Query.error))" }
    }
    catch {
        return [pscustomobject]@{ Text = $Text; Status = "skipped ($($_.Exception.Message))" }
    }
}

# One call for the bridge: style parts, the default SigMap question, and the task.txt style record.
function Get-BridgeBriefRun {
    [CmdletBinding()]
    [OutputType([pscustomobject])]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string] $Text,

        [Parameter(Mandatory = $true)]
        [string] $AgentsRoot,

        [string] $Question,

        [string] $RunDir,

        [switch] $NoStyle,

        [switch] $NoSigmap
    )
    $styleRun = Format-BridgeBrief -Text $Text -AgentsRoot $AgentsRoot -NoStyle:$NoStyle
    $sigmapQuestion = if ([string]::IsNullOrWhiteSpace($Question)) { Get-BridgeSigmapQuestion $Text } else { $Question }
    $sigmap = Add-BridgeSigmapStyle -Text $styleRun.Text -Question $sigmapQuestion -RunDir $RunDir -NoSigmap:$NoSigmap
    $recorded = $sigmap.Text.TrimEnd() + "`n`n<!-- bridge-style: style=$($styleRun.Style); sigmap=$($sigmap.Status) -->"
    return [pscustomobject]@{ Text = $recorded; Style = $styleRun.Style; Sigmap = $sigmap.Status }
}
