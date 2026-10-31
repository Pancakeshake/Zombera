// Offline judge for condition 1: reads Unity's own dependency list from a HouseHashProbe <label>-deps.tsv, then checks
// each path against git and file times since the last fresh check.
// node AgentScripts/house_hash_judge.js <deps.tsv> <since ISO>
const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const [depsFile, sinceText] = process.argv.slice(2);
const repo = path.resolve(__dirname, '..');
const since = new Date(sinceText).getTime();
const git = (...args) => execFileSync('git', ['-C', repo, ...args], { encoding: 'utf8', maxBuffer: 1 << 28 });

const reach = new Map();
for (const line of fs.readFileSync(depsFile, 'utf8').split(/\r?\n/).slice(1)) {
  const [source, dep] = line.split('\t');
  if (!dep) continue;
  if (!reach.has(dep)) reach.set(dep, new Set());
  reach.get(dep).add(source);
}

const committed = new Set(git('log', `--since=${sinceText}`, '--name-only', '--format=', '--', 'Assets', 'Packages').split(/\r?\n/).filter(Boolean));
const dirty = new Set(git('status', '--porcelain', '--no-renames', '--', 'Assets', 'Packages').split(/\r?\n/).filter(Boolean)
  .map((l) => l.slice(3).replace(/^"|"$/g, '')));

const lockChanged = git('log', `--since=${sinceText}`, '--format=%h', '--', 'Packages/packages-lock.json', 'Packages/manifest.json').trim() !== ''
  || git('status', '--porcelain', '--', 'Packages/packages-lock.json', 'Packages/manifest.json').trim() !== '';
const tracked = new Set(git('ls-files', '--', 'Assets', 'Packages').split(/\r?\n/).filter(Boolean));
const isTracked = (file) => tracked.has(file) && tracked.has(file + '.meta');

function mtime(file) {
  try { return fs.statSync(path.join(repo, file)).mtimeMs; } catch { return null; }
}

const changed = [];
const unjudged = [];
for (const [dep, sources] of reach) {
  const times = [mtime(dep), mtime(dep + '.meta')];
  if (times[0] === null) {
    // A cached package has no file under Packages/; it can only change with the lock file, so judge it by that.
    if (dep.startsWith('Packages/com.unity.') && !lockChanged) continue;
    unjudged.push(`${dep} (no file on disk)`);
    continue;
  }
  const reasons = [];
  if (committed.has(dep) || committed.has(dep + '.meta')) reasons.push('committed');
  if (dirty.has(dep) || dirty.has(dep + '.meta')) reasons.push('uncommitted');
  // A newer file time only counts when git can't vouch for the bytes: a tracked, clean file with no commit since the
  // cutoff is byte-identical to the checked state (a restore moves the time and nothing else).
  if (Math.max(...times.filter((t) => t !== null)) > since && !isTracked(dep)) reasons.push('file time');
  if (reasons.length) changed.push(`${dep} [${reasons.join(', ')}] sources=${sources.size}`);
}

console.log(`dependencies=${reach.size} changed=${changed.length} unjudged=${unjudged.length}`);
changed.forEach((c) => console.log('CHANGED ' + c));
unjudged.forEach((u) => console.log('UNJUDGED ' + u));
// Stop rule: any changed non-script dependency, or any path that can't be judged. A changed script only moves on to the
// holder's diff reading: base classes, [SerializeReference] and custom serialization count as serialized fields too.
const nonScript = changed.filter((c) => !/^\S.*?\.cs \[/i.test(c));
for (const c of changed.filter((x) => !nonScript.includes(x))) {
  const dep = c.slice(0, c.indexOf(' ['));
  const commits = git('log', `--since=${sinceText}`, '--format=%h %s', '--', dep).trim().split(/\r?\n/).filter(Boolean);
  console.log(`REVIEW ${dep}: ${commits.length ? commits.join(' ; ') : 'no commit, so uncommitted or file time only: treat as doubt'}`);
}
const pass = nonScript.length === 0 && unjudged.length === 0;
console.log(pass ? 'SCRIPTS-ONLY: read each REVIEW diff before stamping' : 'STOP');
process.exit(pass ? 0 : 1);
