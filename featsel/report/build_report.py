# build_report.py - builds the Part 1 design report (Word) with python-docx.
# Run: <venv>/bin/python build_report.py  -> CCP_Part1_Design_Report.docx  (then soffice -> PDF)
import re
from docx import Document
from docx.enum.section import WD_SECTION
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_BREAK
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Pt, Inches, Cm, RGBColor

FONT = "Times New Roman"
doc = Document()

# ---------- page setup and base styles ----------
sec = doc.sections[0]
sec.page_width, sec.page_height = Cm(21.0), Cm(29.7)
sec.left_margin = sec.right_margin = Cm(2.5)
sec.top_margin = sec.bottom_margin = Cm(2.3)
sec.different_first_page_header_footer = True

def set_font(style, size, bold=None, italic=None):
    style.font.name = FONT
    style.font.size = Pt(size)
    style.font.color.rgb = RGBColor(0, 0, 0)
    if bold is not None: style.font.bold = bold
    if italic is not None: style.font.italic = italic
    rpr = style.element.get_or_add_rPr()
    rf = rpr.find(qn("w:rFonts"))
    if rf is None:
        rf = OxmlElement("w:rFonts"); rpr.append(rf)
    for a in ("w:ascii", "w:hAnsi", "w:eastAsia", "w:cs"): rf.set(qn(a), FONT)
    for a in ("w:asciiTheme", "w:hAnsiTheme", "w:eastAsiaTheme", "w:cstheme"):
        if rf.get(qn(a)) is not None: del rf.attrib[qn(a)]

normal = doc.styles["Normal"]
set_font(normal, 12)
normal.paragraph_format.space_after = Pt(6)
normal.paragraph_format.line_spacing = 1.15
for name, size, before in (("Heading 1", 15, 14), ("Heading 2", 12.5, 10)):
    st = doc.styles[name]
    set_font(st, size, bold=True, italic=False)
    st.paragraph_format.space_before = Pt(before)
    st.paragraph_format.space_after = Pt(5)
    st.paragraph_format.keep_with_next = True
set_font(doc.styles["List Bullet"], 12)
set_font(doc.styles["List Number"], 12)

# ---------- helpers ----------
def runs(p, text, size=None, italic=False):
    """Add text with **bold** markup."""
    for tok in re.split(r"(\*\*.+?\*\*|\*[^*\s][^*]*?\*)", text):
        if not tok: continue
        b = tok.startswith("**") and tok.endswith("**") and len(tok) > 4
        it = (not b) and tok.startswith("*") and tok.endswith("*") and len(tok) > 2
        r = p.add_run(tok[2:-2] if b else tok[1:-1] if it else tok)
        r.bold = b; r.italic = italic or it
        if size: r.font.size = Pt(size)
    return p

def P(text, align="justify", size=None, italic=False, after=None):
    p = doc.add_paragraph()
    p.alignment = {"justify": WD_ALIGN_PARAGRAPH.JUSTIFY, "center": WD_ALIGN_PARAGRAPH.CENTER,
                   "left": WD_ALIGN_PARAGRAPH.LEFT}[align]
    if after is not None: p.paragraph_format.space_after = Pt(after)
    return runs(p, text, size, italic)

def B(items, numbered=False):
    for t in items:
        p = doc.add_paragraph(style="List Number" if numbered else "List Bullet")
        p.alignment = WD_ALIGN_PARAGRAPH.JUSTIFY
        p.paragraph_format.space_after = Pt(3)
        runs(p, t)


def CODE(lines, caption):
    t = doc.add_table(rows=1, cols=1); t.alignment = WD_TABLE_ALIGNMENT.CENTER
    c = t.rows[0].cells[0]; shade(c, "F2F2F2"); set_widths(t, [15.5])
    c.paragraphs[0].text = ""
    for i, ln in enumerate(lines):
        q = c.paragraphs[0] if i == 0 else c.add_paragraph()
        q.paragraph_format.space_after = Pt(0); q.paragraph_format.line_spacing = 1.0
        q.alignment = WD_ALIGN_PARAGRAPH.LEFT
        r = q.add_run(ln); r.font.name = "Courier New"; r.font.size = Pt(9)
        r._element.rPr.rFonts.set(qn("w:ascii"), "Courier New"); r._element.rPr.rFonts.set(qn("w:hAnsi"), "Courier New")
    cp = doc.add_paragraph(); cp.alignment = WD_ALIGN_PARAGRAPH.CENTER
    cp.paragraph_format.space_before = Pt(4)
    rr = cp.add_run("Listing 1: "); rr.bold = True; rr.font.size = Pt(10.5)
    r2 = cp.add_run(caption); r2.font.size = Pt(10.5)

