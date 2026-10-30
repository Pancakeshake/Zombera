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
const session = () => emit({ type: 'session', sessionId: 'session-fake', cwd: process.cwd() });
const answer = () => {
    emit({ type: 'tool_call', tool: 'write', input: { file_path: 'fake/out.txt' } });
    emit({ type: 'final', text: 'fake answer' });
};
const hang = () => setInterval(() => {}, 1000);

// A child that would survive its parent, as a tool call of a real dsh could. Its PID goes to a file for the test.
function spawnGrandchild() {
    const child = spawn(process.execPath, ['-e', 'setInterval(() => {}, 1000)'], { stdio: 'ignore' });
    if (process.env.FAKE_DSH_CHILD_PID) fs.writeFileSync(process.env.FAKE_DSH_CHILD_PID, String(child.pid));
}

switch (mode) {
    case 'healthy':
        session();
        answer();
        break;
    case 'quiet-long':
        // First event at once, then silent for far longer than the start cap.
        session();
        setTimeout(answer, Number(process.env.FAKE_DSH_QUIET_MS || 12000));
        break;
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
    default:
        process.exitCode = 9;
}
