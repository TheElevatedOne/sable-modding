using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UIComponents.Layout.AtomicObjects.Buttons;
using UIComponents.Layout.AtomicObjects.Buttons.ButtonDerivatives;
using UIComponents.Layout.Components.Containers;
using UIComponents.Layout.Components.Lists;
using UIComponents.Screens;
using UIComponents.Screens.Settings;
using UIComponents.Values.Enums;
using UnityEngine;
using UnityEngine.UI;

namespace Scarf
{
    // The rows on screen: copies of the game's own option switches, sliders and buttons.
    internal sealed partial class ModsMenu
    {
        // ---- rows

        private void Build()
        {
            foreach (var v in views) if (v.Go != null) UnityEngine.Object.DestroyImmediate(v.Go);
            views.Clear(); selectable.Clear();
            lastHighlighted = null; scroll = 0f;
            if (layout != null) layout.padding.top = 0;

            if (levels.Count == 0) levels.Add(ModList());
            var level = Current;
            if (level.Page != null) level.Version = level.Page.Version;
            foreach (var row in level.Rows())
            {
                try { Add(row); }
                catch (Exception e) { ScarfPlugin.Logger.LogError($"{level.Title}: row {row.Label}: {e}"); }
            }
            if (level.Page != null) ModSettings.RaiseOpened(level.Page);
            if (description != null) description.text = level.Summary;
        }

        // The list collects and wires its children when it opens; after a rebuild on screen, open it again.
        private void Reopen()
        {
            try
            {
                list.highlighted = null;
                list.selected = null;
                int start = Mathf.Clamp(keepIndex, 0, Math.Max(0, selectable.Count - 1));
                keepIndex = 0;
                list.index = start;
                // While the mouse is in use the list goes by the row the pointer was last over: that one is gone now.
                list.mouseIndex = -1;
                list.OnOpen();
                if (split.ListElementSelected) list.OnHighlighted();
            }
            catch (Exception e) { ScarfPlugin.Logger.LogError("Reopen: " + e); }
        }

        private void Add(Row row)
        {
            switch (row.Kind)
            {
                case RowKind.Header: AddHeader(row); break;
                case RowKind.Option: AddOption(row); break;
                case RowKind.Slider: AddSlider(row); break;
                case RowKind.Step: AddStep(row); break;
                case RowKind.Button: AddButton(row); break;
                case RowKind.Info: AddInfo(row); break;
                case RowKind.Key: case RowKind.Text: AddTyped(row); break;
            }
        }

        private View NewView(Row row, GameObject template, float height, bool canSelect)
        {
            var go = UnityEngine.Object.Instantiate(template, list.transform);
            go.name = "Mod" + row.Kind;
            go.SetActive(true);
            var le = go.GetComponent<LayoutElement>();
            if (le != null) { le.preferredHeight = height; le.minHeight = height; }
            var v = new View { Row = row, Go = go, Height = height };
            views.Add(v);
            if (canSelect) selectable.Add(v);
            return v;
        }

        private void AddHeader(Row row)
        {
            var v = NewView(row, NameText(optionTemplate), HeaderHeight, false);
            var le = v.Go.GetComponent<LayoutElement>() ?? v.Go.AddComponent<LayoutElement>();
            le.ignoreLayout = false; le.preferredHeight = HeaderHeight; le.minHeight = HeaderHeight;
            var t = v.Go.GetComponent<TextMeshProUGUI>();
            t.text = row.Label;
            t.fontStyle = FontStyles.UpperCase;
            t.fontSize = 15f;
            t.enableAutoSizing = false;
            t.alignment = TextAlignmentOptions.BottomLeft;
            t.margin = new Vector4(15f, 0f, 0f, 6f);
            t.color = new Color(0f, 0f, 0f, 0.6f);
        }

        private void AddOption(Row row)
        {
            var v = NewView(row, optionTemplate, RowHeight, true);
            v.Option = NewOption(v.Go);
            v.Option.SetName(row.Label);
            v.Option.add_PlayUiSfxEvent((Action)(() => Sound(UiSfx.Toggle)));
            var names = row.Options?.Invoke() ?? OffOn();
            v.Index = Mathf.Clamp(row.GetIndex(), 0, names.Length - 1);
            v.Option.InjectOptions(names.Length, names);
            v.Option.SetInitialValue(v.Index);
            v.Option.add_onOptionSwitched((Action<int>)(i =>
            {
                if (i == v.Index) return;
                v.Index = i;
                Safe(row, () => row.SetIndex(i));
            }));
        }

        // The value is written as given (the language switch this may be copied from shows it in capitals).
        private static OptionSwitchButton NewOption(GameObject go)
        {
            var option = go.GetComponent<OptionSwitchButton>();
            option.Initialize();
            var value = go.transform.Find("SwitchGroup/Text")?.GetComponent<TextMeshProUGUI>();
            if (value != null) value.fontStyle = FontStyles.Normal;
            return option;
        }

