// Read-only: cross-checks tracked references (HEAD) against local metas and proxy files for the pinned houses.
// node tools/house-bake/pin-scan.js [<out.tsv>]   writes the table; exits 1 on any problem.
// node tools/house-bake/pin-scan.js --check       compares against pinned-guids.tsv; exits 1 on any difference.
const fs = require('fs'), path = require('path'), { execFileSync } = require('child_process');
const repo = path.resolve(__dirname, '../..');
const git = (...a) => execFileSync('git', ['-C', repo, ...a], { encoding: 'utf8', maxBuffer: 1 << 28 });
const walk = (d, out = []) => { for (const e of fs.readdirSync(d, { withFileTypes: true })) { const p = path.join(d, e.name); if (e.isDirectory()) walk(p, out); else out.push(p); } return out; };
const guidOf = (metaFile) => /^guid: ([0-9a-f]{32})/m.exec(fs.readFileSync(metaFile, 'utf8'))[1];

const catalog = git('show', 'HEAD:Assets/Resources/World/StreamedCityCatalog.asset');
const entries = [...catalog.matchAll(/- id: (\S+)\s+prefab: \{fileID: (-?\d+), guid: ([0-9a-f]{32})[\s\S]*?proxyPrefab: \{fileID: (-?\d+), guid: ([0-9a-f]{32})/g)]
  .map((m) => ({ id: m[1], sourceFile: m[2], sourceGuid: m[3], proxyFile: m[4], proxyGuid: m[5] }));

const proxyRoot = path.join(repo, 'Assets/02_Shared/Proxies');
const metaByGuid = new Map();
for (const f of walk(proxyRoot)) if (f.endsWith('.meta') && !fs.statSync(f.slice(0, -5), { throwIfNoEntry: false })?.isDirectory()) metaByGuid.set(guidOf(f), f.slice(0, -5));

const sourceFiles = git('ls-files', '--', 'Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/*.prefab').split(/\r?\n/).filter(Boolean);
const sourceByGuid = new Map();
for (const s of sourceFiles) sourceByGuid.set(guidOf(path.join(repo, s + '.meta')), s);

const rows = ['sourceGuid\tname\tplanGuid\tproxyGuid\tproxyRootFileId'];
const problems = [];
let textProxies = 0;
for (const e of entries) {
  const src = sourceByGuid.get(e.sourceGuid);
  if (!src) { problems.push(`${e.id}: source guid ${e.sourceGuid} not tracked`); continue; }
  const planMatch = [...git('show', 'HEAD:' + src).matchAll(/_plan: \{fileID: (-?\d+), guid: ([0-9a-f]{32})/g)];
  if (planMatch.length !== 1) problems.push(`${e.id}: _plan refs=${planMatch.length}`);
  const planGuid = planMatch[0]?.[2];
  if (planMatch[0]?.[1] !== '11400000') problems.push(`${e.id}: plan fileID ${planMatch[0]?.[1]}`);
  const planPath = metaByGuid.get(planGuid);
  if (!planPath || !planPath.endsWith('_Plan.asset')) problems.push(`${e.id}: plan guid ${planGuid} -> ${planPath}`);
  const proxyPath = metaByGuid.get(e.proxyGuid);
  if (!proxyPath) { problems.push(`${e.id}: proxy guid ${e.proxyGuid} has no local asset`); continue; }
  const proxyText = fs.readFileSync(proxyPath);
  if (proxyText.slice(0, 5).toString() === '%YAML') textProxies++; else problems.push(`${e.id}: proxy not text`);
  const t = proxyText.toString('latin1').replace(/\r/g, '');
  if (!new RegExp(`^--- !u!1 &${e.proxyFile}$`, 'm').test(t)) problems.push(`${e.id}: catalog proxy fileID ${e.proxyFile} is not a GameObject anchor in ${path.basename(proxyPath)}`);
  // The root transform has no father; its GameObject must be what the catalog points at.
  const roots = t.split(/^--- /m).filter((d) => /^!u!4 &/.test(d) && /m_Father: \{fileID: 0\}/.test(d))
    .map((d) => /m_GameObject: \{fileID: (-?\d+)\}/.exec(d)[1]);
  if (!roots.includes(e.proxyFile)) problems.push(`${e.id}: fileID not root (roots ${roots.join(',')})`);
  rows.push([e.sourceGuid, e.id, planGuid, e.proxyGuid, e.proxyFile].join('\t'));
}
const unique = (k) => new Set(rows.slice(1).map((r) => r.split('\t')[k])).size;
console.log(`catalog entries=${entries.length} tracked sources=${sourceFiles.length} rows=${rows.length - 1} textProxies=${textProxies}`);
console.log(`unique sourceGuid=${unique(0)} planGuid=${unique(2)} proxyGuid=${unique(3)} rootFileId=${unique(4)}`);
console.log(`problems=${problems.length}`); problems.slice(0, 30).forEach((p) => console.log('  ' + p));
const text = rows.join('\n') + '\n';
const table = path.join(__dirname, 'pinned-guids.tsv');
let differs = false;
if (process.argv[2] === '--check') { differs = fs.readFileSync(table, 'utf8').replace(/\r/g, '') !== text; console.log(differs ? 'table DIFFERS' : 'table matches'); }
else if (process.argv[2]) { fs.writeFileSync(process.argv[2], text); console.log('wrote ' + process.argv[2]); }
process.exit(problems.length || differs ? 1 : 0);
