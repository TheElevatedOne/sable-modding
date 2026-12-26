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
    internal sealed partial class ModsMenu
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
            public int Index = -1;
            public float Value = float.NaN;
            public string Text;
            public string Label;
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
        private bool built, rebuild, wasShown;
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

        // After SettingsBase.Initialize and after every InitialiseSubSettings (each time the screen opens).
        internal static void AfterInitialize(SettingsBase screen)
        {
            if (screen == null || !Menus.TryGetValue(screen.Pointer, out var menu)) return;
            try { menu.EnsureSettings(); }
            catch (Exception e) { ScarfPlugin.Logger.LogError("Mods category: " + e); }
        }

        // SettingsBase.HandleInput: true = Scarf used the input, the game must not see it.
        internal static bool OnInput(SettingsBase screen, UiPlayerInput input)
        {
            if (screen == null || !Menus.TryGetValue(screen.Pointer, out var menu)) return false;
            try { menu.EnsureSettings(); return menu.Input(input); }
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

        // The game makes one settings object per category every time the screen opens, and throws them all away when
        // it closes. Ours goes after them each time: without it every input in the Mods category is an error.
        private void EnsureSettings()
        {
            var current = screen.currentSettings;
            if (current == null || current.Count != category) return;
            settings = new Credits(list, dummyButton);
            current.Add(new IInternalSettings(settings.Pointer));
            added++;
        }

        private int added;      // how often that was needed (for the probe)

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
                if (wasShown && levels.Count > 1) { levels.RemoveRange(1, levels.Count - 1); keepIndex = levels[0].Index; rebuild = true; }
                if (rebuild && !list.gameObject.activeInHierarchy) { rebuild = false; Build(); }
                wasShown = false; capturing = null;
                return;
            }
            wasShown = true;
            if (Current.Page != null && Current.Page.Version != Current.Version && !rebuild) { rebuild = true; keepIndex = list.index; }
            if (rebuild)
            {
                rebuild = false;
                // Un-highlight first: the list only highlights (and lets its rows take input) when it wasn't already.
                // Then let it forget its rows, while they still exist.
                try { list.OnUnhighlighted(); list.ClearListState(); } catch (Exception e) { ScarfPlugin.Logger.LogError("Unhighlight: " + e); }
                Build();
                Reopen();
            }
            if (capturing != null) { Capture(); return; }

            var current = split.ListElementSelected && list.index >= 0 && list.index < selectable.Count ? selectable[list.index] : null;
            if (current != lastHighlighted)
            {
                lastHighlighted = current;
                description.text = current == null ? Current.Summary : current.Row?.Description ?? "";
                ScrollTo(current);
            }
            if (Time.unscaledTime >= nextRefresh) { nextRefresh = Time.unscaledTime + 0.25f; Refresh(); }
        }

        // A text or a key is being typed on some page, or was a moment ago.
        internal static bool Typing
        {
            get
            {
                foreach (var m in Menus.Values)
                    if (m.capturing != null || Time.unscaledTime < m.swallowUntil) return true;
                return false;
            }
        }

        private bool Input(UiPlayerInput input)
        {
            if (!Shown || !split.ListElementSelected) return false;
            if (capturing != null || Time.unscaledTime < swallowUntil) return true;
            if (levels.Count > 1 && input.InputType == UiPlayerInputType.Back)
            {
                if (input.WasPressed) { Sound(UiSfx.Back); Leave(); }
                return true;
            }
            return false;
        }
    }
}
