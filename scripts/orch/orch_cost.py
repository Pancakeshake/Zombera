#!/usr/bin/env python3
"""orch cost - the same token counts for a period, Claude transcripts and DeepSeek runs.
Counts only: never message text, command text, paths from transcripts or chat titles."""
import argparse, collections, glob, json, math, os, re, sys
from datetime import datetime

SKIP = ('update_plan', 'wrap_up', 'mark_chapter')
GITW = re.compile(r'(^|[ ;&|(])git( -c \S+| -C \S+)* (add|commit|apply|checkout|stash|restore|rm|mv|clone|init|merge|reset|worktree)')
GIT = re.compile(r'(^|[ ;&|(])git ')
WRITE = re.compile(r'cat >|> ?"?[\w/$~.:\\-]+\.(md|txt|json|py|ps1|yml|cs)|set-content|out-file|add-content|copy-item|move-item|remove-item|new-item|(^|[ ;&|])(cp|mv|rm|mkdir|tee) ')
READ = re.compile(r'(^|[ ;&|(])(cat|head|tail|sed -n|grep|rg|ls|find|wc|stat|du|jq|md5sum|sha256sum|get-content|select-string|get-childitem|test-path|get-item|get-filehash|gc|dir|type|awk|cut|sort|diff|cmp) ')
LOOK = ('look at files', 'git look', 'python inline', 'Read', 'Grep', 'Glob', 'list_events', 'get_session', 'list_sessions')
SIG_READ = re.compile(r'(^|[ ;&|(])(cat|head|tail|sed -n|grep|rg|ls|find|wc|get-content|select-string|get-childitem|gc|dir|type|awk) ')
EXT = re.compile(r'\.([a-z0-9]{1,8})(?=["\'\s:;|)\]]|$)')
KNOWN = ('cs', 'py', 'ps1', 'md', 'json', 'jsonl', 'ndjson', 'txt', 'log', 'yml', 'yaml', 'diff', 'blend', 'fbx', 'png', 'unity', 'prefab', 'asset', 'meta', 'js', 'html', 'sh', 'csproj', 'toml')
SIG = re.compile(r'sigmap(\.cmd|\.ps1)? +(ask|--query)')
TOOLNAME = re.compile(r'^[A-Za-z][A-Za-z0-9_]{0,39}$')

def P(u):
    return (u.get('input_tokens') or 0) + (u.get('cache_creation_input_tokens') or 0) + (u.get('cache_read_input_tokens') or 0)

def cls(c):
    c = c.lower()
    if 'invoke-deepseek' in c: return 'launch deepseek'
    if 'invoke-codex' in c: return 'launch codex'
    if 'run-unityjob' in c or 'unity command' in c or 'orch unity' in c or '-unityargs' in c or 'unity.exe' in c: return 'unity'
    if 'blender' in c: return 'blender'
    if 'orch.ps1' in c: return 'orch'
    if 'dotnet ' in c or 'pester' in c or re.search(r'test-\w+\.ps1', c): return 'run tests'
    if GITW.search(c): return 'git write'
    if GIT.search(c): return 'git look'
    if 'until ' in c or 'sleep' in c or 'wait-' in c: return 'wait'
    if re.search(r'python[\w.]* (-c|- ?<<|-$|- )', c) or "python - <<" in c: return 'python inline'
    if 'python' in c: return 'python script'
    if WRITE.search(c): return 'write or copy files'
    if READ.search(c): return 'look at files'
    return 'other'

def pct(values, q):
    """Nearest-rank percentile; the same rule for Claude P and DeepSeek peaks."""
    if not values: return 0
    ordered = sorted(values)
    return ordered[max(0, min(len(ordered) - 1, int(math.ceil(q / 100.0 * len(ordered))) - 1))]

def in_range(day, since, until):
    return bool(day) and day >= since and (not until or day <= until)

def load_json(path):
    try:
        with open(path, encoding='utf-8-sig') as f: return json.load(f)
    except (OSError, ValueError):
        return None