        private void AddSlider(Row row)
        {
            var v = NewView(row, sliderTemplate, RowHeight, true);
            v.Slider = v.Go.GetComponent<SliderButton>();
            v.Slider.Initialize();
            v.Value = row.Snap(row.GetValue());
            v.Slider.SetName($"{row.Label}: {row.Show(v.Value)}");
            float range = Mathf.Max(row.Max - row.Min, 0.0001f);
            float n = Mathf.Clamp01((v.Value - row.Min) / range);
            // (The button starts at 0 and doesn't pass on a value it has already: the bar would stay as it was copied.)
            v.Slider.slider?.SetValueWithoutNotify(n);
            v.Slider.SetInitialValue(n, n);
            v.Slider.add_onValueChanged((Action<float>)(norm =>
            {
                float value = row.Snap(row.Min + Mathf.Clamp01(norm) * range);
                if (Mathf.Approximately(value, v.Value)) return;
                v.Value = value;
                v.Slider.SetName($"{row.Label}: {row.Show(value)}");
                Safe(row, () => row.SetValue(value));
            }));
        }

        // A number without limits: an option switch showing the value, with a neighbour on each side.
        private void AddStep(Row row)
        {
            var v = NewView(row, optionTemplate, RowHeight, true);
            v.Option = NewOption(v.Go);
            v.Option.SetName(row.Label);
            v.Option.add_PlayUiSfxEvent((Action)(() => Sound(UiSfx.Toggle)));
            v.Value = row.GetValue();
            SetStep(v);
            v.Option.add_onOptionSwitched((Action<int>)(i =>
            {
                if (i == v.Index) return;
                float value = row.Snap(v.Value + (i - v.Index) * row.Step);
                v.Index = i;
                if (!Mathf.Approximately(value, v.Value)) { v.Value = value; Safe(row, () => row.SetValue(value)); }
                v.Text = null;      // re-centre on the next refresh, outside the button's own input handling
                nextRefresh = 0f;
            }));
        }

        private void SetStep(View v)
        {
            var row = v.Row;
            bool atMin = row.HasMin && v.Value <= row.Min, atMax = row.HasMax && v.Value >= row.Max;
            var names = new List<string>();
            if (!atMin) names.Add(row.Show(v.Value - row.Step));
            v.Index = names.Count;
            names.Add(row.Show(v.Value));
            if (!atMax) names.Add(row.Show(v.Value + row.Step));
            v.Option.InjectOptions(names.Count, names.ToArray());
            v.Option.SetInitialValue(v.Index);
            v.Text = row.Show(v.Value);
        }

        private View AddButton(Row row)
        {
            var v = NewView(row, buttonTemplate, RowHeight, true);
            v.Button = v.Go.GetComponent<UiPressableButton>();
            v.Button.Initialize();
            v.Label = row.LiveLabel != null ? Safe(row, row.LiveLabel, row.Label) : row.Label;
            v.Button.SetName(v.Label);
            v.Button.add_PlayUiSfxEvent((Action)(() => Sound(UiSfx.Select)));
            if (row.Pressed != null)
                v.Button.add_OnReleased((Action<UiPressableButton>)(_ =>
                {
                    if (Time.unscaledTime < swallowUntil) return;
                    Safe(row, row.Pressed);
                }));
            return v;
        }

        private void AddInfo(Row row)
        {
            var v = AddButton(row);
            v.Text = Safe(row, row.Text, "");
            v.Button.SetName($"{row.Label}: {v.Text}");
        }

        // A key binding or a text: pressing the row starts typing.
        private void AddTyped(Row row)
        {
            View v = null;
            v = AddButton(new Row { Kind = row.Kind, Label = row.Label, Description = row.Description, Pressed = () => StartTyping(v) });
            v.Row = row;
            ShowTyped(v);
        }

        private void ShowTyped(View v)
        {
            var row = v.Row;
            v.Text = row.Kind == RowKind.Key ? KeyName(Safe(row, row.GetKey, KeyCode.None)) : Safe(row, row.GetText, "") ?? "";
            v.Button.SetName($"{row.Label}: {(v.Text.Length == 0 ? "-" : Short(v.Text))}");
        }

        // The end of a long text is what tells paths and lists apart.
        private static string Short(string text) => text.Length <= 44 ? text : "..." + text.Substring(text.Length - 41);

        private static string KeyName(KeyCode k) => k == KeyCode.None ? "not set" : k.ToString();

