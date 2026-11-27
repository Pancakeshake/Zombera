# OrchCodexMedia.ps1 - map accepted Codex message content to staged chat media.
# Called only after the rollout's cwd proved it belongs to the requested repository.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Add-OrchChatMediaPart)) { . (Join-Path $PSScriptRoot 'OrchChatMedia.ps1') }

function Test-OrchCodexMediaProject {
    param($Record)
    if (-not $script:OrchCodexMediaAllowed -or [string]::IsNullOrWhiteSpace($script:OrchCodexMediaRoot)) { return $false }
    $cwd = [string]$Record.cwd
    if ([string]::IsNullOrWhiteSpace($cwd)) { return $false }
    if (Test-Path function:Test-OrchCodexUnderRepo) {
        return (Test-OrchCodexUnderRepo $cwd $script:OrchCodexMediaProject)
    }
    return ($cwd -match ('(?i)^' + [regex]::Escape(([string]$script:OrchCodexMediaProject).TrimEnd('\')) + '(\\|$)'))
}

# Content parts carry attachments; only a user-provenance text part is human text, but an
# image part is accepted only when its provenance row is user or absent on a user message.
function Get-OrchCodexMessageMedia {
    param($Record, $Payload, [string] $Role, [string] $Text)
    if (-not (Test-OrchCodexMediaProject $Record)) { return @() }
    $out = @()
    $content = Get-OrchCodexValue $Payload 'content' $null
    $meta = Get-OrchCodexValue $Payload 'internal_chat_message_metadata_passthrough' $null
    $items = @(Get-OrchCodexValue $meta 'content_item_metadata' @())
    $index = 0
    $max = [int]$script:OrchChatMediaMaxPerMessage
    foreach ($part in @($content)) {
        if (@($out).Count -ge $max) { break }
        if ($null -eq $part) { $index++; continue }
        $type = ([string](Get-OrchCodexValue $part 'type' '')).ToLowerInvariant()
        if ($type -in @('input_image', 'output_image', 'image', 'local_image', 'image_url')) {
            # Assistant image parts are already behind the visible-final/commentary gate;
            # a user image part still needs user provenance when metadata provides it.
            $accepted = $true
            if ($Role -eq 'user' -and $items.Count -gt 0) {
                if ($index -ge $items.Count) {
                    $accepted = $false
                } else {
                    $provenance = Get-OrchCodexValue $items[$index] 'provenance' $null
                    $ptype = [string](Get-OrchCodexValue $provenance 'type' '')
                    if ($ptype -ne 'user') { $accepted = $false }
                }
            }
            if ($accepted) {
                $item = Add-OrchChatMediaPart -Root $script:OrchCodexMediaRoot -Part $part -Role $Role `
                    -BaseDir ([string]$Record.cwd) -Source 'codex-desktop'
                if ($null -ne $item) {
                    $out += ,$item
                    if ($item.placeholder -eq $true) { $script:OrchCodexStats.MediaRejected++ }
                    else { $script:OrchCodexStats.MediaStaged++ }
                }
            }
        }
        $index++
    }
    # Visible final assistant links and human-supplied links. Analysis/tool text never reaches here.
    $remaining = $max - @($out).Count
    if ($remaining -gt 0) {
        foreach ($item in @(Add-OrchChatMediaLinks -Root $script:OrchCodexMediaRoot -Text $Text -Role $Role `
            -BaseDir ([string]$Record.cwd) -Source 'codex-desktop' -MaxCount $remaining)) {
            if ($null -ne $item) { $out += ,$item }
        }
    }
    return @($out)
}
