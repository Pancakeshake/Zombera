"""Passive model benchmark: which model keeps which kind of work.

python scripts/orch/model_bench.py [--out artifacts/orch/model-bench.json]

A try is one WB lab round (keep = P3 merge), one bridge run of another kind (keep = a
landing commit whose Work-Task trailer matches the brief's `work-task:` line), or one
landing commit with Work-Model/Work-Kind trailers and no tagged bridge run. Reads only
files: wb-par runs, bridge run dirs under A:/ZomberaTemp, the DeepSeek token ledger,
Claude transcripts and git logs. Untagged history is classified from the brief and marked
inferred. Tokens are the providers' own counters; null when none attributes them.

`python scripts/orch/model_bench.py` (~2–3 min, reads files only) writes `artifacts/orch/model-bench.json`
plus `model-bench.tries.ndjson` (one row per try, for audit); the Testing tab shows it as the
"Model benchmark · passive" card. A try is a wb-par round, a bridge run (DeepSeek or Codex) of another
kind, or a tagged landing commit.

- **Keep:** a wb-par round is kept when P3's log has `merge slot-X runs/<run>`. Other work is kept when a
  commit carries `Work-Task: <id>` matching a bridge brief's `work-task: <id>` line.
- **Tag new work at brief time.** Put `work-kind: <wb-round|blender|orch-tooling|small-fix|review>` and
  `work-task: <id>` lines in the brief. The landing commit carries `Work-Model:`, `Work-Kind:` and
  `Work-Task:` trailers. WB rounds use `WB_AUTHOR` (`gated-round.sh` requires it).
- **Untagged history is inferred, and the card shows that share.** The model behind a WB round comes from,
  in order: `author.txt`, then the bridge run that launched it, then a bridge run with a diff in that
  slot's lab since the slot's previous round, then the Claude transcript that launched it. The kind of a
  bridge run comes from its brief text, then from its lab's name.
- **Tokens:** provider counters only — the DeepSeek ledger total, or the sum of Codex `turn.completed`
  usage. Claude tokens are never attributed to a try.
"""
import argparse, collections, json, os, re, subprocess, time
from pathlib import Path

LIVE = Path('A:/Zombera')
TEMP = Path('A:/ZomberaTemp')
WBPAR = TEMP / 'wb-par'
CLAUDE = Path.home() / '.claude' / 'projects' / 'A--Zombera'
SKIP = {'.git', 'node_modules', 'Library', 'Temp', 'obj', 'cache', 'Assets', 'Packages', 'bin'}
MERGE = re.compile(r'merge slot-\S+ runs/(\S+)')
OUT_RUN = re.compile(r'-Out\s+[\'"]?[^\s\'"]*?runs[\\/]+([\w.+-]+)')
ROUND_SH = re.compile(r'gated-round\.sh\s+([^\s\'"]+\.sh)')
NAME = re.compile(r'(?:^|[\s;&(])(?:R|name)=["\x27]?([\w.+-]+)|\$\{R:-([\w.+-]+)\}', re.M)  # R=<run> bash gated-round.sh, or name=<run> / ${R:-<run>} inside the .sh
LAUNCH = ('Run-WbLab', 'gated-round')
TAG = re.compile(r'^\s*work-(kind|task|model):\s*(\S+)', re.I | re.M)
TRAILER = re.compile(r'^Work-(Model|Kind|Task):\s*(\S+)', re.M)
EXIT = re.compile(r'^exit:\s*(-?\d+)', re.M)
KINDS = [  # first match wins; tested on the brief only, never the appended SigMap/ctx context
    ('review', re.compile(r'\A[^\n]{0,200}\b(review|audit)', re.I)),
    ('wb-round', re.compile(r'run-wblab|wb-par|offline-world|seedview|gated-round', re.I)),
    ('blender', re.compile(r'scripts[\\/]blender|blender\.exe|\.blend\b|\bbpy\b', re.I)),
    ('orch-tooling', re.compile(r'scripts[\\/](orch|agents)|orch\.ps1|orch-lab', re.I)),
]

