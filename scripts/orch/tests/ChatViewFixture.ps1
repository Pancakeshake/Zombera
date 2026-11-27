# ChatViewFixture.ps1 - deterministic orch-chat-data fixture for the Chat view tests and preview.
# Shape follows contract-t13.md exactly: chat.sidebar, chat.board, chat.info, chat.orch, chat.threads.
function New-OrchChatViewFixture {
    param([switch] $ServerMode)
    $now = [DateTime]::UtcNow
    function Iso([int] $MinutesAgo) {
        return $now.AddMinutes(-$MinutesAgo).ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
    }
    $gpRows = @(
        [ordered]@{ name = 'grandplan'; title = 'Grand Orchestrator'; state = 'working'; carrier = 'claude'; model = 'claude-opus-5-5'; lastUtc = (Iso 1); lastFrom = 'system'; lastText = 'Wanted Police: drafting the generator'; pending = $false; depth = 0; messageCount = 36 },
        [ordered]@{ name = 'fleet-ops'; title = 'Fleet Ops'; state = 'waiting'; carrier = 'deepseek'; lastUtc = (Iso 4); lastFrom = 'deepseek'; lastText = 'queue is ready'; pending = $false; depth = 1; messageCount = 8 }
    )
    $worldRows = @(
        [ordered]@{ name = 'building-gen-lab'; title = 'Building Generator Lab'; state = 'working'; carrier = 'claude'; lastUtc = (Iso 2); lastFrom = 'claude'; lastText = 'facade pass done'; pending = $false; depth = 0; messageCount = 14 },
        [ordered]@{ name = 'wanted-police'; title = "Wanted Police <script>alert('x')</script>"; state = 'waiting'; carrier = 'deepseek'; lastUtc = (Iso 3); lastFrom = 'system'; lastText = 'waiting on editor slot'; pending = $true; depth = 1; messageCount = 12 },
        [ordered]@{ name = 'police-props'; title = 'Police Props'; state = 'idle'; carrier = 'deepseek'; lastUtc = (Iso 42); lastFrom = 'deepseek'; lastText = 'props list closed'; pending = $false; depth = 2; messageCount = 5 },
        [ordered]@{ name = 'witness-system'; title = 'Witness System'; state = 'waiting'; carrier = 'claude'; lastUtc = (Iso 15); lastFrom = 'claude'; lastText = 'needs a decision'; pending = $false; depth = 1; messageCount = 7 },
        [ordered]@{ name = 'dialog-polish'; title = 'Dialog Polish'; state = 'idle'; carrier = 'deepseek'; lastUtc = (Iso 95); lastFrom = 'deepseek'; lastText = 'lines trimmed'; pending = $false; depth = 0; messageCount = 4 },
        [ordered]@{ name = 'tool-smith'; title = 'Tool Smith'; state = 'working'; carrier = 'deepseek'; lastUtc = (Iso 6); lastFrom = 'deepseek'; lastText = 'wiring the probe'; pending = $false; depth = 1; messageCount = 9 }
    )
    $toolRows = @(
        [ordered]@{ name = 'save-pipeline'; title = 'Save Pipeline'; state = 'idle'; carrier = 'claude'; lastUtc = (Iso 130); lastFrom = 'claude'; lastText = 'migration checked'; pending = $false; depth = 0; messageCount = 3 },
        [ordered]@{ name = 'editor-bridge'; title = 'Editor Bridge'; state = 'waiting'; carrier = 'deepseek'; lastUtc = (Iso 22); lastFrom = 'system'; lastText = 'play slot requested'; pending = $false; depth = 1; messageCount = 6 },
        [ordered]@{ name = 'audio-pass'; title = 'Audio Pass'; state = 'idle'; carrier = 'deepseek'; lastUtc = (Iso 300); lastFrom = 'deepseek'; lastText = 'mix exported'; pending = $false; depth = 0; messageCount = 2 },
        [ordered]@{ name = 'telemetry'; title = 'Telemetry'; state = 'idle'; carrier = 'claude'; lastUtc = (Iso 600); lastFrom = 'claude'; lastText = 'dashboard is quiet'; pending = $false; depth = 1; messageCount = 2 }
    )
    $board = @()
    foreach ($r in @($gpRows + $worldRows + $toolRows)) {
        $status = [string]$r.lastText
        if ([string]$r.name -eq 'wanted-police') { $status = 'waiting on editor slot · generator drafted' }
        if ([string]$r.name -eq 'building-gen-lab') { $status = 'facade pass done · books next' }
        if ([string]$r.name -eq 'witness-system') { $status = 'needs a decision on timing' }
        $waitingOn = ''
        if ([string]$r.name -eq 'wanted-police') { $waitingOn = 'editor slot' }
        if ([string]$r.name -eq 'editor-bridge') { $waitingOn = 'play slot' }
        $board += ,([ordered]@{
            name = [string]$r.name; title = [string]$r.title; state = [string]$r.state
            carrier = [string]$r.carrier; status = $status; waitingOn = $waitingOn; lastUtc = [string]$r.lastUtc
        })
    }
    # Deliberately idle first: the renderer must put working and waiting before idle.
    $board = @($board[9], $board[0], $board[2], $board[4], $board[1], $board[3], $board[5], $board[6], $board[7], $board[8], $board[10], $board[11])
    $info = [ordered]@{}
    $info.grandplan = [ordered]@{
        branch = 'main'; labs = @('A:\ZomberaTemp\lab-orch', 'A:\ZomberaTemp\lab-world')
        runs = @(); bookings = @(); questions = @(); next = 'next: collect wanted-police'; waitingOn = 'waiting-on: fleet slot'
        handoffPath = 'A:\ZomberaTemp\orch-lab\test-state\handoffs\grandplan.md'
    }
    $info.'building-gen-lab' = [ordered]@{ branch = 'feature/building-gen'; labs = @('A:\ZomberaTemp\lab-world'); runs = @(); bookings = @(); questions = @(); next = 'next: balcony pass'; waitingOn = ''; handoffPath = 'A:\ZomberaTemp\orch-lab\test-state\handoffs\building-gen-lab.md' }
    $info.'wanted-police' = [ordered]@{
        branch = 'feature/wanted-police'; labs = @('A:\ZomberaTemp\lab-world', 'A:\ZomberaTemp\lab-police')
        runs = @(
            [ordered]@{ dir = '20261105-120000-4100'; utc = (Iso 20); result = 'exit 0' },
            [ordered]@{ dir = '20261105-110000-4099'; utc = (Iso 80); result = 'failed: build' },
            [ordered]@{ dir = '20261105-100000-4098'; utc = (Iso 140); result = 'exit 0' },
            [ordered]@{ dir = '20261105-090000-4097'; utc = (Iso 200); result = 'failed: tests' },
            [ordered]@{ dir = '20261105-080000-4096'; utc = (Iso 260); result = 'exit 0' }
        )
        bookings = @([ordered]@{ id = 'ed-14'; state = 'waiting' }, [ordered]@{ id = 'ed-11'; state = 'done' })
        questions = @('Which jail model?', 'Do gates need collision?')
        next = 'next: generator wiring'; waitingOn = 'waiting-on: editor slot'
        handoffPath = 'A:\ZomberaTemp\orch-lab\test-state\handoffs\wanted-police.md'
    }
    foreach ($r in @($gpRows + $worldRows + $toolRows)) {
        $name = [string]$r.name
        if (-not $info.Contains($name)) {
            $info[$name] = [ordered]@{
                branch = 'main'; labs = @(); runs = @(); bookings = @(); questions = @()
                next = 'next: keep going'; waitingOn = ''; handoffPath = ('A:\ZomberaTemp\orch-lab\test-state\handoffs\' + $name + '.md')
            }
        }
    }
    $threads = [ordered]@{}
    $gpMessages = @()
    for ($i = 1; $i -le 34; $i++) {
        $from = $(if ($i % 5 -eq 0) { 'user' } elseif ($i % 3 -eq 0) { 'system' } else { 'deepseek' })
        $route = $(if ($from -eq 'user') { 'none' } else { 'deepseek' })
        $text = 'GrandPlan turn ' + [string]$i + ': wanted-police moved the generator one step; holds are clear.'
        $ref = ''
        if ($from -eq 'system') { $text = '<b>Wanted Police</b>: run 20261105-120000-4100 finished: exit 0'; $ref = 'wanted-police' }
        $gpMessages += ,([ordered]@{
            id = 'gp-' + [string]$i; utc = (Iso (120 - $i)); from = $from; route = $route; text = $text
            runDir = $(if ($from -eq 'deepseek' -and $i % 4 -eq 0) { 'A:\ZomberaTemp\orch-lab\test-state\bridge\20261105-120000-4100' } else { '' })
            sessionId = ''; status = 'done'; ref = $ref; sourceId = ''
        })
    }
    $threads.grandplan = $gpMessages
    $threads.'wanted-police' = @(
        [ordered]@{ id = 'wp-1'; utc = (Iso 200); from = 'user'; route = 'none'; text = 'Draft the wanted police generator.'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' },
        [ordered]@{ id = 'wp-2'; utc = (Iso 190); from = 'deepseek'; route = 'deepseek'; text = 'Drafted the base generator. Task file: turn-1.md'; runDir = 'A:\ZomberaTemp\orch-lab\test-state\bridge\20261105-100000-4098'; sessionId = ''; status = 'done'; ref = ''; sourceId = '' },
        [ordered]@{ id = 'wp-3'; utc = (Iso 120); from = 'claude'; route = 'claude'; text = 'Use the shared facade helper instead of a second mesh.'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' },
        [ordered]@{ id = 'wp-4'; utc = (Iso 90); from = 'user'; route = 'none'; text = 'Apply that and show me the diff.'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' },
        [ordered]@{ id = 'wp-5'; utc = (Iso 60); from = 'deepseek'; route = 'deepseek'; text = 'Diff is in the lab. <script>bad()</script> is text, not markup.'; runDir = 'A:\ZomberaTemp\orch-lab\test-state\bridge\20261105-120000-4100'; sessionId = ''; status = 'pending'; ref = ''; sourceId = '' },
        [ordered]@{ id = 'wp-6'; utc = (Iso 30); from = 'system'; route = 'none'; text = 'waiting on the editor slot'; runDir = ''; sessionId = ''; status = 'held'; ref = ''; sourceId = '' }
    )
    $threads.'building-gen-lab' = @(
        [ordered]@{ id = 'bg-1'; utc = (Iso 180); from = 'user'; route = 'none'; text = 'How is the building generator?'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' },
        [ordered]@{ id = 'bg-2'; utc = (Iso 170); from = 'claude'; route = 'claude'; text = 'Balcony pass finished; books next.'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' }
    )
    $orch = [ordered]@{
        holds = @(
            [ordered]@{ name = 'bridge-launch'; reason = 'daily budget pause'; since = (Iso 45) },
            [ordered]@{ name = 'blender'; reason = 'play-slot reserved'; since = (Iso 20) }
        )
        delegations = @(
            [ordered]@{ utc = (Iso 8); from = 'grandplan'; to = 'wanted-police'; text = 'Draft the generator'; ref = 'wanted-police' },
            [ordered]@{ utc = (Iso 18); from = 'wanted-police'; to = 'building-gen-lab'; text = 'Shared facade helper is ready'; ref = 'building-gen-lab' },
            [ordered]@{ utc = (Iso 28); from = 'grandplan'; to = 'dialog-polish'; text = 'Trim the interrogation lines'; ref = 'dialog-polish' },
            [ordered]@{ utc = (Iso 40); from = 'fleet-ops'; to = 'editor-bridge'; text = 'Play slot booked'; ref = 'editor-bridge' },
            [ordered]@{ utc = (Iso 55); from = 'tool-smith'; to = 'grandplan'; text = 'Probe <script>delegated()</script> wired'; ref = 'tool-smith' },
            [ordered]@{ utc = (Iso 70); from = 'grandplan'; to = 'witness-system'; text = 'Decide the timing question'; ref = 'witness-system' }
        )
        queue = @(
            [ordered]@{ id = 'q-2'; state = 'waiting'; owner = 'wanted-police' },
            [ordered]@{ id = 'q-1'; state = 'active'; owner = 'building-gen-lab' },
            [ordered]@{ id = 'q-3'; state = 'done'; owner = 'dialog-polish' }
        )
        decisions = @(
            [ordered]@{ id = 'd-14'; question = 'Should the jail use <script> markup?'; options = @('yes', 'no', 'later') },
            [ordered]@{ id = 'd-15'; question = 'Ship the timing change?'; options = @('yes', 'no') }
        )
        mode = 'deepseek'
        fleet = @(
            [ordered]@{ area = 'wanted-police'; state = 'running' },
            [ordered]@{ area = 'dialog-polish'; state = 'queued' }
        )
        budget = '$4.20 of $10.00 today · 42%'
    }
    $chat = [ordered]@{
        generatedUtc = (Iso 0); serverMode = [bool]$ServerMode; mode = 'deepseek'
        root = 'A:\ZomberaTemp\orch-lab-chatui\test-state\preview-state'; chatsError = ''
        sidebar = @(
            [ordered]@{ group = 'Grand Orchestrator'; rows = @($gpRows) },
            [ordered]@{ group = 'World systems'; rows = @($worldRows) },
            [ordered]@{ group = 'Tooling'; rows = @($toolRows) }
        )
        board = @($board)
        info = $info
        orch = $orch
        threads = $threads
    }
    return [ordered]@{ chat = $chat }
}