def H1(t): doc.add_heading(t, level=1)
def H2(t): doc.add_heading(t, level=2)

def shade(cell, hexcolor):
    tcPr = cell._tc.get_or_add_tcPr()
    sh = OxmlElement("w:shd"); sh.set(qn("w:val"), "clear"); sh.set(qn("w:color"), "auto"); sh.set(qn("w:fill"), hexcolor)
    tcPr.append(sh)

def keep_row(row):
    trPr = row._tr.get_or_add_trPr()
    cs = OxmlElement("w:cantSplit"); trPr.append(cs)

def set_widths(t, widths):
    tbl = t._tbl
    grid = tbl.tblGrid
    for gc in list(grid): grid.remove(gc)
    for w in widths:
        gc = OxmlElement("w:gridCol"); gc.set(qn("w:w"), str(int(w * 567))); grid.append(gc)
    tblPr = tbl.tblPr
    tw = tblPr.find(qn("w:tblW"))
    if tw is None: tw = OxmlElement("w:tblW"); tblPr.append(tw)
    tw.set(qn("w:type"), "dxa"); tw.set(qn("w:w"), str(int(sum(widths) * 567)))
    lay = OxmlElement("w:tblLayout"); lay.set(qn("w:type"), "fixed"); tblPr.append(lay)
    mar = OxmlElement("w:tblCellMar")
    for side, v in (("top", 45), ("bottom", 45), ("left", 90), ("right", 90)):
        e = OxmlElement(f"w:{side}"); e.set(qn("w:w"), str(v)); e.set(qn("w:type"), "dxa"); mar.append(e)
    tblPr.append(mar)
    for row in t.rows:
        for i, w in enumerate(widths): row.cells[i].width = Cm(w)

def keep_together(t):
    for row in t.rows[:-1]:
        for c in row.cells:
            for p in c.paragraphs: p.paragraph_format.keep_with_next = True

TN = [0]; FN = [0]
def caption(kind, text):
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_before = Pt(4 if kind == "Figure" else 8)
    p.paragraph_format.space_after = Pt(10 if kind == "Figure" else 4)
    if kind == "Table":
        TN[0] += 1; p.paragraph_format.keep_with_next = True
        r = p.add_run(f"Table {TN[0]}: "); r.bold = True; r.font.size = Pt(11)
    else:
        FN[0] += 1
        r = p.add_run(f"Figure {FN[0]}: "); r.bold = True; r.font.size = Pt(11)
    r2 = p.add_run(text); r2.font.size = Pt(11); r2.italic = (kind == "Figure")

def T(cap, header, rows, widths, center_cols=(), size=10.5):
    caption("Table", cap)
    t = doc.add_table(rows=1, cols=len(header))
    t.style = "Table Grid"
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    t.autofit = False
    for i, h in enumerate(header):
        c = t.rows[0].cells[i]; c.text = ""
        p = c.paragraphs[0]; p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        r = p.add_run(h); r.bold = True; r.font.size = Pt(size)
        shade(c, "D9D9D9")
    # repeat header row on new pages
    trPr = t.rows[0]._tr.get_or_add_trPr(); th = OxmlElement("w:tblHeader"); trPr.append(th)
    for row in rows:
        cells = t.add_row().cells
        for i, v in enumerate(row):
            p = cells[i].paragraphs[0]
            p.alignment = WD_ALIGN_PARAGRAPH.CENTER if i in center_cols else WD_ALIGN_PARAGRAPH.LEFT
            p.paragraph_format.space_after = Pt(0)
            p.paragraph_format.line_spacing = 1.0
            runs(p, str(v), size)
    for row in t.rows: keep_row(row)
    set_widths(t, widths)
    if len(rows) <= 8: keep_together(t)
    doc.add_paragraph().paragraph_format.space_after = Pt(2)

def F(path, width_in, cap):
    p = doc.add_paragraph(); p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.keep_with_next = True
    p.paragraph_format.space_before = Pt(6)
    p.add_run().add_picture(path, width=Inches(width_in))
    caption("Figure", cap)

def page_break(): doc.add_paragraph().add_run().add_break(WD_BREAK.PAGE)

def field(par, code):
    r = par.add_run(); f1 = OxmlElement("w:fldChar"); f1.set(qn("w:fldCharType"), "begin"); r._r.append(f1)
    r = par.add_run(); it = OxmlElement("w:instrText"); it.set(qn("xml:space"), "preserve"); it.text = code; r._r.append(it)
    r = par.add_run(); f2 = OxmlElement("w:fldChar"); f2.set(qn("w:fldCharType"), "end"); r._r.append(f2)