        private void StartTyping(View v)
        {
            capturing = v;
            typed = v.Row.Kind == RowKind.Text ? Safe(v.Row, v.Row.GetText, "") ?? "" : null;
            v.Button.SetName(typed == null ? $"{v.Row.Label}: press a key (Esc cancels, Backspace clears)" : $"{v.Row.Label}: {Short(typed)}_");
            description.text = typed == null ? v.Row.Description : "Type the text. Enter keeps it, Esc cancels.\n" + v.Row.Description;
        }

        private string typed;       // the text being typed, null while waiting for a key

        private void Capture()
        {
            var v = capturing;
            bool done = false;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) done = true;
            else if (typed != null)
            {
                string before = typed, input = UnityEngine.Input.inputString ?? "";
                if (EraseKey(input) && typed.Length > 0) typed = typed.Substring(0, typed.Length - 1);
                foreach (char c in input)
                {
                    if (c == '\b') { if (typed.Length > 0) typed = typed.Substring(0, typed.Length - 1); }
                    else if (c == '\n' || c == '\r') done = true;
                    else if (!char.IsControl(c)) typed += c;
                }
                if (done) { string text = typed; Safe(v.Row, () => v.Row.SetText(text)); }
                else if (typed != before) v.Button.SetName($"{v.Row.Label}: {Short(typed)}_");
            }
            else if (UnityEngine.Input.GetKeyDown(KeyCode.Backspace)) { done = true; Safe(v.Row, () => v.Row.SetKey(KeyCode.None)); }
            else if (UnityEngine.Input.anyKeyDown)
                foreach (KeyCode k in KeyCodes)
                    if (k != KeyCode.None && (int)k < (int)KeyCode.Mouse0 && UnityEngine.Input.GetKeyDown(k)) { done = true; Safe(v.Row, () => v.Row.SetKey(k)); break; }
            if (!done) return;
            capturing = null; typed = null;
            swallowUntil = Time.unscaledTime + 0.3f;
            description.text = v.Row.Description;
            ShowTyped(v);
        }

        // Backspace comes as a character on Windows (repeated while it is held), but not under Wine: then the key itself
        // counts, with a repeat of our own.
        private static bool eraseIsTyped;
        private static float eraseAgain;

        private static bool EraseKey(string input)
        {
            if (input.IndexOf('\b') >= 0) eraseIsTyped = true;
            if (eraseIsTyped) return false;
            float now = Time.unscaledTime;
            // (Down first: in a slow frame the key can be up again already.)
            if (UnityEngine.Input.GetKeyDown(KeyCode.Backspace)) { eraseAgain = now + 0.4f; return true; }
            if (!UnityEngine.Input.GetKey(KeyCode.Backspace) || now < eraseAgain) return false;
            eraseAgain = now + 0.04f;
            return true;
        }

        private static readonly KeyCode[] KeyCodes = (KeyCode[])Enum.GetValues(typeof(KeyCode));

        // Values changed elsewhere (the mod itself, another screen) and live Info rows.
        private void Refresh()
        {
            foreach (var v in views)
            {
                var row = v.Row;
                if (row == null || v.Go == null) continue;
                switch (row.Kind)
                {
                    case RowKind.Option:
                        int i = Safe(row, row.GetIndex, v.Index);
                        if (i != v.Index && i >= 0 && i < v.Option.count) { v.Index = i; v.Option.SetInitialValue(i); }
                        break;
                    case RowKind.Slider:
                        float value = row.Snap(Safe(row, row.GetValue, v.Value));
                        if (!Mathf.Approximately(value, v.Value) && !v.Slider.pressedDown)
                        {
                            v.Value = value;
                            v.Slider.SetName($"{row.Label}: {row.Show(value)}");
                            float n = Mathf.Clamp01((value - row.Min) / Mathf.Max(row.Max - row.Min, 0.0001f));
                            v.Slider.SetInitialValue(n, n);
                        }
                        break;
                    case RowKind.Step:
                        float now = Safe(row, row.GetValue, v.Value);
                        if (v.Text == null || !Mathf.Approximately(now, v.Value)) { v.Value = now; SetStep(v); }
                        break;
                    case RowKind.Info:
                        string text = Safe(row, row.Text, v.Text);
                        if (text != v.Text) { v.Text = text; v.Button.SetName($"{row.Label}: {text}"); }
                        break;
                    case RowKind.Key: case RowKind.Text:
                        if (v == capturing) break;
                        string entered = row.Kind == RowKind.Key ? KeyName(Safe(row, row.GetKey, KeyCode.None)) : Safe(row, row.GetText, "") ?? "";
                        if (entered != v.Text) ShowTyped(v);
                        break;
                    case RowKind.Button:
                        if (row.LiveLabel == null) break;
                        string label = Safe(row, row.LiveLabel, v.Label);
                        if (label != v.Label) { v.Label = label; v.Button.SetName(label); }
                        break;
                }
            }
        }

