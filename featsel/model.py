# model.py - (C# version) Amdahl / Gustafson / communication-cost model from the measured CSV files (stdlib only).
import csv, json, statistics as st, re, math
R='cs_results/'   # measurements from the C# prototype (FeatSel)
cost = [(int(r['k']), float(r['eval_ms_median'])) for r in csv.DictReader(open(R+'cost_k.csv'))]
n=len(cost); mx=sum(k for k,_ in cost)/n; my=sum(t for _,t in cost)/n
b=sum((k-mx)*(t-my) for k,t in cost)/sum((k-mx)**2 for k,_ in cost); a=my-b*mx
prof=dict(re.findall(r'(\w+)=([\d.]+)', [l for l in open(R+'ga_seed1.err') if l.startswith('PROFILE')][0]))
T1=float(prof['total_ms']); Tev=float(prof['eval_ms']); evals=int(prof['evals'])
load_ms=float(re.search(r'scale = ([\d.]+)', open(R+'ga_seed1.err').read()).group(1))
serial=load_ms+(T1-Tev); f=serial/(T1+load_ms)
gens=[int(r['new_evals']) for r in csv.DictReader(l for l in open(R+'ga_seed1.out') if l[:1].isdigit() or l.startswith('gen'))]
tbar=Tev/evals; tmax=a+b*40
rows=list(csv.DictReader(open(R+'timing_threads.csv')))
med={p: st.median(float(r['total_ms']) for r in rows if int(r['threads'])==p) for p in sorted({int(r['threads']) for r in rows})}
S={p: med[1]/med[p] for p in med}
kf={p:(1/S[p]-1/p)/(1-1/p) for p in S if p>1}
alpha,beta=0.5,1/(100e6/8)*1e3   # assumed LAN: 0.5 ms latency, 100 Mbit/s (ms per byte); measured in Part 3
def t_gen(n_new,P,nodes):
    # makespan with dynamic scheduling <= W/P + t_max ; comm: one batch out + back per node per generation
    W=n_new*tbar
    comm=nodes*2*alpha + n_new*(8+4)*beta if nodes>1 else 0
    return W/P + (min(tmax,W/P) if n_new>P else 0) + comm
def pred(P,nodes,node_eff):
    Peff=P*node_eff
    return (serial + sum(t_gen(g,Peff,nodes) for g in gens))
node_eff=S[6]/6
out={'eval_cost_ms':{'a':round(a,3),'b_per_feature':round(b,3)},'T1_ms':T1,'eval_ms':Tev,'serial_ms':round(serial,1),
     'serial_fraction_f':f,'mean_eval_ms':round(tbar,2),'evals':evals,
     'thread_median_ms':med,'thread_speedup':{p:round(s,2) for p,s in S.items()},'karp_flatt':{p:round(e,3) for p,e in kf.items()},
     'amdahl_limit_1_over_f':round(1/f),'amdahl':{P:round(1/(f+(1-f)/P),2) for P in (6,12,18)},
     'gustafson':{P:round(P-f*(P-1),2) for P in (6,12,18)},'node_efficiency_measured':round(node_eff,3),
     'assumed':{'alpha_ms':alpha,'bandwidth_Mbit':100},
     'pred_speedup':{f'{nd}x6':round(T1/pred(6*nd,nd,node_eff),2) for nd in (1,2,3)},
     'comm_ms_per_gen_3nodes':round(3*2*alpha+70*12*beta,3),'compute_ms_per_gen_seq_mean':round(st.mean(gens)*tbar,1)}
json.dump(out,open(R+'model.json','w'),indent=1); print(json.dumps(out,indent=1))
