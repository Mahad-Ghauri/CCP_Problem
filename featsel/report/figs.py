import json
m=json.load(open('model.json'))
F='font-family="Times New Roman, serif"'
def box(x,y,w,h,t,fill='#eef3fb',stroke='#2a4d8f',fs=13):
    lines=t.split('|'); s=f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="6" fill="{fill}" stroke="{stroke}" stroke-width="1.5"/>'
    y0=y+h/2-(len(lines)-1)*fs*0.6
    for i,l in enumerate(lines): s+=f'<text x="{x+w/2}" y="{y0+i*fs*1.2+fs*0.35}" text-anchor="middle" font-size="{fs}" {F}>{l}</text>'
    return s
def arrow(x1,y1,x2,y2,lab='',dy=-6):
    s=f'<line x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" stroke="#333" stroke-width="1.4" marker-end="url(#a)"/>'
    if lab: s+=f'<text x="{(x1+x2)/2}" y="{(y1+y2)/2+dy}" text-anchor="middle" font-size="11" {F}>{lab}</text>'
    return s
W,H=900,900
s=[f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}"><rect width="100%" height="100%" fill="white"/>',
'<defs><marker id="a" markerWidth="9" markerHeight="7" refX="9" refY="3.5" orient="auto"><polygon points="0 0,9 3.5,0 7" fill="#333"/></marker></defs>']
s.append(box(300,15,300,120,'MASTER (node 0)|GA loop: selection, crossover, mutation|Fitness cache (mask → correct count)|Task queue + heartbeat monitor|Checkpoint each generation',fill='#fdf3e6',stroke='#b5651d'))
s.append(box(640,40,220,60,'Checkpoint file|population, RNG state, cache','#f4f4f4','#777',12))
s.append(arrow(600,70,640,70))
xs=[40,330,620]
for i,x in enumerate(xs):
    s.append(box(x,225,240,190,'',fill='#eef3fb'))
    s.append(f'<text x="{x+120}" y="246" text-anchor="middle" font-size="14" font-weight="bold" {F}>Worker node {i+1}</text>')
    s.append(box(x+15,258,210,34,'Receiver / heartbeat thread','#ffffff','#2a4d8f',12))
    s.append(box(x+15,300,210,34,'Local queue of masks','#ffffff','#2a4d8f',12))
    for j in range(6): s.append(box(x+15+j*35,343,30,30,f'T{j}','#dfe9f7','#2a4d8f',11))
    s.append(f'<text x="{x+120}" y="392" text-anchor="middle" font-size="11" {F}>OpenMP threads, schedule(dynamic,1)</text>')
    s.append(f'<text x="{x+120}" y="407" text-anchor="middle" font-size="11" {F}>train/val built locally from (rows, seed)</text>')
    cx=x+120
    s.append(arrow(420+i*30,135,cx-25,225,'batch of masks' if i==0 else ''))
    s.append(arrow(cx+25,225,480+i*30,135,'(mask, correct)' if i==2 else '',-6))
s.append(f'<text x="{W/2}" y="450" text-anchor="middle" font-size="12" {F}>TCP sockets over LAN. Per generation: master → each node one batch (8 B per mask); node → master results (12 B per mask) + heartbeat every 0.5 s.</text>')
s.append('</svg>'); open('report/arch.svg','w').write(''.join(s))
# speedup chart
W,H=620,620; L,B,R,T=60,330,590,20; P=12
X=lambda p:L+(R-L)*p/P; Y=lambda v:B-(B-T)*v/P
s=[f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}"><rect width="100%" height="100%" fill="white"/>']
for v in range(0,13,2):
    s.append(f'<line x1="{L}" y1="{Y(v)}" x2="{R}" y2="{Y(v)}" stroke="#e5e5e5"/><text x="{L-8}" y="{Y(v)+4}" text-anchor="end" font-size="12" {F}>{v}</text>')
    s.append(f'<text x="{X(v)}" y="{B+18}" text-anchor="middle" font-size="12" {F}>{v}</text>')
s.append(f'<line x1="{L}" y1="{B}" x2="{R}" y2="{B}" stroke="#333"/><line x1="{L}" y1="{B}" x2="{L}" y2="{T}" stroke="#333"/>')
s.append(f'<line x1="{X(0)}" y1="{Y(0)}" x2="{X(12)}" y2="{Y(12)}" stroke="#999" stroke-dasharray="5,4"/>')
pts=[(int(p),v) for p,v in m['omp_speedup'].items()]
s.append('<polyline fill="none" stroke="#2a4d8f" stroke-width="2.2" points="'+' '.join(f'{X(p)},{Y(v)}' for p,v in pts)+'"/>')
for p,v in pts: s.append(f'<circle cx="{X(p)}" cy="{Y(v)}" r="4" fill="#2a4d8f"/><text x="{X(p)+6}" y="{Y(v)+16}" font-size="11" {F}>{v}</text>')
s.append(f'<line x1="{X(6)}" y1="{T}" x2="{X(6)}" y2="{B}" stroke="#b5651d" stroke-dasharray="3,3"/><text x="{X(6)+4}" y="{T+120}" font-size="11" fill="#b5651d" {F}>6 physical cores</text>')
s.append(f'<text x="{(L+R)/2}" y="{B+40}" text-anchor="middle" font-size="13" {F}>OpenMP threads (one node, i9-8950HK)</text>')
s.append(f'<text x="18" y="{(B+T)/2}" text-anchor="middle" font-size="13" transform="rotate(-90 18 {(B+T)/2})" {F}>Speedup of GA run</text>')
s.append(f'<text x="{X(7.5)}" y="{Y(10.5)}" font-size="12" fill="#666" {F}>ideal (linear)</text><text x="{X(9)}" y="{Y(5.4)}" font-size="12" fill="#2a4d8f" {F}>measured (median of 3)</text>')
s.append('</svg>'); open('report/speedup.svg','w').write(''.join(s))
