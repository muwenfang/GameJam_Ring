using System.Collections;
using Ring.UI;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Ring.Stage
{
    /// <summary>
    /// CharacterStage 演示场景的主菜单：一层压暗遮罩 + 标题 + 开始 / 退出 / 设置。
    ///
    /// 为什么运行时搭而不是手写 .unity：本场景只做展示，菜单元素不多，
    /// 代码搭能保证「一处改、处处一致」；配色与圆角复用 <see cref="UiBuilder"/> / <see cref="HudSprites"/>，
    /// 与游戏内 HUD 是同一套视觉，不会出现两种灰。
    ///
    /// 层级：Screen Space - Overlay + sortingOrder 500，永远压在弹道（SpriteRenderer order 30）之上。
    /// 遮罩除了压暗背景，还兼任「挡住点击」——菜单开着时不会点到后面的战斗。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StageMainMenu : MonoBehaviour
    {
        [Header("遮罩")]
        [Range(0f, 1f)] public float backdropAlpha = 0.84f;

        [Header("文案")]
        public string title = "钟 声";
        public string subtitle = "T H E   B E L L";
        public string startLabel = "开始游戏";
        public string exitLabel = "退出游戏";
        public string settingsLabel = "设 置";

        [Header("布局（1920x1080 参考分辨率下的像素偏移）")]
        public Vector2 titleOffset = new Vector2(0f, 262f);
        public Vector2 startOffset = new Vector2(0f, 8f);
        public Vector2 exitOffset = new Vector2(0f, -132f);
        public Vector2 settingsOffset = new Vector2(-90f, -70f);
        public Vector2 buttonSize = new Vector2(430f, 104f);

        private Canvas canvas;
        private CanvasGroup menuGroup;
        private CanvasGroup settingsGroup;
        private Text fullscreenLabel;
        private bool fading;

        private static readonly Color InkColor = new Color(0.055f, 0.065f, 0.085f, 0.88f);
        private static readonly Color GoldText = new Color(0.88f, 0.74f, 0.44f, 1f);
        private static readonly Color GoldLine = new Color(0.88f, 0.74f, 0.44f, 0.40f);
        private static readonly Color LabelColor = new Color(0.94f, 0.93f, 0.89f, 1f);

        private const int CanvasOrder = 500;
        private const float FadeDuration = 0.38f;

        private void Awake()
        {
            Build();
        }

        // ---------------------------------------------------------------- 构建

        private void Build()
        {
            canvas = UiBuilder.CreateCanvas("StageMenuCanvas", CanvasOrder);
            canvas.transform.SetParent(transform, false);

            // 压暗遮罩：同时吃掉点击，菜单开着时不会误触后面的东西
            UiBuilder.CreateFullScreenPanel(canvas.transform, "Backdrop", new Color(0.02f, 0.025f, 0.035f, backdropAlpha));

            RectTransform root = UiBuilder.CreateRect(canvas.transform, "MenuRoot");
            UiBuilder.Stretch(root);
            menuGroup = root.gameObject.AddComponent<CanvasGroup>();

            BuildTitle(root);
            BuildButtons(root);
            BuildSettingsButton(root);
            BuildSettingsPanel(canvas.transform);

            settingsGroup.alpha = 0f;
            settingsGroup.interactable = false;
            settingsGroup.blocksRaycasts = false;
        }

        private void BuildTitle(RectTransform root)
        {
            RectTransform area = UiBuilder.CreateRect(root, "TitleArea");
            UiBuilder.Place(area, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), titleOffset, new Vector2(1200f, 420f));

            // 主标题：隶书/中宋优先，取不到就用工程统一的中文字体
            var titleText = CreateText(area, "Title", title, 168, new Color(0.95f, 0.84f, 0.58f, 1f), TextAnchor.MiddleCenter);
            titleText.font = PickFont(new[] { "LiSu", "隶书", "STZhongsong", "华文中宋", "Microsoft YaHei", "微软雅黑" }, 128);
            titleText.fontStyle = FontStyle.Normal;
            var outline = titleText.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.07f, 0.05f, 0.02f, 0.9f);
            outline.effectDistance = new Vector2(3f, -3f);
            var shadow = titleText.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.42f);
            shadow.effectDistance = new Vector2(5f, -8f);

            // 副标题：中英夹排，拉开字距当装饰线用
            CreateText(area, "Subtitle", subtitle, 26, new Color(0.82f, 0.73f, 0.55f, 0.92f), TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0f, -130f), new Vector2(900f, 50f));

            // 标题两侧短横线
            AddRule(area, -1f);
            AddRule(area, 1f);
        }

        /// <summary>标题两侧的短装饰线：一侧一条，靠标题外侧摆放。</summary>
        private void AddRule(RectTransform parent, float side)
        {
            RectTransform line = UiBuilder.CreateRect(parent, side < 0 ? "RuleL" : "RuleR");
            UiBuilder.Place(line, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(side * 330f, -130f), new Vector2(150f, 2f));
            var img = line.gameObject.AddComponent<Image>();
            img.color = GoldLine;
            img.raycastTarget = false;
        }

        private void BuildButtons(RectTransform root)
        {
            Button start = CreateMenuButton(root, "Btn_Start", startLabel, startOffset, buttonSize, 38, OnStart);
            CreateMenuButton(root, "Btn_Exit", exitLabel, exitOffset, buttonSize, 38, OnExit);
            // 让「开始游戏」默认高亮，键盘/手柄也好直接确认
            if (start != null) start.Select();
        }

        private void BuildSettingsButton(RectTransform root)
        {
            Button button = CreateMenuButton(root, "Btn_Settings", settingsLabel, Vector2.zero,
                new Vector2(178f, 66f), 28, OpenSettings);
            RectTransform rect = (RectTransform)button.transform;
            // 右上角：贴右边、贴顶边
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = settingsOffset;
            StyleFrame(button, new Vector2(178f, 66f), 8, 0.42f);
        }

        /// <summary>深色圆角底 + 细金边的菜单按钮，hover 时整块提亮。</summary>
        private Button CreateMenuButton(Transform parent, string name, string label, Vector2 pos, Vector2 size,
            int fontSize, UnityEngine.Events.UnityAction onClick, bool showAccent = true)
        {
            RectTransform rect = UiBuilder.CreateRect(parent, name);
            UiBuilder.Place(rect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size);

            var image = rect.gameObject.AddComponent<Image>();
            image.color = InkColor;
            image.raycastTarget = true;

            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.35f, 1.32f, 1.22f, 1f);
            colors.pressedColor = new Color(0.78f, 0.76f, 0.72f, 1f);
            colors.selectedColor = colors.highlightedColor;
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            if (onClick != null) button.onClick.AddListener(onClick);

            StyleFrame(button, size, 10, 0.55f);

            Text text = CreateText(rect, "Label", label, fontSize, LabelColor, TextAnchor.MiddleCenter);
            UiBuilder.Stretch((RectTransform)text.transform);
            text.fontStyle = FontStyle.Normal;

            if (!showAccent) return button;

            // 左侧一道金色短竖线，让按钮不至于是一块纯灰
            RectTransform accent = UiBuilder.CreateRect(rect, "Accent");
            UiBuilder.Place(accent, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(24f, 0f), new Vector2(3f, Mathf.Max(22f, size.y * 0.34f)));
            var accentImage = accent.gameObject.AddComponent<Image>();
            accentImage.color = new Color(0.88f, 0.74f, 0.44f, 0.75f);
            accentImage.raycastTarget = false;

            return button;
        }

        /// <summary>给按钮套一层圆角贴图与描边。尺寸固定，用 1:1 生成的贴图即可，不需要九宫格。</summary>
        private void StyleFrame(Button button, Vector2 size, int radius, float borderAlpha)
        {
            int w = Mathf.RoundToInt(size.x);
            int h = Mathf.RoundToInt(size.y);

            var body = button.GetComponent<Image>();
            if (body != null)
            {
                body.sprite = HudSprites.RoundedFill(w, h, radius);
                body.type = Image.Type.Simple;
            }

            RectTransform frame = UiBuilder.CreateRect(button.transform, "Frame");
            UiBuilder.Stretch(frame);
            var frameImage = frame.gameObject.AddComponent<Image>();
            frameImage.sprite = HudSprites.RoundedOutline(w, h, radius, 2);
            frameImage.color = new Color(0.86f, 0.72f, 0.44f, borderAlpha);
            frameImage.raycastTarget = false;
        }

        private void BuildSettingsPanel(Transform parent)
        {
            RectTransform root = UiBuilder.CreateRect(parent, "SettingsRoot");
            UiBuilder.Stretch(root);
            settingsGroup = root.gameObject.AddComponent<CanvasGroup>();

            // 点击面板外关闭
            var blocker = root.gameObject.AddComponent<Image>();
            blocker.color = new Color(0f, 0f, 0f, 0.55f);
            blocker.raycastTarget = true;
            var blockerButton = root.gameObject.AddComponent<Button>();
            blockerButton.targetGraphic = blocker;
            blockerButton.transition = Selectable.Transition.None;
            blockerButton.onClick.AddListener(CloseSettings);

            RectTransform card = UiBuilder.CreateRect(root, "Card");
            UiBuilder.Place(card, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(680f, 460f));
            var cardImage = card.gameObject.AddComponent<Image>();
            cardImage.sprite = HudSprites.RoundedFill(680, 460, 16);
            cardImage.type = Image.Type.Simple;
            cardImage.color = new Color(0.07f, 0.08f, 0.10f, 1f);
            cardImage.raycastTarget = true;
            card.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(0f, -16f);

            RectTransform frame = UiBuilder.CreateRect(card, "CardFrame");
            UiBuilder.Stretch(frame);
            var frameImage = frame.gameObject.AddComponent<Image>();
            frameImage.sprite = HudSprites.RoundedOutline(680, 460, 16, 2);
            frameImage.color = new Color(0.86f, 0.72f, 0.44f, 0.45f);
            frameImage.raycastTarget = false;

            Text heading = CreateText(card, "Heading", "设 置", 44, GoldText, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0f, 140f), new Vector2(600f, 70f));
            heading.fontStyle = FontStyle.Normal;

            Button fullscreen = CreateMenuButton(card, "Btn_Fullscreen", "", Vector2.zero,
                new Vector2(470f, 88f), 30, ToggleFullscreen, false);
            ((RectTransform)fullscreen.transform).anchoredPosition = new Vector2(0f, 30f);
            fullscreenLabel = fullscreen.transform.Find("Label").GetComponent<Text>();
            fullscreenLabel.text = Screen.fullScreen ? "退出全屏" : "全 屏";

            Button back = CreateMenuButton(card, "Btn_Back", "返 回", Vector2.zero,
                new Vector2(470f, 88f), 30, CloseSettings, false);
            ((RectTransform)back.transform).anchoredPosition = new Vector2(0f, -90f);
        }

        // ---------------------------------------------------------------- 交互

        private void OnStart()
        {
            if (fading) return;
            fading = true;
            StartCoroutine(FadeOutAndClose());
        }

        private IEnumerator FadeOutAndClose()
        {
            var raycaster = canvas.GetComponent<GraphicRaycaster>();
            if (raycaster != null) raycaster.enabled = false;

            float t = 0f;
            while (t < FadeDuration)
            {
                t += Time.unscaledDeltaTime;
                menuGroup.alpha = 1f - Mathf.Clamp01(t / FadeDuration);
                yield return null;
            }
            menuGroup.alpha = 0f;
            canvas.gameObject.SetActive(false);
        }

        private void OnExit()
        {
#if UNITY_EDITOR
            EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OpenSettings()
        {
            settingsGroup.alpha = 1f;
            settingsGroup.interactable = true;
            settingsGroup.blocksRaycasts = true;
        }

        private void CloseSettings()
        {
            settingsGroup.alpha = 0f;
            settingsGroup.interactable = false;
            settingsGroup.blocksRaycasts = false;
        }

        private void ToggleFullscreen()
        {
            Screen.fullScreen = !Screen.fullScreen;
            if (fullscreenLabel != null) fullscreenLabel.text = Screen.fullScreen ? "退出全屏" : "全 屏";
        }

        // ---------------------------------------------------------------- 小工具

        private static Text CreateText(Transform parent, string name, string content, int size, Color color, TextAnchor anchor,
            Vector2? anchorPoint = null, Vector2? position = null, Vector2? rectSize = null)
        {
            Vector2 point = anchorPoint ?? new Vector2(0.5f, 0.5f);
            Vector2 pos = position ?? Vector2.zero;
            Vector2 sz = rectSize ?? new Vector2(900f, 200f);

            RectTransform rect = UiBuilder.CreateRect(parent, name);
            UiBuilder.Place(rect, point, new Vector2(0.5f, 0.5f), pos, sz);

            var text = rect.gameObject.AddComponent<Text>();
            text.text = content;
            text.font = PickFont(null, 64);
            text.fontSize = size;
            text.color = color;
            text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.supportRichText = false;
            return text;
        }

        private static Font cachedFont;
        private static Font cachedTitleFont;

        /// <summary>系统字体里挑一个能显示中文的；标题另外优先书法体。</summary>
        private static Font PickFont(string[] preferred, int sizeHint)
        {
            bool isTitle = preferred != null;
            if (isTitle && cachedTitleFont != null) return cachedTitleFont;
            if (!isTitle && cachedFont != null) return cachedFont;

            string[] candidates = preferred ?? new[]
            {
                "Microsoft YaHei", "微软雅黑", "SimHei", "黑体", "SimSun", "宋体", "Noto Sans CJK SC"
            };

            string[] installed = null;
            try { installed = Font.GetOSInstalledFontNames(); }
            catch (System.Exception) { installed = null; }

            if (installed != null)
            {
                foreach (string name in candidates)
                {
                    if (System.Array.IndexOf(installed, name) < 0) continue;
                    Font font = Font.CreateDynamicFontFromOSFont(name, sizeHint);
                    if (font == null) continue;
                    if (isTitle) cachedTitleFont = font; else cachedFont = font;
                    return font;
                }
            }

            Font fallback = UiBuilder.GetFont();
            if (isTitle) cachedTitleFont = fallback; else cachedFont = fallback;
            return fallback;
        }
    }
}
