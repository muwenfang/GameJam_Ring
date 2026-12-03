using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Ring.EditorTools
{
    /// <summary>
    /// 主菜单的扁平主题：把场景里手工搭的 MainMenu 一次调成「深石板底 + 暖金强调」。
    ///
    /// 为什么全部用纯色：
    /// - 改版前三个按钮用的是 Unity 内置 <c>UISprite</c>（九宫格），这块贴图自带纵向明暗，肉眼看就是渐变；
    /// - 背景是浅黄绿纯色（0.911, 1, 0.796），与游戏内石板色 HUD 完全两个体系。
    /// 所以这里把按钮的 <c>sprite</c> 清成 null（只剩纯色矩形）、<c>Material</c> 保持默认，
    /// 层次只靠**明度差**与**留白**，所有色值都能在 Inspector 的 Color 里直接读懂、直接改。
    ///
    /// 分工：
    /// - <see cref="MainMenuThemeBootstrap"/>：脚本重编译后自动跑一次（只在背景还是改版前那个浅黄绿时才动手，
    ///   所以不会覆盖你后来的手动调整）；
    /// - 「应用主菜单扁平主题」菜单：任何时候都可以再手动跑一遍；
    /// - 「补建主菜单分隔线」才新建 Divider，不点也不影响页面完整。
    /// 全部走 Undo，改坏了 Ctrl+Z 就回去。
    /// </summary>
    public static class MainMenuThemeTools
    {
        internal const string MenuCanvasName = "MainMenu";

        private const string Op = "主菜单扁平主题";

        // ---------- 纯色方案（sRGB） ----------
        private static readonly Color Backdrop = Rgb(0x12, 0x15, 0x1B);
        private static readonly Color Gold = Rgb(0xE8, 0xC0, 0x74);
        private static readonly Color PrimaryFillColor = Rgb(0xD8, 0xA8, 0x4E);
        private static readonly Color PrimaryInkColor = Rgb(0x14, 0x17, 0x1C);
        private static readonly Color SecondaryFillColor = Rgb(0x1F, 0x24, 0x2D);
        private static readonly Color SecondaryInkColor = Rgb(0xC6, 0xCE, 0xDA);
        private static readonly Color DividerColor = new Color(0.910f, 0.753f, 0.455f, 0.18f);

        /// <summary>
        /// 改版前的背景色（场景里的原值）。只有背景仍是这个颜色时才认为「还没上过主题」，
        /// 自动流程据此判断要不要动手，避免把你后来的手动调色又改回去。
        /// </summary>
        private static readonly Color LegacyBackdrop = new Color(0.9110289f, 1f, 0.79559743f, 1f);

        // ---------- 版式（1920×1080 参考像素，Canvas 中心为原点；没有副标题） ----------
        private const int TitleFontSize = 140;
        private const int ButtonFontSize = 40;

        private const float TitleTop = 250f;
        private const float TitleWidth = 900f;
        private const float TitleHeight = 180f;

        private const float ButtonWidth = 340f;
        private const float ButtonHeight = 76f;
        private const float ButtonStep = 96f;

        private const float DividerTop = 150f;
        private const float DividerWidth = 520f;

        [MenuItem("钟声/界面/应用主菜单扁平主题（场景）", false, 45)]
        private static void ApplyFlatTheme()
        {
            Canvas canvas = FindMenuCanvas();
            if (canvas == null)
            {
                Debug.LogWarning(
                    "[主菜单] 当前场景里没有名为 " + MenuCanvasName + " 的根 Canvas，先打开 SampleScene。");
                return;
            }

            Undo.SetCurrentGroupName(Op);
            int group = Undo.GetCurrentGroup();

            ApplyTo(canvas);
            Undo.CollapseUndoOperations(group);

            Selection.activeGameObject = canvas.gameObject;
            Debug.Log(
                "[主菜单] 已切到扁平主题：背景 #12151B、标题暖金 #E8C074 140 号、"
                + "主按钮实心金 #D8A84E + 深字、次按钮 #1F242D + 浅字；按钮贴图已清空（纯色矩形，无渐变）。"
                + "记得 Ctrl+S 保存场景。", canvas);
        }

        [MenuItem("钟声/界面/补建主菜单分隔线（场景）", false, 46)]
        private static void BuildDecor()
        {
            Canvas canvas = FindMenuCanvas();
            if (canvas == null)
            {
                Debug.LogWarning(
                    "[主菜单] 当前场景里没有名为 " + MenuCanvasName + " 的根 Canvas，先打开 SampleScene。");
                return;
            }

            Undo.SetCurrentGroupName("补建主菜单分隔线");
            int group = Undo.GetCurrentGroup();

            Transform parent = canvas.transform;
            Transform found = parent.Find("Divider");
            RectTransform divider;
            if (found is RectTransform existing)
            {
                divider = existing;
                Undo.RecordObject(divider, "补建主菜单分隔线");
            }
            else
            {
                var go = new GameObject("Divider", typeof(RectTransform), typeof(CanvasRenderer));
                Undo.RegisterCreatedObjectUndo(go, "补建主菜单分隔线");
                Undo.SetTransformParent(go.transform, parent, "补建主菜单分隔线");
                divider = (RectTransform)go.transform;
            }

            divider.anchorMin = new Vector2(0.5f, 0.5f);
            divider.anchorMax = new Vector2(0.5f, 0.5f);
            divider.pivot = new Vector2(0.5f, 0.5f);
            divider.sizeDelta = new Vector2(DividerWidth, 2f);
            divider.anchoredPosition = new Vector2(0f, DividerTop);

            Image image = divider.GetComponent<Image>();
            if (image == null)
            {
                image = Undo.AddComponent<Image>(divider.gameObject);
            }
            else
            {
                Undo.RecordObject(image, "补建主菜单分隔线");
            }

            image.sprite = null;
            image.type = Image.Type.Simple;
            image.color = DividerColor;
            image.raycastTarget = false;
            EditorUtility.SetDirty(image);

            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(canvas.gameObject.scene);
            Debug.Log(
                "[主菜单] 已补建分隔线（#E8C074 透明度 0.18、520×2、y=" + DividerTop
                + "，压在 140 号标题的字形下沿之下）。位置与长度可以继续在 Inspector 里调。", canvas);
        }

        // ---------- 主流程 ----------

        /// <summary>
        /// 把主题真正落到画布上。返回是否**确实改动**了东西。
        /// 调用方负责 Undo 分组与 MarkSceneDirty。
        /// </summary>
        internal static bool ApplyTo(Canvas canvas)
        {
            bool changed = false;
            changed |= ApplyCanvasScaler(canvas);
            changed |= PaintBackdrop(canvas.transform);
            changed |= StyleTitle(canvas.transform);
            changed |= StyleButton(canvas.transform, "Start", 0f, true);
            changed |= StyleButton(canvas.transform, "Setting", -ButtonStep, false);
            changed |= StyleButton(canvas.transform, "Exit", -ButtonStep * 2f, false);
            return changed;
        }

        /// <summary>还在改版前的样子吗（背景仍是那抹浅黄绿）？只有这时自动流程才动手。</summary>
        internal static bool LooksUntouched(Canvas canvas)
        {
            RectTransform backdrop = FindRect(canvas.transform, "MenuImage");
            Image image = backdrop != null ? backdrop.GetComponent<Image>() : null;
            if (image == null)
            {
                return false;
            }

            Color c = image.color;
            return Mathf.Abs(c.r - LegacyBackdrop.r) < 0.02f
                && Mathf.Abs(c.g - LegacyBackdrop.g) < 0.02f
                && Mathf.Abs(c.b - LegacyBackdrop.b) < 0.02f;
        }

        internal static Canvas FindMenuCanvas()
        {
            foreach (Canvas canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include))
            {
                if (canvas.name == MenuCanvasName && canvas.isRootCanvas)
                {
                    return canvas;
                }
            }

            return null;
        }

        // ---------- 分步处理 ----------

        /// <summary>
        /// 与 HudCanvas 统一：按 1920×1080 等比缩放。原来主菜单是 Constant Pixel Size，
        /// 4K 下标题只有 1080p 的一半大、窗口模式下又会顶满，只有等比缩放才稳定。
        /// </summary>
        private static bool ApplyCanvasScaler(Canvas canvas)
        {
            var scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler == null)
            {
                scaler = Undo.AddComponent<CanvasScaler>(canvas.gameObject);
            }
            else
            {
                Undo.RecordObject(scaler, Op);
            }

            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            EditorUtility.SetDirty(scaler);
            return true;
        }

        /// <summary>全屏底图：单一深色，顺手关掉 Raycast Target（它盖在按钮下面，勾着会吃点击）。</summary>
        private static bool PaintBackdrop(Transform root)
        {
            RectTransform backdrop = FindRect(root, "MenuImage");
            if (backdrop == null)
            {
                Debug.LogWarning("[主菜单] 找不到 MenuImage，背景没有改成深色。", root);
                return false;
            }

            var image = backdrop.GetComponent<Image>();
            if (image == null)
            {
                return false;
            }

            Undo.RecordObject(image, Op);
            image.sprite = null;
            image.type = Image.Type.Simple;
            image.color = Backdrop;
            image.raycastTarget = false;
            EditorUtility.SetDirty(image);
            return true;
        }

        private static bool StyleTitle(Transform root)
        {
            RectTransform title = FindRect(root, "Title");
            if (title == null)
            {
                Debug.LogWarning("[主菜单] 找不到 Title，标题样式未改。", root);
                return false;
            }

            Undo.RecordObject(title, Op);
            title.sizeDelta = new Vector2(TitleWidth, TitleHeight);
            title.anchoredPosition = new Vector2(0f, TitleTop);

            var text = title.GetComponent<Text>();
            if (text == null)
            {
                return true;
            }

            Undo.RecordObject(text, Op);
            text.fontSize = TitleFontSize;
            text.fontStyle = FontStyle.Bold;
            text.color = Gold;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            EditorUtility.SetDirty(text);
            return true;
        }

        /// <summary>
        /// 一个按钮：统一尺寸与位置；「开始游戏」做主行动（实心金 + 深字），其余深灰底浅字。
        /// <c>sprite</c> 清成 null 是关键——内置 UISprite 自带明暗，留着就还是有渐变。
        /// </summary>
        private static bool StyleButton(Transform root, string name, float y, bool primary)
        {
            RectTransform rect = FindRect(root, name);
            if (rect == null)
            {
                Debug.LogWarning("[主菜单] 找不到按钮 " + name + "，跳过。", root);
                return false;
            }

            Undo.RecordObject(rect, Op);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(ButtonWidth, ButtonHeight);
            rect.anchoredPosition = new Vector2(0f, y);

            var image = rect.GetComponent<Image>();
            if (image != null)
            {
                Undo.RecordObject(image, Op);
                image.sprite = null;
                image.type = Image.Type.Simple;
                image.color = primary ? PrimaryFillColor : SecondaryFillColor;
                image.raycastTarget = true;
                EditorUtility.SetDirty(image);
            }

            Text label = rect.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                Undo.RecordObject(label, Op);
                label.fontSize = ButtonFontSize;
                label.fontStyle = primary ? FontStyle.Bold : FontStyle.Normal;
                label.color = primary ? PrimaryInkColor : SecondaryInkColor;
                label.alignment = TextAnchor.MiddleCenter;
                label.raycastTarget = false;
                EditorUtility.SetDirty(label);
            }

            // 过渡只做「乘色压暗/提亮」，不产生渐变填充：静止 0.94、悬停 1.0、按下 0.82。
            var button = rect.GetComponent<Button>();
            if (button != null)
            {
                Undo.RecordObject(button, Op);
                ColorBlock colors = button.colors;
                colors.normalColor = new Color(0.94f, 0.94f, 0.94f, 1f);
                colors.highlightedColor = Color.white;
                colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
                colors.selectedColor = Color.white;
                colors.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.5f);
                colors.colorMultiplier = 1f;
                colors.fadeDuration = 0.06f;
                button.colors = colors;
                EditorUtility.SetDirty(button);
            }

            return true;
        }

        // ---------- 小工具 ----------

        private static RectTransform FindRect(Transform root, string name)
        {
            foreach (RectTransform child in root.GetComponentsInChildren<RectTransform>(true))
            {
                if (string.Equals(child.name, name, System.StringComparison.OrdinalIgnoreCase))
                {
                    return child;
                }
            }

            return null;
        }

        private static Color Rgb(int r, int g, int b)
        {
            return new Color(r / 255f, g / 255f, b / 255f, 1f);
        }
    }

    /// <summary>
    /// 首次加载自动应用：脚本重编译（含改这一行代码）后，域重载结束就会跑一次
    /// <see cref="MainMenuThemeTools.ApplyTo"/>，不需要在菜单里手点。
    ///
    /// 两道保险，防止「手点过一次之后又被自动改回去」：
    /// - 只在背景仍是改版前那抹浅黄绿（<see cref="MainMenuThemeTools.LooksUntouched"/>）时才动手；
    /// - 场景里没有 MainMenu 画布（比如开着 CharacterStage）就直接跳过。
    /// 应用后会 MarkSceneDirty，Unity 里会显示未保存标记，Ctrl+S 落盘即可。
    /// </summary>
    [InitializeOnLoad]
    internal static class MainMenuThemeBootstrap
    {
        /// <summary>域重载后可能正在刷资源（isUpdating），一次性放弃就等于「没反应」，所以允许有限次重试。</summary>
        private const int MaxRetries = 200;

        private static int retries;

        static MainMenuThemeBootstrap()
        {
            EditorApplication.delayCall += TryApplyOnLoad;
        }

        private static void TryApplyOnLoad()
        {
            // Play 模式下改场景不会落盘，直接等到退出后再来。
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer)
            {
                if (retries++ < MaxRetries)
                {
                    EditorApplication.delayCall += TryApplyOnLoad;
                }

                return;
            }

            retries = 0;

            Canvas canvas = MainMenuThemeTools.FindMenuCanvas();
            if (canvas == null || !MainMenuThemeTools.LooksUntouched(canvas))
            {
                return;
            }

            Undo.SetCurrentGroupName("主菜单扁平主题（自动）");
            int group = Undo.GetCurrentGroup();
            bool changed = MainMenuThemeTools.ApplyTo(canvas);
            Undo.CollapseUndoOperations(group);

            if (!changed)
            {
                return;
            }

            EditorSceneManager.MarkSceneDirty(canvas.gameObject.scene);
            Debug.Log(
                "[主菜单] 已自动应用扁平主题（首次加载）：背景 #12151B、标题暖金 140 号、"
                + "主按钮实心金、次按钮深灰；按钮贴图已清空成纯色矩形，没有渐变。"
                + "场景已标记为未保存，Ctrl+S 保存即可。若要回到旧样式，Ctrl+Z 或直接改颜色。", canvas);
        }
    }
}
