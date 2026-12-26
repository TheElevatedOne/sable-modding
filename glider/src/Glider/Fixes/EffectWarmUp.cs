using System;
using System.Collections.Generic;
using System.Diagnostics;
using Glider.Native;
using UnityEngine;

namespace Glider.Fixes
{
    // The smoke over a camp fire is set to start as if it had been burning for a while. When its scenery arrives, the
    // engine plays through the whole life of its particles in that frame: 45 seconds of smoke take 30 to 70 ms, the
    // more the faster the game runs, because Sable ties the length of a step to the frame rate. On a ride past a camp
    // that is the longest frame there is. Dust on the dunes and gusts of wind start the same way, three or four of them
    // every second of a ride, one or two milliseconds each.
    //
    // Here such an effect starts empty and unseen, plays through that time in the engine's own steps, a small share of
    // a frame at a time, and is shown when it is where the engine would have put it: a few frames later, half a second
    // for the largest, while its scenery is still far away. Near the player, in a cutscene and while a screen hides the
    // world, all of it is done at once, as in the game.
    //
    // The engine's steps: an effect with more than 10 seconds to play through takes whole seconds until 5 are left, one
    // with 5 to 10 seconds fifths of a second, and only the last 5 seconds are played in the short steps of a running
    // effect. Smoke that drifts in the wind looks different after long steps, so they are taken here exactly like that.
    public sealed unsafe class EffectWarmUp : Optimization
    {
        public override string Category => "Streaming";
        public override string Name => "SpreadEffectWarmUp";
        public override string Description => "Effects that start as if they had been running for a while, like the smoke over a fire, get there over a few frames while they are far away, instead of in one long frame.";
        public override string Status => $"{inSteps} over {Math.Max(1, frames) / Math.Max(1, inSteps)} frames each, {atOnce} at once, {spentMs:0.0} ms in all (longest step {worstMs:0.00} ms)"
                                         + (warming.Count > 0 ? $", {warming.Count} under way" : "");

        private const float Share = 0.15f, LeastMs = 0.3f, MostMs = 2.5f;   // of a frame's time, for all that are under way
        private const float Near = 60f;                                     // metres: closer than this it is done at once
        private const float Latest = 0.5f;                                  // seconds after its start by which an effect is there
        private const float FirstChunk = 0.16f, LeastChunk = 0.04f;         // seconds of the effect's time in one go (a step is 0.02)

        // The engine's side of an effect (UnityPlayer.dll; Arrivals checks that it is the one this was written for).
        private const int OffSettings = 0x40, OffState = 0x48, SettingsDuration = 0x28, SettingsSpeed = 0x2c, SettingsUnscaled = 0x38;

        private sealed class Warm
        {
            public ParticleSystem System;
            public IntPtr Ptr, ObjectPtr, PlacePtr, RendererPtr;
            public int Long;                    // long steps still to take,
            public float LongStep;              // and how long one is, in seconds of ours
            public float Left;                  // after them: seconds still to play through in short steps
            public float Chunk;                 // how many of them the last step played through,
            public long Took;                   // and how long that took
            public bool Unscaled;               // runs on while the game is paused
            public int Frames;
            public long Ticks;
            public float Since;                 // when it started
            public float Whole, Distance;       // for the log: seconds played through, metres away at the start
        }

        private static readonly HashSet<IntPtr> underWay = new HashSet<IntPtr>();

        // An effect that is not yet where it will be: nobody should judge its size.
        internal static bool UnderWay(IntPtr system) => underWay.Count > 0 && underWay.Contains(system);

        private readonly List<Warm> warming = new List<Warm>();
        private int inSteps, atOnce, frames;
        private float usual = 1f / 60f;
        private double spentMs, worstMs;

        private static delegate* unmanaged[Cdecl]<IntPtr*, float> lifetime;
        private static delegate* unmanaged[Cdecl]<float> longestStep;
        private static delegate* unmanaged[Cdecl]<float, void> setLongestStep;
        private static delegate* unmanaged[Cdecl]<IntPtr> clock;    // the engine's keeper of time, and where in it the longest step is
        private static int offLongestStep;