# ---------- header and footer (not on the title page) ----------
hp = sec.header.paragraphs[0]; hp.alignment = WD_ALIGN_PARAGRAPH.CENTER
r = hp.add_run("CS-426 Parallel and Distributed Computing  |  CCP Part 1: Design Report"); r.font.size = Pt(9.5); r.italic = True
fp = sec.footer.paragraphs[0]; fp.alignment = WD_ALIGN_PARAGRAPH.CENTER
r = fp.add_run("Page "); r.font.size = Pt(10); field(fp, "PAGE")

# ================= TITLE PAGE =================
def tp(text, size, bold=False, italic=False, after=6, before=0):
    p = doc.add_paragraph(); p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_after = Pt(after); p.paragraph_format.space_before = Pt(before)
    r = p.add_run(text); r.font.size = Pt(size); r.bold = bold; r.italic = italic
    return p

p = doc.add_paragraph(); p.alignment = WD_ALIGN_PARAGRAPH.CENTER; p.paragraph_format.space_before = Pt(10)
p.add_run().add_picture("au_logo.png", width=Inches(1.9))
tp("AIR UNIVERSITY, MULTAN CAMPUS", 20, bold=True, after=2, before=8)
tp("Department of Computer Science", 14, after=26)
tp("Parallel and Distributed Computing (CS-426)", 14, bold=True, after=2)
tp("BSCS-VII, Fall 2026", 12, after=2)
tp("Complex Computing Problem (CCP)", 12, after=30)
tp("Parallel Search for an Optimal Feature Subset", 22, bold=True, after=0)
tp("for Machine Learning", 22, bold=True, after=14)
tp("Part 1: Problem Analysis and Design Report", 14, italic=True, after=34)
tp("Submitted by", 13, bold=True, after=6)
t = doc.add_table(rows=1, cols=2); t.style = "Table Grid"; t.alignment = WD_TABLE_ALIGNMENT.CENTER
for i, h in enumerate(("Name", "Roll No.")):
    c = t.rows[0].cells[i]; c.text = ""; pp = c.paragraphs[0]; pp.alignment = WD_ALIGN_PARAGRAPH.CENTER
    rr = pp.add_run(h); rr.bold = True; shade(c, "D9D9D9")
for n, roll in (("Mahad", "233523"), ("Mahateer", "233539"), ("Wajahat", "233559")):
    cells = t.add_row().cells
    for i, v in enumerate((n, roll)):
        cells[i].text = ""; pp = cells[i].paragraphs[0]; pp.alignment = WD_ALIGN_PARAGRAPH.CENTER
        pp.paragraph_format.space_after = Pt(2); pp.add_run(v)
set_widths(t, [5.0, 4.0])
tp("", 6, after=20)
tp("Submitted to", 13, bold=True, after=2)
tp("Malik Kashif", 13, after=20)
tp("Date of submission: 12 December 2026", 12, after=0)
page_break()

# ================= 1. INTRODUCTION =================
H1("1. Introduction")
P("Machine learning models often use many input columns, called **features**. Not all of them are useful. Some carry real "
  "information, some repeat other features, and some are only random noise. Noisy features make a model slower and can "
  "make its predictions worse. **Feature selection** means choosing a small group of features that still gives high accuracy.")
P("In this project we have a dataset with **40 features**, and we must find a good subset of them. We write a subset as a "
  "40-bit number called a **mask**: bit *j* is 1 if feature *j* is used. To check how good one mask is, we train a "
  "classifier using only those features and measure its accuracy. We call this one **evaluation**.")
P("The difficulty is the size of the search. There are 2^40 = **1,099,511,627,776** possible masks. One evaluation takes "
  "about 30 ms on our computer, so checking all of them would take about **1,000 years** on one core. We cannot try every "
  "mask. Instead we use a smart search (a **genetic algorithm**) that tries only a few thousand good candidates, and we use "
  "**parallel and distributed computing** to make each search run many times faster.".replace("2^40", "2⁴⁰"))

H2("1.1 Objectives")
B(["Find a small feature subset with high accuracy, without ever using the test data during the search.",
   "Build a **sequential** version (one core) to use as the correct reference answer and as the base for speedup.",
   "Build a **parallel** version that uses all cores of one computer with **C# multithreading** (the Thread class).",
   "Build a **distributed** version that uses **3 or more computers** connected by a LAN, using **TCP sockets**.",
   "Keep working correctly if one worker computer **crashes** during a run (fault tolerance).",
   "Measure time, speedup and efficiency, and compare them with our predictions."])

H2("1.2 Why this problem is a good parallel computing problem")
P("Every evaluation is **independent**: scoring one mask does not need the result of any other mask. This makes the main "
  "work easy to split. But the problem also has real challenges, which is what makes it a complex computing problem:")
