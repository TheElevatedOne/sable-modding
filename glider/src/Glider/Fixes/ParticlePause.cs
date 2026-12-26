using System;
using System.Collections.Generic;
using Glider.Native;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace Glider.Fixes
{
    // The engine pauses looping particle effects that nobody sees, but only the simple ones and only if they are left
    // at "automatic". Most effects of Sable (dust on the dunes, wind) are set to always run: over a hundred of them do,
    // a dozen are in view. And those it does pause it makes up for: when one comes into view, the engine works through
    // all the time that was missed in that very frame, which takes 15 to 70 ms for a large one.
    //
    // This pauses all of them its own way. An effect that is paused has no particles to tell where it would be visible,
    // so while it runs Glider notes the space its particles take up; once that is known, it is paused while that space is
    // out of view and goes on from there before it comes into view.
    public sealed unsafe class ParticlePause : Optimization
    {
        public override string Category => "Rendering";
        public override string Name => "PauseUnseenParticles";
        public override string Description => "Particle effects that would run on out of sight pause, and go on when they come into view.";
        public override string Status => $"{paused} of {effects.Count} paused";

        // UnityPlayer.dll: the list of all running effects, and the engine's side of one.
        private const int RvaCull = 0x1BC7B0, RvaRunning = 0x19C9400;
        private const int OffId = 0x08, OffSettings = 0x40, OffState = 0x48;
        private const int SettingsLoops = 0x35, SettingsMode = 0x40, StateSimple = 0x21, StateNotSimple = 0x22;
        private const int Automatic = 0, CatchUp = 1, Pause = 2, Always = 3;

        private sealed class Effect
        {
            public ParticleSystem System;
            public GameObject Object;
            public Transform Place;
            public ParticleSystemRenderer Renderer;
            public IntPtr Ptr, ObjectPtr, PlacePtr, RendererPtr;
            public int Mode;                    // the game's own setting
            public int Runs;                    // the setting while it runs: the engine may not pause it itself
            public bool Paused;
            public Vector3 At, Min, Max;        // where it is, and the space its particles were seen in so far
            public Vector3 Middle, Room;        // the same space with some room for places they have not been to yet
            public float Known, Settles, Next;  // time spent looking, needed to look, of the next look
        }

        private readonly List<Effect> effects = new List<Effect>();
        private readonly HashSet<int> known = new HashSet<int>();
        private IntPtr running;
        private int cursor, paused;

        private static delegate* unmanaged[Cdecl]<IntPtr*, int, void> setMode;
        private static delegate* unmanaged[Cdecl]<IntPtr*, float> lifetime;
        private static delegate* unmanaged[Cdecl]<IntPtr*, byte> hasSubEmitters;

        protected internal override void Apply(GliderPlugin plugin)
        {
            running = EnginePatch.Function(RvaCull, 0x40, 0x130a148055e08f0) - RvaCull + RvaRunning;
            setMode = (delegate* unmanaged[Cdecl]<IntPtr*, int, void>)Engine.Resolve("ParticleSystem/MainModule::set_cullingMode_Injected");
            lifetime = (delegate* unmanaged[Cdecl]<IntPtr*, float>)Engine.Resolve("ParticleSystem/MainModule::get_startLifetimeMultiplier_Injected");
            hasSubEmitters = (delegate* unmanaged[Cdecl]<IntPtr*, byte>)Engine.Resolve("ParticleSystem/SubEmittersModule::get_enabled_Injected");
            Arrivals.Install();
            GliderDriver.OnUpdate(this, Tick);
        }

        protected override void Switched(bool on)
        {
            if (on) return;
            foreach (var e in effects)
            {
                if (!Engine.Alive(e.Ptr)) continue;
                if (e.Paused) Resume(e);
                if (e.Runs != e.Mode) Set(e, e.Mode);
            }
            effects.Clear(); known.Clear();     // found again when it is switched on
            paused = 0;
        }

        private void Tick()
        {
            Discover();
            if (!View.Exists || effects.Count == 0) return;
            float now = Engine.GameTime;
            for (int i = effects.Count - 1; i >= 0; i--)
            {
                var e = effects[i];
                if (!Engine.Alive(e.Ptr) || !Engine.Alive(e.ObjectPtr) || !Engine.Alive(e.RendererPtr))
                {
                    if (e.Paused) paused--;
                    effects[i] = effects[effects.Count - 1];
                    effects.RemoveAt(effects.Count - 1);
                    continue;
                }
                if (e.Paused)
                {
                    bool moved = Calc.Distance2(Engine.Position(e.PlacePtr), e.At) > 0.01f;
                    if (moved || InView(e)) { Resume(e); paused--; }
                    if (moved) e.Known = 0f;
                }
                else if (now >= e.Next && Engine.Active(e.ObjectPtr))
                {
                    e.Next = now + 0.25f;
                    if (EffectWarmUp.UnderWay(e.Ptr)) { e.Known = 0f; continue; }       // (not yet as large as it gets)
                    Look(e);
                    if (e.Known < e.Settles || InView(e) || Engine.Visible(e.RendererPtr)) continue;     // (seen by whatever camera)
                    Set(e, Pause);
                    e.Paused = true;
                    paused++;
                }
            }
        }

        // Effects are looked at when they start: one that is out of view then is paused by the engine in the next frame, and
        // gone from its list of running effects. The list is followed too, a few per frame, for those that started before
        // this was switched on.
        private void Discover()
        {
            while (Arrivals.Effects.Next(out var arrived, out bool lost) || lost)
                if (Engine.Alive(arrived)) Examine(*(IntPtr*)(arrived + 0x10));
            var list = *(IntPtr*)running;
            if (list == IntPtr.Zero) return;
            var items = *(IntPtr**)list;
            long count = *(long*)(list + 0x10);
            for (int i = 0; i < 12 && i < count; i++)
            {
                if (++cursor >= count) cursor = 0;
                Examine(items[cursor]);
            }
        }

        private void Examine(IntPtr system)
        {
            if (system == IntPtr.Zero || !known.Add(*(int*)(system + OffId))) return;
            byte* settings = *(byte**)(system + OffSettings), state = *(byte**)(system + OffState);
            int mode = *(int*)(settings + SettingsMode);
            bool engines = mode == CatchUp || (mode == Automatic && state[StateSimple] != 0 && state[StateNotSimple] == 0);
            if (settings[SettingsLoops] != 0 && mode != Pause) Add(*(int*)(system + OffId), mode, engines);
        }

        private void Add(int id, int mode, bool engines)
        {
            var ptr = Engine.Find(id);
            if (!Engine.Alive(ptr)) return;
            var system = new ParticleSystem(ptr);
            var renderer = system.GetComponent<ParticleSystemRenderer>();
            // An effect that throws a shadow, starts others or belongs to the player is left alone.
            if (renderer == null || renderer.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off || hasSubEmitters(&ptr) != 0) return;
            if (system.GetComponentInParent<SableCharacterController>() != null || system.GetComponentInParent<Vehicle>() != null) return;
            var e = new Effect { System = system, Object = system.gameObject, Place = system.transform, Renderer = renderer, Mode = mode, Runs = engines ? Always : mode };
            e.Ptr = ptr; e.ObjectPtr = e.Object.Pointer; e.PlacePtr = e.Place.Pointer; e.RendererPtr = renderer.Pointer;
            e.At = Engine.Position(e.PlacePtr);
            // (one that starts as if it had been running for long is as large as it gets at once)
            e.Settles = system.main.prewarm ? 2f : Math.Clamp(3f * lifetime(&ptr), 6f, 20f);
            effects.Add(e);
            if (e.Runs != mode) Set(e, e.Runs);
        }

        private static void Look(Effect e)
        {
            var at = Engine.Position(e.PlacePtr);
            if (Calc.Distance2(at, e.At) > 0.01f) { e.At = at; e.Known = 0f; }
            Engine.Bounds(e.RendererPtr, out var b);
            if (Calc.Zero(b.m_Extents)) return;
            bool first = e.Known == 0f;
            Grow(ref e.Min.x, ref e.Max.x, b.m_Center.x, b.m_Extents.x, first);
            Grow(ref e.Min.y, ref e.Max.y, b.m_Center.y, b.m_Extents.y, first);
            Grow(ref e.Min.z, ref e.Max.z, b.m_Center.z, b.m_Extents.z, first);
            e.Middle = new Vector3 { x = (e.Min.x + e.Max.x) * 0.5f, y = (e.Min.y + e.Max.y) * 0.5f, z = (e.Min.z + e.Max.z) * 0.5f };
            e.Room = new Vector3 { x = (e.Max.x - e.Min.x) * 0.65f + 3f, y = (e.Max.y - e.Min.y) * 0.65f + 3f, z = (e.Max.z - e.Min.z) * 0.65f + 3f };
            e.Known += 0.25f;
        }

        private static void Grow(ref float min, ref float max, float middle, float half, bool first)
        {
            min = first ? middle - half : Math.Min(min, middle - half);
            max = first ? middle + half : Math.Max(max, middle + half);
        }

        private static bool InView(Effect e) => View.Sees(e.Middle, e.Room);

        private static void Resume(Effect e)
        {
            e.Paused = false;
            Set(e, Always);                     // the engine starts it again only with this one
            if (e.Runs != Always) Set(e, e.Runs);
        }

        private static void Set(Effect e, int mode)
        {
            var ptr = e.Ptr;                    // a MainModule is just a reference to its effect
            setMode(&ptr, mode);
        }
    }
}
