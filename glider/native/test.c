// Compares CollectMoved with a transcription of the engine's function on random hierarchies: gcc -O2 -mno-red-zone
// -fno-strict-aliasing test.c -o test && ./test (Linux; the functions keep the Windows calling convention).
#include "hierarchy.c"
#include "tiny.c"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

typedef struct { Hierarchy *h; int32_t index; uint64_t bits; uint32_t job; } Seen;
static Seen seen[2][400000]; static uint32_t seenCount[2]; static int into;

static __attribute__((ms_abi)) void Collect(void *user, uint32_t job, const Access *a, const uint64_t *s, uint32_t n)
{
    if (user != (void *)0x1234 || n == 0 || n > 32) { puts("bad call"); exit(1); }
    for (uint32_t i = 0; i < n; i++) seen[into][seenCount[into]++] = (Seen){ a[i].hierarchy, a[i].index, s[i], job };
}

static __attribute__((ms_abi, noinline)) void Engine(void **task)
{
    uint8_t *data = task[0]; uint32_t job = *(uint32_t *)(task + 1);
    uint64_t wanted = *(uint64_t *)(data + 8);
    Block *block = (Block *)(data + 0x18) + job;
    Hierarchy **queue = **(Hierarchy ****)(data + 0x10);
    uint32_t start = block->start, end = start + block->count, kept = 0, n = 0;
    Access acc[32]; uint64_t sys[32];
    Report report = *(Report *)(data + 0x1A8); void *user = *(void **)(data + 0x1A0);
    for (uint32_t k = start; k < end; k++)
    {
        Hierarchy *h = queue[k];
        uint64_t any = ~*(uint64_t *)(data + 0x1B0) & h->anyChanged;
        if (wanted & any)
        {
            int32_t i = 0;
            do {
                uint64_t v = h->changed[i], b = v & wanted;
                if (b) { h->changed[i] = v & ~wanted; acc[n] = (Access){ h, i, 0 }; sys[n] = b; if (++n == 32) { report(user, job, acc, sys, 32); n = 0; } }
                i = h->next[i];
            } while (i != -1);
            any &= ~wanted; h->anyChanged = any;
        }
        if (!any) h->queueIndex = -1; else { h->queueIndex = -2; queue[start + kept++] = h; }
    }
    if (n) report(user, job, acc, sys, n);
    *(uint64_t *)&block->count = kept;
}

static uint64_t rnd(void) { static uint64_t x = 88172645463325252ull; x ^= x << 13; x ^= x >> 7; x ^= x << 17; return x; }

// Slots 0..used-1 in a random or sequential chain, the rest free; `moved` runs of moved objects.
static Hierarchy *Make(uint32_t cap, uint32_t used, int shuffled, int runs, int clean, uint64_t bitsMask)
{
    Hierarchy *h = calloc(1, sizeof *h);
    h->capacity = cap; h->changed = calloc(cap, 8); h->next = malloc(cap * 4); h->prev = malloc(cap * 4);
    int32_t *order = malloc(cap * 4);
    for (uint32_t i = 0; i < cap; i++) order[i] = i;
    if (shuffled) for (uint32_t i = cap - 1; i > 1; i--) { uint32_t j = 1 + rnd() % i; int32_t t = order[i]; order[i] = order[j]; order[j] = t; }
    for (uint32_t i = 0; i < cap; i++)
    {
        h->next[order[i]] = i + 1 == used || i + 1 == cap ? -1 : order[i + 1];
        h->prev[order[i]] = i == 0 || i == used ? -1 : order[i - 1];
    }
    h->firstFree = used < cap ? order[used] : -1;
    for (int r = 0; r < runs; r++)
    {
        uint32_t at = rnd() % used, len = 1 + rnd() % 40;
        for (uint32_t i = at; i < at + len && i < used; i++) { uint64_t b = rnd() & rnd() & bitsMask; h->changed[order[i]] |= b; h->anyChanged |= b; }
    }
    if (!clean) for (uint32_t i = used; i < cap; i++) h->changed[order[i]] = rnd();      // stale bits of free slots
    h->clean = clean ? CLEAN : 0;
    h->queueIndex = rnd() % 100;
    free(order);
    return h;
}

static Hierarchy *Copy(const Hierarchy *a)
{
    Hierarchy *h = malloc(sizeof *h); *h = *a;
    h->changed = memcpy(malloc(a->capacity * 8), a->changed, a->capacity * 8);
    return h;
}

static int ByPlace(const void *x, const void *y)
{
    const Seen *a = x, *b = y;
    if (a->h != b->h) return a->h < b->h ? -1 : 1;
    return a->index - b->index;
}

static double Now(void) { struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return t.tv_sec * 1e6 + t.tv_nsec / 1e3; }