B(["**Waiting point (barrier).** The genetic algorithm must wait for all masks of one round before it can make the next round.",
   "**Uneven work.** A mask with many features takes up to 16 times longer to evaluate than a mask with few features.",
   "**Shrinking work.** Repeated masks are skipped (we remember old results), so later rounds have fewer new masks to share.",
   "**Same answer after a crash.** The final answer must not change if a computer stops in the middle of a run."])

# ================= 2. DATASET AND SETUP =================
H1("2. Dataset and Problem Setup")
H2("2.1 Dataset")
P("We use **Breiman's waveform dataset, version 2** [1], a well-known benchmark from the UCI Machine Learning Repository. "
  "It is ideal for this project because it has exactly 40 features and we **already know** which ones are useful: features "
  "x1 to x21 carry the signal, and features x22 to x40 are pure random noise added on purpose. So we can check whether our "
  "search really throws the noise away. We wrote our own generator program with a fixed random seed, so any computer can "
  "rebuild exactly the same data from two numbers: the number of rows and the seed.")
P("Our dataset **D1** has **5,000 rows** (seed 42), **40 numeric features** and **3 classes** of roughly equal size. "
  "The CSV file is 1.48 MB.")
H2("2.2 Train, validation and test split")
P("We split the data **once**, with a fixed seed, so every experiment uses exactly the same rows. Each class keeps the same "
  "share in each part (a stratified split). Feature scaling uses only the training rows.")
P("**Training (60%, 2,998 rows):** the classifier looks up neighbours here. **Validation (20%, 1,001 rows):** used to "
  "score each mask during the search. **Test (20%, 1,001 rows):** used **only once**, at the very end, on the final mask.")
H2("2.3 How a mask is scored")
B(["**Classifier:** k-nearest neighbours (kNN) with k = 5. To classify a row, find the 5 closest training rows and take the "
   "most common class. kNN has no random parts, so it gives the same answer on every computer.",
   "**Fitness (score of a mask):** validation accuracy − 0.02 × (number of selected features ÷ 40). The small penalty "
   "prefers smaller subsets when accuracy is similar. An empty mask gets the lowest score.",
   "**Search method:** a genetic algorithm (GA) with 100 masks per round (a *generation*) and 50 rounds. Good masks are "
   "combined (crossover) and slightly changed (mutation) to make the next round. A **cache** remembers every mask already "
   "scored, so no mask is scored twice."])

# ================= 3. TARGETS =================
H1("3. Measurable Targets")
P("These are the goals we will test in Parts 2 and 3. Each one can be checked with a number.")
T("Project targets", ["ID", "Target", "How we check it"],
  [["T1", "**Correctness:** the parallel and distributed versions give exactly the same best mask and score as the sequential version", "Compare output files for seeds 1 to 5"],
   ["T2", "**One computer:** at least 3.0× faster with 6 threads", "Median of 5 runs"],
   ["T3", "**Three computers:** at least 6× faster (18 cores in total)", "Median of 5 runs"],
   ["T4", "**Weak scaling:** efficiency of at least 70% when the work grows with the number of computers", "Time per generation"],
   ["T5", "**Run time:** one full GA search in 18 s or less on 3 computers (about 101 s on one core)", "Wall-clock time"],
   ["T6", "**Recovery:** if one worker is killed, the answer stays the same; the crash is noticed within 2 s; extra time is at most 10%", "Kill a worker during the run"],
   ["T7", "**Search quality:** the GA beats greedy search, and comes within 0.005 of the true best on a 20-feature test case", "Score, subset size, test accuracy"]],
  [1.2, 9.3, 5.0], center_cols=(0,))

# ================= 4. PROTOTYPE =================
H1("4. Sequential Prototype and Profiling")
P("Before designing the parallel system we wrote a quick one-core version in **C# (.NET 10)**, about 330 lines, and timed "
  "every part with the Stopwatch class. All numbers below were measured on our own laptop: Intel Core i9-8950HK "
  "(**6 physical cores**, 12 hardware threads), macOS 15.8, Release build.")
T("Where the time goes in one GA run (seed 1)", ["Part of the program", "Time (ms)", "Share of total"],
  [["Load data, split and scale", "48.7", "0.05%"],
   ["**Scoring masks (3,385 kNN evaluations)**", "**100,762.1**", "**99.93%**"],
   ["GA steps (sorting, selection, crossover, mutation)", "21.2", "0.02%"],
   ["Cache look-ups and other work", "4.3", "< 0.01%"],
   ["**Total**", "**100,836.3**", "**100%**"]], [9.0, 3.0, 3.5], center_cols=(1, 2))
P("**What this tells us:** almost all the time (99.93%) is spent scoring masks, and this part can run in parallel. The part "
  "that cannot run in parallel takes only 74 ms, so the **serial fraction is f ≈ 0.0007**. The hotspot is one loop "
  "inside the kNN code that adds up squared distances between each validation row and all 2,998 training rows.")
