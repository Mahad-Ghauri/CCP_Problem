#!/usr/bin/env python3
"""Turns the raw CSV files in results/ into results/summary.md (medians, speedup, efficiency, Karp-Flatt, predictions)."""
import csv, json, os, statistics as st
from collections import defaultdict
os.chdir(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
def load(p): return list(csv.DictReader(open(p))) if os.path.exists(p) else []
def med(rows, f='total_ms'): return st.median(float(r[f]) for r in rows)
def group(rows, *ks):
    g = defaultdict(list)
    for r in rows: g[tuple(r[k] for k in ks)].append(r)
    return g
def kf(s, p): return f'{(1/s-1/p)/(1-1/p):.3f}' if p > 1 else '-'
out = []
def table(title, head, rows, note=''):
    out.append(f'\n## {title}\n')
    out.append('| ' + ' | '.join(head) + ' |'); out.append('|' + '---|' * len(head))
    for r in rows: out.append('| ' + ' | '.join(str(x) for x in r) + ' |')
    if note: out.append('\n' + note)
def spread(rows): v = [float(r['total_ms']) for r in rows]; return f'{min(v)/1000:.1f} to {max(v)/1000:.1f}'

p2 = load('results/part2.csv')
if p2:
    for kern in ('scalar', 'simd'):
        g = group([r for r in p2 if r['tag'] == 'threads' and r['kernel'] == kern], 'cores'); t1 = med(g[('1',)])
        table(f'Threads on one computer, {kern} kernel (6 physical cores)', ['threads', 'runs', 'median s', 'range s', 'speedup', 'efficiency', 'Karp-Flatt', 'idle %', 'core compute s'],
              [[p, len(v), f'{med(v)/1000:.2f}', spread(v), f'{t1/med(v):.2f}', f'{t1/med(v)/int(p)*100:.0f}%', kf(t1/med(v), int(p)), f"{med(v,'idle_pct'):.1f}", f"{med(v,'compute_core_ms')/1000:.1f}"]
               for (p,), v in sorted(g.items(), key=lambda x: int(x[0][0]))])
    g = group([r for r in p2 if r['tag'] == 'sched'], 'sched')
    table('Schedules, 6 threads, scalar kernel', ['schedule', 'runs', 'median s', 'range s', 'idle % (barrier wait)'],
          [[k[0], len(v), f'{med(v)/1000:.2f}', spread(v), f"{med(v,'idle_pct'):.1f}"] for k, v in g.items()])
    g = group([r for r in p2 if r['tag'].startswith('size')] + [dict(r, tag='size5000') for r in p2 if r['tag'] == 'threads' and r['kernel'] == 'simd'], 'tag', 'cores')
    rows = []
    for n in (2500, 5000, 10000):
        a, b = g.get((f'size{n}', '1')), g.get((f'size{n}', '6'))
        if a and b: rows.append([n, f'{med(a)/1000:.2f}', f'{med(b)/1000:.2f}', f'{med(a)/med(b):.2f}'])
    table('Input size, SIMD kernel', ['rows', '1 thread s', '6 threads s', 'speedup'], rows)

im = load('results/imbalance.csv')
if im:
    g = group(im, 'sched'); s0 = med(g[('static',)])
    table('Load imbalance before and after: 200 masks of 1 to 40 features in size order, 6 threads', ['schedule', 'runs', 'median s', 'idle %', 'time vs static'],
          [[k[0], len(v), f'{med(v)/1000:.2f}', f"{med(v,'idle_pct'):.1f}", f'{(med(v)/s0-1)*100:+.0f}%'] for k, v in g.items()])

base, p3 = load('results/part3_baseline.csv'), load('results/part3.csv')
if base and p3:
    b = {(r[0], r[1]): med(v) for r, v in group(base, 'tag', 'kernel').items()}
    for tag, kern, title in (('strong', 'scalar', 'GA, scalar kernel'), ('strong', 'simd', 'GA, SIMD kernel'), ('bulk', 'simd', 'classify all records of the big file')):
        g = group([r for r in p3 if r['tag'] == tag and r['kernel'] == kern], 'nodes'); t1 = b[(tag, kern)]
        rows = [[1, 1, len([r for r in base if r['tag'] == tag and r['kernel'] == kern]), f'{t1/1000:.2f}', '-', '1.00', '100%', '-', '-', '-', '-', '-']]
        for (n,), v in sorted(g.items()):
            P = int(v[0]['cores']); s = t1 / med(v); w = med(v, 'eval_wall_ms'); c = med(v, 'compute_core_ms') / P
            rows.append([n, P, len(v), f'{med(v)/1000:.2f}', spread(v), f'{s:.2f}', f'{s/P*100:.0f}%', kf(s, P), f'{c/1000:.2f}', f'{(w-c)/1000:.2f}', f"{med(v,'net_ms_per_task'):.2f}", f"{(med(v,'tx_bytes')+med(v,'rx_bytes'))/1024:.0f}"])
        table(f'Strong scaling: {title}', ['nodes', 'cores', 'runs', 'median s', 'range s', 'speedup', 'efficiency', 'Karp-Flatt', 'compute s (per core)', 'communication + waiting s', 'network ms per task', 'KB on network'], rows)
    g = group([r for r in p3 if r['tag'] == 'weak'], 'nodes'); t1 = med(g[('1',)])
    table('Weak scaling: big file, records grow with the nodes', ['nodes', 'records', 'median s', 'efficiency vs 1 node'],
          [[n, v[0]['work'].split('-')[1], f'{med(v)/1000:.2f}', f'{t1/med(v)*100:.0f}%'] for (n,), v in sorted(g.items())])
    g = group([r for r in p3 if r['tag'] == 'weakga'], 'nodes'); one = g[('1',)]; rate = int(one[0]['evals']) / med(one)
    table('Weak scaling: GA, 100 masks per node per generation', ['nodes', 'masks scored', 'median s', 'masks per s', 'efficiency (masks per s per node)'],
          [[n, v[0]['evals'], f'{med(v)/1000:.2f}', f"{int(v[0]['evals'])/med(v)*1000:.0f}", f"{int(v[0]['evals'])/med(v)/int(n)/rate*100:.0f}%"] for (n,), v in sorted(g.items())],
          'The number of new masks does not grow exactly with the population (repeats come from the cache), so efficiency uses masks per second.')
    r = p3; out.append(f"\nMeasured network: round trip {med(r,'rtt_ms'):.2f} ms, {med(r,'mbps'):.0f} Mbit/s (Part 1 assumed 0.5 ms latency and 100 Mbit/s).")

    # Part 1 model with the measured values of this hardware put in
    trace = [l.split(',') for l in open('results/ref_ga100.txt') if l[:1].isdigit()]
    gens = [int(t[4]) for t in trace]; T1 = b[('strong', 'scalar')]; tbar = T1 / sum(gens); tmax = tbar * 40 / 20
    alpha, beta = med(r, 'rtt_ms') / 2, 8 / (med(r, 'mbps') * 1000)
    eff = T1 / med(group([x for x in p3 if x['tag'] == 'strong' and x['kernel'] == 'scalar'], 'nodes')[('1',)]) / 2
    def pred(n): P = 2 * n * eff; return sum(g * tbar / P + (min(tmax, g * tbar / P) if g > P else 0) + n * 2 * alpha + g * 12 * beta for g in gens)
    f = json.load(open('cs_results/model.json'))['serial_fraction_f']; rows = []
    for n in (1, 2, 3):
        v = [x for x in p3 if x['tag'] == 'strong' and x['kernel'] == 'scalar' and x['nodes'] == str(n)]; P = 2 * n
        rows.append([n, P, f'{1/(f+(1-f)/P):.2f}', f'{P-f*(P-1):.2f}', f'{T1/pred(n):.2f}', f'{T1/med(v):.2f}'])
    table('Prediction against measurement (scalar kernel)', ['nodes', 'cores', 'Amdahl', 'Gustafson', 'Part 1 model', 'measured speedup'], rows,
          f'The Part 1 model is evaluated for this hardware: 2 cores per node, measured per-node efficiency {eff:.2f}, measured latency and bandwidth.')

ft = load('results/faults.csv')
if ft:
    g = group(ft, 'scenario'); t0 = med(g[('none',)])
    name = {'none': 'no failure', 'kill': 'kill -9 one worker at generation 25', 'freeze': 'freeze one worker at generation 25', 'kill2': 'kill one at 25 and another at 40', 'master': 'kill -9 the master at 25, restart'}
    table('Fault tolerance: 3 nodes, 300 masks per generation', ['scenario', 'runs', 'median s', 'overhead', 'detection ms (median)', 'tasks requeued (median)', 'same output as fault-free run'],
          [[name[k[0]], len(v), f'{med(v)/1000:.2f}', f'{(med(v)/t0-1)*100:+.0f}%', f"{med(v,'detect_ms'):.0f}" if k[0] in ('kill', 'freeze', 'kill2') else '-', f"{med(v,'requeued'):.0f}", f"{sum(r['same_output']=='yes' for r in v)}/{len(v)}"] for k, v in g.items()])
open('results/summary.md', 'w').write('# Measured results\n\nMade by scripts/analyze.py from the CSV files in this folder. Times are medians.\n' + '\n'.join(out) + '\n')
print('\n'.join(out))