LAB_KINDS = [
    ('wb-round', re.compile(r'ZomberaTemp[\\/](wb-par|seedview|city-|coregrid|offline-world|roadau)', re.I)),
    ('orch-tooling', re.compile(r'ZomberaTemp[\\/](orch-|bridge-|live-guard)', re.I)),
    ('blender', re.compile(r'ZomberaTemp[\\/](kit-|blender|surface-library|prop)', re.I)),
]


def brief_of(task):
    for mark in ('## Start here', '<!-- bridge-style', '<!-- ctx-guidance'):
        task = task.split(mark, 1)[0]
    return task


def classify(task):
    """(kind, inferred) for a bridge brief."""
    brief = brief_of(task)
    tags = {k.lower(): v for k, v in TAG.findall(brief)}
    if 'kind' in tags:
        return tags['kind'], False
    for kind, rx in KINDS:
        if rx.search(brief):
            return kind, True
    return 'other', True


def bridge_roots():
    roots = [LIVE / 'artifacts' / 'agent-bridge']
    for root, dirs, _ in os.walk(TEMP):
        if root.replace('\\', '/').endswith('artifacts/agent-bridge'):
            roots.append(Path(root)); dirs[:] = []; continue
        if root[len(str(TEMP)):].replace('\\', '/').count('/') >= 6:
            dirs[:] = []
        dirs[:] = [d for d in dirs if d not in SKIP]
    return roots


def read(path, limit=None):
    try:
        with open(path, encoding='utf-8-sig', errors='replace') as f:
            return f.read(limit) if limit else f.read()
    except OSError:
        return ''


def bridge_run(path, ledger, wb_names):
    events = path / 'events.ndjson'
    head = read(events, 200)
    model = 'codex' if 'thread.started' in head else 'deepseek' if '"session"' in head else None
    if not model:
        return None
    task = read(path / 'task.txt')
    kind, inferred = classify(task)
    if kind == 'other':  # many briefs open with a vendored style block; the lab's name is the next best hint
        kind = next((k for k, rx in LAB_KINDS if rx.search(str(path))), 'other')
    if kind == 'wb-round' and not re.search(r'wb-par[\\/]', str(path)):
        kind = 'world-lab'  # pre-wb-par city/seed labs: no merge log, so keep them out of wb-round tokens/keep
    tags = {k.lower(): v for k, v in TAG.findall(brief_of(task))}
    m = EXIT.search(read(path / 'summary.txt'))
    tokens, produced = None, set()
    if model == 'deepseek' and path.name in ledger:
        tokens = ledger[path.name].get('total')
    with open(events, encoding='utf-8', errors='replace') as f:
        for line in f:
            if model == 'codex' and '"usage"' in line:
                u = (json.loads(line).get('usage') or {})
                tokens = (tokens or 0) + u.get('input_tokens', 0) + u.get('output_tokens', 0)
            if any(k in line for k in LAUNCH):
                produced.update(launched(line, wb_names))
    faults = read(path / 'live-guard.ndjson').count('"class":"attributed"')
    return {'source': 'bridge', 'id': str(path), 'model': tags.get('model', model), 'kind': kind,
            'inferred': inferred, 'task': tags.get('task'), 'finished': (int(m.group(1)) == 0) if m else None,
            'scopeFault': faults > 0, 'tokens': tokens, 'produced': sorted(produced)}


def launched(text, wb_names):
    """WB run names a command launches: -Out runs/<name>, or name=<run> in the text or in the gated-round .sh it runs."""
    text = text.replace('\\\\', '\\')  # JSON-escaped paths
    names = set(OUT_RUN.findall(text)) | {a or b for a, b in NAME.findall(text)}
    for sh in ROUND_SH.findall(text):
        body = read(WBPAR / sh.replace('\\', '/').split('wb-par/')[-1])
        names.update(OUT_RUN.findall(body), (a or b for a, b in NAME.findall(body)))
    return {n for n in names if n in wb_names}


