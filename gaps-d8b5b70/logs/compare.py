import json, sys
b = json.load(open(sys.argv[1])); a = json.load(open(sys.argv[2]))
ids = [c['id'] for c in a['combinations']]
bm = {c['id']: c for c in b['combinations']}; am = {c['id']: c for c in a['combinations']}
rows = []
for i in ids:
    rows.append({'id': i, 'before': bm[i]['problems'], 'after': am[i]['problems']})
out = {'before': {'frontendCommit': b.get('frontendCommit'), 'count': b['count'], 'unique': b['unique'], 'withProblems': b['withProblems']},
       'after': {'frontendCommit': a.get('frontendCommit'), 'count': a['count'], 'unique': a['unique'], 'withProblems': a['withProblems']},
       'referenceEqual': {k: b['reference'][k] == a['reference'][k] for k in ('dailyFinance', 'plan')},
       'combinations': rows}
json.dump(out, open(sys.argv[3], 'w'), ensure_ascii=False, indent=2)
lines = ['| Сочетание | Проблем до | До (кратко) | Проблем после |', '|---|---|---|---|']
for r in rows:
    short = '; '.join(p.replace('|', '/')[:70] for p in r['before']) or '—'
    lines.append(f"| {r['id']} | {len(r['before'])} | {short} | {len(r['after'])} |")
open(sys.argv[4], 'w').write('\n'.join(lines) + '\n')
by = {}
for r in rows:
    route = r['id'].split('__')[0]; size = r['id'].split('__')[2]
    k = (route, size); by.setdefault(k, [0, 0]); by[k][0] += bool(r['before']); by[k][1] += bool(r['after'])
for k, v in sorted(by.items()): print(k, 'before', v[0], '/8  after', v[1], '/8')
print(out['referenceEqual'], b['reference']['dailyFinance'], a['reference']['dailyFinance'])
