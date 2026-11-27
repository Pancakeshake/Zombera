# Scoped comparison-card theme and compact summary/table layout.
function Get-OrchUsageBenchmarkCss {
    return @'
#benchmarks-card,#unity-checks-card{--bench-bg:var(--card);--bench-panel:var(--soft);--bench-head:var(--soft);--bench-ink:var(--ink);--bench-muted:var(--muted);--bench-divider:var(--grid);--bench-purple:var(--accent);--bench-outline:var(--border);background:var(--bench-bg);border:1px solid var(--bench-outline);color:var(--bench-ink)}
:root[data-theme="light"] #benchmarks-card,:root[data-theme="light"] #unity-checks-card{--bench-bg:var(--card);--bench-panel:var(--soft);--bench-head:var(--soft);--bench-ink:var(--ink);--bench-muted:var(--muted);--bench-divider:var(--grid);--bench-purple:var(--accent);--bench-outline:var(--border)}
#benchmarks-card .card-head,#unity-checks-card .card-head{display:flex;align-items:center;justify-content:space-between;gap:8px 16px;flex-wrap:wrap;margin-bottom:12px;padding-bottom:8px;border-bottom:1px solid var(--bench-divider);color:var(--bench-muted)}
.benchmark-card-heading{display:flex;align-items:center;gap:8px;min-width:0}
#benchmarks-card .benchmark-card-heading>span:first-child,#unity-checks-card .benchmark-card-heading>span:first-child{font-size:11px;font-weight:700;line-height:1.2;letter-spacing:.1em;text-transform:uppercase;color:var(--bench-muted)}
.benchmark-read-only{display:inline-flex;align-items:center;flex:none;padding:3px 8px;border:1px solid var(--bench-outline);border-radius:999px;color:var(--bench-purple);font-size:12px;font-weight:650;letter-spacing:normal;text-transform:none}
.benchmark-generated{flex:none;color:var(--bench-muted);font-size:12px;font-variant-numeric:tabular-nums;letter-spacing:normal;text-transform:none}
.benchmark-summary{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));margin:0 0 12px;overflow:hidden;border:1px solid var(--bench-outline);border-radius:12px;background:var(--bench-panel)}
.benchmark-summary-item{display:grid;align-content:center;gap:4px;min-width:0;padding:9px 12px;background:transparent}
.benchmark-summary-item+.benchmark-summary-item{border-left:1px solid var(--bench-divider)}
.benchmark-summary-item>span{color:var(--bench-muted);font-size:11px;font-weight:650;letter-spacing:.04em;text-transform:uppercase}
.benchmark-summary-item>strong{min-width:0;color:var(--bench-ink);font-size:16px;font-weight:700;font-variant-numeric:tabular-nums;overflow-wrap:anywhere}
.benchmark-summary-item>small{color:var(--bench-muted);font-size:11px;line-height:1.35;overflow-wrap:anywhere}
.benchmark-status-summary>strong{display:flex;align-items:center;gap:4px 8px;flex-wrap:wrap;font-size:13px}
.summary-status{white-space:nowrap}
.summary-separator{color:var(--bench-muted);font-weight:400}
#unity-checks-card .summary-status.status-passed,#unity-checks-card .unity-check-row.status-passed .unity-check-status{color:var(--green)}
#unity-checks-card .summary-status.status-blocked,#unity-checks-card .unity-check-row.status-blocked .unity-check-status{color:var(--amber)}
#unity-checks-card .summary-status.status-failed,#unity-checks-card .unity-check-row.status-failed .unity-check-status{color:var(--red)}
#benchmarks-card .summary-status.status-passed,#benchmarks-card .benchmark-result-status.status-passed,#benchmarks-card .summary-status.status-manual-passed,#benchmarks-card .benchmark-result-status.status-manual-passed{color:var(--green)}
#benchmarks-card .summary-status.status-failed,#benchmarks-card .benchmark-result-status.status-failed,#benchmarks-card .summary-status.status-manual-failed,#benchmarks-card .benchmark-result-status.status-manual-failed{color:var(--red)}
#benchmarks-card .summary-status.status-needs-review,#benchmarks-card .benchmark-result-status.status-needs-review,#benchmarks-card .summary-status.status-unavailable,#benchmarks-card .benchmark-result-status.status-unavailable,#benchmarks-card .summary-status.status-execution-failed,#benchmarks-card .benchmark-result-status.status-execution-failed,#benchmarks-card .summary-status.status-not-run,#benchmarks-card .benchmark-result-status.status-not-run{color:var(--bench-muted)}
#unity-checks-card .summary-status.status-not-run,#unity-checks-card .unity-check-row.status-not-run .unity-check-status{color:var(--bench-muted)}
.benchmark-card .table-scroll{border:1px solid var(--bench-divider);border-radius:9px;background:var(--bench-panel)}
.benchmark-card table{margin:0;color:var(--bench-ink)}
.benchmark-card thead{background:var(--bench-head)}
.benchmark-card th,.benchmark-card td{border-top:1px solid var(--bench-divider);border-right:1px solid var(--bench-divider);color:var(--bench-ink)}
.benchmark-card th:last-child,.benchmark-card td:last-child{border-right:0}
.benchmark-card th{white-space:nowrap;color:var(--bench-muted)}
.benchmark-card th:last-child{white-space:normal;text-align:right}
.benchmark-card td:last-child{white-space:nowrap;text-align:right;font-variant-numeric:tabular-nums}
.benchmarks-table{table-layout:fixed;min-width:620px}
.benchmarks-table th:nth-child(1){width:45%}.benchmarks-table th:nth-child(2){width:23%}.benchmarks-table th:nth-child(3){width:16%}.benchmarks-table th:nth-child(4){width:16%}
.unity-checks-table{table-layout:fixed;min-width:1080px}
.unity-checks-table th:nth-child(1){width:24%}.unity-checks-table th:nth-child(2){width:11%}.unity-checks-table th:nth-child(3){width:35%}.unity-checks-table th:nth-child(4){width:11%}.unity-checks-table th:nth-child(5){width:11%}.unity-checks-table th:nth-child(6){width:8%}
.benchmark-card td{overflow-wrap:normal}
.benchmark-card td:first-child,.unity-check-evidence{overflow-wrap:anywhere;line-height:1.45}
.unity-check-status{display:inline-flex;align-items:center;gap:6px;font-weight:650;white-space:nowrap;color:var(--bench-muted)}
.unity-check-dot{display:inline-block;width:8px;height:8px;flex:0 0 8px;border-radius:50%;background:currentColor}
#unity-checks-card .unity-check-row.status-blocked{background:rgba(224,169,74,.08)}
#unity-checks-card .unity-check-row.status-failed{background:rgba(255,123,114,.08)}
.unity-checks-table th:nth-child(4),.unity-checks-table td:nth-child(4),.unity-checks-table th:nth-child(5),.unity-checks-table td:nth-child(5){white-space:nowrap;text-align:right;font-variant-numeric:tabular-nums}
.benchmark-card .note{margin-top:8px;color:var(--bench-muted)}
@media(max-width:640px){.benchmark-summary{grid-template-columns:repeat(2,minmax(0,1fr))}.benchmark-summary-item{padding:8px}.benchmark-summary-item:nth-child(3),.benchmark-summary-item:nth-child(4){border-top:1px solid var(--bench-divider)}.benchmark-summary-item:nth-child(3){border-left:0}.benchmark-card .card-head{align-items:flex-start}.benchmark-card-heading{flex-wrap:wrap}}
'@
}