        // Keeps the highlighted row (and the header above it) inside the list's window.
        private void ScrollTo(View target)
        {
            if (target == null || layout == null) return;
            float top = 0f, y = 0f, height = target.Height;
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i] == target)
                {
                    top = y;
                    if (i > 0 && views[i - 1].Row?.Kind == RowKind.Header) { top -= views[i - 1].Height; height += views[i - 1].Height; }
                    break;
                }
                y += views[i].Height;
            }
            float window = listRect.rect.height;
            if (window <= 0f) return;
            float wanted = scroll;
            if (top < wanted) wanted = top;
            if (top + height > wanted + window) wanted = top + height - window;
            if (Mathf.Approximately(wanted, scroll)) return;
            scroll = wanted;
            layout.padding.top = -Mathf.RoundToInt(scroll);
            LayoutRebuilder.MarkLayoutForRebuild(listRect);
        }

        private string[] OffOn()
        {
            string off = "Off", on = "On";
            try
            {
                var tp = screen.textProvider;
                if (tp != null) { off = tp.SettingsScreen_ControlSettings_SwitchOptions_Off_Name ?? off; on = tp.SettingsScreen_ControlSettings_SwitchOptions_On_Name ?? on; }
            }
            catch { }
            return new[] { off, on };
        }

        private static void Sound(UiSfx sound)
        {
            try { SingletonAsset.Instance<AudioManager>()?.PlayUiSfx(sound); }
            catch (Exception e) { ScarfPlugin.Logger.LogDebug("sound: " + e.Message); }
        }

        private static void Safe(Row row, Action action)
        {
            try { action(); }
            catch (Exception e) { ScarfPlugin.Logger.LogError($"{row.Label}: {e}"); }
        }

        private static T Safe<T>(Row row, Func<T> get, T fallback)
        {
            try { return get(); }
            catch (Exception e) { ScarfPlugin.Logger.LogError($"{row.Label}: {e}"); return fallback; }
        }

        // ---- for the probe

        // The sliders on screen whose bar doesn't show their value.
        internal static string DebugWrongBars()
        {
            var wrong = "";
            foreach (var m in Menus.Values)
                if (m.Shown)
                    foreach (var v in m.views)
                        if (v.Slider != null && Mathf.Abs(v.Slider.slider.normalizedValue - Mathf.Clamp01((v.Value - v.Row.Min) / Mathf.Max(v.Row.Max - v.Row.Min, 0.0001f))) > 0.03f)
                            wrong += $"{v.Row.Label} {v.Value} drawn at {v.Slider.slider.normalizedValue:0.00}; ";
            return wrong;
        }

        // The highlighted row of the menu on screen: its text and its object.
        internal static string DebugRow(out Transform row)
        {
            row = null;
            foreach (var m in Menus.Values)
            {
                if (!m.Shown || m.list.index < 0 || m.list.index >= m.selectable.Count) continue;
                var v = m.selectable[m.list.index];
                row = v.Go.transform;
                return v.Go.transform.GetComponentInChildren<TextMeshProUGUI>()?.text ?? v.Row.Label;
            }
            return "";
        }

        // The row that gets the button presses: the list keeps it apart from its index.
        private static int HighlightedIndex(ModsMenu m)
        {
            var h = m.list?.highlighted;
            if (h == null) return -1;
            for (int i = 0; i < m.selectable.Count; i++) if (m.selectable[i].Go.GetComponent<UIComponents.Layout.Components.UiComponent>()?.Pointer == h.Pointer) return i;
            return -2;
        }

        // What has been typed so far, "(key)" while a key is waited for, or null.
        internal static string DebugTyped()
        {
            foreach (var m in Menus.Values) if (m.capturing != null) return m.typed ?? "(key)";
            return Typing ? "(key)" : null;
        }

        internal static string DebugState()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var m in Menus.Values)
                sb.Append($"[{m.screen?.name}: category={m.category} shown={m.Shown} page={(m.levels.Count < 2 ? "(mods)" : m.Current.Title)} rows={string.Join("|", System.Linq.Enumerable.Select(m.selectable, v => v.Row?.Label))} views={m.views.Count} selectable={m.selectable.Count} listChildren={m.list?.children?.Count ?? -1} listIndex={m.list?.index} mouseIndex={m.list?.mouseIndex} interactive={m.list?.Interactive} pressGoesTo={HighlightedIndex(m)} moving={UIComponents.Layout.Components.UiComponent.uiIsMoving} input={UIComponents.Layout.Components.UiComponent.inputState} settings={m.screen?.currentSettings?.Count} added={m.added} scroll={m.scroll} desc=\"{m.description?.text}\"] ");
            return sb.ToString();
        }
    }
}