        protected internal override void Apply(GliderPlugin plugin)
        {
            lifetime = (delegate* unmanaged[Cdecl]<IntPtr*, float>)Engine.Resolve("ParticleSystem/MainModule::get_startLifetimeMultiplier_Injected");
            longestStep = (delegate* unmanaged[Cdecl]<float>)Engine.Resolve("Time::get_maximumParticleDeltaTime");
            setLongestStep = (delegate* unmanaged[Cdecl]<float, void>)Engine.Resolve("Time::set_maximumParticleDeltaTime");
            // The engine's routine won't set it below the length of a physics step, which in Sable is the length of the
            // last frame: after a long frame the old value could not be put back. Its reader shows where the value is:
            // sub rsp, 28h; call (the keeper); movss xmm0, [rax + offset].
            byte* read = (byte*)longestStep;
            if (read != null && *(uint*)read == 0x28EC8348 && read[4] == 0xE8 && *(uint*)(read + 9) == 0x80100FF3)
            {
                clock = (delegate* unmanaged[Cdecl]<IntPtr>)(read + 9 + *(int*)(read + 5));
                offLongestStep = *(int*)(read + 13);
            }
            Arrivals.Install();
            if (!Arrivals.Cold.Available) throw new InvalidOperationException("the engine's code that starts effects is not the one this was written for");
            Cutscene.Watch();
            GliderDriver.OnUpdate(this, Tick);
        }

        protected override void Switched(bool on)
        {
            Arrivals.SpreadWarmUp = on;
            if (on) return;
            // Those that started empty must not stay so.
            while (Arrivals.Cold.Next(out var arrived, out bool lost) || lost)
                if (Engine.Alive(arrived)) Begin(arrived);
            foreach (var w in warming)
            {
                try { if (Usable(w)) Finish(w); else Show(w); }
                catch (Exception e) { GliderPlugin.Instance?.Log.LogWarning($"{Name}: {e.Message}"); }
            }
            warming.Clear(); underWay.Clear();
        }

        private void Tick()
        {
            while (Arrivals.Cold.Next(out var arrived, out bool lost) || lost)
                if (Engine.Alive(arrived)) Begin(arrived);
            // How long a frame takes these days: one long frame doesn't earn the next one a larger share.
            float delta = Engine.Delta, scaled = delta * Engine.TimeScale;
            usual += (Math.Min(delta, usual * 1.5f) - usual) * 0.1f;
            if (warming.Count == 0) return;

            // All at once when the picture changes in a way nobody can foresee, or nobody sees it.
            bool hurry = !View.Exists || View.Jumped || Cutscene.Playing || Loading();
            long start = Stopwatch.GetTimestamp(), budget = (long)(Math.Clamp(usual * 1000f * Share, LeastMs, MostMs) * Stopwatch.Frequency / 1000.0);
            float clock = Engine.Now;
            // One after the other: the first gets what there is, the next what is left of it.
            for (int i = 0; i < warming.Count; i++)
            {
                var w = warming[i];
                if (!Usable(w)) { Show(w); Remove(i--); continue; }             // gone, switched off or stopped by the game
                w.Left += w.Unscaled ? delta : scaled;                          // (the time that passes meanwhile is missed too)
                w.Whole += w.Unscaled ? delta : scaled;
                w.Frames++;
                long now = Stopwatch.GetTimestamp();
                bool steps = !hurry && Calc.Distance2(Engine.Position(w.PlacePtr), View.Eye) >= Near * Near;
                if (steps)
                {
                    long room = budget - (now - start);
                    while (w.Long > 0 && room > 0)
                    {
                        LongStep(w);
                        long after = Stopwatch.GetTimestamp();
                        Spent(w, after - now, true);
                        now = after; room = budget - (now - start);
                    }
                    if (w.Long > 0) continue;
                    // What it takes to be there in time: a large one may use more than the share.
                    float due = w.Left * delta / Math.Max(Latest - (clock - w.Since), delta);
                    if (room <= 0 && due < LeastChunk) continue;
                    // A second of an effect's time costs the more the further it has got (it has more particles), so
                    // the next step is sized by what the last one took, and grows slowly.
                    float chunk = FirstChunk;
                    if (w.Chunk > 0f)
                    {
                        chunk = w.Chunk * Math.Clamp(0.7f * budget / Math.Max(1L, w.Took), 0.5f, 2f);
                        double cost = w.Took * (double)chunk / w.Chunk;
                        if (cost > room) chunk *= (float)(Math.Max(room, 0) / cost);
                    }
                    chunk = Math.Min(w.Left, Math.Max(LeastChunk, Math.Max(chunk, due)));
                    w.System.Simulate(chunk, false, false, true);
                    w.Left -= chunk;
                    long took = Stopwatch.GetTimestamp() - now;
                    w.Chunk = chunk; w.Took = took;
                    if (w.Left > 0.0005f) { Spent(w, took, true); continue; }
                }
                Finish(w);
                Spent(w, Stopwatch.GetTimestamp() - now, steps);
                if (steps) { inSteps++; frames += w.Frames; } else atOnce++;
                GliderPlugin.Instance.Log.LogDebug($"{Name}: {w.System.name}, {w.Distance:0} m away, {w.Whole:0.0} s played through in {w.Ticks * 1000.0 / Stopwatch.Frequency:0.00} ms over {w.Frames} frame(s)");
                Remove(i--);
            }
        }