def claude_half(transcripts, since, until):
    if not transcripts or not os.path.isdir(transcripts): return None
    chats = []; sig_calls = cs_lookups = total_compactions = 0
    for path in sorted(glob.glob(os.path.join(transcripts, '*.jsonl'))):
        chat = {'name': os.path.basename(path), 'reqs': collections.OrderedDict(), 'compactions': 0}
        turn = 0; sig_seen = set()
        try: fh = open(path, encoding='utf-8', errors='replace')
        except OSError: continue
        with fh:
            for raw in fh:
                try: o = json.loads(raw)
                except ValueError: continue
                if not isinstance(o, dict) or o.get('isSidechain'): continue
                ts = str(o.get('timestamp') or ''); day = ts[:10]
                if day and not in_range(day, since, until): continue
                if '"subtype":"compact_boundary"' in raw: chat['compactions'] += 1; total_compactions += 1
                ty = o.get('type'); msg = o.get('message') if isinstance(o.get('message'), dict) else {}
                content = msg.get('content'); blocks = content if isinstance(content, list) else []
                if ty == 'user' and ('turnOrigin' in o or 'promptSource' in o): turn += 1
                if ty != 'assistant': continue
                # Rule 7 reads every assistant tool block in the file, not only counted requests.
                for b in blocks:
                    if not (isinstance(b, dict) and b.get('type') == 'tool_use'): continue
                    bid = b.get('id')
                    if bid is not None:
                        if bid in sig_seen: continue
                        sig_seen.add(bid)
                    n = str(b.get('name') or ''); inp = b.get('input') if isinstance(b.get('input'), dict) else {}; s = None
                    if n in ('Bash', 'PowerShell'):
                        c = str(inp.get('command') or '').lower()
                        if 'sigmap' in c and SIG.search(c): sig_calls += 1
                        if SIG_READ.search(c) and 'invoke-deepseek' not in c and 'invoke-codex' not in c: s = c
                    elif n == 'Read': s = str(inp.get('file_path') or '').lower()
                    elif n in ('Grep', 'Glob'):
                        s = (str(inp.get('path') or '') + ' ' + str(inp.get('glob') or '') + ' ' +
                             str(inp.get('pattern') or '') + (' .cs' if inp.get('type') == 'cs' else '')).lower()
                    if s is not None and 'cs' in set(e for e in EXT.findall(s) if e in KNOWN): cs_lookups += 1
                u = msg.get('usage')
                if not isinstance(u, dict): continue
                rid = o.get('requestId') or o.get('uuid') or ('line-%d' % len(chat['reqs']))
                req = chat['reqs'].get(rid)
                if req is None: req = chat['reqs'][rid] = {'first': ts, 'last': ts, 'turn': turn, 'usage': u, 'calls': {}}
                req['last'] = ts; req['usage'] = u
                for b in blocks:
                    if not (isinstance(b, dict) and b.get('type') == 'tool_use'): continue
                    bid = b.get('id') or ('block-%d' % len(req['calls']))
                    inp = b.get('input') if isinstance(b.get('input'), dict) else {}
                    req['calls'][bid] = (str(b.get('name') or '').split('__')[-1], str(inp.get('command') or ''))
        reqs = []
        for req in chat['reqs'].values():
            u = req['usage']; p = P(u)
            if p == 0: continue
            cc = u.get('cache_creation') if isinstance(u.get('cache_creation'), dict) else {}
            h1 = cc.get('ephemeral_1h_input_tokens') or 0; m5 = cc.get('ephemeral_5m_input_tokens') or 0
            if not h1 and not m5: m5 = u.get('cache_creation_input_tokens') or 0
            req.update(p=p, cache1h=h1, cache5m=m5, cache_write=h1 + m5, fresh=u.get('input_tokens') or 0,
                       cache_read=u.get('cache_read_input_tokens') or 0, output=u.get('output_tokens') or 0)
            reqs.append(req)
        if reqs: chat['reqs'] = reqs; chats.append(chat)

    all_reqs = [r for c in chats for r in c['reqs']]
    total_p = sum(r['p'] for r in all_reqs)
    rewrites = collections.OrderedDict((k, {'requests': 0, 'tokens': 0}) for k in
                                       ('after compaction', 'idle gap >= 60m', 'idle gap 5-60m', 'other'))
    for chat in chats:
        prev = None
        for r in chat['reqs']:
            group = 'other'
            if prev is not None:
                if prev['p'] - r['p'] > 50000: group = 'after compaction'
                else:
                    try:
                        gap = (datetime.fromisoformat(r['first'].replace('Z', '+00:00')) -
                               datetime.fromisoformat(prev['first'].replace('Z', '+00:00'))).total_seconds()
                    except ValueError: gap = 0
                    if gap >= 3600: group = 'idle gap >= 60m'
                    elif gap >= 300: group = 'idle gap 5-60m'
            if r['cache_write'] >= r['p'] / 2.0:
                rewrites[group]['requests'] += 1; rewrites[group]['tokens'] += r['cache_write']
            prev = r

    tool_counts = collections.Counter()
    for r in all_reqs:
        for name, _ in r['calls'].values(): tool_counts[name] += 1
    tool_total = sum(tool_counts.values())
    top_tools = [{'name': n, 'calls': c, 'share': round(100.0 * c / tool_total, 1)}
                 for n, c in tool_counts.most_common(8)] if tool_total else []

    lookup_reqs = 0; runs = collections.Counter(); run_p = collections.Counter()
    for chat in chats:
        run = runp = 0; last_turn = None
        for r in chat['reqs']:
            calls = dict((bid, v) for bid, v in r['calls'].items() if v[0] not in SKIP); k = None
            if len(calls) == 1:
                n, cmd = next(iter(calls.values())); k = cls(cmd) if n in ('Bash', 'PowerShell') else n
            if k in LOOK: lookup_reqs += 1
            if r['turn'] != last_turn:
                if run: runs[min(run, 6)] += run; run_p[min(run, 6)] += runp
                run = runp = 0; last_turn = r['turn']
            if k in LOOK: run += 1; runp += r['p']
            else:
                if run: runs[min(run, 6)] += run; run_p[min(run, 6)] += runp
                run = runp = 0
        if run: runs[min(run, 6)] += run; run_p[min(run, 6)] += runp
    lookups_in_runs = sum(v for k, v in runs.items() if k >= 2)
    run_tokens_share = 100.0 * sum(v for k, v in run_p.items() if k >= 2) / total_p if total_p else 0.0

    ge = [r for r in all_reqs if r['p'] >= 150000]
    top_chats = []
    for chat in sorted(chats, key=lambda c: -sum(r['p'] for r in c['reqs']))[:5]:
        p = sum(r['p'] for r in chat['reqs'])
        top_chats.append({'chat': chat['name'][:8], 'requests': len(chat['reqs']),
                          'prompt_tokens': p, 'mean_p': round(p / float(len(chat['reqs'])), 1)})
    return {
        'found': True, 'chats': len(chats), 'requests': len(all_reqs), 'prompt_tokens': total_p,
        'mean_p': round(total_p / float(len(all_reqs)), 1) if all_reqs else 0.0,
        'p50_p': pct([r['p'] for r in all_reqs], 50), 'p90_p': pct([r['p'] for r in all_reqs], 90),
        'fresh_input': sum(r['fresh'] for r in all_reqs), 'cache_write_1h': sum(r['cache1h'] for r in all_reqs),
        'cache_write_5m': sum(r['cache5m'] for r in all_reqs), 'cache_read': sum(r['cache_read'] for r in all_reqs),
        'output': sum(r['output'] for r in all_reqs),
        'cache_read_share': round(100.0 * sum(r['cache_read'] for r in all_reqs) / total_p, 1) if total_p else 0.0,
        'requests_ge_150k': len(ge),
        'requests_ge_150k_share': round(100.0 * len(ge) / len(all_reqs), 1) if all_reqs else 0.0,
        'prompt_tokens_ge_150k_share': round(100.0 * sum(r['p'] for r in ge) / total_p, 1) if total_p else 0.0,
        'compactions': total_compactions, 'rewrites': rewrites,
        'tool_calls': tool_total,
        'tool_calls_per_request': round(tool_total / float(len(all_reqs)), 2) if all_reqs else 0.0,
        'top_tools': top_tools,
        'lookups': {'requests': lookup_reqs, 'in_runs': lookups_in_runs, 'run_tokens_share': round(run_tokens_share, 1)},
        'sigmap': {'ask_calls': sig_calls, 'cs_lookups': cs_lookups}, 'top_chats': top_chats,
    }