H2("4.1 Uneven work")
P("We timed one evaluation for every subset size from 1 to 40 features. The time grows almost in a straight line, "
  "**about 2.1 ms more for each extra feature**, from 4.1 ms for 1 feature to 65.6 ms for 40 features. So some tasks "
  "are about 16 times bigger than others. Also, the number of **new** masks per generation drops from 100 at the start to "
  "about 40 at the end, because repeated masks come from the cache. Both facts make it hard to keep all cores busy.")
H2("4.2 First search results")
T("Search results on dataset D1", ["Method", "Features", "Validation accuracy", "Test accuracy", "Masks scored", "Time"],
  [["All 40 features", "40", "0.799", "0.779", "1", "–"],
   ["Only x1 to x21 (the known useful ones)", "21", "0.820", "0.823", "1", "–"],
   ["Greedy search (add the best feature each step)", "12", "0.842", "0.822", "442", "5.9 s"],
   ["Genetic algorithm (5 runs, range)", "14 to 17", "0.858 to 0.861", "0.803 to 0.821", "3,385 to 4,180", "101 to 137 s"]],
  [5.6, 1.7, 2.3, 2.1, 2.2, 1.6], center_cols=(1, 2, 3, 4, 5))
P("The GA finds better scores than greedy search on the validation data, and it keeps mostly the real features (x1 to x21). "
  "However, its **test accuracy is about 5 points lower** than its validation accuracy: the search has learned the "
  "validation rows too well (overfitting). To fix this, in Part 2 we will also try a second scoring method: the "
  "average accuracy over **5 fixed cross-validation folds**. It costs about 4.3 times more work per mask, which is one more "
  "reason the search needs parallel computing.")
H2("4.3 Early proof that parallel results are correct")
P("We added a multithreaded mode to the same C# program. It scores the new masks of each generation with several "
  "**Thread** objects (code below). With 1, 2, 4, 6, 8 and 12 threads it printed **exactly the same** best mask, "
  "score and all 51 generation lines as the one-core version.")
CODE(["int next = -1;                      // shared task counter",
      "int[] res = new int[todo.Length];   // one slot per mask",
      "Thread[] pool = new Thread[threads];",
      "for (int t = 0; t < threads; t++) {",
      "    pool[t] = new Thread(() => {",
      "        while (true) {",
      "            int i = Interlocked.Increment(ref next); // atomic",
      "            if (i >= todo.Length) break;             // no work left",
      "            res[i] = KnnCorrect(todo[i], VA);        // own slot only",
      "        }",
      "    });",
      "    pool[t].Start();",
      "}",
      "foreach (var th in pool) th.Join(); // barrier: wait for all"],
     "How one worker scores a batch of masks with C# threads (from FeatSel/Program.cs).")

# ================= 5. DESIGN =================
H1("5. Proposed Design")
P("We use a **master–worker** design with two levels of parallelism. **Between computers** the work is shared using TCP "
  "messages (distributed computing). **Inside each computer** the work is shared among 6 C# worker threads (shared-memory "
  "parallel computing).")
H2("5.1 System overview")
F("fig1_overview.png", 5.6, "System overview. One master runs the search; three worker computers score masks. Down arrows "
  "carry tasks; up arrows carry results and heartbeats.")
P("The **master** owns everything that changes during the search: the list of masks (population), the random number "
  "generator, the cache and the task queue. The **workers** only score masks. Each worker builds its own copy of the data "
  "from the seed, so **the dataset is never sent over the network**.")
H2("5.2 Inside one worker computer")
F("fig2_worker.png", 4.7, "Inside one worker computer: a receiver thread fills a local queue, six C# worker threads score "
  "masks, and a sender thread returns the results.")
B(["The **receiver thread** reads task batches from the network and puts them in a local queue.",
   "**Six worker threads** (System.Threading.Thread, one per physical core) share one counter. Each thread calls "
   "*Interlocked.Increment(ref next)* to take the next mask, so a thread that finishes early simply takes another one "
   "(dynamic load balancing), and two threads can never take the same mask.",
   "All threads **only read** the shared training and validation data. Each thread has its own distance buffer and writes "
   "its result into its own slot. So there are **no locks and no race conditions** in the main loop. "
   "*Join()* on every thread is the barrier that waits until the whole batch is finished.",
   "The **sender thread** returns the results; the **heartbeat thread** tells the master \"I am alive\" every 0.5 s."])
H2("5.3 What happens in one generation")
F("fig3_generation.png", 4.3, "Flow of one generation of the genetic algorithm. Only the evaluation step runs on the "
  "workers; everything else runs on the master.")
