// gen_waveform.cpp - Breiman's waveform generator, version 2 (40 features: 21 signal + 19 pure noise).
// Same construction as the UCI "Waveform Database Generator (Version 2)", re-implemented with a
// fixed, portable RNG so every dataset is reproducible from (rows, seed).
// Usage: ./gen_waveform <rows> <seed> <out.csv>
// Output: CSV, no header; column 0 = class (0,1,2), columns 1..40 = features x1..x40.
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>

static uint64_t s;
static uint64_t next_u64() {  // splitmix64
    uint64_t z = (s += 0x9E3779B97F4A7C15ULL);
    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ULL;
    z = (z ^ (z >> 27)) * 0x94D049BB133111EBULL;
    return z ^ (z >> 31);
}
static double unif() { return (next_u64() >> 11) * (1.0 / 9007199254740992.0); }
static double gauss() {  // Box-Muller
    double u1 = unif(), u2 = unif();
    if (u1 < 1e-300) u1 = 1e-300;
    return std::sqrt(-2.0 * std::log(u1)) * std::cos(6.283185307179586 * u2);
}

int main(int argc, char** argv) {
    if (argc != 4) { std::fprintf(stderr, "usage: %s rows seed out.csv\n", argv[0]); return 1; }
    long rows = std::atol(argv[1]);
    s = std::strtoull(argv[2], nullptr, 10);
    FILE* f = std::fopen(argv[3], "w");
    if (!f) { std::perror("open"); return 1; }
    double h[3][21];  // the three base triangular waves, peaks at t = 11, 7, 15 (1-based)
    for (int t = 1; t <= 21; t++) {
        h[0][t - 1] = std::fmax(6.0 - std::fabs(t - 11.0), 0.0);
        h[1][t - 1] = std::fmax(6.0 - std::fabs(t - 7.0), 0.0);
        h[2][t - 1] = std::fmax(6.0 - std::fabs(t - 15.0), 0.0);
    }
    const int pairA[3] = {0, 0, 1}, pairB[3] = {1, 2, 2};  // class c mixes waves pairA[c] and pairB[c]
    for (long r = 0; r < rows; r++) {
        int c = (int)(next_u64() % 3);
        double u = unif();
        std::fprintf(f, "%d", c);
        for (int t = 0; t < 21; t++)
            std::fprintf(f, ",%.4f", u * h[pairA[c]][t] + (1 - u) * h[pairB[c]][t] + gauss());
        for (int t = 21; t < 40; t++) std::fprintf(f, ",%.4f", gauss());  // x22..x40: irrelevant noise
        std::fputc('\n', f);
    }
    std::fclose(f);
    return 0;
}