def deepseek_half(index_path, since, until):
    data = load_json(index_path) if index_path and os.path.isfile(index_path) else None
    if not isinstance(data, dict) or not isinstance(data.get('runs'), list): return None
    runs = [r for r in data['runs'] if isinstance(r, dict) and r.get('provider') == 'deepseek'
            and in_range(str(r.get('start') or '')[:10], since, until)]
    missing = read_runs = prompt_calls = prompt_tokens = cache_read = output = 0
    tools = collections.Counter(); peaks = []
    for run in runs:
        events = os.path.join(str(run.get('path') or ''), 'events.ndjson')
        if not run.get('path') or not os.path.isfile(events):
            missing += 1; continue
        read_runs += 1; peak = 0
        try: fh = open(events, encoding='utf-8-sig', errors='replace')
        except OSError:
            missing += 1; read_runs -= 1; continue
        with fh:
            for raw in fh:
                try: o = json.loads(raw)
                except ValueError: continue
                if not isinstance(o, dict): continue
                if o.get('type') == 'tool_call':
                    name = str(o.get('tool') or '?')
                    tools[name if TOOLNAME.match(name) else 'other'] += 1
                elif o.get('type') == 'status' and isinstance(o.get('usage'), dict):
                    u = o['usage']
                    p = (u.get('inputTokens') or 0) + (u.get('cacheReadTokens') or 0) + (u.get('cacheWriteTokens') or 0)
                    if p == 0: continue
                    prompt_calls += 1; prompt_tokens += p
                    cache_read += u.get('cacheReadTokens') or 0; output += u.get('outputTokens') or 0
                    peak = max(peak, p)
        if peak: peaks.append(peak)
    tool_calls = sum(tools.values())
    return {
        'found': True, 'runs': len(runs), 'missing': missing, 'read_runs': read_runs, 'tool_calls': tool_calls,
        'mean_tool_calls_per_run': round(tool_calls / float(read_runs), 2) if read_runs else 0.0,
        'prompt_calls': prompt_calls, 'prompt_tokens': prompt_tokens,
        'cache_read_share': round(100.0 * cache_read / prompt_tokens, 1) if prompt_tokens else 0.0,
        'output_tokens': output, 'peak_p50': pct(peaks, 50), 'peak_max': max(peaks) if peaks else 0,
        'tools': [{'name': n, 'calls': c, 'share': round(100.0 * c / tool_calls, 1) if tool_calls else 0.0}
                  for n, c in tools.most_common()],
    }

