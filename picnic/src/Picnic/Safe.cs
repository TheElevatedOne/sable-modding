using System;

namespace Picnic
{
    // Calls every handler of an event separately, so one failing mod doesn't stop the others.
    internal static class Safe
    {
        internal static void Invoke(Action handlers, string name)
        {
            if (handlers == null) return;
            foreach (Action h in handlers.GetInvocationList())
            {
                try { h(); }
                catch (Exception e) { PicnicLog.Error($"{name} handler {h.Method.DeclaringType?.FullName}.{h.Method.Name} failed: {e}"); }
            }
        }

        internal static void Invoke<T>(Action<T> handlers, T arg, string name)
        {
            if (handlers == null) return;
            foreach (Action<T> h in handlers.GetInvocationList())
            {
                try { h(arg); }
                catch (Exception e) { PicnicLog.Error($"{name} handler {h.Method.DeclaringType?.FullName}.{h.Method.Name} failed: {e}"); }
            }
        }
    }
}
