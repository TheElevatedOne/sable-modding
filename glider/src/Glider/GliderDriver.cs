using System;
using System.Collections.Generic;
using UnityEngine;

namespace Glider
{
    // Runs the optimizations' per-frame work from MonoBehaviour.Update. (A custom PlayerLoop entry doesn't
    // survive: the game resets the player loop after plugins load.) Update runs before coroutines resume, which
    // is what StreamingBudget needs.
    public class GliderDriver : MonoBehaviour
    {
        public GliderDriver(IntPtr ptr) : base(ptr) { }

        private static readonly List<Action> callbacks = new List<Action>();

        internal static void OnUpdate(Action callback) => callbacks.Add(callback);

        private void Update()
        {
            for (int i = 0; i < callbacks.Count; i++)
            {
                try { callbacks[i](); }
                catch (Exception e) { GliderPlugin.Instance?.Log.LogError(e); callbacks.RemoveAt(i--); }
            }
        }
    }
}
