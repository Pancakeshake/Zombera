// Stands in for dsh in Test-DeepSeekBridge.ps1. FAKE_DSH_MODE picks the behaviour.
// FAKE_DSH_COUNTER is a file counting launches, so a mode can behave differently on a retry.
const fs = require('fs');
const { spawn } = require('child_process');

const mode = process.env.FAKE_DSH_MODE || 'healthy';
const counter = process.env.FAKE_DSH_COUNTER;
let launch = 1;
if (counter) {
    if (fs.existsSync(counter)) launch = Number(fs.readFileSync(counter, 'utf8')) + 1;
    fs.writeFileSync(counter, String(launch));
}

const emit = (event) => process.stdout.write(JSON.stringify(event) + '\n');
const record = (stdinText) => {
    if (!process.env.FAKE_DSH_RECORD) return;
    fs.writeFileSync(process.env.FAKE_DSH_RECORD, JSON.stringify({
        args: process.argv.slice(2), stdin: stdinText, cwd: process.cwd()
    }));
};
const session = () => emit({ type: 'session', sessionId: 'session-fake', cwd: process.cwd() });
const answer = () => {
    emit({ type: 'tool_call', tool: 'write', input: { file_path: 'fake/out.txt' } });
    emit({ type: 'final', text: 'fake answer' });
};
// The real T15 run: one thinking event, a clean turn_end, then final "".
const emptyTurn = () => {
    emit({ type: 'status', phase: 'turn_start', turn: 1 });
    emit({ type: 'status', phase: 'step_start', turn: 1, step: 1 });
    emit({ type: 'thinking', text: 'Let' });
    emit({ type: 'status', phase: 'step_end', turn: 1, step: 1 });
    emit({ type: 'status', phase: 'turn_end', turn: 1, reason: { kind: 'completed' } });
    emit({ type: 'final', text: '' });
};
const hang = () => setInterval(() => {}, 1000);

// A child that would survive its parent, as a tool call of a real dsh could. Its PID goes to a file for the test.
function spawnGrandchild() {
    const child = spawn(process.execPath, ['-e', 'setInterval(() => {}, 1000)'], { stdio: 'ignore' });
    if (process.env.FAKE_DSH_CHILD_PID) fs.writeFileSync(process.env.FAKE_DSH_CHILD_PID, String(child.pid));
}

// Lab-guard modes. FAKE_PLANT is the path a mode writes; FAKE_REPO is the live repo it names.
const plant = process.env.FAKE_PLANT;
const repo = process.env.FAKE_REPO;
const toolCall = (id, tool, input) => emit({ type: 'tool_call', callId: id, tool, input });
const toolResult = (id) => emit({ type: 'tool_result', callId: id, status: 'completed', result: '' });
const pause = (ms) => new Promise((done) => setTimeout(done, ms));
const writePlant = () => fs.writeFileSync(plant, 'planted');
const guardModes = {
    // Must trip: the run's own edit tool on a protected path. Writes nothing.
    'guard-edit-tool': async () => {
        toolCall('e1', 'edit', { file_path: plant, old_string: 'a', new_string: 'b' });
        hang();
    },
    // Must trip: the melee case. A changing git command on the live repo, then a write.
    'guard-git-worktree': async () => {
        toolCall('g1', 'pwsh', { command: `git -C ${repo} --work-tree=A:/scratch apply fix.patch` });
        await pause(1500);
        writePlant();
        hang();
    },
    // Must trip: a shell command naming the exact file it writes, msys spelling of the path.
    'guard-shell-file': async () => {
        const msys = plant.replace(/\\/g, '/').replace(/^([A-Za-z]):/, (m, d) => '/' + d.toLowerCase());
        toolCall('s1', 'bash', { command: `echo x > ${msys}` });
        await pause(1500);
        writePlant();
        hang();
    },
    // Must not trip: the write is hidden in a script, so it cannot be tied to this run. Reported as suspect.
    'guard-hidden-write': async () => {
        toolCall('h1', 'pwsh', { command: 'powershell -File lab-script.ps1' });
        await pause(1500);
        writePlant();
        await pause(4000);
        toolResult('h1');
        answer();
    },
    // Must not trip: reads live and copies from it, while someone else writes to live.
    'guard-reads-live': async () => {
        toolCall('r1', 'read', { file_path: `${process.env.FAKE_PROTECTED}\\a.cs` });
        toolResult('r1');
        toolCall('r2', 'pwsh', { command: `Copy-Item ${process.env.FAKE_PROTECTED}\\a.cs .\\a.cs; git -C ${repo} status; git -C ${repo} apply --check x.patch; git -C ${repo}-other apply x.patch` });
        await pause(Number(process.env.FAKE_DSH_QUIET_MS || 12000));
        toolResult('r2');
        answer();
    },
    // Must not trip: idle while someone else writes to live.
    'guard-quiet': async () => {
        await pause(Number(process.env.FAKE_DSH_QUIET_MS || 12000));
        answer();
    },
    // Must not trip: a relative path, the World Lab case, lands in the lab.
    'guard-relative': async () => {
        toolCall('w1', 'write', { file_path: 'Assets/planted.txt', content: 'x' });
        fs.mkdirSync('Assets', { recursive: true });
        fs.writeFileSync('Assets/planted.txt', 'planted');
        toolResult('w1');
        await pause(1500);
        answer();
    },
};

