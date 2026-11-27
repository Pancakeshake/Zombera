# OrchUsagePageChatMarks.ps1 - small inline provider marks (no image or font download).
# Each mark carries a title tooltip and an aria/sr-only text label.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchUsageLogoDataUri)) { . (Join-Path $PSScriptRoot 'OrchUsagePageLogo.ps1') }

function Get-OrchUsageProviderName {
    param([string] $Driver)
    switch (([string]$Driver).ToLowerInvariant()) {
        'deepseek' { return 'DeepSeek' }
        'qwen' { return 'Qwen (local)' }
        'codex' { return 'Codex' }
        'antigravity' { return 'Antigravity' }
        'ollama' { return 'Ollama' }
        default { return 'Claude' }
    }
}

function Get-OrchUsageProviderSvg {
    param([string] $Driver)
    $d = ([string]$Driver).ToLowerInvariant()
    if ($d -eq 'deepseek') {
        return '<svg viewBox="0 0 16 16" role="img" aria-label="DeepSeek" focusable="false"><title>DeepSeek</title>' +
            '<path d="M1.6 9.2c2.4 0 3.2-2.4 5.3-2.4 1.4 0 2.1.9 2.7 1.8.7 1.1 1.4 1.8 2.6 1.8 1.1 0 1.8-.5 2.2-1.1" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round"/>' +
            '<path d="M2.4 12.1c2.1 0 3.1-1.4 4.7-1.4 1.2 0 1.9.6 2.5 1.3" fill="none" stroke="currentColor" stroke-width="1.1" stroke-linecap="round"/>' +
            '<circle cx="11.8" cy="5.1" r="1.15" fill="currentColor"/></svg>'
    }
    if ($d -eq 'qwen') {
        return '<svg viewBox="0 0 16 16" role="img" aria-label="Qwen (local)" focusable="false"><title>Qwen (local)</title>' +
            '<path d="M8 1.2l5.6 3.2v7.2L8 14.8l-5.6-3.2V4.4z" fill="none" stroke="currentColor" stroke-width="1.3"/>' +
            '<circle cx="8" cy="8" r="2.4" fill="none" stroke="currentColor" stroke-width="1.3"/>' +
            '<path d="M9.8 9.8l2 2" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round"/></svg>'
    }
    if ($d -eq 'codex') {
        return '<svg viewBox="0 0 16 16" role="img" aria-label="Codex" focusable="false"><title>Codex</title>' +
            '<path d="M11.9 4.4a5.1 5.1 0 1 0 0 7.2" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round"/>' +
            '<path d="M6.6 6.1 4.8 8l1.8 1.9M9.4 6.1 11.2 8l-1.8 1.9" fill="none" stroke="currentColor" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"/></svg>'
    }
    if ($d -eq 'ollama') {
        # Monochrome llama-head outline: two ears, muzzle and long neck.
        return '<svg viewBox="0 0 16 16" role="img" aria-label="Ollama" focusable="false"><title>Ollama</title>' +
            '<path d="M5.6 4.6V1.5M8.1 4.6V1.5" fill="none" stroke="currentColor" stroke-width="1.2" stroke-linecap="round"/>' +
            '<path d="M5 4.8h3.7c1.6 0 2.9 1.3 2.9 2.9v1.1c0 .7-.6 1.3-1.3 1.3H9.1v3.4H5.9v-3.4H5c-.9 0-1.6-.7-1.6-1.6V6.4c0-.9.7-1.6 1.6-1.6z" fill="none" stroke="currentColor" stroke-width="1.25" stroke-linejoin="round"/>' +
            '<path d="M9.6 8.4h2.2c.4 0 .7.3.7.7v.3c0 .4-.3.7-.7.7H9.4" fill="none" stroke="currentColor" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>' +
            '<circle cx="7.1" cy="6.7" r=".65" fill="currentColor"/></svg>'
    }
    if ($d -eq 'antigravity') {
        return '<svg viewBox="0 0 16 16" role="img" aria-label="Antigravity" focusable="false"><title>Antigravity</title>' +
            '<path d="M8 1.2 10 6l4.8 2L10 10l-2 4.8L6 10 1.2 8 6 6z" fill="none" stroke="currentColor" stroke-width="1.35" stroke-linejoin="round"/></svg>'
    }
    return '<svg viewBox="0 0 16 16" role="img" aria-label="Claude" focusable="false"><title>Claude</title>' +
        '<path d="M8 1.2v4.2M8 10.6v4.2M1.2 8h4.2M10.6 8h4.2M3.2 3.2l3 3M9.8 9.8l3 3M12.8 3.2l-3 3M6.2 9.8l-3 3" fill="none" stroke="currentColor" stroke-width="1.35" stroke-linecap="round"/></svg>'
}

function Get-OrchUsageProviderMark {
    param([string] $Driver, [string] $ExtraClass = '', [switch] $Root)
    $d = ([string]$Driver).ToLowerInvariant()
    if ($d -notin @('claude', 'deepseek', 'qwen', 'codex', 'ollama', 'antigravity')) { $d = 'claude' }
    $name = if ($Root) { 'Grand Orchestrator' } else { Get-OrchUsageProviderName $d }
    $title = if ($Root) { $name + ' - orch icon' } elseif ($d -eq 'ollama') { $name + ' - local model' } else { $name + ' - current driver' }
    $cls = 'provider-mark driver-' + $d
    if (-not [string]::IsNullOrWhiteSpace($ExtraClass)) { $cls += ' ' + $ExtraClass }
    $svg = $null
    if ($Root) {
        if (-not [string]::IsNullOrWhiteSpace((Get-OrchUsageLogoDataUri 'orch-icon-64'))) {
            $cls += ' provider-logo provider-root'
        } else {
            $svg = Get-OrchUsageProviderSvg $d
        }
    } elseif ($d -eq 'codex' -and -not [string]::IsNullOrWhiteSpace((Get-OrchUsageLogoDataUri 'codex-logo-64'))) {
        $cls += ' provider-logo provider-codex'
    } elseif ($d -in @('claude', 'deepseek') -and -not [string]::IsNullOrWhiteSpace((Get-OrchUsageLogoDataUri ($d + '-logo-64')))) {
        $cls += ' provider-logo ico ico-' + $d
    } else {
        $svg = Get-OrchUsageProviderSvg $d
    }
    $out = '<span class="' + $cls + '" data-driver="' + $d + '" role="img" aria-label="' + $name + '" title="' + $title + '">'
    if ($null -ne $svg) { $out += $svg }
    return $out + '<span class="sr-only">' + $name + '</span></span>'
}