def claude_producers(wb_names):
    """WB run name -> Claude model whose tool call ran launched round <name> (first seen)."""
    found = {}
    # rg narrows ~15 GB of transcripts to the few files that mention Run-WbLab
    hits = subprocess.run(['rg', '-l', '--no-messages', '-g', '*.jsonl', 'Run-WbLab|gated-round', str(CLAUDE)],
                          capture_output=True, text=True).stdout.split('\n')
    for path in sorted(p for p in hits if p):
        with open(path, encoding='utf-8', errors='replace') as f:
            for line in f:
                if '"assistant"' not in line or not any(k in line for k in LAUNCH):
                    continue
                msg = json.loads(line).get('message') or {}
                for part in msg.get('content') or []:
                    if isinstance(part, dict) and part.get('type') == 'tool_use':
                        cmd = json.dumps(part.get('input'))
                        if any(k in cmd for k in LAUNCH):
                            for n in launched(cmd, wb_names):
                                found.setdefault(n, msg.get('model') or 'claude')
    return found


def window_authors(runs_dir, wb_names, bridge):
    """Round -> bridge model when a bridge run in that slot's lab (units/<slot>) with a non-empty
    lab.diff finished after the slot's previous round started and before this one did."""
    done = collections.defaultdict(list)
    for r in bridge:
        m = re.search(r'wb-par[\\/]units[\\/]([^\\/]+)[\\/]', r['id'])
        diff = Path(r['id']) / 'lab.diff'
        if m and diff.exists() and diff.stat().st_size:
            done[m.group(1)].append(((Path(r['id']) / 'summary.txt').stat().st_mtime
                                     if (Path(r['id']) / 'summary.txt').exists() else diff.stat().st_mtime, r['model']))
    rounds = collections.defaultdict(list)
    for n in wb_names:
        rounds[n.split('-')[0]].append(((runs_dir / n).stat().st_ctime, n))
    found = {}
    for unit, rs in rounds.items():
        prev = 0.0
        for start, n in sorted(rs):
            models = {mdl for t, mdl in done.get(unit, []) if prev < t <= start}
            if models:
                found[n] = models.pop() if len(models) == 1 else 'mixed'
            prev = start
    return found


def trailer_commits(repo):
    log = subprocess.run(['git', '-C', str(repo), 'log', '--format=%H%x1f%B%x1e'], capture_output=True,
                         text=True, encoding='utf-8', errors='replace').stdout
    for entry in log.split('\x1e'):
        sha, _, body = entry.strip().partition('\x1f')
        tags = {k.lower(): v for k, v in TRAILER.findall(body)}
        if 'model' in tags and 'kind' in tags:
            yield sha, tags


def collect():
    ledger = {}
    for line in read(LIVE / 'artifacts' / 'agent-bridge' / 'prompt-budget.ndjson').splitlines():
        if line.strip():
            row = json.loads(line); ledger[row['runDir']] = row
    runs_dir = WBPAR / 'runs'
    wb_names = {p.name for p in runs_dir.iterdir() if p.is_dir()}
    bridge = [r for root in bridge_roots() for p in root.iterdir() if (p / 'events.ndjson').exists()
              for r in [bridge_run(p, ledger, wb_names)] if r]
    by_bridge = {}
    for r in sorted(bridge, key=lambda r: r['id']):
        for n in r['produced']:
            by_bridge.setdefault(n, r['model'])
    by_claude = claude_producers(wb_names)
    by_window = window_authors(runs_dir, wb_names, bridge)
    p3 = subprocess.run(['git', '-C', str(WBPAR / 'units' / 'P3' / 'repo'), 'log', '--format=%s'],
                        capture_output=True, text=True).stdout
    kept = set(MERGE.findall(p3))
    tries = []
    for n in sorted(wb_names):
        stamp = read(runs_dir / n / 'author.txt').strip()
        if stamp and stamp != 'unknown':
            model, how = stamp, 'stamped'
        elif n in by_bridge:
            model, how = by_bridge[n], 'bridge-run'
        elif n in by_window:
            model, how = by_window[n], 'bridge-window'
        elif n in by_claude:
            model, how = by_claude[n], 'transcript'
        else:
            model, how = 'unknown', 'none'
        tries.append({'source': 'wb-round', 'id': n, 'model': model, 'kind': 'wb-round',
                      'inferred': how != 'stamped', 'attribution': how, 'kept': n in kept})
    landed = {}
    for repo in (LIVE, WBPAR / 'units' / 'P3' / 'repo'):
        for sha, tags in trailer_commits(repo):
            landed[tags.get('task') or sha] = tags
    for r in bridge:
        if r['kind'] == 'wb-round':
            r['kept'] = None  # its WB rounds are the tries; this run only adds tokens
        elif r['task']:
            r['kept'] = r['task'] in landed
        else:
            r['kept'] = None
    tasks = {r['task'] for r in bridge if r['task']}
    for key, tags in landed.items():
        if key not in tasks:
            tries.append({'source': 'commit', 'id': key, 'model': tags['model'], 'kind': tags['kind'],
                          'inferred': False, 'kept': True})
    return tries, bridge


