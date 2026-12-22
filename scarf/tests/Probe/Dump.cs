using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Il2CppInterop.Runtime;
using TMPro;
using UIComponents.Layout.AtomicObjects.Buttons;
using UIComponents.Layout.AtomicObjects.Buttons.ButtonDerivatives;
using UIComponents.Layout.Components.Lists;
using UnityEngine;
using UnityEngine.UI;

namespace ScarfProbe
{
    // Writes what the game's UI is made of: the object tree with the facts needed to copy widgets.
    internal static class Dump
    {
        internal static void Tree(Transform root, TextWriter w, int depth = 0)
        {
            var sb = new StringBuilder();
            sb.Append(' ', depth * 2).Append(root.name).Append(root.gameObject.activeSelf ? "" : " (off)");
            var rt = root.TryCast<RectTransform>();
            if (rt != null)
                sb.Append($" [a {V(rt.anchorMin)}-{V(rt.anchorMax)} p {V(rt.pivot)} pos {V(rt.anchoredPosition)} sd {V(rt.sizeDelta)} rect {rt.rect.width:0}x{rt.rect.height:0} sc {root.localScale.x:0.##}]");
            w.WriteLine(sb.ToString());
            foreach (var c in root.GetComponents<Component>())
            {
                if (c == null || c.TryCast<Transform>() != null) continue;
                string line = Describe(c);
                if (line != null) w.WriteLine(new string(' ', depth * 2 + 4) + "- " + line);
            }
            for (int i = 0; i < root.childCount; i++) Tree(root.GetChild(i), w, depth + 1);
        }

        private static string V(Vector2 v) => $"{v.x:0.##},{v.y:0.##}";
        private static string C(Color c) => $"#{(int)(c.r * 255):X2}{(int)(c.g * 255):X2}{(int)(c.b * 255):X2}{(int)(c.a * 255):X2}";

        private static string Describe(Component c)
        {
            string type = c.GetIl2CppType().FullName;
            var beh = c.TryCast<Behaviour>();
            string off = beh != null && !beh.enabled ? " (disabled)" : "";
            var tmp = c.TryCast<TextMeshProUGUI>();
            if (tmp != null)
                return $"TMP{off} \"{Short(tmp.text)}\" font={tmp.font?.name} mat={tmp.fontSharedMaterial?.name} size={tmp.fontSize} auto={tmp.enableAutoSizing}({tmp.fontSizeMin}-{tmp.fontSizeMax}) color={C(tmp.color)} align={tmp.alignment} wrap={tmp.enableWordWrapping} overflow={tmp.overflowMode} style={tmp.fontStyle} ray={tmp.raycastTarget}";
            var img = c.TryCast<Image>();
            if (img != null) return $"Image{off} sprite={img.sprite?.name} color={C(img.color)} type={img.type} fill={img.fillAmount:0.##} ray={img.raycastTarget} mat={img.material?.name}";
            var lg = c.TryCast<HorizontalOrVerticalLayoutGroup>();
            if (lg != null)
                return $"{type}{off} spacing={lg.spacing} pad={lg.padding.left},{lg.padding.right},{lg.padding.top},{lg.padding.bottom} align={lg.childAlignment} control={lg.childControlWidth},{lg.childControlHeight} expand={lg.childForceExpandWidth},{lg.childForceExpandHeight} scale={lg.childScaleWidth},{lg.childScaleHeight}";
            var grid = c.TryCast<GridLayoutGroup>();
            if (grid != null) return $"Grid{off} cell={V(grid.cellSize)} spacing={V(grid.spacing)} constraint={grid.constraint}:{grid.constraintCount}";
            var le = c.TryCast<LayoutElement>();
            if (le != null) return $"LayoutElement{off} min={le.minWidth},{le.minHeight} pref={le.preferredWidth},{le.preferredHeight} flex={le.flexibleWidth},{le.flexibleHeight} ignore={le.ignoreLayout}";
            var csf = c.TryCast<ContentSizeFitter>();
            if (csf != null) return $"ContentSizeFitter{off} h={csf.horizontalFit} v={csf.verticalFit}";
            var cg = c.TryCast<CanvasGroup>();
            if (cg != null) return $"CanvasGroup alpha={cg.alpha} interactable={cg.interactable} blocks={cg.blocksRaycasts}";
            var canvas = c.TryCast<Canvas>();
            if (canvas != null) return $"Canvas mode={canvas.renderMode} override={canvas.overrideSorting} order={canvas.sortingOrder} scale={canvas.scaleFactor}";
            var anim = c.TryCast<Animator>();
            if (anim != null) return $"Animator{off} controller={anim.runtimeAnimatorController?.name}";
            var slider = c.TryCast<Slider>();
            if (slider != null) return $"Slider{off} {slider.minValue}..{slider.maxValue} value={slider.value} whole={slider.wholeNumbers} fill={slider.fillRect?.name} handle={slider.handleRect?.name}";
            var sr = c.TryCast<ScrollRect>();
            if (sr != null) return $"ScrollRect{off} content={sr.content?.name} viewport={sr.viewport?.name} h={sr.horizontal} v={sr.vertical}";
            var box = c.TryCast<BoxCollider2D>();
            if (box != null) return $"BoxCollider2D size={V(box.size)} offset={V(box.offset)}";
            var list = c.TryCast<UiList>();
            if (list != null)
                return $"{type}{off} axis={list.axis} component={list.component?.name} alternate={list.alternateComponent?.name} dumb={list.dumbObject?.name} defaultSize={list.defaultListSize} keep={list.shouldNotTearDownList} children={list.children?.Count ?? -1} index={list.index}";
            var opt = c.TryCast<OptionSwitchButton>();
            if (opt != null) return $"{type}{off} index={opt.index} count={opt.count} names=[{(opt.names == null ? "" : string.Join("|", (string[])opt.names))}] text={opt.text?.name} info=\"{Short(opt.highlightedInfo)}\" {Button(opt)}";
            var sl = c.TryCast<SliderButton>();
            if (sl != null) return $"{type}{off} value={sl.normalizedValue} speed={sl.SliderSpeed} slider={sl.slider?.name} {Button(sl)}";
            var sel = c.TryCast<UiSelectableButton>();
            if (sel != null) return $"{type}{off} selected={sel.IsSelected} canDeselect={sel.CanDeselect} selImage={sel.selectableImage?.name} selColour={C(sel.selectableColour)} custom={sel.customSelectableColour} {Button(sel)}";
            var btn = c.TryCast<UiButtonBase>();
            if (btn != null) return $"{type}{off} {Button(btn)}";
            return type + off;
        }

