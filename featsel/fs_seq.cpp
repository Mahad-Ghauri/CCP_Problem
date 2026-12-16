// fs_seq.cpp - sequential baseline and profiling prototype for wrapper feature selection.
// Classifier: k-nearest neighbours (k = 5, Euclidean, ties broken by training-row index).
// Fitness(mask) = validation accuracy - LAMBDA * |mask| / 40. Test data is used only once, at the end.
//
// Usage:
//   ./fs_seq ga     data.csv [seed] [pop] [gens]   genetic algorithm (phase timing on stderr)
//   ./fs_seq greedy data.csv                       greedy forward selection
//   ./fs_seq costk  data.csv                       time of one evaluation vs number of features k
//   ./fs_seq base   data.csv                       baselines: all 40 features, features 1..21
#include <algorithm>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <unordered_map>
#include <vector>

using Clock = std::chrono::steady_clock;
static double ms(Clock::time_point a, Clock::time_point b) {
    return std::chrono::duration<double, std::milli>(b - a).count();
}

static const int D = 40, KNN = 5;
static const double LAMBDA = 0.02;
static const uint64_t ALL = (1ULL << D) - 1;

struct Set {             // column-major: x[f][i]
    int n = 0;
    std::vector<std::vector<float>> x;
    std::vector<int> y;
};
static Set TR, VA, TE;