P("The diamond \"All masks of this generation done?\" is the **barrier**: the master must have every score before it can "
  "choose the best masks for the next round. Only the master uses random numbers, and only after the barrier. So the "
  "order in which results arrive can never change the answer. This is how we guarantee target T1.")
H2("5.4 How the work is split and balanced")
T("Decomposition, mapping and load balancing", ["Decision", "What we do", "Why"],
  [["Decomposition", "One task = one new mask of the current generation", "Masks are independent; each result is one number"],
   ["Mapping between computers", "Workers **ask** for work in small batches of 4 masks", "Faster computers simply take more batches"],
   ["Mapping inside a computer", "6 C# threads take masks with Interlocked.Increment", "Handles the 16× difference in task size"],
   ["Task order", "Biggest masks first (sorted by predicted time)", "A big task started last would keep everyone waiting"],
   ["Synchronisation", "One barrier per generation on the master", "Selection needs every score"]],
  [3.4, 6.2, 5.9])
H2("5.5 Messages between computers")
P("There are only four kinds of message: a **hello** at the start (about 32 bytes), a **task batch** of up to 4 masks "
  "(8 bytes per mask), **results** (12 bytes per mask) and a **heartbeat** every 0.5 s (8 bytes).")
P("One generation sends less than **1 KB** in total. The network cost is mainly the delay of each message (latency), not "
  "the amount of data. Sending masks in batches keeps the number of messages small.")

# ================= 6. FAULT TOLERANCE =================
H1("6. Fault Tolerance")
H2("6.1 What can fail and how we notice")
T("Failure model", ["Failure", "Covered?", "How we notice it", "What we do"],
  [["A worker program crashes or is killed", "Yes, live", "TCP connection closes, or 3 heartbeats missed (1.5 s)", "Give its unfinished masks to other workers"],
   ["A worker computer loses power or network", "Yes, live", "3 heartbeats missed (1.5 s)", "Same as above"],
   ["A slow worker that later comes back", "Yes", "Its late results arrive after the masks were re-sent", "Keep the first result, ignore the copy"],
   ["The master crashes", "Yes, by restart", "The run stops", "Restart and continue from the last checkpoint"],
   ["A worker sends wrong results on purpose", "No", "–", "Outside our scope"]],
  [4.3, 2.2, 4.5, 4.5], center_cols=(1,))
H2("6.2 How recovery works")
F("fig4_recovery.png", 5.4, "Recovery when Worker 2 crashes: its batch is put back in the queue and Worker 1 scores it. "
  "The final answer does not change.")
B(["The master remembers which masks each worker is holding. When a worker is declared dead, **those masks go back to the "
   "front of the queue** and the other workers take them. No other work is lost.",
   "Scoring a mask always gives the same number on any computer. So doing a task twice is always safe; if a late "
   "duplicate arrives, the master keeps the first result.",
   "The master moves to the next generation only when every mask has a result. A crash can **delay** a generation, but "
   "it cannot **change** it. So the final answer is identical to the sequential answer.",
   "After every generation the master saves a **checkpoint** (population, random number state and cache, about 60 KB). "
   "If the master itself crashes, we restart it and it continues from the last saved generation.",
   "**Expected cost of one crash:** about 1.5 s to notice + up to 0.3 s to redo one batch, plus slower generations "
   "afterwards with 12 cores instead of 18. Because a short run takes only about 15 s, we will measure target T6 on the "
   "larger run (300 masks per generation)."])

# ================= 7. ALTERNATIVES =================
H1("7. Design Options Compared")
P("We compared three designs before choosing one.")
T("Comparison of three candidate designs", ["Question", "A: Master–worker GA (chosen)", "B: Island GA with MPI", "C: Split all masks into fixed ranges"],
  [["Main idea", "One GA on the master; workers only score masks", "Each computer runs its own GA and shares its best masks every 5 rounds", "Each computer checks every mask in its own range"],
   ["Same answer as sequential?", "**Yes, exactly**", "No, it is a different search", "Yes"],
   ["Waiting points", "One per generation", "Only when sharing masks", "None"],
   ["Load balance", "Good: workers ask for work", "Weaker: each island has its own mix of task sizes", "Poor: some ranges are much slower"],
   ["Network use", "About 1 KB per generation", "About 200 bytes per sharing step", "Only final results"],
   ["After a crash", "Lost masks re-sent; same answer", "MPI job stops unless restarted from a checkpoint", "Re-run the lost range"],
   ["Works for 40 features?", "Yes", "Yes", "**No:** 2⁴⁰ masks would take about 1,000 years"]],
  [3.0, 4.3, 4.2, 4.0])