static float Random(float from, float to) { return from + (to - from) * (float)(rnd() % 100000) / 100000.f; }

// The filter against the size worked out the long way: the angle a box fills, in pixels of a picture `height` high.
static int TestTiny(void)
{
    enum { N = 6000 };
    static char renderers[N][0x100], context[0x100D0], culling[0x290];
    static Node nodes[N]; static Box boxes[N]; static int32_t items[N], all[N];
    static Shared data; shared = &data;
    uint32_t droppedTotal = 0, close = 0; double time = 0;
    for (int round = 0; round < 300; round++)
    {
        Culling *c = (Culling *)culling;
        double fov = Random(8, 90) * M_PI / 180, pixels = Random(0.5f, 8), scale = 1 / tan(fov / 2);
        // A camera turned some way: the second row of its matrix is its up direction, as long as `scale`.
        double yaw = Random(0, 6.28f), pitch = Random(-1.5f, 1.5f);
        double up[3] = { sin(pitch) * sin(yaw), cos(pitch), sin(pitch) * cos(yaw) };
        for (int i = 0; i < 16; i++) c->matrix[i] = Random(-1, 1);
        for (int i = 0; i < 3; i++) { c->matrix[1 + 4 * i] = (float)(up[i] * scale); c->origin[i] = Random(-4000, 4000); }
        c->lod.pixelHeight = 400 + (int)(rnd() % 2000);
        c->orthographic = c->lod.orthographic = 0;
        data.strength = (float)(1 / (pixels * pixels));
        int count = 1 + (int)(rnd() % N), kept = 0; uint32_t before = data.dropped;
        for (int i = 0; i < count; i++)
        {
            nodes[i].renderer = renderers[i];
            *(uint32_t *)(renderers[i] + KindInRenderer) = (uint32_t)rnd() << 6 | (rnd() % 4 ? 1 : rnd() % 16);
            for (int k = 0; k < 3; k++) { boxes[i].center[k] = c->origin[k] + Random(-900, 900); boxes[i].extents[k] = Random(0, 1.5f); }
            items[i] = all[i] = i;
        }
        SetFilter(context, culling);
        void (__attribute__((ms_abi)) *filter)(const Node *, const Box *, IndexList *, const Culling *) = *(void **)(culling + FilterInCulling);
        if (filter != Filter || *(void **)(culling + UserInCulling) != culling) { puts("no filter"); return 1; }
        IndexList list = { items, count, count };
        double t0 = Now(); filter(nodes, boxes, &list, *(void **)(culling + UserInCulling)); time += Now() - t0;
        for (int i = 0; i < count; i++)
        {
            double e = 0, d = 0;
            for (int k = 0; k < 3; k++) { double a = boxes[i].extents[k], b = (double)boxes[i].center[k] - c->origin[k]; e += a * a; d += b * b; }
            double size = 2 * sqrt(e) / sqrt(d) * scale * c->lod.pixelHeight / 2;
            uint32_t kind = *(uint32_t *)(renderers[i] + KindInRenderer) & 63;
            int keep = size >= pixels || (kind != 1 && kind != 2), is = kept < list.count && items[kept] == i;
            if (is) kept++;
            if (keep != is) { if (fabs(size / pixels - 1) < 1e-4) { close++; continue; } printf("box %d of %.4f pixels: %d instead of %d\n", i, size, is, keep); return 1; }
        }
        if (kept != list.count || data.dropped - before != (uint32_t)(count - kept)) { puts("wrong count"); return 1; }
        droppedTotal += (uint32_t)(count - kept);
        // Without a perspective there is no distance to go by, and a filter of the game comes first.
        c->lod.orthographic = 1; list = (IndexList){ all, count, count }; filter(nodes, boxes, &list, c);
        if (list.count != count) { puts("orthographic camera filtered"); return 1; }
        *(void **)(context + FilterInContext) = context; *(void **)(context + UserInContext) = nodes; SetFilter(context, culling);
        if (*(void **)(culling + FilterInCulling) != context || *(void **)(culling + UserInCulling) != nodes) { puts("the game's filter lost"); return 1; }
        *(void **)(context + FilterInContext) = *(void **)(context + UserInContext) = 0; data.strength = 0; SetFilter(context, culling);
        if (*(void **)(culling + FilterInCulling) || *(void **)(culling + UserInCulling)) { puts("filter while off"); return 1; }
    }
    printf("tiny things: %u dropped as they should be (%u on the edge), %.1f us a round\n", droppedTotal, close, time / 300);
    return 0;
}

