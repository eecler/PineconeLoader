using System;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Mgt2.Loader;

internal static class ModsMenu
{
    private const string ButtonName = "Button_Mgt2Mods";

    internal static void Attach(Menu_Start menu, ModHost host)
    {
        var buttons = menu.uiObjects[4].transform;
        var existing = buttons.Find(ButtonName);
        var settings = GameObject.FindWithTag("Main").GetComponent<settingsScript>();
        if (existing)
        {
            existing.GetComponentInChildren<Text>().text = settings.language == 9 ? "Моды" : "Mods";
            return;
        }

        var template = buttons.Find("Button_Optionen").gameObject;
        var view = new View(menu, host, settings, template);
        var button = view.NewButton(buttons, view.Translate("Mods", "Моды"), view.Open, ButtonName);
        button.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);
    }

    private sealed class View
    {
        private readonly Menu_Start menu;
        private readonly ModHost host;
        private readonly settingsScript settings;
        private readonly GameObject template;
        private readonly Text templateText;
        private GameObject overlay;
        private RectTransform window;
        private RectTransform entries;
        private RectTransform details;
        private ScrollRect listScroll;
        private ScrollRect detailsScroll;
        private CanvasGroup menuButtons;
        private CanvasGroup languageDropdown;
        private Text title;
        private Text notice;
        private Button safe;
        private Button restart;
        private Button logs;
        private Button close;
        private int selected;
        private string error;

        internal View(Menu_Start menu, ModHost host, settingsScript settings, GameObject template)
        {
            this.menu = menu;
            this.host = host;
            this.settings = settings;
            this.template = template;
            templateText = template.GetComponentInChildren<Text>();
        }

        internal string Translate(string english, string russian) => settings.language == 9 ? russian : english;

        internal void Open()
        {
            try
            {
                Show();
            }
            catch (Exception exception)
            {
                if (overlay)
                {
                    overlay.SetActive(false);
                    Object.Destroy(overlay);
                    overlay = null;
                }
                SetMenuInteraction(true);
                Debug.LogException(exception);
            }
        }

        private void Show()
        {
            if (!overlay)
                Build();

            var area = ((RectTransform)menu.transform).rect;
            window.sizeDelta = new Vector2(Mathf.Clamp(area.width - 20f, 500f, 820f),
                Mathf.Clamp(area.height - 20f, 350f, 550f));
            window.localScale = Vector3.one * Mathf.Clamp(Mathf.Min(area.width / 1070f, area.height / 730f), 1f, 2f);
            overlay.transform.SetAsLastSibling();
            SetMenuInteraction(false);
            overlay.SetActive(true);
            Render();
            Canvas.ForceUpdateCanvases();
            listScroll.verticalNormalizedPosition = 1f;
            detailsScroll.verticalNormalizedPosition = 1f;
            EventSystem.current?.SetSelectedGameObject(close.gameObject);
        }

        internal Button NewButton(Transform parent, string label, Action action, string name = "Button")
        {
            var clone = Object.Instantiate(template, parent, false);
            clone.name = name;
            var button = clone.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() => action());
            var text = clone.GetComponentInChildren<Text>(true);
            var localizer = text.GetComponent<setText>();
            if (localizer)
                localizer.enabled = false;
            text.supportRichText = false;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 10;
            text.resizeTextMaxSize = text.fontSize;
            text.text = label;
            return button;
        }

        private void Build()
        {
            var canvas = menu.GetComponentInParent<GUI_Main>();
            var nativeWindow = canvas.uiObjects[150].transform.Find("WindowMain");
            var nativeFill = nativeWindow.Find("Fill_Window").GetComponent<Image>();
            var nativeTitle = nativeWindow.Find("Fill_Titleleiste/Titelleiste");
            if (!menuButtons)
                menuButtons = menu.uiObjects[4].AddComponent<CanvasGroup>();
            if (!languageDropdown)
                languageDropdown = menu.uiObjects[3].AddComponent<CanvasGroup>();

            var root = Rect(menu.transform, "Mgt2ModsWindow");
            overlay = root.gameObject;
            overlay.SetActive(false);
            Stretch(root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            root.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .56f);

            window = Rect(root, "WindowMain");
            Style(window.gameObject.AddComponent<Image>(), nativeWindow.GetComponent<Image>());
            var fill = Rect(window, "Fill_Window");
            Stretch(fill, Vector2.zero, Vector2.one, new Vector2(5f, 5f), new Vector2(-5f, -5f));
            Style(fill.gameObject.AddComponent<Image>(), nativeFill);

            var header = Rect(window, "TitleBar");
            Stretch(header, new Vector2(0, 1), Vector2.one, new Vector2(8, -47), new Vector2(-8, -8));
            Style(header.gameObject.AddComponent<Image>(), nativeTitle.GetComponent<Image>());
            var titleBox = Rect(header, "Title");
            Stretch(titleBox, Vector2.zero, Vector2.one, new Vector2(16, 0), new Vector2(-58, 0));
            title = Label(titleBox, 22, TextAnchor.MiddleLeft, FontStyle.Bold);

            var closeObject = Object.Instantiate(nativeTitle.Find("Button_Close").gameObject, header, false);
            closeObject.name = "Button_Close";
            var closeRect = (RectTransform)closeObject.transform;
            Stretch(closeRect, Vector2.one, Vector2.one, new Vector2(-41, -35), new Vector2(-5, -4));
            close = closeObject.GetComponent<Button>();
            close.onClick = new Button.ButtonClickedEvent();
            close.onClick.AddListener(Close);

            var listBox = Rect(window, "ModsList");
            Stretch(listBox, Vector2.zero, new Vector2(.34f, 1), new Vector2(14, 59), new Vector2(-5, -56));
            listScroll = Scroll(listBox, nativeWindow, out entries);

            var detailsBox = Rect(window, "ModDetails");
            Stretch(detailsBox, new Vector2(.34f, 0), Vector2.one, new Vector2(5, 59), new Vector2(-14, -56));
            detailsScroll = Scroll(detailsBox, nativeWindow, out details);

            var footer = Rect(window, "Footer");
            Stretch(footer, Vector2.zero, Vector2.right, new Vector2(14, 12), new Vector2(-14, 48));
            var horizontal = footer.gameObject.AddComponent<HorizontalLayoutGroup>();
            horizontal.spacing = 8;
            horizontal.childControlWidth = horizontal.childControlHeight = true;
            horizontal.childForceExpandWidth = horizontal.childForceExpandHeight = false;
            var noticeBox = Rect(footer, "Notice");
            notice = Label(noticeBox, 14, TextAnchor.MiddleLeft);
            noticeBox.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
            safe = NewButton(footer, "", () => Run(() => host.SetSafeMode(!host.SafeMode), refresh: true));
            Layout(safe.gameObject, 140, 30);
            restart = NewButton(footer, "", () => Run(host.Restart));
            Layout(restart.gameObject, 114, 30);
            logs = NewButton(footer, "", () => Run(OpenLog));
            Layout(logs.gameObject, 76, 30);
        }

        private void Close()
        {
            overlay.SetActive(false);
            SetMenuInteraction(true);
            var button = menu.uiObjects[4].transform.Find(ButtonName);
            if (button)
                EventSystem.current?.SetSelectedGameObject(button.gameObject);
        }

        private void SetMenuInteraction(bool value)
        {
            if (menuButtons)
                menuButtons.interactable = value;
            if (languageDropdown)
                languageDropdown.interactable = value;
        }

        private void OpenLog()
        {
            var path = Path.GetFullPath(host.LogPath);
            if (!File.Exists(path))
                path = Path.GetDirectoryName(path);
            if (path == null || (!File.Exists(path) && !Directory.Exists(path)))
                throw new IOException(Translate("Log is unavailable.", "Журнал пока недоступен."));
            Application.OpenURL(new Uri(path).AbsoluteUri);
        }

        private void Render()
        {
            title.text = "PineconeLoader  •  " + Translate("Mods", "Моды");
            SetButtonText(safe, host.SafeMode ? Translate("Safe mode: on", "Без модов: вкл.") :
                Translate("Safe mode: off", "Без модов: выкл."));
            SetButtonText(restart, Application.platform == RuntimePlatform.WindowsPlayer
                ? Translate("Save & quit", "Выйти из игры") : Translate("Restart", "Перезапуск"));
            SetButtonText(logs, Translate("Logs", "Журнал"));
            restart.interactable = host.RestartRequired;
            UpdateNotice();
            Clear(entries);

            var mods = host.Mods;
            if (mods.Count == 0)
            {
                Body(entries, Translate("No installed mods", "Моды не установлены"));
                Clear(details);
                return;
            }

            selected = Mathf.Clamp(selected, 0, mods.Count - 1);
            for (int i = 0; i < mods.Count; i++)
            {
                var index = i;
                var entry = mods[i];
                var active = i == selected;
                var button = NewButton(entries, (active ? "● " : "") + (entry.Name ?? entry.Id), () =>
                {
                    selected = index;
                    error = null;
                    Render();
                    Canvas.ForceUpdateCanvases();
                    detailsScroll.verticalNormalizedPosition = 1f;
                });
                Layout(button.gameObject, -1, 38);
                var text = button.GetComponentInChildren<Text>();
                text.resizeTextMinSize = 12;
                text.resizeTextMaxSize = 17;
                if (active)
                {
                    var colors = button.colors;
                    colors.normalColor = colors.selectedColor;
                    button.colors = colors;
                }
            }

            RenderDetails(mods[selected]);
        }

        private void RenderDetails(ModInfo mod)
        {
            Clear(details);
            var name = Body(details, mod.Name ?? mod.Id, 21, FontStyle.Bold);
            name.color = new Color(.01f, .25f, .30f);
            Body(details, Translate("Author: ", "Автор: ") + (mod.Author ?? ""));
            Body(details, Translate("Version: ", "Версия: ") + (mod.Version ?? ""));
            Body(details, Translate("Status: ", "Состояние: ") + (mod.Status ?? ""));
            if (mod.Manifest != null)
                Body(details, mod.Manifest.Mode switch
                {
                    ModMode.Client => Translate("Multiplayer • Local only", "Сетевая игра • Только на этом компьютере"),
                    ModMode.Synchronized => Translate("Multiplayer • Required for all players", "Сетевая игра • Нужен всем игрокам"),
                    _ => Translate("Single-player only • Disable and restart before joining",
                        "Только одиночная игра • Для сетевой отключите мод и перезапустите игру")
                });
            if (!string.IsNullOrWhiteSpace(mod.Description))
                Body(details, mod.Description);
            Body(details, Translate("Dependencies: ", "Зависимости: ") +
                (mod.Dependencies.Count == 0 ? "—" : string.Join(", ", mod.Dependencies)));
            Body(details, Translate("Incompatibilities: ", "Несовместимости: ") +
                (mod.Incompatibilities.Count == 0 ? "—" : string.Join(", ", mod.Incompatibilities)));
            if (!string.IsNullOrWhiteSpace(mod.Error))
                Body(details, Translate("Error: ", "Ошибка: ") + mod.Error).color = new Color(.52f, .05f, .02f);

            if (!string.IsNullOrWhiteSpace(mod.Id) && mod.Status != "Invalid")
            {
                var enabled = host.IsEnabled(mod.Id);
                var toggle = NewButton(details,
                    enabled ? Translate("Disable on restart", "Отключить при перезапуске") :
                    Translate("Enable on restart", "Включить при перезапуске"),
                    () => Run(() => host.SetEnabled(mod.Id, !enabled), refresh: true));
                Layout(toggle.gameObject, -1, 34);
            }

            if (mod.Options.Count > 0)
                Body(details, Translate("Settings", "Настройки"), 18, FontStyle.Bold);
            foreach (var option in mod.Options)
                ShowOption(mod, option);
        }

        private void ShowOption(ModInfo mod, ModOption option)
        {
            var kind = option.Kind?.ToLowerInvariant();
            if (kind == "action" || kind == "bool" || kind == "boolean")
            {
                var isAction = kind == "action";
                var enabled = bool.TryParse(option.Value, out var value) && value;
                var label = isAction ? option.Label : option.Label + (enabled ? Translate(": on", ": вкл.") :
                    Translate(": off", ": выкл."));
                var button = NewButton(details, label, () => Run(() => host.SetOption(mod.Id, option.Key,
                    isAction ? option.Value ?? "" : enabled ? "false" : "true"), refresh: true));
                Layout(button.gameObject, -1, 32);
                return;
            }

            Body(details, option.Label);
            var row = Rect(details, "Setting");
            Layout(row.gameObject, -1, 32);
            var inputBox = Rect(row, "Value");
            Stretch(inputBox, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-96, 0));
            Style(inputBox.gameObject.AddComponent<Image>(), menu.uiObjects[6].GetComponent<Image>());
            var field = inputBox.gameObject.AddComponent<InputField>();
            field.targetGraphic = inputBox.GetComponent<Image>();
            var inputText = Rect(inputBox, "Text");
            Stretch(inputText, Vector2.zero, Vector2.one, new Vector2(9, 1), new Vector2(-9, -1));
            field.textComponent = Label(inputText, 16, TextAnchor.MiddleLeft);
            field.textComponent.horizontalOverflow = HorizontalWrapMode.Overflow;
            field.textComponent.verticalOverflow = VerticalWrapMode.Truncate;
            field.textComponent.raycastTarget = false;
            field.text = option.Value ?? "";
            var apply = NewButton(row, Translate("Apply", "Применить"),
                () => Run(() => host.SetOption(mod.Id, option.Key, field.text)));
            Stretch((RectTransform)apply.transform, Vector2.right, Vector2.one, new Vector2(-88, 0), Vector2.zero);
        }

        private void Run(Action action, bool refresh = false)
        {
            try
            {
                action();
                error = null;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Debug.LogException(ex);
            }

            if (refresh)
                Render();
            else
            {
                restart.interactable = host.RestartRequired;
                UpdateNotice();
            }
        }

        private void UpdateNotice()
        {
            notice.text = error ?? (host.RestartRequired ?
                Translate("Changes apply after restart.", "Изменения вступят в силу после перезапуска.") : "");
            notice.color = error == null ? Color.black : new Color(.52f, .05f, .02f);
        }

        private Text Body(RectTransform parent, string value, int size = 16, FontStyle style = FontStyle.Normal)
        {
            var rect = Rect(parent, "Text");
            var label = Label(rect, size, TextAnchor.UpperLeft, style);
            label.text = value;
            return label;
        }

        private Text Label(RectTransform rect, int size, TextAnchor alignment, FontStyle style = FontStyle.Normal)
        {
            var text = rect.gameObject.AddComponent<Text>();
            text.font = templateText.font;
            text.fontSize = size;
            text.fontStyle = style;
            text.alignment = alignment;
            text.color = alignment == TextAnchor.MiddleLeft && style == FontStyle.Bold ? Color.white : new Color(.075f, .105f, .14f);
            text.supportRichText = false;
            text.raycastTarget = false;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        private static ScrollRect Scroll(RectTransform box, Transform nativeWindow, out RectTransform content)
        {
            var native = nativeWindow.Find("Scroll View");
            var scroll = box.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 27;
            var viewport = Rect(box, "Viewport");
            Stretch(viewport, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-16, 0));
            var backdrop = viewport.gameObject.AddComponent<Image>();
            backdrop.color = new Color(1f, 1f, 1f, .42f);
            viewport.gameObject.AddComponent<RectMask2D>();

            content = Rect(viewport, "Content");
            content.pivot = new Vector2(.5f, 1f);
            Stretch(content, Vector2.up, Vector2.one, Vector2.zero, Vector2.zero);
            var list = content.gameObject.AddComponent<VerticalLayoutGroup>();
            list.padding = new RectOffset(8, 8, 8, 8);
            list.spacing = 6;
            list.childControlWidth = list.childControlHeight = true;
            list.childForceExpandWidth = true;
            list.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var bar = Object.Instantiate(native.Find("Scrollbar Vertical").gameObject, box, false);
            Stretch((RectTransform)bar.transform, Vector2.right, Vector2.one, new Vector2(-14, 0), Vector2.zero);
            var scrollbar = bar.GetComponent<Scrollbar>();
            scrollbar.onValueChanged = new Scrollbar.ScrollEvent();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.verticalScrollbar = scrollbar;
            return scroll;
        }

        private static void Clear(Transform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                var child = root.GetChild(i).gameObject;
                child.SetActive(false);
                Object.Destroy(child);
            }
        }

        private static void Layout(GameObject obj, float width, float height)
        {
            var layout = obj.AddComponent<LayoutElement>();
            layout.preferredWidth = width;
            layout.preferredHeight = height;
        }

        private static void SetButtonText(Button button, string label) =>
            button.GetComponentInChildren<Text>(true).text = label;

        private static void Style(Image image, Image source)
        {
            image.sprite = source.sprite;
            image.type = source.type;
            image.color = source.color;
            image.material = source.material;
            image.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
        }

        private static RectTransform Rect(Transform parent, string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Stretch(RectTransform rect, Vector2 min, Vector2 max, Vector2 start, Vector2 end)
        {
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = start;
            rect.offsetMax = end;
        }
    }
}