// ---------- deterministic RNG (splitmix64) ----------
struct Rng {
    uint64_t s;
    explicit Rng(uint64_t seed) : s(seed) {}
    uint64_t u64() {
        uint64_t z = (s += 0x9E3779B97F4A7C15ULL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ULL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBULL;
        return z ^ (z >> 31);
    }
    double unif() { return (u64() >> 11) * (1.0 / 9007199254740992.0); }
    int below(int n) { return (int)(u64() % (uint64_t)n); }
};

// ---------- load, stratified 60/20/20 split (seed 7), standardise with train statistics ----------
static void load(const char* path) {
    FILE* f = std::fopen(path, "r");
    if (!f) { std::perror(path); std::exit(1); }
    std::vector<int> y;
    std::vector<std::vector<float>> rows;
    char line[4096];
    while (std::fgets(line, sizeof line, f)) {
        char* p = line;
        y.push_back((int)std::strtol(p, &p, 10));
        std::vector<float> r(D);
        for (int j = 0; j < D; j++) { p++; r[j] = std::strtof(p, &p); }
        rows.push_back(r);
    }
    std::fclose(f);
    Rng rng(7);
    std::vector<int> idx[3];
    for (int i = 0; i < (int)y.size(); i++) idx[y[i]].push_back(i);
    std::vector<int> tr, va, te;
    for (auto& v : idx) {
        for (int i = (int)v.size() - 1; i > 0; i--) std::swap(v[i], v[rng.below(i + 1)]);
        int a = (int)(v.size() * 0.6), b = (int)(v.size() * 0.8);
        tr.insert(tr.end(), v.begin(), v.begin() + a);
        va.insert(va.end(), v.begin() + a, v.begin() + b);
        te.insert(te.end(), v.begin() + b, v.end());
    }
    std::sort(tr.begin(), tr.end()); std::sort(va.begin(), va.end()); std::sort(te.begin(), te.end());
    double mean[D], sd[D];
    for (int j = 0; j < D; j++) {
        double s = 0, s2 = 0;
        for (int i : tr) { s += rows[i][j]; s2 += (double)rows[i][j] * rows[i][j]; }
        mean[j] = s / tr.size();
        sd[j] = std::max(1e-9, std::sqrt(s2 / tr.size() - mean[j] * mean[j]));
    }
    auto fill = [&](Set& S, const std::vector<int>& ids) {
        S.n = (int)ids.size();
        S.x.assign(D, std::vector<float>(S.n));
        S.y.resize(S.n);
        for (int k = 0; k < S.n; k++) {
            S.y[k] = y[ids[k]];
            for (int j = 0; j < D; j++) S.x[j][k] = (float)((rows[ids[k]][j] - mean[j]) / sd[j]);
        }
    };
    fill(TR, tr); fill(VA, va); fill(TE, te);
}

// ---------- the hotspot: kNN correct-count on set E using features in mask ----------
static int knn_correct(uint64_t mask, const Set& E) {
    std::vector<int> feats;
    for (int j = 0; j < D; j++) if (mask >> j & 1) feats.push_back(j);
    std::vector<float> dist(TR.n);
    int correct = 0;
    for (int v = 0; v < E.n; v++) {
        std::fill(dist.begin(), dist.end(), 0.0f);
        for (int j : feats) {
            const float xv = E.x[j][v];
            const float* t = TR.x[j].data();
            for (int i = 0; i < TR.n; i++) { float d = t[i] - xv; dist[i] += d * d; }
        }
        int bi[KNN]; float bd[KNN];  // 5 smallest, sorted, ties -> lower index
        int m = 0;
        for (int i = 0; i < TR.n; i++) {
            float d = dist[i];
            if (m == KNN && d >= bd[KNN - 1]) continue;
            int p = (m < KNN) ? m++ : KNN - 1;
            while (p > 0 && bd[p - 1] > d) { bd[p] = bd[p - 1]; bi[p] = bi[p - 1]; p--; }
            bd[p] = d; bi[p] = i;
        }
        int votes[3] = {0, 0, 0};
        for (int k = 0; k < KNN; k++) votes[TR.y[bi[k]]]++;
        int best = TR.y[bi[0]];  // tie -> class of the nearest neighbour among the tied classes
        for (int c = 0; c < 3; c++) if (votes[c] > votes[best]) best = c;
        if (best == E.y[v]) correct++;
    }
    return correct;
}

static long n_eval = 0, n_hit = 0;
static double t_eval = 0;
static std::unordered_map<uint64_t, int> cache;
static double fitness(uint64_t mask) {
    if (!mask) return -1.0;
    auto it = cache.find(mask);
    int c;
    if (it != cache.end()) { n_hit++; c = it->second; }
    else {
        auto a = Clock::now();
        c = knn_correct(mask, VA);
        t_eval += ms(a, Clock::now());
        n_eval++;
        cache.emplace(mask, c);
    }
    return (double)c / VA.n - LAMBDA * __builtin_popcountll(mask) / D;
}

static void report(const char* name, uint64_t m, double ttotal) {
    int k = __builtin_popcountll(m);
    std::printf("%s,mask=%010llx,k=%d,val_acc=%.4f,fitness=%.4f,test_acc=%.4f,evals=%ld,cache_hits=%ld,time_ms=%.1f\n",
                name, (unsigned long long)m, k, (double)knn_correct(m, VA) / VA.n, fitness(m),
                (double)knn_correct(m, TE) / TE.n, n_eval, n_hit, ttotal);
    std::printf("  features:");
    for (int j = 0; j < D; j++) if (m >> j & 1) std::printf(" x%d", j + 1);
    std::printf("\n");
}

int main(int argc, char** argv) {
    if (argc < 3) { std::fprintf(stderr, "usage: %s ga|greedy|costk|base data.csv [seed pop gens]\n", argv[0]); return 1; }
    std::string mode = argv[1];
    auto t0 = Clock::now();
    load(argv[2]);
    auto t1 = Clock::now();
    std::fprintf(stderr, "rows train/val/test = %d/%d/%d, load+split+scale = %.1f ms\n", TR.n, VA.n, TE.n, ms(t0, t1));

    if (mode == "costk") {  // cost model: one evaluation vs k, 5 reps, median
        std::printf("k,eval_ms_median\n");
        Rng rng(99);
        for (int k = 1; k <= D; k++) {
            std::vector<double> ts;
            for (int r = 0; r < 5; r++) {
                std::vector<int> p(D); for (int j = 0; j < D; j++) p[j] = j;
                for (int i = D - 1; i > 0; i--) std::swap(p[i], p[rng.below(i + 1)]);
                uint64_t m = 0; for (int j = 0; j < k; j++) m |= 1ULL << p[j];
                auto a = Clock::now(); volatile int c = knn_correct(m, VA); (void)c;
                ts.push_back(ms(a, Clock::now()));
            }
            std::sort(ts.begin(), ts.end());
            std::printf("%d,%.3f\n", k, ts[2]);
        }
        return 0;
    }
    if (mode == "base") {
        report("all40", ALL, 0);
        report("x1-x21", (1ULL << 21) - 1, 0);
        return 0;
    }
    if (mode == "greedy") {  // forward selection, stop when fitness stops improving
        auto a = Clock::now();
        uint64_t cur = 0; double fcur = -1;
        int step = 0;
        while (true) {
            uint64_t bestm = 0; double bestf = fcur;
            for (int j = 0; j < D; j++) if (!(cur >> j & 1)) {
                double f = fitness(cur | 1ULL << j);
                if (f > bestf) { bestf = f; bestm = cur | 1ULL << j; }
            }
            if (!bestm) break;
            cur = bestm; fcur = bestf; step++;
            std::fprintf(stderr, "step %d k=%d fitness=%.4f candidates=%d\n", step, step, fcur, D - step + 1);
        }
        report("greedy", cur, ms(a, Clock::now()));
        return 0;
    }
    // ---------- genetic algorithm ----------
    uint64_t seed = argc > 3 ? std::strtoull(argv[3], nullptr, 10) : 1;
    int POP = argc > 4 ? std::atoi(argv[4]) : 100, GENS = argc > 5 ? std::atoi(argv[5]) : 50;
    Rng rng(seed);
    double t_ops = 0;
    auto a = Clock::now();
    std::vector<uint64_t> pop(POP);
    for (auto& m : pop) { m = 0; for (int j = 0; j < D; j++) if (rng.unif() < 0.5) m |= 1ULL << j; }
    std::vector<double> fit(POP);
    std::printf("gen,best_fitness,best_k,new_evals\n");
    for (int g = 0; g <= GENS; g++) {
        long before = n_eval;
#ifdef _OPENMP
        {   // probe: evaluate this generation's uncached masks concurrently, then fill the cache in order
            std::vector<uint64_t> todo;
            for (auto m : pop) if (m && !cache.count(m) && std::find(todo.begin(), todo.end(), m) == todo.end()) todo.push_back(m);
            std::vector<int> res(todo.size());
            auto e0 = Clock::now();
            #pragma omp parallel for schedule(dynamic, 1)
            for (int i = 0; i < (int)todo.size(); i++) res[i] = knn_correct(todo[i], VA);
            t_eval += ms(e0, Clock::now());
            for (size_t i = 0; i < todo.size(); i++) { cache.emplace(todo[i], res[i]); n_eval++; }
        }
        for (int i = 0; i < POP; i++) { long h = n_hit; fit[i] = fitness(pop[i]); (void)h; }
#else
        for (int i = 0; i < POP; i++) fit[i] = fitness(pop[i]);  // <- the parallel part
#endif
        auto b = Clock::now();
        std::vector<int> ord(POP);
        for (int i = 0; i < POP; i++) ord[i] = i;
        std::sort(ord.begin(), ord.end(), [&](int x, int y) { return fit[x] != fit[y] ? fit[x] > fit[y] : pop[x] < pop[y]; });
        std::printf("%d,%.4f,%d,%ld\n", g, fit[ord[0]], __builtin_popcountll(pop[ord[0]]), n_eval - before);
        if (g == GENS) { t_ops += ms(b, Clock::now()); break; }
        auto tour = [&]() { int w = rng.below(POP); for (int t = 1; t < 3; t++) { int c = rng.below(POP); if (fit[c] > fit[w]) w = c; } return pop[w]; };
        std::vector<uint64_t> nxt = {pop[ord[0]], pop[ord[1]]};  // elitism: keep best 2
        while ((int)nxt.size() < POP) {
            uint64_t p1 = tour(), p2 = tour(), c = p1;
            if (rng.unif() < 0.9) { uint64_t mix = rng.u64() & ALL; c = (p1 & mix) | (p2 & ~mix); }
            for (int j = 0; j < D; j++) if (rng.unif() < 1.0 / D) c ^= 1ULL << j;
            nxt.push_back(c);
        }
        pop.swap(nxt);
        t_ops += ms(b, Clock::now());
    }
    double ttot = ms(a, Clock::now());
    int bi = 0; for (int i = 1; i < POP; i++) if (fit[i] > fit[bi] || (fit[i] == fit[bi] && pop[i] < pop[bi])) bi = i;
    std::fprintf(stderr, "PROFILE total_ms=%.1f eval_ms=%.1f ga_ops_ms=%.1f other_ms=%.1f evals=%ld hits=%ld\n",
                 ttot, t_eval, t_ops, ttot - t_eval - t_ops, n_eval, n_hit);
    report("ga", pop[bi], ttot);
    return 0;
}
