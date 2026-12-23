using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GliderProbe
{
    // Trigger test (GLIDER_PROBE_MODE=triggers): moves player triggers onto the standing player and away again and logs
    // every state change with its time, for triggers with and without delays. Run it with and without Glider: the
    // lines must be the same (Glider calls Update only for triggers that are counting down).
    internal sealed partial class Probe
    {
        private void PlanTriggers()
        {
            List<PlayerTrigger> all = null;
            var used = new HashSet<int>();
            phases.Add(new Phase { Name = "triggers: count", Seconds = 5f, Apply = () =>
            {
                if (all != null) return;
                all = UnityEngine.Object.FindObjectsOfType<PlayerTrigger>().ToList();
                Log($"  {all.Count} player triggers: enabled {all.Count(t => t.enabled)}, delayed enter {all.Count(t => t.EnterDelay)}, delayed exit {all.Count(t => t.ExitDelay)}, state not 0: {all.Count(t => (int)t._currentState != 0)}");
                Log("  kinds: " + string.Join(", ", all.GroupBy(t => t.GetIl2CppType().Name).Select(g => $"{g.Key} {g.Count()}")));
                Log("  " + FixStatus());
            } });
            void Add(string name, Func<PlayerTrigger, bool> fits, bool switchOff = false)
            {
                PlayerTrigger t = null; Vector3 home = default; int state = 0; int step = 0; float moved = 0f, hold = 2f;
                phases.Add(new Phase { Name = "triggers: " + name, Seconds = 14f, Apply = () =>
                {
                    float el = Time.realtimeSinceStartup - phaseStart;
                    if (step == 0)
                    {
                        step = 1;
                        t = all.Where(x => x != null && x.isActiveAndEnabled && (int)x._currentState == 0 && !used.Contains(x.GetInstanceID()) && fits(x) && Mathf.Max(x.WaitForSecondsOnEnter, x.WaitForSecondsOnExit) < 4f)
                            .OrderBy(x => x.gameObject.name.Contains("Postbox") ? 0 : 1).ThenByDescending(x => Vector3.Distance(x.transform.position, Picnic.Player.Position)).FirstOrDefault();
                        if (t == null) { Log("  none in the world"); step = 9; return; }
                        used.Add(t.GetInstanceID());
                        home = t.transform.position;
                        hold = (t.EnterDelay ? t.WaitForSecondsOnEnter : 0f) + 1.5f;
                        Log($"  {t.GetIl2CppType().Name} '{t.gameObject.name}' at {home}, enter {(t.EnterDelay ? t.WaitForSecondsOnEnter + " s" : "at once")}, exit {(t.ExitDelay ? t.WaitForSecondsOnExit + " s" : "at once")}");
                    }
                    if (step == 9 || t == null) return;
                    if ((int)t._currentState != state) { Log($"    +{el - moved:0.0} s: state {state} -> {(int)t._currentState}"); state = (int)t._currentState; }
                    if (step == 1 && el > 0.5f) { step = 2; moved = el; t.transform.position = Picnic.Player.Position; Log("   onto the player"); }
                    else if (step == 2 && switchOff && el > moved + 0.3f) { step = 3; Log("   switched off"); t.enabled = false; }
                    else if (step == 3 && switchOff && el > moved + 0.6f) { step = 4; Log("   switched on"); t.enabled = true; }
                    else if (step is 2 or 4 && el > moved + hold) { step = 5; moved = el; t.transform.position = home; Log("   away"); }
                } });
            }
            Add("no delay", t => !t.EnterDelay && !t.ExitDelay);
            Add("delayed enter", t => t.EnterDelay && !t.ExitDelay);
            Add("delayed exit", t => !t.EnterDelay && t.ExitDelay);
            Add("both delayed", t => t.EnterDelay && t.ExitDelay);
            Add("location", t => t.GetIl2CppType().Name == "LocationTrigger");
            Add("switched off while entering", t => t.EnterDelay && t.WaitForSecondsOnEnter > 0.8f, true);
            phases.Add(new Phase { Name = "triggers: end", Seconds = 2f, Apply = () => { }, End = () => Log("  " + FixStatus()) });
        }
    }
}
