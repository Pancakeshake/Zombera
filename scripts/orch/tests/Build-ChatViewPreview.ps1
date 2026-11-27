# Build-ChatViewPreview.ps1 - writes a standalone Chat view preview (no server, no network).
[CmdletBinding()]
param([string] $Out = '')
$ErrorActionPreference = 'Stop'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($Out)) { $Out = Join-Path $testState 'preview\index.html' }
$full = [IO.Path]::GetFullPath($Out)
if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
    throw "refusing to write a preview outside the lab test-state: $full"
}
. (Join-Path $PSScriptRoot 'ChatViewFixture.ps1')
. (Join-Path $PSScriptRoot '..\OrchUsagePageChatCss.ps1')
if (-not (Get-Command Get-OrchUsageIconCss -ErrorAction SilentlyContinue)) {
    function Get-OrchUsageIconCss { return '' }
}
. (Join-Path $PSScriptRoot '..\OrchUsagePageStyle.ps1')
. (Join-Path $PSScriptRoot '..\OrchUsagePageChatHtml.ps1')
. (Join-Path $PSScriptRoot '..\OrchUsagePageChatScript.ps1')
$data = New-OrchChatViewFixture
$css = $script:OrchUsagePageCss
$html = Get-OrchUsageChatTabHtml -Data $data -IncludeData
$js = Get-OrchUsageChatScript
$page = '<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">'
$page += '<title>Chat preview</title><style>' + $css + '</style></head><body class="tab-chat"><div class="wrap"><main>'
$tabs = @(
    @('chat', 'Chat'), @('overview', 'Overview'), @('running', 'Running'), @('slots', 'Slots'),
    @('agents', 'Agents'), @('jobs', 'Jobs &amp; CLI'), @('usage', 'Usage &amp; Cost'), @('testing', 'Testing')
)
$page += '<div class="tabs" role="tablist" aria-label="Sections">'
foreach ($t in $tabs) {
    $sel = $(if ($t[0] -eq 'chat') { 'true' } else { 'false' })
    $idx = $(if ($t[0] -eq 'chat') { '0' } else { '-1' })
    $page += '<button type="button" role="tab" id="tab-' + $t[0] + '" data-tab="' + $t[0] +
        '" aria-controls="panel-' + $t[0] + '" aria-selected="' + $sel + '" tabindex="' + $idx + '">' + $t[1] + '</button>'
}
$page += '</div>'
$page += $html
$page += '</main></div><script>' + $js + '</script></body></html>'
$dir = [IO.Path]::GetDirectoryName($full)
if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
[IO.File]::WriteAllText($full, $page, (New-Object Text.UTF8Encoding($false)))
Write-Host ('chat preview: ' + $full + ' (' + $page.Length + ' chars)')
return $full
