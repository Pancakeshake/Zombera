[CmdletBinding()] param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
. (Join-Path $root 'scripts/orch/OrchUsagePageChatHtml.ps1')
. (Join-Path $root 'scripts/orch/OrchUsagePageChatCss.ps1')
$script:checks = 0
function Check([string]$Name, [bool]$Ok) { if (-not $Ok) { throw "FAIL: $Name" }; $script:checks++; Write-Host "ok $Name" }
$ids = 'chat-composer-target','chat-profile','chat-worker-auto','chat-clean','chat-attach','chat-file-input','chat-attachment-count','chat-input','chat-send','chat-send-note','chat-composer-status','chat-attachments','chat-routing-notice','chat-clean-preview','chat-clean-draft','chat-clean-use','chat-clean-original','chat-clean-cancel'
foreach ($server in @($true,$false)) {
    $html = Get-OrchUsageChatComposerHtml 'chat & room' 'A & B' $server
    foreach ($id in $ids) { Check "unique $id ($server)" (([regex]::Matches($html,'id="'+$id+'"')).Count -eq 1) }
    Check "escaped target and title ($server)" ($html.Contains('data-chat-target="chat &amp; room"') -and $html.Contains('placeholder="Message A &amp; B"'))
    Check "profile values and order ($server)" ($html -match '(?s)value="gpt62-astra-medium".*value="deepseek-flash".*value="claude55-opus-high".*value="gpt62-astra-high"')
    Check "native checked worker controls ($server)" (([regex]::Matches($html,'name="chat-worker" value="(?:local|luna|deepseek)" checked')).Count -eq 3)
    Check "image input restrictions ($server)" ($html.Contains('accept="image/png,image/jpeg,image/webp,image/gif,.png,.jpg,.jpeg,.webp,.gif" multiple hidden'))
    Check "status live regions and hidden previews ($server)" ($html.Contains('class="chat-composer-status" role="status" aria-live="polite"') -and $html.Contains('aria-label="Cleaned prompt preview" hidden') -and $html.Contains('aria-live="polite" hidden'))
    Check "compact toolbar precedes input and footer ($server)" ($html.IndexOf('chat-composer-toolbar') -lt $html.IndexOf('chat-composer-input') -and $html.IndexOf('chat-composer-input') -lt $html.IndexOf('chat-composer-footer') -and $html.Contains('rows="1"'))
    $label = if ($server) { 'Send' } else { 'Copy command' }
    $mode = if ($server) { 'server' } else { 'static' }
    Check "correct send mode ($server)" ($html.Contains('data-chat-mode="'+$mode+'" id="chat-send">'+$label))
    Check "composer wrappers balanced ($server)" (([regex]::Matches($html,'<div\b')).Count -eq ([regex]::Matches($html,'</div>')).Count)
}
$css = Get-OrchUsagePageChatPrototypeCss
$all = Get-OrchUsageChatCss
Check 'prototype appended exactly once, deterministically' (([regex]::Matches($all,'/\* Chat prototype:')).Count -eq 1 -and $all.TrimEnd().EndsWith($css.TrimEnd()) -and $all -ceq (Get-OrchUsageChatCss))
Check 'actual dynamic search classes styled' ($css.Contains('.orch-search-input') -and $css.Contains('.orch-search-status.is-error:not(:empty){color:var(--red)}') -and $css.Contains('.orch-search-status.is-limited:not(:empty){color:var(--amber)}'))
Check 'live status retained and empty attachments collapsed' ($css -notmatch 'chat-composer-status[^{}]*\{[^}]*display\s*:\s*none' -and $css.Contains('.chat-attachments:empty{display:none}'))
Check 'native auto control stays inline and input stays compact' ($css -match 'chat-worker-auto\{[^}]*width:auto' -and $css -match 'chat-composer-controls.chat-composer-input\{[^}]*flex-wrap:nowrap' -and $css -match 'textarea#chat-input\{[^}]*min-width:0')
Check 'narrow layout and keyboard focus included' ($css.Contains('@media(max-width:720px)') -and $css.Contains('grid-template-columns:38px minmax(0,1fr) auto') -and $css.Contains(':focus-visible{outline:2px'))
Check 'sidebar sizing, user preferences and scale untouched' ($css -notmatch '(?i)\bzoom\s*:|scale\s*\(|chat-sidebar[^{}]*\{[^}]*(?:display|width)\s*:|chat-view\[[^]]*sidebar')
Check 'disabled and hidden behavior retained' ($all.Contains('.chat-send:disabled{opacity:.55;cursor:not-allowed}') -and $all.Contains('.chat-clean-preview[hidden]{display:none}'))
function Get-Luminance([string]$Hex) {
    $hex = $Hex.TrimStart('#'); if ($hex.Length -eq 3) { $hex = -join ($hex.ToCharArray() | ForEach-Object { "$_$_" }) }
    $rgb = @(0,2,4 | ForEach-Object { $v = [Convert]::ToInt32($hex.Substring($_,2),16)/255.0; if ($v -le .04045) { $v/12.92 } else { [Math]::Pow(($v+.055)/1.055,2.4) } })
    return .2126*$rgb[0]+.7152*$rgb[1]+.0722*$rgb[2]
}
function Get-Contrast([string]$A,[string]$B) { $a=Get-Luminance $A; $b=Get-Luminance $B; return ([Math]::Max($a,$b)+.05)/([Math]::Min($a,$b)+.05) }
foreach ($theme in [regex]::Matches($css,'(?s)(?:^|\n)(?::root\[data-theme="light"\] )?\.chat-view\{(.*?)\}')) {
    $tokens=@{}; foreach($token in [regex]::Matches($theme.Groups[1].Value,'--chat-([a-z-]+):(#[a-f0-9]+)')) { $tokens[$token.Groups[1].Value]=$token.Groups[2].Value }
    Check ('theme text contrast '+$tokens.bg) ((Get-Contrast $tokens.ink $tokens.panel) -ge 4.5 -and (Get-Contrast $tokens.muted $tokens.panel) -ge 4.5)
    Check ('theme control boundary contrast '+$tokens.bg) ((Get-Contrast $tokens['control-border'] $tokens.bg) -ge 3 -and (Get-Contrast $tokens['control-border'] $tokens.panel) -ge 3)
}
$send = [regex]::Match($css,'(?s)\.chat-view \.chat-composer-input \.chat-send\{([^}]+)\}').Groups[1].Value
$foreground=[regex]::Match($send,'(?:^|;)color:(#[a-f0-9]+)').Groups[1].Value
$gradient=[regex]::Match($send,'linear-gradient\(([^)]+)\)').Groups[1].Value
foreach($stop in [regex]::Matches($gradient,'#[a-f0-9]+')) { Check ('send contrast '+$stop.Value) ((Get-Contrast $foreground $stop.Value) -ge 4.5) }
Write-Output ("PASS: $script:checks compact composer and styling checks")
