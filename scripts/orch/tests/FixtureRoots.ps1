# FixtureRoots.ps1 - fixture-only ORCH_TEST_* roots for suites. Dot-sourced; not a suite.
# Explicit per-child $Vars win; then a non-empty process env; then an empty test-state dir.

if (-not (Test-Path function:Test-OrchUnderTestState)) {
    . (Join-Path $PSScriptRoot '..\OrchStore.ps1')
}

function Merge-OrchFixtureRoots {
    param([string] $StateRoot, [hashtable] $Vars = @{})
    if (-not (Test-OrchUnderTestState $StateRoot)) {
        throw "fixture roots need a state root under test-state: $StateRoot"
    }
    $base = Join-Path $StateRoot 'fixture-roots'
    foreach ($name in @('claude', 'bridge', 'chats-sessions', 'chats-projects', 'chats-notes', 'chats-bridge', 'thread-bridge', 'thread-transcripts')) {
        $null = New-Item -ItemType Directory -Path (Join-Path $base $name) -Force
    }
    $job = Join-Path $base 'last-job.txt'
    if (-not [IO.File]::Exists($job)) { [IO.File]::WriteAllText($job, '', (New-Object Text.UTF8Encoding($false))) }
    $defaults = [ordered]@{
        ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $base 'claude')
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $base 'bridge')
        ORCH_TEST_USAGE_EDITOR_JOB = $job
        ORCH_TEST_CHATS_SESSIONS_ROOT = (Join-Path $base 'chats-sessions')
        ORCH_TEST_CHATS_PROJECTS_ROOT = (Join-Path $base 'chats-projects')
        ORCH_TEST_CHATS_NOTES_ROOT = (Join-Path $base 'chats-notes')
        ORCH_TEST_CHATS_BRIDGE_ROOT = (Join-Path $base 'chats-bridge')
        ORCH_TEST_THREAD_BRIDGE_ROOT = (Join-Path $base 'thread-bridge')
        ORCH_TEST_THREAD_TRANSCRIPTS_ROOT = (Join-Path $base 'thread-transcripts')
    }
    $merged = @{}
    foreach ($key in $Vars.Keys) { $merged[$key] = $Vars[$key] }
    foreach ($key in $defaults.Keys) {
        if ($merged.ContainsKey($key) -and -not [string]::IsNullOrWhiteSpace([string]$merged[$key])) { continue }
        $envValue = [Environment]::GetEnvironmentVariable($key)
        if (-not [string]::IsNullOrWhiteSpace($envValue)) { $merged[$key] = $envValue; continue }
        $merged[$key] = [string]$defaults[$key]
        [Environment]::SetEnvironmentVariable($key, [string]$defaults[$key])
    }
    return $merged
}