def text_report(result):
    A = result['claude']; D = result['deepseek']
    L = ['orch cost %s .. %s' % (result['since'], result['until'] or 'now')]
    if A is None: L.append('claude transcripts: not found')
    else:
        L += ['claude: %d chats, %d requests, %d prompt tokens; mean %.1f, p50 %d, p90 %d' %
              (A['chats'], A['requests'], A['prompt_tokens'], A['mean_p'], A['p50_p'], A['p90_p']),
              '  tokens: fresh input %d, cache write 1h %d, cache write 5m %d, cache read %d, output %d; cache read %.1f%% of P' %
              (A['fresh_input'], A['cache_write_1h'], A['cache_write_5m'], A['cache_read'], A['output'], A['cache_read_share']),
              '  requests >= 150000: %d (%.1f%%), %.1f%% of prompt tokens; compactions %d' %
              (A['requests_ge_150k'], A['requests_ge_150k_share'], A['prompt_tokens_ge_150k_share'], A['compactions']),
              '  whole-context rewrites (cache write >= half of P):']
        for name, row in A['rewrites'].items():
            L.append('    %-18s %d requests, %d tokens written' % (name + ':', row['requests'], row['tokens']))
        top = ', '.join('%s %d (%.1f%%)' % (t['name'], t['calls'], t['share']) for t in A['top_tools']) or 'none'
        L.append('  tool calls %d (%.2f per request); top 8: %s' % (A['tool_calls'], A['tool_calls_per_request'], top))
        lk = A['lookups']
        L.append('  single look-ups: %d requests; %d in runs of 2+; %.1f%% of prompt tokens in those runs' %
                 (lk['requests'], lk['in_runs'], lk['run_tokens_share']))
        L.append('  sigmap: %d ask/--query shell calls; %d look-up calls naming a .cs file' %
                 (A['sigmap']['ask_calls'], A['sigmap']['cs_lookups']))
        L.append('  top chats:')
        for c in A['top_chats']:
            L.append('    %s  %d requests  %d prompt tokens  mean %.1f' % (c['chat'], c['requests'], c['prompt_tokens'], c['mean_p']))
    if D is None: L.append('deepseek runs index: not found')
    else:
        L += ['deepseek: %d runs (%d missing), %d tool calls; %.2f per readable run' %
              (D['runs'], D['missing'], D['tool_calls'], D['mean_tool_calls_per_run']),
              '  prompt calls %d, prompt tokens %d, cache read %.1f%%, output %d' %
              (D['prompt_calls'], D['prompt_tokens'], D['cache_read_share'], D['output_tokens']),
              '  peak P p50 %d, max %d' % (D['peak_p50'], D['peak_max']),
              '  tools: ' + (', '.join('%s %d (%.1f%%)' % (t['name'], t['calls'], t['share']) for t in D['tools'][:8]) or 'none')]
    L.append('counts of tokens sent, not plan quota')
    return '\n'.join(L)

def main(argv=None):
    ap = argparse.ArgumentParser(add_help=True)
    ap.add_argument('--transcripts', default=''); ap.add_argument('--runs-index', default='')
    ap.add_argument('--since', required=True); ap.add_argument('--until', default='')
    ap.add_argument('--out', required=True)
    args = ap.parse_args(argv)
    result = {'since': args.since, 'until': args.until,
              'claude': claude_half(args.transcripts, args.since, args.until),
              'deepseek': deepseek_half(args.runs_index, args.since, args.until)}
    out_dir = os.path.dirname(os.path.abspath(args.out))
    if out_dir: os.makedirs(out_dir, exist_ok=True)
    with open(args.out, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(result, f, ensure_ascii=False, indent=2); f.write('\n')
    sys.stdout.write(text_report(result) + '\n')
    return 0

if __name__ == '__main__':
    sys.exit(main())