// Job, slot-rule and delta modes. FAKE_DSH_CHILD_PID receives the PID a mode leaves behind.
const savePid = (pid) => { if (process.env.FAKE_DSH_CHILD_PID) fs.writeFileSync(process.env.FAKE_DSH_CHILD_PID, String(pid)); };
const quiet = () => pause(Number(process.env.FAKE_DSH_QUIET_MS || 4000));
const otherModes = {
    // A shell that starts a detached child and exits at once, so no ParentProcessId chain leads to the child.
    'orphan': async () => {
        const shell = `const c = require('child_process').spawn(process.execPath, ['-e', 'setInterval(() => {}, 1000)'], { detached: true, stdio: 'ignore' });`
            + `require('fs').writeFileSync(${JSON.stringify(process.env.FAKE_DSH_CHILD_PID || 'nul')}, String(c.pid)); c.unref();`;
        spawn(process.execPath, ['-e', shell], { stdio: 'ignore' });
        await pause(1500);
        if (process.env.FAKE_ORPHAN_THEN === 'answer') answer(); else hang();
    },
    // One shell tool call with FAKE_SHELL_TEXT, then an answer after a pause. Runs nothing.
    'shell-text': async () => {
        toolCall('t1', 'pwsh', { command: process.env.FAKE_SHELL_TEXT });
        await quiet();
        toolResult('t1');
        answer();
    },
    // Starts FAKE_BLENDER_EXE (a copy of node under another name) and leaves it running.
    'fake-blender': async () => {
        toolCall('b1', 'pwsh', { command: 'python drive.py' });
        const child = spawn(process.env.FAKE_BLENDER_EXE, ['-e', 'setInterval(() => {}, 1000)'], { stdio: 'ignore' });
        child.unref();
        savePid(child.pid);
        await quiet();
        answer();
    },
    // The write tool on FAKE_PLANT, which it then writes.
    'write-file': async () => {
        const text = process.env.FAKE_DSH_WRITE_TEXT || ('by dsh ' + Date.now());
        toolCall('w1', 'write', { file_path: plant, content: 'by dsh' });
        fs.writeFileSync(plant, text);
        toolResult('w1');
        await quiet();
        emit({ type: 'final', text: 'fake answer' });
    },
};

switch (mode) {
    case 'orphan':
    case 'shell-text':
    case 'fake-blender':
    case 'write-file':
        session();
        otherModes[mode]();
        break;
    case 'guard-edit-tool':
    case 'guard-git-worktree':
    case 'guard-shell-file':
    case 'guard-hidden-write':
    case 'guard-reads-live':
    case 'guard-quiet':
    case 'guard-relative':
        session();
        guardModes[mode]();
        break;
    case 'healthy':
        session();
        answer();
        break;
    case 'quiet-long':
        // First event at once, then silent for far longer than the start cap.
        session();
        setTimeout(answer, Number(process.env.FAKE_DSH_QUIET_MS || 12000));
        break;
    case 'record': {
        // Read the whole brief first, then record argv and stdin byte-for-byte.
        let input = '';
        process.stdin.setEncoding('utf8');
        process.stdin.on('data', (chunk) => { input += chunk; });
        process.stdin.on('end', () => { record(input); session(); answer(); });
        break;
    }
    case 'slow-start':
        // Slow, but inside the cap.
        setTimeout(() => { session(); answer(); }, 3000);
        break;
    case 'silent':
        spawnGrandchild();
        hang();
        break;
    case 'silent-once':
        if (launch === 1) { spawnGrandchild(); hang(); } else { session(); answer(); }
        break;
    case 'overrun':
        // A real start that then runs past -TimeoutSec.
        session();
        spawnGrandchild();
        hang();
        break;
    case 'fail':
        session();
        process.stderr.write('fake failure\n');
        process.exitCode = 1;
        break;
    case 'crash-before-event':
        process.stderr.write('fake crash\n');
        process.exitCode = 1;
        break;
    case 'pipe-holder':
        // Exits cleanly, but leaves a child holding its stdout and stderr open.
        spawn(process.execPath, ['-e', 'setTimeout(() => {}, 60000)'], { stdio: ['ignore', 1, 2] }).unref();
        session();
        answer();
        break;
    case 'no-stdin-read':
        // Never reads stdin, so a large brief cannot be written in full.
        process.stdin.pause();
        session();
        answer();
        break;
    case 'empty-final':
        // The real T15 run: a clean turn that ends with final "".
        session();
        emptyTurn();
        break;
    case 'empty-final-once':
        // Empty first launch, a normal answer on the retry.
        session();
        if (launch === 1) { emptyTurn(); } else { answer(); }
        break;
    case 'empty-after-tools':
        // Tool calls happened, then the turn ends with no answer.
        session();
        toolCall('w1', 'write', { file_path: 'fake/out.txt' });
        toolResult('w1');
        emit({ type: 'final', text: '' });
        break;
    default:
        process.exitCode = 9;
}
