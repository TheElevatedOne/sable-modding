// Native part of SkipTinyThings, see src/Glider/Fixes/TinyThings.cs (Unity 2020.3.35f1). UnityPlayer.dll calls an
// optional filter at the end of every job that looks for the renderers in view, and of every job that looks for those
// that cast shadows into it. The game sets none; this puts one there that drops meshes too small to be seen. Built by
// build.sh, like hierarchy.c.

#include <stddef.h>
#include <stdint.h>

#define EXPORT __attribute__((ms_abi, used))

typedef struct { int32_t *items; int32_t count, reserved; } IndexList;
typedef struct { float center[3], extents[3]; } Box;
typedef struct { const char *renderer; int32_t layer, lodGroupUnused; uint16_t lod; uint8_t lodMask, occludee; uint32_t flags; } Node;

// SceneCullingParameters begins like UnityEngine.Rendering.ScriptableCullingParameters.
typedef struct
{
    int32_t orthographic;
    struct { int32_t orthographic; float position[3], fieldOfView, size; int32_t pixelHeight; } lod;
    float planes[10][4];
    int32_t planeCount;
    uint32_t layers;
    uint64_t scenes;
    float layerDistances[32];
    int32_t layerMode;
    float matrix[16];                       // world to clip space, column by column
    float origin[3];                        // where the camera is
} Culling;
_Static_assert(offsetof(Culling, lod.pixelHeight) == 0x1C && offsetof(Culling, layers) == 0xC4 && offsetof(Culling, layerDistances) == 0xD0, "layout");
_Static_assert(offsetof(Culling, matrix) == 0x154 && offsetof(Culling, origin) == 0x194 && sizeof(Node) == 24, "layout");

enum { FilterInCulling = 0x278, UserInCulling = 0x280, FilterInContext = 0x100C0, UserInContext = 0x100C8 };
enum { KindInRenderer = 0xF0, MeshRenderer = 1, SkinnedMeshRenderer = 2 };

// Set by Glider: 1 / smallest size in pixels, squared, or 0 while the fix is off. Counted here: what was dropped.
typedef struct { volatile float strength; volatile uint32_t dropped; } Shared;
static Shared *volatile shared = (void *)1;

static __attribute__((ms_abi)) void Filter(const Node *nodes, const Box *boxes, IndexList *list, const Culling *c)
{
    if (c->orthographic | c->lod.orthographic) return;
    // How many pixels one metre is at a distance of one metre, squared; times 4, for extents are half a box.
    const float *m = c->matrix, *eye = c->origin;
    float height = (float)c->lod.pixelHeight;
    float strength = height * height * (m[1] * m[1] + m[5] * m[5] + m[9] * m[9]) * shared->strength;
    if (!(strength > 0)) return;
    int32_t *items = list->items, count = list->count, kept = 0;
    for (int32_t i = 0; i < count; i++)
    {
        int32_t item = items[i];
        const float *p = boxes[item].center, *e = boxes[item].extents;
        float x = p[0] - eye[0], y = p[1] - eye[1], z = p[2] - eye[2];
        if ((e[0] * e[0] + e[1] * e[1] + e[2] * e[2]) * strength < x * x + y * y + z * z)
        {
            // Particles grow only while they are in view: those stay, like everything else that isn't a mesh.
            const char *renderer = nodes[item].renderer;
            uint32_t kind = renderer ? *(const uint32_t *)(renderer + KindInRenderer) & 63 : 0;
            if (kind == MeshRenderer || kind == SkinnedMeshRenderer) continue;
        }
        items[kept++] = item;
    }
    list->count = kept;
    if (kept != count) __atomic_fetch_add(&shared->dropped, (uint32_t)(count - kept), __ATOMIC_RELAXED);
}

// ScriptableRenderContext::SetCullingPostprocessing: hands the filter on, if the game's pipeline has set one.
EXPORT void SetFilter(const char *context, char *culling)
{
    void *filter = *(void *const *)(context + FilterInContext), *user = *(void *const *)(context + UserInContext);
    if (!filter && shared->strength > 0) { filter = (void *)Filter; user = culling; }
    *(void **)(culling + FilterInCulling) = filter;
    *(void **)(culling + UserInCulling) = user;
}
