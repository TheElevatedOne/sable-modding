using System;
using UnityEngine;

namespace Scarf
{
    // Thin MonoBehaviour (Il2Cpp-injected classes can't hold managed logic comfortably): ticks the menus.
    internal sealed class ScarfDriver : MonoBehaviour
    {
        public ScarfDriver(IntPtr ptr) : base(ptr) { }
        private void Update() => ModsMenu.TickAll();
    }
}