def cells(tries, bridge):
    c = collections.defaultdict(lambda: collections.Counter(tokens=0, tokenRuns=0))
    for t in tries:
        x = c[(t['model'], t['kind'])]
        x['tries'] += 1; x['inferred'] += t['inferred']
        if t['kept'] is not None:
            x['judged'] += 1; x['kept'] += t['kept']
    for r in bridge:
        x = c[(r['model'], r['kind'])]
        if r['kind'] != 'wb-round':
            x['tries'] += 1; x['inferred'] += r['inferred']
            if r['kept'] is not None:
                x['judged'] += 1; x['kept'] += r['kept']
        x['runs'] += 1; x['scopeFaults'] += r['scopeFault']
        if r['finished'] is not None:
            x['exits'] += 1; x['finished'] += r['finished']
        if r['tokens'] is not None:
            x['tokens'] += r['tokens']; x['tokenRuns'] += 1
    out = []
    for (model, kind), x in sorted(c.items()):
        judged, kept = x['judged'], x['kept']
        out.append({'model': model, 'kind': kind, 'tries': x['tries'], 'judged': judged, 'kept': kept,
                    'keepRate': round(kept / judged, 3) if judged else None,
                    'triesPerKeep': round(judged / kept, 2) if kept else None,
                    'bridgeRuns': x['runs'], 'finishedRate': round(x['finished'] / x['exits'], 3) if x['exits'] else None,
                    'scopeFaultRate': round(x['scopeFaults'] / x['runs'], 3) if x['runs'] else None,
                    'tokens': x['tokens'] if x['tokenRuns'] else None,
                    'tokensPerKeep': round(x['tokens'] / kept) if x['tokenRuns'] and kept else None,
                    'inferredShare': round(x['inferred'] / x['tries'], 3) if x['tries'] else None,
                    'thin': judged < 5})
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', default=str(LIVE / 'artifacts' / 'orch' / 'model-bench.json'))
    out = Path(ap.parse_args().out)
    t0 = time.time()
    tries, bridge = collect()
    report = {'generatedUtc': time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()), 'layer': 'passive',
              'seconds': round(time.time() - t0, 1), 'wbRounds': sum(t['source'] == 'wb-round' for t in tries),
              'bridgeRuns': len(bridge), 'cells': cells(tries, bridge)}
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(report, indent=1), encoding='utf-8')
    with open(out.with_suffix('.tries.ndjson'), 'w', encoding='utf-8') as f:
        for row in tries + bridge:
            f.write(json.dumps(row) + '\n')
    for x in report['cells']:
        print(f"{x['model']:22} {x['kind']:13} tries={x['tries']:5} kept={x['kept']:4}/{x['judged']:<5} "
              f"keep={x['keepRate']} tpk={x['triesPerKeep']} fin={x['finishedRate']} scope={x['scopeFaultRate']} "
              f"tok/keep={x['tokensPerKeep']} inferred={x['inferredShare']}")


if __name__ == '__main__':
    main()
