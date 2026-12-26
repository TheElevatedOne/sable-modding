// Native stubs in front of four functions of UnityPlayer.dll (Unity 2020.3.35f1), see src/Glider/Native/Arrivals.cs.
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

// ParticleSystem::Play(bool prewarm). A looping effect that is set to start as if it had been running for a while (the
// smoke over a camp fire) plays through the whole life of its particles inside this call, in steps as short as the
// physics step: 40 ms and more for a large one, in the frame in which its scenery arrives. While *spread is 1 such an
// effect starts empty and is noted, and Glider gets it there in small steps (Fixes/EffectWarmUp.cs).
static Ring *volatile cold = (void *)1;
static const volatile int32_t *volatile spread = (void *)1;
static void (__attribute__((ms_abi)) *volatile playInEngine)(void *self, uint8_t prewarm) = (void *)1;

EXPORT void EffectPlay(void *self, uint8_t prewarm)
{
    if (prewarm && *spread == 1)
    {
        const uint8_t *settings = *(const uint8_t *const *)((const char *)self + 0x40);
        const uint8_t *state = *(const uint8_t *const *)((const char *)self + 0x48);
        const uint8_t *modules = *(const uint8_t *const *)((const char *)self + 0x50);
        // What the engine asks before it does that work (warm up, looping, a start and not a resume), and only for an
        // effect that is stopped and starts no other effects: one that is started again while it plays stays the
        // engine's business.
        if (settings[0x36] && settings[0x35] && !state[0x20] && state[0xc] && *(const int32_t *)(state + 8) == 0 && !modules[0x11f8])
        {
            Note(cold, self);
            prewarm = 0;
        }
    }
    playInEngine(self, prewarm);
}
