// Native stubs in front of three functions of UnityPlayer.dll (Unity 2020.3.35f1), see src/Glider/Native/Arrivals.cs.
// They note the instance id of every animator that is switched on, of every rigidbody that wakes up and of every particle
// effect that starts, so that nobody has to search the whole world for new ones. Built by build.sh, like hierarchy.c.

#include <stdint.h>

#define EXPORT __attribute__((ms_abi, used))
#define SIZE 8192

typedef struct { uint32_t count, reserved; int32_t ids[SIZE]; } Ring;

// Filled in by Glider: where to note them, and the engine's own functions (a copy of their first instructions).
static Ring *volatile animators = (void *)1, *volatile bodies = (void *)1, *volatile effects = (void *)1;
static void (__attribute__((ms_abi)) *volatile animatorInEngine)(void *self) = (void *)1;
static void (__attribute__((ms_abi)) *volatile bodyInEngine)(void *self, int32_t mode) = (void *)1;
static void (__attribute__((ms_abi)) *volatile effectInEngine)(void *self) = (void *)1;

static inline void Note(Ring *ring, const void *object)
{
    ring->ids[ring->count % SIZE] = *(const int32_t *)((const char *)object + 8);
    ring->count++;
}

EXPORT void AnimatorAdded(void *self)
{
    Note(animators, self);
    animatorInEngine(self);
}

EXPORT void BodyAwake(void *self, int32_t mode)
{
    Note(bodies, self);
    bodyInEngine(self, mode);
}

EXPORT void EffectAdded(void *self)
{
    Note(effects, self);
    effectInEngine(self);
}