int main(void)
{
    if (TestTiny()) return 1;
    uint32_t total = 0;
    for (int round = 0; round < 3000; round++)
    {
        enum { N = 12 };
        Hierarchy *a[N], *b[N], *qa[N], *qb[N];
        for (int i = 0; i < N; i++)
        {
            uint32_t cap = 1 + rnd() % 700, used = rnd() % 3 ? 1 + rnd() % cap : cap;
            a[i] = Make(cap, used, rnd() & 1, rnd() % 6, rnd() % 4 != 0, rnd() & 1 ? ~0ull : 0xFFFF); b[i] = Copy(a[i]); qa[i] = a[i]; qb[i] = b[i];
        }
        uint8_t da[0x1C0] = {0}, db[0x1C0];
        Hierarchy **pa = qa, **pb = qb;
        *(uint64_t *)(da + 8) = rnd() & rnd(); *(uint64_t *)(da + 0x1B0) = rnd() & rnd() & rnd();
        *(void **)(da + 0x1A0) = (void *)0x1234; *(Report *)(da + 0x1A8) = Collect;
        Block *blocks = (Block *)(da + 0x18); blocks[0].start = 0; blocks[0].count = 5; blocks[1].start = 5; blocks[1].count = 7; blocks[2].start = 3; blocks[2].count = 0;
        memcpy(db, da, sizeof da);
        *(void **)(da + 0x10) = &pa; *(void **)(db + 0x10) = &pb;
        seenCount[0] = seenCount[1] = 0;
        for (uint64_t j = 0; j < 3; j++) { void *ta[2] = { da, (void *)j }, *tb[2] = { db, (void *)j }; into = 0; Engine(ta); into = 1; CollectMoved(tb); }
        if (memcmp(da + 0x18, db + 0x18, 0x48)) { puts("different counts"); return 1; }
        for (int i = 0; i < N; i++)
        {
            if (a[i]->anyChanged != b[i]->anyChanged || a[i]->queueIndex != b[i]->queueIndex || memcmp(a[i]->changed, b[i]->changed, a[i]->capacity * 8)) { puts("different state"); return 1; }
            int x = -1, y = -1; for (int j = 0; j < N; j++) { if (qa[i] == a[j]) x = j; if (qb[i] == b[j]) y = j; } if (x != y) { puts("different queue"); return 1; }
        }
        // Moved neighbours keep their order: a slot is never reported after the one that follows it in the chain.
        for (uint32_t i = 1; i < seenCount[1]; i++) if (seen[1][i].h == seen[1][i - 1].h && seen[1][i - 1].h->prev[seen[1][i - 1].index] == seen[1][i].index) { puts("child first"); return 1; }
        for (int s = 0; s < 2; s++) for (uint32_t i = 0; i < seenCount[s]; i++) for (int j = 0; j < N; j++) if (seen[s][i].h == (s ? b[j] : a[j])) { seen[s][i].h = (Hierarchy *)(uintptr_t)(j + 1); break; }
        qsort(seen[0], seenCount[0], sizeof(Seen), ByPlace); qsort(seen[1], seenCount[1], sizeof(Seen), ByPlace);
        if (seenCount[0] != seenCount[1]) { printf("different number: %u %u\n", seenCount[0], seenCount[1]); return 1; }
        for (uint32_t i = 0; i < seenCount[0]; i++) if (seen[0][i].h != seen[1][i].h || seen[0][i].index != seen[1][i].index || seen[0][i].bits != seen[1][i].bits || seen[0][i].job != seen[1][i].job) { puts("different objects"); return 1; }
        total += seenCount[0];
        for (int i = 0; i < N; i++) { free(a[i]->next); free(a[i]->prev); free(a[i]->changed); free(a[i]); free(b[i]->changed); free(b[i]); }
    }
    printf("same results: 3000 rounds, %u moved objects\n", total);

    for (int shuffled = 0; shuffled < 2; shuffled++)
    {
        Hierarchy *h = Make(24000, 20000, shuffled, 5, 1, 0xFF); uint64_t *was = memcpy(malloc(24000 * 8), h->changed, 24000 * 8), any = h->anyChanged;
        double t[2] = { 0, 0 };
        for (int r = 0; r < 400; r++) for (int s = 0; s < 2; s++)
        {
            memcpy(h->changed, was, 24000 * 8); h->anyChanged = any;
            Hierarchy *q[1] = { h }, **p = q; uint8_t d[0x1C0] = {0}; void *task[2] = { d, 0 };
            *(uint64_t *)(d + 8) = 0xFF; *(void **)(d + 0x10) = &p; ((Block *)(d + 0x18))->count = 1; *(void **)(d + 0x1A0) = (void *)0x1234; *(Report *)(d + 0x1A8) = Collect;
            into = s; seenCount[s] = 0; double t0 = Now(); if (s) CollectMoved(task); else Engine(task); t[s] += Now() - t0;
        }
        printf("20000 objects, %s: engine %.1f us, new %.1f us\n", shuffled ? "shuffled" : "in order", t[0] / 400, t[1] / 400);
    }
    return 0;
}