        private void Spent(Warm w, long ticks, bool step)
        {
            double ms = ticks * 1000.0 / Stopwatch.Frequency;
            w.Ticks += ticks;
            spentMs += ms;
            if (step && ms > worstMs) worstMs = ms;
        }

        private void Begin(IntPtr obj)
        {
            if (underWay.Contains(obj)) return;
            var system = new ParticleSystem(obj);
            if (system.isStopped) return;               // (its object is switched off: the engine did not start it)
            bool held = system.isPaused;                // (the game paused it right after the start: it stays so)
            IntPtr ptr = obj, engine = *(IntPtr*)(obj + 0x10);
            byte* settings = *(byte**)(engine + OffSettings);
            float duration = *(float*)(settings + SettingsDuration), speed = Math.Max(0.001f, *(float*)(settings + SettingsSpeed));
            // What the engine plays through: the longest life of a particle (the length of the loop if they live forever).
            float life = lifetime(&ptr);
            if (float.IsInfinity(life) || float.IsNaN(life)) life = duration;
            if (!(life > 0f) || !(duration > 0f)) return;
            // And it starts at the place in the loop from which the loop begins anew when the effect is warm.
            system.time = (float)((Math.Ceiling(life / duration) * duration - life) % duration);
            var w = new Warm
            {
                System = system, Ptr = obj, ObjectPtr = system.gameObject.Pointer, PlacePtr = system.transform.Pointer,
                Whole = life / speed, Unscaled = settings[SettingsUnscaled] != 0,
            };
            // The engine's arithmetic, in the effect's time. (Once it takes seconds it goes on with them below 10.)
            float left = life / speed * speed, step = Math.Min(duration, left > 10f ? 1f : 0.2f);
            while (left > 5f) { left -= step; w.Long++; }
            w.LongStep = step / speed;
            w.Left = left / speed;
            if (held) { Rest(w); atOnce++; return; }
            w.Distance = View.Exists ? Calc.Distance(Engine.Position(w.PlacePtr), View.Eye) : 0f;
            w.Since = Engine.Now;
            var renderer = system.GetComponent<ParticleSystemRenderer>();
            if (renderer != null) { w.RendererPtr = renderer.Pointer; Engine.Hide(w.RendererPtr, true); }
            warming.Add(w);
            underWay.Add(obj);
        }

        // All that is left, the long steps first. (Asked by a script to play through a time, the engine takes none.)
        private static void Rest(Warm w)
        {
            while (w.Long > 0) LongStep(w);
            if (w.Left > 0.0005f) w.System.Simulate(w.Left, false, false, true);
            w.Left = 0f;
        }

        // One long step: a running effect takes no steps longer than 30 ms unless it is allowed to. (2 s: anything above
        // the step itself, which is a second of the effect's time at most; a longer one would be cut in two.)
        private static void LongStep(Warm w)
        {
            w.Long--;
            if (clock != null)
            {
                float* longest = (float*)(clock() + offLongestStep);
                float usual = *longest;
                *longest = 2f;
                try { w.System.Simulate(w.LongStep, false, false, false); }
                finally { *longest = usual; }
            }
            else
            {
                float usual = longestStep();
                setLongestStep(2f);
                try { w.System.Simulate(w.LongStep, false, false, false); }
                finally { setLongestStep(usual); }
            }
        }

        private static bool Usable(Warm w) => Engine.Alive(w.Ptr) && Engine.Alive(w.ObjectPtr) && Engine.Active(w.ObjectPtr) && !w.System.isStopped;

        // The rest in one go, and on it runs.
        private static void Finish(Warm w)
        {
            Rest(w);
            w.System.Play(false);
            Show(w);
        }

        private static void Show(Warm w)
        {
            if (w.RendererPtr != IntPtr.Zero && Engine.Alive(w.RendererPtr)) Engine.Hide(w.RendererPtr, false);
        }

        private void Remove(int i)
        {
            underWay.Remove(warming[i].Ptr);
            warming.RemoveAt(i);
        }

        // A screen that hides the world while it is put together.
        private static bool Loading()
        {
            try
            {
                var screen = GameTemplate.GameManagerCore.LoadingScreen;
                return screen != null && screen.CurrentState != GameTemplate.EAnimateOnOffState.Off;
            }
            catch { return false; }
        }
    }
}
