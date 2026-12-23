using System;
using UnityEngine;
using Il2Cpp = Il2CppInterop.Runtime.IL2CPP;

namespace Glider
{
    // A few engine getters, called directly. Il2CppInterop's wrappers go through il2cpp_runtime_invoke and box every
    // result (some 0.2 µs and some garbage per call), which adds up in checks that run over thousands of objects.
    //
    // All take the Pointer of the script object. Whoever calls them has to keep that object referenced and check
    // Alive first: the engine throws for destroyed objects, which nothing here could catch.
    internal static unsafe class Engine
    {
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> behaviourEnabled = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Resolve("Behaviour::get_enabled");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte, void> setBehaviourEnabled = (delegate* unmanaged[Cdecl]<IntPtr, byte, void>)Resolve("Behaviour::set_enabled");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> activeInHierarchy = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Resolve("GameObject::get_activeInHierarchy");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void> position = (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)Resolve("Transform::get_position_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Matrix4x4*, void> localToWorld = (delegate* unmanaged[Cdecl]<IntPtr, Matrix4x4*, void>)Resolve("Transform::get_localToWorldMatrix_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> rendererEnabled = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Resolve("Renderer::get_enabled");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> rendererVisible = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Resolve("Renderer::get_isVisible");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte, void> setRendererEnabled = (delegate* unmanaged[Cdecl]<IntPtr, byte, void>)Resolve("Renderer::set_enabled");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte, void> forceRenderingOff = (delegate* unmanaged[Cdecl]<IntPtr, byte, void>)Resolve("Renderer::set_forceRenderingOff");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> hasPropertyBlock = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Resolve("Renderer::HasPropertyBlock");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> sharedMaterial = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)Resolve("Renderer::GetSharedMaterial");

        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Bounds*, void> bounds = (delegate* unmanaged[Cdecl]<IntPtr, Bounds*, void>)Resolve("Renderer::get_bounds_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Matrix4x4*, void> cullingMatrix = (delegate* unmanaged[Cdecl]<IntPtr, Matrix4x4*, void>)Resolve("Camera::get_cullingMatrix_Injected");

        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Matrix4x4*, void> projection = (delegate* unmanaged[Cdecl]<IntPtr, Matrix4x4*, void>)Resolve("Camera::get_projectionMatrix_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Matrix4x4*, void> worldToCamera = (delegate* unmanaged[Cdecl]<IntPtr, Matrix4x4*, void>)Resolve("Camera::get_worldToCameraMatrix_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, float> fieldOfView = (delegate* unmanaged[Cdecl]<IntPtr, float>)Resolve("Camera::get_fieldOfView");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> orthographic = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Resolve("Camera::get_orthographic");
        private static readonly delegate* unmanaged[Cdecl]<int> screenHeight = (delegate* unmanaged[Cdecl]<int>)Resolve("Screen::get_height");

        private static readonly delegate* unmanaged[Cdecl]<float> realtime = (delegate* unmanaged[Cdecl]<float>)Resolve("Time::get_realtimeSinceStartup");
        private static readonly delegate* unmanaged[Cdecl]<float> gameTime = (delegate* unmanaged[Cdecl]<float>)Resolve("Time::get_time");
        private static readonly delegate* unmanaged[Cdecl]<float> unscaledDelta = (delegate* unmanaged[Cdecl]<float>)Resolve("Time::get_unscaledDeltaTime");
        private static readonly delegate* unmanaged[Cdecl]<float> timeScale = (delegate* unmanaged[Cdecl]<float>)Resolve("Time::get_timeScale");
        private static readonly delegate* unmanaged[Cdecl]<int> frameCount = (delegate* unmanaged[Cdecl]<int>)Resolve("Time::get_frameCount");

        private static readonly delegate* unmanaged[Cdecl]<int, byte> mouseButton = (delegate* unmanaged[Cdecl]<int, byte>)Resolve("Input::GetMouseButton");
        private static readonly delegate* unmanaged[Cdecl]<Vector3*, void> mousePosition = (delegate* unmanaged[Cdecl]<Vector3*, void>)Resolve("Input::get_mousePosition_Injected");
        private static readonly delegate* unmanaged[Cdecl]<Vector2*, void> mouseScroll = (delegate* unmanaged[Cdecl]<Vector2*, void>)Resolve("Input::get_mouseScrollDelta_Injected");

        // UnityEngine.Time: realtimeSinceStartup, time, unscaledDeltaTime, timeScale and frameCount.
        internal static float Now => realtime();
        internal static float GameTime => gameTime();
        internal static float Delta => unscaledDelta();
        internal static float TimeScale => timeScale();
        internal static int Frame => frameCount();

        internal static int ScreenHeight => screenHeight();
        internal static bool MouseButton(int button) => mouseButton(button) != 0;
        internal static Vector3 MousePosition { get { Vector3 v; mousePosition(&v); return v; } }
        internal static bool MouseScrolls { get { Vector2 v; mouseScroll(&v); return v.x != 0f || v.y != 0f; } }

        // The share of the picture's height that one metre has at a distance of one metre.
        internal static float Zoom(IntPtr camera) => orthographic(camera) != 0 ? 1000f : 0.5f / MathF.Tan(fieldOfView(camera) * (MathF.PI / 360f));

        // World to clip space.
        internal static void ViewProjection(IntPtr camera, out Matrix4x4 matrix)
        {
            Matrix4x4 p, v;
            projection(camera, &p);
            worldToCamera(camera, &v);
            Calc.Multiply(p, v, out matrix);
        }

        internal static IntPtr Resolve(string name)
        {
            var p = Il2Cpp.il2cpp_resolve_icall("UnityEngine." + name);
            return p != IntPtr.Zero ? p : throw new MissingMethodException(name);
        }

        private static readonly delegate* unmanaged[Cdecl]<int, IntPtr> find = (delegate* unmanaged[Cdecl]<int, IntPtr>)Resolve("Object::FindObjectFromInstanceID");

        // How many a List<T> of the game has.
        internal static int Count(IntPtr list) => *(int*)(list + 0x18);

        // The script object with an instance id, or 0.
        internal static IntPtr Find(int id) => find(id);

        // UnityEngine.Object.m_CachedPtr: the engine's side of the object, 0 once it is destroyed.
        internal static bool Alive(IntPtr obj) => obj != IntPtr.Zero && *(IntPtr*)(obj + 0x10) != IntPtr.Zero;

        internal static bool BehaviourEnabled(IntPtr behaviour) => behaviourEnabled(behaviour) != 0;
        internal static void SetBehaviourEnabled(IntPtr behaviour, bool on) => setBehaviourEnabled(behaviour, on ? (byte)1 : (byte)0);
        internal static bool Active(IntPtr gameObject) => activeInHierarchy(gameObject) != 0;
        internal static Vector3 Position(IntPtr transform) { Vector3 v; position(transform, &v); return v; }
        internal static void Matrix(IntPtr transform, out Matrix4x4 matrix) { fixed (Matrix4x4* m = &matrix) localToWorld(transform, m); }
        internal static void Bounds(IntPtr renderer, out Bounds box) { fixed (Bounds* b = &box) bounds(renderer, b); }
        internal static void CullingMatrix(IntPtr camera, out Matrix4x4 matrix) { fixed (Matrix4x4* m = &matrix) cullingMatrix(camera, m); }
        internal static bool RendererEnabled(IntPtr renderer) => rendererEnabled(renderer) != 0;
        internal static void SetRendererEnabled(IntPtr renderer, bool on) => setRendererEnabled(renderer, on ? (byte)1 : (byte)0);
        internal static bool Visible(IntPtr renderer) => rendererVisible(renderer) != 0;

        // Not drawn any more, while "enabled" keeps what the game set.
        internal static void Hide(IntPtr renderer, bool hidden) => forceRenderingOff(renderer, hidden ? (byte)1 : (byte)0);
        internal static bool HasPropertyBlock(IntPtr renderer) => hasPropertyBlock(renderer) != 0;

        // The script object of the first material.
        internal static IntPtr SharedMaterial(IntPtr renderer) => sharedMaterial(renderer);

        internal static bool Same(in Matrix4x4 a, in Matrix4x4 b)
        {
            fixed (Matrix4x4* pa = &a, pb = &b)
            {
                long* x = (long*)pa, y = (long*)pb;
                for (int i = 0; i < 8; i++) if (x[i] != y[i]) return false;
                return true;
            }
        }
    }
}
