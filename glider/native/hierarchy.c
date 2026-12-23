// Native replacements for two functions of UnityPlayer.dll (Unity 2020.3.35f1), see src/Glider/Fixes/MoveLookup.cs.
//
// Built by build.sh into position-independent machine code for the Windows x64 calling convention. No library, no
// relocations, no static data.

#include <emmintrin.h>
#include <stdint.h>

#define EXPORT __attribute__((ms_abi, used))

// A root object with everything below it. All arrays have one entry per slot; slots in use are chained through
// `next` and `prev` in depth-first order from slot 0, free ones likewise from `firstFree`.
typedef struct
{
    uint8_t fence[0x10];
    uint32_t capacity;              // 0x10
    int32_t firstFree;              // 0x14
    void *local;                    // 0x18
    int32_t *parent;                // 0x20
    uint32_t *deepChildCount;       // 0x28
    void **transforms;              // 0x30
    int32_t queueIndex;             // 0x38
    uint64_t anyChanged;            // 0x40  all of `changed` together
    uint64_t *changed;              // 0x48  per slot: the systems that have yet to hear that it moved
    uint64_t *interested;           // 0x50
    uint64_t anyInterested;         // 0x58
    uint32_t *hierarchyInterested;  // 0x60
    uint8_t *lateLatch;             // 0x68
    int32_t *next;                  // 0x70
    int32_t *prev;                  // 0x78
    int32_t label;                  // 0x80
    uint32_t clean;                 // 0x84  padding in the engine, 0 in a new hierarchy
} Hierarchy;

#define CLEAN 0x47444C52            // the free slots of this hierarchy have no bits left in `changed`

typedef struct { Hierarchy *hierarchy; int32_t index; int32_t pad; } Access;
typedef struct { uint32_t start, pad0, count, pad1; uint64_t reserved; } Block;     // `count` becomes the result

typedef void (__attribute__((ms_abi)) *Report)(void *user, uint32_t job, const Access *moved, const uint64_t *systems, uint32_t count);

EXPORT void FreeSlots(Hierarchy *h, int32_t first, int32_t last)
{
    // The engine leaves the bits of freed slots as they were.
    for (int32_t i = first; i != -1; i = h->next[i])
    {
        h->changed[i] = 0;
        if (i == last) break;
    }
    int32_t old = h->firstFree;
    h->firstFree = first;
    h->next[last] = old;
    if (old != -1) h->prev[old] = last;
}

// Filled in by Glider: the engine's own function, by way of a copy of its first instructions.
static Hierarchy *(__attribute__((ms_abi)) *volatile createInEngine)(uint32_t capacity, int32_t label) = (void *)1;

EXPORT Hierarchy *CreateHierarchy(uint32_t capacity, int32_t label)
{
    // The engine leaves `changed` of slots that are not used yet as the memory was.
    Hierarchy *h = createInEngine(capacity, label);
    for (uint32_t i = 0; i < capacity; i++) h->changed[i] = 0;
    h->clean = CLEAN;
    return h;
}

// The first slot from i on that has any of the wanted bits, or n.
static inline uint32_t NextChanged(const uint64_t *changed, uint32_t i, uint32_t n, uint64_t wanted)
{
    __m128i mask = _mm_set1_epi64x((int64_t)wanted), zero = _mm_setzero_si128();
    for (; i < n && (i & 7); i++) if (changed[i] & wanted) return i;
    for (; i + 8 <= n; i += 8)
    {
        const __m128i *p = (const __m128i *)(changed + i);
        __m128i any = _mm_or_si128(_mm_or_si128(_mm_loadu_si128(p), _mm_loadu_si128(p + 1)), _mm_or_si128(_mm_loadu_si128(p + 2), _mm_loadu_si128(p + 3)));
        if (_mm_movemask_epi8(_mm_cmpeq_epi8(_mm_and_si128(any, mask), zero)) != 0xFFFF) break;
    }
    for (; i < n; i++) if (changed[i] & wanted) return i;
    return n;
}

typedef struct
{
    Access moved[32];
    uint64_t systems[32];
    uint32_t count, job;
    Report report;
    void *user;
} Batch;

static inline void Add(Batch *b, Hierarchy *h, int32_t slot, uint64_t bits)
{
    b->moved[b->count].hierarchy = h;
    b->moved[b->count].index = slot;
    b->systems[b->count] = bits;
    if (++b->count < 32) return;
    b->report(b->user, b->job, b->moved, b->systems, 32);
    b->count = 0;
}

// Job of TransformChangeDispatch::GetAndClearChangedAsBatchedJobs: tells the caller which of the objects in a part of
// the queued hierarchies have moved, for the systems it asks for. The engine walks the chain of all slots of a
// hierarchy even if a single object in it moved; this looks through the bits themselves, eight at a time.
EXPORT void CollectMoved(void **task)
{
    uint8_t *data = task[0];
    uint32_t job = *(uint32_t *)(task + 1);
    uint64_t wanted = *(uint64_t *)(data + 0x08), dropped = *(uint64_t *)(data + 0x1B0);
    Hierarchy **queue = **(Hierarchy ****)(data + 0x10);
    Block *block = (Block *)(data + 0x18) + job;
    uint32_t start = block->start, count = block->count, kept = 0;
    Batch b;
    b.count = 0; b.job = job;
    b.user = *(void **)(data + 0x1A0);
    b.report = *(Report *)(data + 0x1A8);

    for (uint32_t k = 0; k < count; k++)
    {
        Hierarchy *h = queue[start + k];
        uint64_t any = h->anyChanged & ~dropped;
        if (any & wanted)
        {
            uint64_t *changed = h->changed;
            const int32_t *next = h->next, *prev = h->prev;
            if (h->clean == CLEAN)
            {
                uint32_t n = h->capacity;
                for (uint32_t i = 0; (i = NextChanged(changed, i, n, wanted)) < n; i++)
                {
                    // Parents before children, as in the engine: whatever follows a moved object in the chain is
                    // reported along with it, from the start of that stretch.
                    int32_t before = prev[i];
                    if (before != -1 && (changed[before] & wanted)) continue;
                    for (int32_t slot = (int32_t)i; slot != -1; slot = next[slot])
                    {
                        uint64_t bits = changed[slot] & wanted;
                        if (!bits) break;
                        changed[slot] &= ~wanted;
                        Add(&b, h, slot, bits);
                    }
                }
            }
            else
            {
                // Made before Glider was there: the engine's way.
                for (int32_t slot = 0; slot != -1; slot = next[slot])
                {
                    uint64_t bits = changed[slot] & wanted;
                    if (!bits) continue;
                    changed[slot] &= ~wanted;
                    Add(&b, h, slot, bits);
                }
            }
            any &= ~wanted;
            h->anyChanged = any;
        }
        if (any == 0) h->queueIndex = -1;
        else
        {
            h->queueIndex = -2;
            queue[start + kept++] = h;
        }
    }
    if (b.count) b.report(b.user, job, b.moved, b.systems, b.count);
    *(uint64_t *)&block->count = kept;
}
