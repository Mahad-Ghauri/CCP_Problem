# diagrams.py - black-and-white figures for the Part 1 report (pure SVG, stdlib only).
# Run from the featsel folder: python3 report/diagrams.py  -> report/fig*.svg
import json, os
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)))
FONT = 'font-family="Times New Roman, Times, serif"'

class SVG:
    def __init__(s, w, h):
        s.w, s.h, s.p = w, h, []
    def add(s, x): s.p.append(x)
    def text(s, x, y, t, size=14, anchor="middle", bold=False, italic=False):
        st = (' font-weight="bold"' if bold else '') + (' font-style="italic"' if italic else '')
        t = t.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
        s.add(f'<text x="{x}" y="{y}" text-anchor="{anchor}" font-size="{size}"{st} {FONT}>{t}</text>')
    def box(s, x, y, w, h, lines, size=14, bold_first=True, dash=False, thick=1.6, fill="white", rx=4):
        d = ' stroke-dasharray="6,4"' if dash else ''
        s.add(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{rx}" fill="{fill}" stroke="black" stroke-width="{thick}"{d}/>')
        if isinstance(lines, str): lines = [lines]
        lh = size * 1.25
        y0 = y + h / 2 - (len(lines) - 1) * lh / 2 + size * 0.35
        for i, l in enumerate(lines):
            s.text(x + w / 2, y0 + i * lh, l, size, bold=(bold_first and i == 0))
    def diamond(s, cx, cy, w, h, lines, size=13):
        s.add(f'<polygon points="{cx},{cy-h/2} {cx+w/2},{cy} {cx},{cy+h/2} {cx-w/2},{cy}" fill="white" stroke="black" stroke-width="1.6"/>')
        lh = size * 1.2; y0 = cy - (len(lines) - 1) * lh / 2 + size * 0.35
        for i, l in enumerate(lines): s.text(cx, y0 + i * lh, l, size)
    def arrow(s, pts, label=None, lx=None, ly=None, dash=False, size=12, anchor="middle", both=False):
        d = ' stroke-dasharray="7,4"' if dash else ''
        ms = ' marker-start="url(#hs)"' if both else ''
        s.add(f'<polyline points="{" ".join(f"{x},{y}" for x, y in pts)}" fill="none" stroke="black" stroke-width="1.6"{d} marker-end="url(#h)"{ms}/>')
        if label:
            for i, l in enumerate(label if isinstance(label, list) else [label]):
                tw = len(l) * size * 0.48
                bx = lx - tw / 2 if anchor == "middle" else (lx if anchor == "start" else lx - tw)
                s.add(f'<rect x="{bx-3}" y="{ly+i*size*1.2-size+1}" width="{tw+6}" height="{size*1.2}" fill="white"/>')
                s.text(lx, ly + i * size * 1.2, l, size, anchor=anchor)
    def circle(s, cx, cy, r, t, size=12):
        s.add(f'<circle cx="{cx}" cy="{cy}" r="{r}" fill="black"/>')
        s.add(f'<text x="{cx}" y="{cy+size*0.35}" text-anchor="middle" font-size="{size}" font-weight="bold" fill="white" {FONT}>{t}</text>')
    def save(s, name):
        side = max(s.w, s.h)  # square canvas: QuickLook renders square, we trim afterwards
        head = (f'<svg xmlns="http://www.w3.org/2000/svg" width="{side}" height="{side}" viewBox="0 0 {side} {side}">'
                '<rect width="100%" height="100%" fill="white"/><defs>'
                '<marker id="h" markerWidth="12" markerHeight="9" refX="11" refY="4.5" orient="auto" markerUnits="userSpaceOnUse"><polygon points="0 0,12 4.5,0 9" fill="black"/></marker>'
                '<marker id="hs" markerWidth="12" markerHeight="9" refX="1" refY="4.5" orient="auto" markerUnits="userSpaceOnUse"><polygon points="12 0,0 4.5,12 9" fill="black"/></marker>'
                '</defs>')
        open(os.path.join(OUT, name), "w").write(head + "".join(s.p) + "</svg>")

# ---------------- Figure 1: system overview ----------------
g = SVG(1000, 640)
g.box(330, 20, 340, 150, ["MASTER NODE (node 0)", "Runs the genetic algorithm (GA)", "Keeps the fitness cache",
                          "Keeps the task queue", "Watches worker heartbeats"], 15)
g.box(760, 55, 210, 80, ["Checkpoint file", "saved after every generation"], 13, dash=True)
g.arrow([(670, 95), (758, 95)], "save", 714, 88)
g.box(380, 250, 240, 46, ["Network switch (LAN, TCP)"], 14)
g.arrow([(470, 170), (470, 248)], "tasks (masks)", 462, 214, anchor="end")
g.arrow([(530, 248), (530, 172)], "results", 538, 214, anchor="start")
for i, x in enumerate([40, 370, 700]):
    g.box(x, 400, 260, 150, [f"WORKER NODE {i+1}", "6 CPU cores, 6 C# worker threads", "evaluates the masks it receives",
                             "builds its own copy of the data", "sends a heartbeat every 0.5 s"], 13)
# worker 1 (left): down into x=200, up from x=140
g.arrow([(400, 296), (400, 350), (200, 350), (200, 398)], "task batch", 208, 384, anchor="start")
g.arrow([(140, 400), (140, 320), (380, 320), (380, 298)], "results", 132, 384, anchor="end")
# worker 2 (middle): straight lines
g.arrow([(470, 296), (470, 398)], "task batch", 462, 384, anchor="end")
g.arrow([(530, 400), (530, 298)], "results", 538, 384, anchor="start")
# worker 3 (right): down into x=800, up from x=860
g.arrow([(600, 296), (600, 350), (800, 350), (800, 398)], "task batch", 792, 384, anchor="end")
g.arrow([(860, 400), (860, 320), (620, 320), (620, 298)], "results", 868, 384, anchor="start")
g.text(500, 590, "Every arrow is a message over TCP. Down arrows carry masks to evaluate; up arrows carry (mask, score) pairs and heartbeats.", 13, italic=True)
g.text(500, 612, "The dashed box is a file on the master's own disk, used to restart the master if it fails.", 13, italic=True)
g.save("fig1_overview.svg")

# ---------------- Figure 2: inside one worker node ----------------
g = SVG(1000, 740)
g.box(20, 20, 960, 670, [""], 14, thick=2.4)
g.text(560, 52, "ONE WORKER NODE (one PC with 6 physical cores)", 16, bold=True)
g.box(60, 100, 240, 80, ["Receiver thread", "reads task batches", "from the master"], 13)
g.arrow([(180, 2), (180, 98)], "from master (TCP)", 190, 80, anchor="start")
g.box(380, 100, 240, 80, ["Local task queue", "masks waiting to be", "evaluated"], 13)
g.arrow([(300, 140), (378, 140)], "push", 339, 132)
g.box(690, 90, 260, 100, ["Shared data (read-only)", "training set: 2,998 rows", "validation set: 1,001 rows",
                          "same copy for all threads"], 13, dash=True)
centers = [125 + j * 150 for j in range(6)]
for j, cx in enumerate(centers):
    g.arrow([(500, 180), (500, 225), (cx, 225), (cx, 278)])
    g.box(cx - 65, 280, 130, 80, [f"Thread T{j}", "kNN on 1 mask", "reads shared data"], 12)
    g.arrow([(cx, 360), (cx, 418)])
g.text(510, 212, "Each free thread takes the next mask:  i = Interlocked.Increment(ref next)", 13, anchor="start", italic=True)
g.text(140, 400, "write result", 12, italic=True)
g.box(60, 420, 880, 60, ["Results array: one number (correct count) per mask.",
                         "Each thread writes only its own slot, so no locks are needed."], 13, bold_first=False)
g.arrow([(500, 480), (500, 528)])
g.box(380, 530, 240, 70, ["Sender thread", "returns (mask, score)", "pairs to the master"], 13)
g.arrow([(500, 600), (500, 735)], "to master (TCP)", 510, 660, anchor="start")
g.box(690, 530, 250, 70, ["Heartbeat thread", "sends \"I am alive\"", "every 0.5 seconds"], 13)
g.arrow([(815, 600), (815, 735)], "to master (TCP)", 825, 660, anchor="start")
g.save("fig2_worker.svg")

# ---------------- Figure 3: one generation, flowchart ----------------
g = SVG(1000, 880)
cx = 330
steps = [("Start: create 100 random masks (generation 0)", 20),
         ("Find masks not yet in the cache (new masks)", 100),
         ("Sort new masks by expected cost, largest first", 180),
         ("Send masks to workers in batches of 4", 260),
         ("Workers evaluate masks in parallel (C# threads)", 340),
         ("Master stores each result in the cache", 420)]
for t, y in steps:
    g.box(cx - 230, y, 460, 50, [t], 14, bold_first=False)
for (_, y1), (_, y2) in zip(steps, steps[1:]):
    g.arrow([(cx, y1 + 50), (cx, y2 - 2)])
g.diamond(cx, 545, 300, 90, ["All masks of this", "generation done?"])
g.arrow([(cx, 470), (cx, 498)])
g.arrow([(cx + 150, 545), (640, 545), (640, 445), (562, 445)])
g.text(650, 500, "No: wait for the", 13, anchor="start"); g.text(650, 518, "remaining results", 13, anchor="start")
g.text(650, 536, "(this is the barrier)", 13, anchor="start", italic=True)
g.box(cx - 230, 640, 460, 50, ["Selection, crossover, mutation: build next generation"], 14, bold_first=False)
g.arrow([(cx, 590), (cx, 638)], "Yes", cx + 22, 618)
g.box(cx - 230, 720, 460, 46, ["Save checkpoint (population, RNG, cache)"], 14, bold_first=False)
g.arrow([(cx, 690), (cx, 718)])
g.diamond(cx, 820, 260, 80, ["Last generation", "reached?"])
g.arrow([(cx, 766), (cx, 778)])
g.arrow([(cx - 130, 820), (40, 820), (40, 125), (cx - 232, 125)], "No", 70, 812)
g.text(48, 470, "next", 13, anchor="start", italic=True); g.text(48, 488, "generation", 13, anchor="start", italic=True)
g.box(620, 795, 340, 50, ["Output best mask, k, accuracy, time"], 14, bold_first=False)
g.arrow([(cx + 130, 820), (618, 820)], "Yes", 540, 812)
g.box(640, 120, 330, 130, ["Done by the MASTER: all boxes", "except \"Workers evaluate\".", "",
                            "Done by the WORKERS: only", "the evaluation box (parallel)."], 13, bold_first=False, dash=True)
g.save("fig3_generation.svg")

# ---------------- Figure 4: failure and recovery timeline ----------------
g = SVG(1000, 620)
lanes = [("Master", 170), ("Worker 1", 520), ("Worker 2", 830)]
for name, x in lanes:
    g.box(x - 80, 20, 160, 44, [name], 15)
    g.add(f'<line x1="{x}" y1="64" x2="{x}" y2="590" stroke="black" stroke-width="1.2" stroke-dasharray="4,4"/>')
M, W1, W2 = 170, 520, 830
g.arrow([(M, 100), (W1 - 2, 100)], "batch A (4 masks)", 345, 93)
g.arrow([(M, 130), (W2 - 2, 130)], "batch B (4 masks)", 500, 123)
g.arrow([(W2, 165), (M + 2, 165)], "heartbeat", 650, 158, dash=True)
g.add(f'<line x1="{W2-18}" y1="200" x2="{W2+18}" y2="236" stroke="black" stroke-width="3"/><line x1="{W2+18}" y1="200" x2="{W2-18}" y2="236" stroke="black" stroke-width="3"/>')
g.text(W2 + 26, 224, "Worker 2 crashes", 13, anchor="start", bold=True)
g.add(f'<rect x="{W2-6}" y="240" width="12" height="350" fill="white"/>')
g.text(W2, 300, "(no more", 12); g.text(W2, 316, "messages)", 12)
g.arrow([(W1, 230), (M + 2, 230)], "results of batch A", 345, 223)
g.box(M - 150, 270, 300, 64, ["3 heartbeats missed (1.5 s)", "Worker 2 marked DEAD"], 13, bold_first=False)
g.box(M - 150, 350, 300, 64, ["Batch B put back at the", "front of the task queue"], 13, bold_first=False)
g.arrow([(M, 334), (M, 348)])
g.arrow([(W1, 440), (M + 2, 440)], "\"I am free, send work\"", 345, 433)
g.arrow([(M, 475), (W1 - 2, 475)], "batch B (same 4 masks)", 345, 468)
g.arrow([(W1, 525), (M + 2, 525)], "results of batch B", 345, 518)
g.box(M - 150, 545, 300, 44, ["Generation finishes normally"], 13, bold_first=False)
g.text(500, 612, "The answer is the same as without the crash, because a mask always gives the same score on any worker.", 13, italic=True)
g.save("fig4_recovery.svg")

# ---------------- Figure 5: measured speedup (black and white) ----------------
m = json.load(open("cs_results/model.json"))
g = SVG(700, 470)
L, B, R, T, P = 80, 400, 660, 30, 12
X = lambda p: L + (R - L) * p / P
Y = lambda v: B - (B - T) * v / P
for v in range(0, 13, 2):
    g.add(f'<line x1="{L}" y1="{Y(v)}" x2="{R}" y2="{Y(v)}" stroke="#cccccc" stroke-width="0.8"/>')
    g.text(L - 10, Y(v) + 5, str(v), 13, anchor="end")
    g.text(X(v), B + 22, str(v), 13)
g.add(f'<line x1="{L}" y1="{B}" x2="{R}" y2="{B}" stroke="black" stroke-width="1.5"/><line x1="{L}" y1="{B}" x2="{L}" y2="{T}" stroke="black" stroke-width="1.5"/>')
g.add(f'<line x1="{X(0)}" y1="{Y(0)}" x2="{X(12)}" y2="{Y(12)}" stroke="black" stroke-width="1.2" stroke-dasharray="7,5"/>')
pts = [(int(p), v) for p, v in m["thread_speedup"].items()]
g.add('<polyline fill="none" stroke="black" stroke-width="2.4" points="' + " ".join(f"{X(p)},{Y(v)}" for p, v in pts) + '"/>')
for p, v in pts:
    g.add(f'<rect x="{X(p)-5}" y="{Y(v)-5}" width="10" height="10" fill="black"/>')
    g.text(X(p) + 4, Y(v) + 24, f"{v:.2f}", 13)
g.add(f'<line x1="{X(6)}" y1="{T}" x2="{X(6)}" y2="{B}" stroke="black" stroke-width="1" stroke-dasharray="2,3"/>')
g.text(X(6) + 6, Y(11), "6 physical cores", 13, anchor="start", italic=True)
g.text(X(9.2), Y(8.2), "ideal (linear)", 13, italic=True)
g.text(X(10), Y(4.5), "measured", 13, bold=True)
g.text((L + R) / 2, B + 50, "Number of C# worker threads (one node, Intel i9-8950HK)", 15)
g.add(f'<text x="24" y="{(B+T)/2}" text-anchor="middle" font-size="15" transform="rotate(-90 24 {(B+T)/2})" {FONT}>Speedup (time on 1 thread / time on p threads)</text>')
g.save("fig5_speedup.svg")
print("ok")
