# OrchUsagePageChatResultsCss.ps1 - optional scoped CSS for result cards and chat search.
# B appends these strings to the common Chat CSS; no common CSS file is edited here.
function Get-OrchUsageChatResultCardsCss {
@'
.orch-rc { border: 1px solid var(--line, rgba(127,127,127,.28)); border-radius: 8px; padding: 8px 10px; margin: 8px 0; font-size: 12px; line-height: 1.35; background: rgba(127,127,127,.05); }
.orch-rc-head { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; margin-bottom: 4px; }
.orch-rc-provider { font-weight: 600; }
.orch-rc-model { opacity: .72; font-family: ui-monospace, Consolas, monospace; font-size: 11px; }
.orch-rc-badge { border: 1px solid currentColor; border-radius: 999px; padding: 0 7px; font-size: 10px; letter-spacing: .04em; text-transform: uppercase; }
.orch-rc-badge.is-finished { color: #2f8f5b; }
.orch-rc-badge.is-failed { color: #b23c3c; }
.orch-rc-badge.is-unknown { color: #9a6b16; }
.orch-rc-row { display: grid; grid-template-columns: 9.5em minmax(0, 1fr); gap: 6px; padding: 3px 0; border-top: 1px dashed rgba(127,127,127,.2); }
.orch-rc-k { opacity: .68; }
.orch-rc-v { min-width: 0; }
.orch-rc-file { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; padding: 1px 0; }
.orch-rc-path { font-family: ui-monospace, Consolas, monospace; font-size: 11px; word-break: break-all; }
.orch-rc-change, .orch-rc-muted { opacity: .65; }
.orch-rc-summary { font-variant-numeric: tabular-nums; }
.orch-rc-copy, .orch-search-copy, .orch-rc-retry { border: 1px solid var(--line, rgba(127,127,127,.35)); border-radius: 5px; background: transparent; color: inherit; font: inherit; padding: 1px 6px; cursor: pointer; }
.orch-rc-copy { font-size: 10px; }
.orch-rc-retry { margin-top: 6px; }
.orch-rc-copy:disabled, .orch-rc-retry:disabled { opacity: .45; cursor: default; }
.orch-rc-status { opacity: .75; margin-top: 4px; }
.orch-rc-note { opacity: .68; }
.orch-rc-error { color: #b23c3c; }
.orch-rc-stale { font-style: italic; }
.orch-rc-caveat { opacity: .72; font-style: italic; }
.orch-rc-copy:focus-visible, .orch-rc-retry:focus-visible, .orch-search-copy:focus-visible, .orch-search-input:focus-visible, .orch-search-clear:focus-visible { outline: 2px solid currentColor; outline-offset: 1px; }
'@
}

function Get-OrchUsageChatSearchCss {
@'
.orch-search { display: flex; align-items: center; gap: 6px; padding: 6px 8px; border-bottom: 1px solid var(--line, rgba(127,127,127,.28)); flex-wrap: wrap; }
.orch-search-input { flex: 1 1 12em; min-width: 8em; padding: 4px 7px; border: 1px solid var(--line, rgba(127,127,127,.35)); border-radius: 6px; background: transparent; color: inherit; font: inherit; }
.orch-search-input::placeholder { opacity: .6; }
.orch-search-clear { border: 1px solid transparent; background: transparent; color: inherit; font: inherit; cursor: pointer; padding: 0 5px; }
.orch-search-clear:disabled { opacity: .4; cursor: default; }
.orch-search-status { flex: 1 1 100%; font-size: 11px; opacity: .72; min-height: 1em; }
.orch-search-status.is-error { color: #b23c3c; opacity: .95; }
.orch-search-status.is-limited { color: #9a6b16; opacity: .95; }
.orch-search-results { list-style: none; margin: 0; padding: 0; max-height: 38vh; overflow: auto; }
.orch-search-result-item { display: flex; align-items: flex-start; gap: 6px; border-top: 1px solid rgba(127,127,127,.16); padding: 3px 8px; }
.orch-search-result { flex: 1 1 auto; min-width: 0; display: flex; flex-direction: column; gap: 1px; text-align: left; border: 0; background: transparent; color: inherit; font: inherit; padding: 2px 0; cursor: pointer; }
.orch-search-result-title { font-weight: 600; overflow-wrap: anywhere; }
.orch-search-result-meta { font-size: 10px; opacity: .62; overflow-wrap: anywhere; }
.orch-search-result-snippet { font-size: 11px; opacity: .8; overflow-wrap: anywhere; }
.orch-search-copy { font-size: 10px; margin-top: 2px; }
.orch-search-result:hover, .orch-search-result:focus-visible { background: rgba(127,127,127,.08); }
.orch-sr { position: absolute; width: 1px; height: 1px; padding: 0; margin: -1px; overflow: hidden; clip: rect(0,0,0,0); white-space: nowrap; border: 0; }
'@
}