P("**Our choice is design A.** It is the only design that gives exactly the same answer as the sequential program for the "
  "full 40-feature problem, and it recovers from a crash without changing the answer. Design B could need less waiting, "
  "but its results can only be compared on average; we may test it in Part 3 if time allows. **Design C is still "
  "useful as a checking tool:** on a small 20-feature version (x1 to x10 plus x22 to x31, so 2²⁰ = 1,048,576 masks) it can "
  "find the true best mask, so we can see how close the GA gets (target T7). This should take about 6 hours on one "
  "core, or about 1 hour on 18 cores.")

# ================= 8. PERFORMANCE =================
H1("8. Performance Prediction")
H2("8.1 Measured speedup on one computer")
T("C# multithreading test on one computer (median of 3 runs for each thread count)", ["Threads", "1", "2", "4", "6", "8", "12"],
  [["Time (s)", "109.18", "55.96", "33.76", "33.43", "28.96", "28.70"],
   ["Speedup", "1.00", "1.95", "3.23", "**3.27**", "3.77", "3.80"],
   ["Efficiency", "100%", "98%", "81%", "54%", "47%", "32%"],
   ["Karp-Flatt e", "–", "0.025", "0.079", "0.167", "0.160", "0.196"]],
  [3.0, 2.0, 2.0, 2.0, 2.0, 2.0, 2.0], center_cols=(1, 2, 3, 4, 5, 6))
F("fig5_speedup.png", 4.0, "Measured speedup of the GA on one computer compared with ideal (linear) speedup.")
P("**What the numbers mean.** Speedup = time on 1 thread ÷ time on p threads. Efficiency = speedup ÷ p. The Karp-Flatt "
  "value *e* estimates how much of the run behaves like serial work. Up to 4 threads the speedup is good (3.23×, 81% "
  "efficiency). From 4 to 6 threads there is almost no gain, and 8 to 12 threads give only a little more (3.8×), using the "
  "hyper-threads that share the 6 real cores. Since the true serial part is tiny (0.07%), the loss mostly comes from "
  "**waiting at the barrier** with uneven tasks and, probably, from the laptop lowering its clock speed when all cores "
  "are busy (runs of the same setting differed by up to 10%). Part 2 will check these causes.")
H2("8.2 Amdahl's law and Gustafson's law")
B(["**Amdahl's law** gives the best possible speedup for a fixed problem: S = 1 ÷ (f + (1 − f) ÷ p). With f = 0.0007 "
   "it allows 17.8× on 18 cores. This is an upper limit; real overheads make it lower.",
   "**Gustafson's law** is for a problem that grows with the number of cores: S = p − f × (p − 1) ≈ 18.0 on 18 cores. "
   "This matches our weak-scaling plan, where each computer adds 100 masks per generation."])
H2("8.3 Our model including waiting and communication")
P("For each generation we take the real number of new masks from our measured run and add three costs: (1) the "
  "scoring work shared over the cores (with the measured 54% efficiency per computer at 6 threads); (2) the time of one big task "
  "that may finish last; and (3) the network cost: 2 × latency × number of computers + 12 bytes per mask ÷ bandwidth. "
  "We assume a latency of 0.5 ms and a 100 Mbit/s network; we will measure both in Part 3.")
T("Predicted speedup for one GA run (100 masks, 50 generations)", ["Setup", "Amdahl limit", "Gustafson (scaled)", "Our model", "Predicted time"],
  [["1 computer × 6 cores", "5.98", "6.00", "2.86 (measured: 3.27)", "35.2 s"],
   ["2 computers × 6 cores", "11.90", "11.99", "5.05", "20.0 s"],
   ["3 computers × 6 cores", "17.78", "17.99", "**6.77**", "**14.9 s**"]],
  [4.2, 2.6, 3.0, 3.6, 2.6], center_cols=(1, 2, 3, 4))
P("Our model is a little pessimistic: it predicted 2.86× on one computer, but we measured 3.27×. The network cost is only "
  "about 3 ms per generation, while the scoring work is about 200 ms per generation on 18 cores. So the **barrier, not the "
  "network, is what limits speedup**. A larger population (more masks per generation) reduces this problem, which is "
  "why we expect weak-scaling efficiency above 70%.")

# ================= 9. TEST PLAN =================
H1("9. Test and Experiment Plan")
P("**Correctness tests.** Each must give exactly the same result as the sequential program:")
B(["A tiny hand-made dataset (6 rows) whose kNN answers we work out by hand.",
   "Sequential vs multithreaded vs distributed GA for seeds 1 to 5: output files must be identical.",
   "Kill one worker at generation 25 (and a second at generation 40), and kill and restart the master: same output.",
   "A 16-feature full search, sequential vs parallel: same best mask."])
