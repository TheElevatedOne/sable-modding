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
    // The Mods category of one settings screen (the pause menu and the title screen each have their own).
    //
    // The game's screen is a list of category buttons beside one panel per category, and one "settings" object per
    // category that receives the input. Scarf adds an eighth of each before the screen initialises, so the game
    // treats it like its own: a copy of the Credits button, a copy of the Credits panel (a UiList), and a game
    // Credits object pointing at that list (all it does is pass input to its list). The rows are copies of the
    // game's own option switches, sliders and buttons.
    internal sealed class ModsMenu
    {
        private const float RowHeight = 50f, HeaderHeight = 46f, DescriptionHeight = 96f, SideMargin = 96f, TopMargin = 30f;
        private const int Rows = 6;

        private static readonly Dictionary<IntPtr, ModsMenu> Menus = new Dictionary<IntPtr, ModsMenu>();

        private sealed class View
        {
            public Row Row;
            public GameObject Go;
            public float Height;
            public OptionSwitchButton Option;
            public SliderButton Slider;
            public UiPressableButton Button;
            public ModPage Target;          // root rows: the page this opens
            public int Index = -1;
            public float Value = float.NaN;
            public string Text;
        }

        private SettingsBase screen;
        private UiSplitInputContainer split;
        private UiList list;
        private VerticalLayoutGroup layout;
        private RectTransform listRect;
        private TextMeshProUGUI description;
        private Credits settings;
        private GameObject optionTemplate, sliderTemplate, buttonTemplate;
        private int category = -1;

        private readonly List<View> views = new List<View>();
        private readonly List<View> selectable = new List<View>();
        private ModPage page;               // null = the list of mods
        private int pageVersion = -1;
        private bool built, rebuild, wasShown;
        private ModPage lastPage;
        private float nextRefresh, swallowUntil;
        private View capturing, lastHighlighted;
        private int keepIndex;
        private float scroll;

        // ---- hooks

        // Before SettingsBase.Initialize: add the category so the game sets it up with the others.
        internal static void BeforeInitialize(SettingsBase screen)
        {
            if (screen == null || Menus.ContainsKey(screen.Pointer)) return;
            var menu = new ModsMenu { screen = screen };
            try
            {
                if (menu.Inject()) Menus[screen.Pointer] = menu;
            }
            catch (Exception e) { ScarfPlugin.Logger.LogError("Could not add the Mods category: " + e); }
        }

        internal static void AfterInitialize(SettingsBase screen)
        {
            if (screen != null && Menus.TryGetValue(screen.Pointer, out var menu)) menu.EnsureSettings();
        }

        // SettingsBase.HandleInput: true = Scarf used the input, the game must not see it.
        internal static bool OnInput(SettingsBase screen, UiPlayerInput input)
        {
            if (screen == null || !Menus.TryGetValue(screen.Pointer, out var menu)) return false;
            try { return menu.Input(input); }
            catch (Exception e) { ScarfPlugin.Logger.LogError(e); return false; }
        }

        private static Vector3 lastMouse;
        private static float mouseMovedAt = -10f;

        internal static bool IgnoreHover(UiList hovered)
        {
            if (hovered == null || Time.unscaledTime - mouseMovedAt < 0.3f) return false;
            foreach (var m in Menus.Values) if (m.list != null && m.list.Pointer == hovered.Pointer) return true;
            return false;
        }

        internal static void TickAll()
        {
            var mouse = UnityEngine.Input.mousePosition;
            if ((mouse - lastMouse).sqrMagnitude > 1f) { lastMouse = mouse; mouseMovedAt = Time.unscaledTime; }
            List<IntPtr> dead = null;
            foreach (var pair in Menus)
            {
                var menu = pair.Value;
                if (menu.screen == null) { (dead ??= new List<IntPtr>()).Add(pair.Key); continue; }
                try { menu.Tick(); }
                catch (Exception e) { ScarfPlugin.Logger.LogError(e); }
            }
            if (dead != null) foreach (var p in dead) Menus.Remove(p);
        }

        internal static int Count => Menus.Count;

        // ---- building the category

        private bool Inject()
        {
            split = screen.GetComponentInChildren<UiSplitInputContainer>(true);
            var categories = split?.list;
            var components = split?.components;
            var creditsButton = screen.CreditsButton;
            if (categories == null || components == null || components.Length == 0 || creditsButton == null)
            {
                ScarfPlugin.Logger.LogWarning($"{screen.name}: unexpected settings screen, no Mods category added");
                return false;
            }
            var panel = components[components.Length - 1];
            var panelParent = panel.transform.parent;
            foreach (var c in components)
            {
                if (optionTemplate == null) optionTemplate = c.GetComponentInChildren<OptionSwitchButton>(true)?.gameObject;
                if (sliderTemplate == null) sliderTemplate = c.GetComponentInChildren<SliderButton>(true)?.gameObject;
            }
            buttonTemplate = Pressable(panel)?.gameObject;
            if (optionTemplate == null || sliderTemplate == null || buttonTemplate == null || panel.GetComponent<UiList>() == null || panel.GetComponent<RectTransform>() == null)
            {
                ScarfPlugin.Logger.LogWarning($"{screen.name}: the settings widgets to copy were not found, no Mods category added");
                return false;
            }

            // Category button.
            var buttonGo = UnityEngine.Object.Instantiate(creditsButton.gameObject, categories.transform);
            buttonGo.name = "ModsButton";
            var text = buttonGo.transform.Find("BodyGroup/TextCategory")?.GetComponent<TextMeshProUGUI>();
            if (text != null) text.text = "Mods";
            var icon = buttonGo.transform.Find("BodyGroup/IconBackground/Icon")?.GetComponent<Image>();
            var sprite = Icon.Sprite;
            if (icon != null && sprite != null) icon.sprite = sprite;

            // Panel: a copy of the Credits list, emptied. Its one button is kept, hidden, for the Credits object.
            var listGo = UnityEngine.Object.Instantiate(panel, panelParent);
            listGo.name = "ModsList";
            listGo.SetActive(false);
            list = listGo.GetComponent<UiList>();
            var dummy = Pressable(listGo);
            dummy.gameObject.name = "ScarfUnused";
            dummy.transform.SetParent(panelParent, false);
            dummy.gameObject.SetActive(false);
            dummyButton = dummy;
            for (int i = listGo.transform.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(listGo.transform.GetChild(i).gameObject);

            layout = listGo.GetComponent<VerticalLayoutGroup>();
            if (layout != null) layout.padding = new RectOffset(0, 0, 0, 0);
            listRect = listGo.GetComponent<RectTransform>();
            // Placed against the panel (the pause menu and the title screen nest their lists differently): the
            // margins of the game's lists, room for six rows, and the description under them.
            var panelRoot = panelParent;
            while (panelRoot.parent != null && panelRoot.parent != split.transform) panelRoot = panelRoot.parent;
            listGo.transform.SetParent(panelRoot, false);
            var ignore = listGo.GetComponent<LayoutElement>() ?? listGo.AddComponent<LayoutElement>();
            ignore.ignoreLayout = true;
            listRect.anchorMin = new Vector2(0f, 1f); listRect.anchorMax = new Vector2(1f, 1f); listRect.pivot = new Vector2(0.5f, 1f);
            listRect.sizeDelta = new Vector2(-2f * SideMargin, Rows * RowHeight);
            listRect.anchoredPosition = new Vector2(0f, -TopMargin);
            listGo.AddComponent<RectMask2D>();

            // Description of the highlighted row, under the list.
            var descGo = UnityEngine.Object.Instantiate(NameText(optionTemplate), panelRoot);
            descGo.name = "ModsDescription";
            descGo.SetActive(false);
            var le = descGo.GetComponent<LayoutElement>();
            if (le != null) le.ignoreLayout = true;
            var drt = descGo.GetComponent<RectTransform>();
            drt.anchorMin = new Vector2(0f, 1f); drt.anchorMax = new Vector2(1f, 1f); drt.pivot = new Vector2(0.5f, 1f);
            drt.sizeDelta = new Vector2(-2f * SideMargin - 30f, DescriptionHeight);
            drt.anchoredPosition = new Vector2(0f, -TopMargin - Rows * RowHeight - 10f);
            description = descGo.GetComponent<TextMeshProUGUI>();
            description.text = "";
            description.fontSize = 15f;
            description.enableAutoSizing = false;
            description.alignment = TextAlignmentOptions.TopLeft;
            description.enableWordWrapping = true;
            description.overflowMode = TextOverflowModes.Ellipsis;
            description.color = new Color(0f, 0f, 0f, 0.72f);

            var grown = new Il2CppReferenceArray<GameObject>(components.Length + 1);
            for (int i = 0; i < components.Length; i++) grown[i] = components[i];
            category = components.Length;
            grown[category] = listGo;
            split.components = grown;
            ScarfPlugin.Logger.LogInfo($"Mods category added to {screen.name} (category {category})");
            return true;
        }

        private UiPressableButton dummyButton;

        // The label of a row. Looked up by name: the buttons only fill in their own references when they initialise.
        private static GameObject NameText(GameObject row)
        {
            var t = row.transform.Find("Name");
            if (t != null) return t.gameObject;
            return row.GetComponentInChildren<TextMeshProUGUI>(true).gameObject;
        }

        private static UiPressableButton Pressable(GameObject under)
        {
            foreach (var b in under.GetComponentsInChildren<UiPressableButton>(true)) if (b != null) return b;
            return null;
        }

        // The game makes one settings object per category when the screen initialises; ours goes after them.
        private void EnsureSettings()
        {
            var current = screen.currentSettings;
            if (current == null || settings != null || current.Count != category) return;
            settings = new Credits(list, dummyButton);
            current.Add(new IInternalSettings(settings.Pointer));
        }

        // ---- per frame

        private bool Shown => category >= 0 && split != null && split.Index == category && list != null && list.gameObject.activeInHierarchy;

        private void Tick()
        {
            EnsureSettings();
            if (!built) { built = true; Build(); }
            bool shown = Shown;
            if (description != null && description.gameObject.activeSelf != shown) description.gameObject.SetActive(shown);
            if (!shown)
            {
                // Leaving the category goes back to the list of mods.
                if (wasShown && page != null) { page = null; rebuild = true; }
                if (rebuild && !list.gameObject.activeInHierarchy) { rebuild = false; Build(); }
                wasShown = false; capturing = null;
                return;
            }
            wasShown = true;
            if (page != null && page.Version != pageVersion && !rebuild) { rebuild = true; keepIndex = list.index; }
            if (rebuild)
            {
                rebuild = false;
                // Un-highlight first: the list only highlights (and lets its rows take input) when it wasn't already.
                try { list.OnUnhighlighted(); } catch (Exception e) { ScarfPlugin.Logger.LogError("Unhighlight: " + e); }
                Build();
                Reopen();
            }
            if (capturing != null) { Capture(); return; }

            var current = split.ListElementSelected && list.index >= 0 && list.index < selectable.Count ? selectable[list.index] : null;
            if (current != lastHighlighted)
            {
                lastHighlighted = current;
                description.text = current == null ? (page == null ? "" : page.Summary) : Describe(current);
                ScrollTo(current);
            }
            if (Time.unscaledTime >= nextRefresh) { nextRefresh = Time.unscaledTime + 0.25f; Refresh(); }
        }

        private string Describe(View v) => v.Target != null ? v.Target.Summary : v.Row?.Description ?? "";

        private bool Input(UiPlayerInput input)
        {
            if (!Shown || !split.ListElementSelected) return false;
            if (capturing != null || Time.unscaledTime < swallowUntil) return true;
            if (page != null && input.InputType == UiPlayerInputType.Back)
            {
                if (input.WasPressed) { lastPage = page; page = null; rebuild = true; }
                return true;
            }
            return false;
        }

        // ---- rows

        private void Build()
        {
            foreach (var v in views) if (v.Go != null) UnityEngine.Object.DestroyImmediate(v.Go);
            views.Clear(); selectable.Clear();
            lastHighlighted = null; scroll = 0f;
            if (layout != null) layout.padding.top = 0;

            if (page == null)
            {
                foreach (var p in Discovery.Pages())
                {
                    var target = p;
                    var v = AddButton(new Row { Kind = RowKind.Button, Label = p.Title, Pressed = () => { page = target; rebuild = true; } });
                    v.Target = p;
                }
                pageVersion = -1;
            }
            else
            {
                pageVersion = page.Version;
                foreach (var row in Discovery.Rows(page))
                {
                    try { Add(row); }
                    catch (Exception e) { ScarfPlugin.Logger.LogError($"{page.Title}: row {row.Label}: {e}"); }
                }
                ModSettings.RaiseOpened(page);
            }
            if (description != null) description.text = page == null ? "" : page.Summary;
        }

        // The list collects and wires its children when it opens; after a rebuild on screen, open it again.
        private void Reopen()
        {
            try
            {
                list.ClearListState();
                int start = Mathf.Clamp(keepIndex, 0, Math.Max(0, selectable.Count - 1));
                keepIndex = 0;
                if (page == null && lastPage != null) start = Math.Max(0, selectable.FindIndex(v => v.Target == lastPage));
                lastPage = null;
                list.index = start;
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
                case RowKind.Key: AddKey(row); break;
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
            v.Button.SetName(row.Label);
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

        private void AddKey(Row row)
        {
            View v = null;
            var press = new Row { Kind = RowKind.Key, Label = row.Label, Description = row.Description, Pressed = () => { capturing = v; v.Button.SetName($"{row.Label}: press a key (Esc cancels, Backspace clears)"); } };
            v = AddButton(press);
            v.Row = row;
            v.Text = KeyName(row.GetKey());
            v.Button.SetName($"{row.Label}: {v.Text}");
        }

        private static string KeyName(KeyCode k) => k == KeyCode.None ? "not set" : k.ToString();

        private void Capture()
        {
            var v = capturing;
            KeyCode found = KeyCode.None;
            bool done = false;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) done = true;
            else if (UnityEngine.Input.GetKeyDown(KeyCode.Backspace)) { done = true; Safe(v.Row, () => v.Row.SetKey(KeyCode.None)); }
            else if (UnityEngine.Input.anyKeyDown)
                foreach (KeyCode k in KeyCodes)
                    if (k != KeyCode.None && (int)k < (int)KeyCode.Mouse0 && UnityEngine.Input.GetKeyDown(k)) { found = k; break; }
            if (found != KeyCode.None) { done = true; Safe(v.Row, () => v.Row.SetKey(found)); }
            if (!done) return;
            capturing = null;
            swallowUntil = Time.unscaledTime + 0.3f;
            v.Text = KeyName(Safe(v.Row, v.Row.GetKey, KeyCode.None));
            v.Button.SetName($"{v.Row.Label}: {v.Text}");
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
                    case RowKind.Key:
                        if (v == capturing) break;
                        string key = KeyName(Safe(row, row.GetKey, KeyCode.None));
                        if (key != v.Text) { v.Text = key; v.Button.SetName($"{row.Label}: {key}"); }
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

        internal static string DebugState()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var m in Menus.Values)
                sb.Append($"[{m.screen?.name}: category={m.category} shown={m.Shown} page={(m.page == null ? "(mods)" : m.page.Title)} views={m.views.Count} selectable={m.selectable.Count} listChildren={m.list?.children?.Count ?? -1} listIndex={m.list?.index} settings={m.screen?.currentSettings?.Count} scroll={m.scroll} desc=\"{m.description?.text}\"] ");
            return sb.ToString();
        }
    }
}