        private static string Button(UiButtonBase b) =>
            $"type={b.buttonType} text={b.buttonText?.name} image={b.buttonImage?.name} highlight={b.highlightableImage?.name} hcolour={C(b.highlightColour)} customH={b.customHighlightColour} interactive={b.Interactive} behaviour={b.buttonBehaviour?.Cast<Il2CppSystem.Object>().GetIl2CppType().Name} animator={b.animator?.name}";

        private static string Short(string s) => s == null ? "" : (s.Length > 60 ? s.Substring(0, 60) + "..." : s).Replace("\n", "\\n");

        // "rva Namespace.Class::Method" for every method with code, and "Class +offset type name" for every field of
        // the game's own classes, so a disassembly of GameAssembly.dll can be read.
        internal static unsafe int Symbols(string dir)
        {
            var ga = NativeLibrary.Load("GameAssembly.dll");
            var lines = new List<(long, string)>();
            using var fields = new StreamWriter(Path.Combine(dir, "gameassembly.fields"));
            uint n = 0;
            var asms = IL2CPP.il2cpp_domain_get_assemblies(IL2CPP.il2cpp_domain_get(), ref n);
            for (uint a = 0; a < n; a++)
            {
                var image = IL2CPP.il2cpp_assembly_get_image(asms[a]);
                string imageName = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_image_get_name(image));
                bool own = imageName.StartsWith("Assembly-CSharp") || imageName.StartsWith("GameTemplate");
                uint count = IL2CPP.il2cpp_image_get_class_count(image);
                for (uint c = 0; c < count; c++)
                {
                    var klass = IL2CPP.il2cpp_image_get_class(image, c);
                    string cname = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_namespace(klass)) + "." + Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(klass));
                    var decl = IL2CPP.il2cpp_class_get_declaring_type(klass);
                    if (decl != IntPtr.Zero) cname = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(decl)) + "/" + cname.TrimStart('.');
                    IntPtr iter = IntPtr.Zero, m;
                    while ((m = IL2CPP.il2cpp_class_get_methods(klass, ref iter)) != IntPtr.Zero)
                    {
                        var code = *(IntPtr*)m;
                        if (code == IntPtr.Zero) continue;
                        long rva = (long)code - (long)ga;
                        if (rva <= 0 || rva > 0x10000000) continue;
                        lines.Add((rva, cname + "::" + Marshal.PtrToStringAnsi(IL2CPP.il2cpp_method_get_name(m))));
                    }
                    if (!own) continue;
                    iter = IntPtr.Zero;
                    IntPtr f;
                    while ((f = IL2CPP.il2cpp_class_get_fields(klass, ref iter)) != IntPtr.Zero)
                    {
                        var ft = IL2CPP.il2cpp_field_get_type(f);
                        fields.WriteLine($"{cname} +0x{IL2CPP.il2cpp_field_get_offset(f):x} {Marshal.PtrToStringAnsi(IL2CPP.il2cpp_type_get_name(ft))} {Marshal.PtrToStringAnsi(IL2CPP.il2cpp_field_get_name(f))}");
                    }
                }
            }
            lines.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            using var w = new StreamWriter(Path.Combine(dir, "gameassembly.sym"));
            foreach (var (rva, name) in lines) w.WriteLine($"{rva:x} {name}");
            return lines.Count;
        }
    }
}