T("Performance experiments (each run 5 times; we report the median)", ["#", "Experiment", "What we change", "What we record"],
  [["1", "One computer (Part 2)", "1, 2, 4, 6, 8 threads; fixed split vs Interlocked counter vs Parallel.For; with and without biggest-first order", "Speedup, efficiency, idle time"],
   ["2", "Strong scaling (Part 3)", "1, 2, 3 computers × 6 threads; same problem size", "Speedup, compute time and network time separately"],
   ["3", "Weak scaling", "100 masks per computer (100, 200, 300)", "Time per generation, efficiency"],
   ["4", "Fault tolerance", "Kill 1 worker, then 2 workers", "Extra time caused by the crash"],
   ["5", "Search quality", "GA vs greedy vs random search; two scoring methods; penalty 0, 0.01, 0.02, 0.05", "Score, number of features, test accuracy"]],
  [0.8, 3.4, 6.6, 4.7], center_cols=(0,))

# ================= 10. WORK PLAN =================
H1("10. Work Plan and Division of Work")
T("Who does what", ["Member", "Part 1 (design)", "Part 2 (8 to 14 Dec)", "Part 3 (15 to 21 Dec)"],
  [["Mahad (233523)", "Prototype, profiling, performance model", "C# thread scoring, scheduling tests, biggest-first order, second scoring method", "Strong and weak scaling, Karp-Flatt, comparison with predictions"],
   ["Mahateer (233539)", "Architecture, failure model, design comparison", "Socket messages, master task queue", "Heartbeats, re-sending lost tasks, checkpoint, live demo"],
   ["Wajahat (233559)", "Data generator, tests, report", "Known-answer tests, experiment scripts, CSV files and plots", "20-feature full search (design C), quality experiments, final report"]],
  [3.0, 3.8, 4.4, 4.3])
P("**Note on the change of topic.** Our first Part 1 report was about detecting brute-force attacks in server logs "
  "(Domain C). Our group has now chosen problem idea 5, feature selection. This report replaces the earlier one. We keep "
  "TCP sockets for communication, and we now write all code in C# (.NET), using the multithreading we studied in the course, and the same team roles. The brief's \"1 GB or 10 million records\" rule "
  "fits data-heavy problems; in our problem the work comes from the size of the search, not the size of the file. We will "
  "confirm this with the instructor at the design review.")

# ================= REFERENCES =================
H1("Tools Used and References")
P("**Tools:** C# with .NET 10 (System.Threading for threads, System.Net.Sockets for TCP), Python (standard library only) "
  "for the performance model and figures, and "
  "Claude (Anthropic) as a writing and coding assistant. Every number in this report comes from the scripts in our "
  "submitted *featsel* folder.")
refs = [
    "L. Breiman, J. Friedman, R. Olshen and C. Stone, *Classification and Regression Trees*. Wadsworth, 1984. Dataset: \"Waveform Database Generator (Version 2)\", UCI Machine Learning Repository, doi:10.24432/C56014.",
    "G. M. Amdahl, \"Validity of the single processor approach to achieving large scale computing capabilities,\" in *Proc. AFIPS Spring Joint Computer Conf.*, 1967, pp. 483–485.",
    "J. L. Gustafson, \"Reevaluating Amdahl's law,\" *Commun. ACM*, vol. 31, no. 5, pp. 532–533, 1988.",
    "A. H. Karp and H. P. Flatt, \"Measuring parallel processor performance,\" *Commun. ACM*, vol. 33, no. 5, pp. 539–543, 1990.",
    "Microsoft, \"Managed threading\" and \"System.Threading.Interlocked class,\" *.NET documentation*, learn.microsoft.com, 2024.",
    "I. Guyon and A. Elisseeff, \"An introduction to variable and feature selection,\" *J. Mach. Learn. Res.*, vol. 3, pp. 1157–1182, 2003.",
    "E. Cantú-Paz, *Efficient and Accurate Parallel Genetic Algorithms*. Kluwer, 2000.",
    "P. Pacheco and M. Malensek, *An Introduction to Parallel Programming*, 2nd ed. Morgan Kaufmann, 2021."]
for i, ref in enumerate(refs, 1):
    p = doc.add_paragraph(); p.alignment = WD_ALIGN_PARAGRAPH.LEFT
    p.paragraph_format.left_indent = Cm(0.9); p.paragraph_format.first_line_indent = Cm(-0.9)
    p.paragraph_format.space_after = Pt(3)
    r = p.add_run(f"[{i}]\t"); r.font.size = Pt(11)
    for j, part in enumerate(ref.split("*")):
        rr = p.add_run(part); rr.italic = (j % 2 == 1); rr.font.size = Pt(11)

doc.save("CCP_Part1_Design_Report.docx")
print("saved; tables:", TN[0], "figures:", FN[0])
