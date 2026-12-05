using Ring.Abilities;
using UnityEngine;
using UnityEngine.UI;

namespace Ring.UI
{
    /// <summary>
    /// 用代码搭一套战斗 HUD 的默认布局（左右血条 + 五个能力槽、中间倒计时 / 回合数 / 地图机制说明）。
    ///
    /// 用途有两个：
    /// 1）场景里没有 HUD 时，<see cref="GameUiController"/> 在运行时兜底搭一套，保证「点开始就有界面」；
    /// 2）编辑器菜单「钟声 / 界面 / 生成战斗 HUD（场景）」调它，把同一套结构落成场景里的真实物体，
    ///    之后就可以在 Hierarchy 里随便挪、在 Inspector 里随便调，不再受代码约束。
    ///
    /// 尺寸按 1920×1080 参考分辨率给（与 <see cref="UiBuilder.CreateCanvas"/> 的 CanvasScaler 一致），
    /// 左右两块各 820 宽、中间 200 宽，留出 28 的边距，互不重叠。
    /// 纵向：左右两块不贴屏幕顶，下移到「血条底边」与「中间倒计时底牌底边」齐平（见 <see cref="SideTopInset"/>）。
    /// </summary>
    public static class BattleHudBuilder
    {
        private const float Margin = 28f;
        private const float SideHeight = 176f;
        private const float NameHeight = 30f;
        private const float BarHeight = 34f;
        private const float BarTop = 34f;
        private const float TraitBoxHeight = 84f;
        private const float TraitBoxTop = 78f;
        private const float BadgeSize = 112f;

        /// <summary>
        /// 倒计时底牌顶部的阶段标签：字号 14、高 20，贴在底牌顶部内缘。
        /// 底牌 112 高、数字 56 号垂直居中（约占 23.5..88.5），标签占 2..22，刚好不压数字。
        /// </summary>
        private const int PhaseLabelFontSize = 14;
        private const float PhaseLabelHeight = 20f;

        /// <summary>
        /// 地图机制说明那一行：字号 15、宽 230、两行高，贴在「回合」下面 4 像素。
        /// 宽度刻意压到中间空带（1920 下约 845..1075）以内，折行也不会压到两侧技能槽的虚线框。
        /// </summary>
        private const int MapInfoFontSize = 15;
        private const float MapInfoWidth = 230f;
        private const float MapInfoHeight = 44f;
        private const float MapInfoGap = 4f;

        /// <summary>
        /// 单个能力槽格：宽 148、高 68（上行槽位名 13、中间人设名 20、最底一行为按键提示 16）。
        /// 5 格 ×148 + 4 ×8 间距 = 772，仍在 796 的槽位行（血条 817）以内；
        /// 112 宽时「蒸汽机械师」这类 5 字人设会顶到格子边缘，所以留出这段余量。
        ///
        /// 纵向余量来自槽位框（<see cref="TraitBoxHeight"/> 84 减去上下各 6 的内边距 = 72）与格子 68 之间。
        /// 格子高 68：上行槽位名 14 + 中间人设名 ≈30（20 号字单行）+ 底部按键提示 20（16 号字）= 64，另留 4 的间隙。
        ///
        /// 按键提示为什么是 16 号而不是 11：这份 HUD 按 1920×1080 参考分辨率缩放到实际屏幕，
        /// 11 号在 1920 显示器上只剩 3~5 像素高，基本认不出；16 号才既压得住、又看得清。
        /// </summary>
        private const float SlotChipWidth = 148f;
        private const float SlotChipHeight = 68f;
        private const float SlotChipBaseHeight = 58f;
        private const int SlotCaptionFontSize = 13;
        private const int SlotValueFontSize = 20;
        private const int SlotKeyFontSize = 16;

        /// <summary>按键提示角标的高度（贴槽格右下角的小长方块；与 BattleHud.KeyHintChipHeight 同口径）。</summary>
        private const float SlotKeyHintHeight = 18f;

        /// <summary>角标初始宽度（运行时由 BattleHud 按文案宽度改写）。</summary>
        private const float SlotKeyHintWidth = 32f;

        /// <summary>角标里的字号：18 高的方块扣掉留白后放 13 号字刚好。</summary>
        private const int SlotKeyHintFontSize = 13;

        /// <summary>中间倒计时那一列的顶边距屏幕顶的距离。</summary>
        private const float CenterTopInset = 8f;

        /// <summary>
        /// 左右两侧根物体的顶边距屏幕顶的距离：血条不贴顶，让「血条底边」与「倒计时底牌底边」齐平。
        /// 推导（单位均为 1920×1080 参考像素）：底牌底边距顶 = CenterTopInset + BadgeSize = 120；
        /// 血条底边距侧块顶 = BarTop + BarHeight = 68；故侧块顶边距顶 = 120 - 68 = 52。
        /// 想整体上下挪只改这个数；场景里对应 Player / Opponent 的 RectTransform 的 Pos Y（取负值，即 -52）。
        /// </summary>
        private const float SideTopInset = CenterTopInset + BadgeSize - BarTop - BarHeight;

        /// <summary>左右两块各占屏幕宽度的这一比例（1920 下约 820 像素），窄屏也不会挤到中间。</summary>
        private const float SideWidthRatio = 0.44f;

        /// <summary>在给定父级下搭一套 HUD，返回挂在根物体上的 <see cref="BattleHud"/>。</summary>
        public static BattleHud Build(Transform parent, string rootName = "BattleHud")
        {
            RectTransform root = UiBuilder.CreateRect(parent, rootName);
            UiBuilder.Stretch(root);

            // 先关掉再挂组件：Awake 会去解析引用，等零件都建好、回填完再让它跑。
            root.gameObject.SetActive(false);
            var hud = root.gameObject.AddComponent<BattleHud>();

            var parts = new BattleHudParts();
            BuildSide(root, "Player", true, new Vector2(Margin, -SideTopInset), ref parts);
            BuildSide(root, "Opponent", false, new Vector2(-Margin, -SideTopInset), ref parts);
            BuildCenter(root, ref parts);
            BuildDetail(root, ref parts);

            hud.AssignParts(parts);
            return hud;
        }

        /// <summary>搭一个带 Canvas / CanvasScaler / GraphicRaycaster 的 HUD 画布（编辑器工具用）。</summary>
        public static BattleHud BuildOnNewCanvas(string canvasName = "HudCanvas", int sortingOrder = 90)
        {
            Canvas canvas = UiBuilder.CreateCanvas(canvasName, sortingOrder);
            return Build(canvas.transform);
        }

        // ---------- 一侧 ----------

        private static void BuildSide(Transform root, string prefix, bool playerSide, Vector2 position, ref BattleHudParts parts)
        {
            // 宽度用相对锚点（左右各占 44%），窄屏时血条跟着缩短，不会挤到中间的倒计时。
            RectTransform side = UiBuilder.CreateRect(root, prefix);
            side.anchorMin = new Vector2(playerSide ? 0f : 1f - SideWidthRatio, 1f);
            side.anchorMax = new Vector2(playerSide ? SideWidthRatio : 1f, 1f);
            side.pivot = new Vector2(playerSide ? 0f : 1f, 1f);
            side.offsetMin = playerSide
                ? new Vector2(Margin, position.y - SideHeight)
                : new Vector2(0f, position.y - SideHeight);
            side.offsetMax = playerSide
                ? new Vector2(0f, position.y)
                : new Vector2(-Margin, position.y);

            // 名字
            Text name = CreateText(
                side, prefix + "Name", playerSide ? "玩家" : "对手", 26,
                new Color(0.96f, 0.97f, 0.99f, 1f),
                playerSide ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(0f, NameHeight));

            // 血条
            RectTransform bar = CreateRect(
                side, prefix + "Bar",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -BarTop), new Vector2(0f, BarHeight));

            var barImage = bar.gameObject.AddComponent<Image>();
            barImage.color = new Color(0.9f, 0.92f, 0.95f, 0.94f);
            barImage.raycastTarget = false;

            RectTransform border = UiBuilder.CreateRect(bar, prefix + "BarBorder");
            UiBuilder.Stretch(border);
            var borderImage = border.gameObject.AddComponent<Image>();
            borderImage.color = new Color(0.14f, 0.19f, 0.29f, 1f);
            borderImage.raycastTarget = false;

            RectTransform fill = UiBuilder.CreateRect(bar, prefix + "BarFill");
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.offsetMin = new Vector2(3f, 3f);
            fill.offsetMax = new Vector2(-3f, -3f);
            var fillImage = fill.gameObject.AddComponent<Image>();
            fillImage.color = playerSide
                ? new Color(0.28f, 0.75f, 0.51f, 1f)
                : new Color(0.88f, 0.35f, 0.31f, 1f);
            fillImage.type = Image.Type.Filled;
            fillImage.fillMethod = Image.FillMethod.Horizontal;
            fillImage.fillOrigin = playerSide ? (int)Image.OriginHorizontal.Left : (int)Image.OriginHorizontal.Right;
            fillImage.fillAmount = 1f;
            fillImage.raycastTarget = false;

            Text value = CreateText(
                bar, prefix + "BarValue", string.Empty, 20, Color.white, TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            // 技能槽（虚线框 + 五格：特质 / 普攻 / 本我 / 自我 / 超我 → 对应人设名）
            RectTransform box = CreateRect(
                side, prefix + "TraitBox",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -TraitBoxTop), new Vector2(0f, TraitBoxHeight));

            var boxImage = box.gameObject.AddComponent<Image>();
            boxImage.color = new Color(0.85f, 0.88f, 0.93f, 0.55f);
            boxImage.raycastTarget = false;

            RectTransform row = UiBuilder.CreateRect(box, prefix + "TraitRow");
            row.anchorMin = Vector2.zero;
            row.anchorMax = Vector2.one;
            row.offsetMin = new Vector2(10f, 6f);
            row.offsetMax = new Vector2(-10f, -6f);

            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 8f;
            layout.childAlignment = playerSide ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.padding = new RectOffset(0, 0, 0, 0);

            for (int i = 0; i < AbilitySlots.Count; i++)
            {
                BuildSlotChip(row, i);
            }

            Text empty = CreateText(
                box, prefix + "TraitEmpty", "状态栏", 18,
                new Color(0.86f, 0.89f, 0.94f, 0.45f), TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            if (playerSide)
            {
                parts.playerName = name;
                parts.playerBar = barImage;
                parts.playerBarBorder = borderImage;
                parts.playerBarFill = fillImage;
                parts.playerBarValue = value;
                parts.playerTraitBox = boxImage;
                parts.playerTraitRow = row;
                parts.playerTraitEmpty = empty;
            }
            else
            {
                parts.opponentName = name;
                parts.opponentBar = barImage;
                parts.opponentBarBorder = borderImage;
                parts.opponentBarFill = fillImage;
                parts.opponentBarValue = value;
                parts.opponentTraitBox = boxImage;
                parts.opponentTraitRow = row;
                parts.opponentTraitEmpty = empty;
            }
        }

        /// <summary>
        /// 一个三行式槽格：上行槽位名（特质 / 普攻 / 本我 / 自我 / 超我），中间人设名，最下行按键提示。
        /// 按键提示的文案由 <see cref="BattleHud"/> 按玩家当前键位填写（占位放默认键位）。
        /// </summary>
        private static void BuildSlotChip(RectTransform row, int index)
        {
            RectTransform slot = UiBuilder.CreateRect(row, "Slot_" + index);
            slot.sizeDelta = new Vector2(SlotChipWidth, SlotChipHeight);

            var image = slot.gameObject.AddComponent<Image>();
            image.color = new Color(0.55f, 0.60f, 0.68f, 0.22f);
            image.raycastTarget = false;

            CreateText(
                slot, "Caption", AbilitySlots.All[index].ToDisplayName(), SlotCaptionFontSize,
                new Color(0.80f, 0.84f, 0.90f, 0.55f), TextAnchor.UpperCenter,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, 0f), new Vector2(-6f, SlotCaptionFontSize + 4f));

            Text value = CreateText(
                slot, "Label", "—", SlotValueFontSize,
                new Color(0.10f, 0.13f, 0.17f, 1f), TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            var valueRect = (RectTransform)value.transform;
            valueRect.offsetMin = new Vector2(3f, 3f);
            valueRect.offsetMax = new Vector2(-(SlotKeyHintHeight + 6f), -(SlotCaptionFontSize + 4f));

            // 按键提示：白底方块角标 + 黑字，贴槽格右下角。
            // 槽格只有 148×32 时放不下「人设名 + 键位」两行，所以键位走角标，人设名靠左让位。
            RectTransform keyChip = CreateRect(
                slot, "KeyHint",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-3f, 3f), new Vector2(SlotKeyHintWidth, SlotKeyHintHeight));

            var keyChipImage = keyChip.gameObject.AddComponent<Image>();
            keyChipImage.color = new Color(0.97f, 0.98f, 1f, 1f);
            keyChipImage.raycastTarget = false;
            keyChipImage.sprite = HudSprites.RoundedFill(
                Mathf.RoundToInt(SlotKeyHintWidth), Mathf.RoundToInt(SlotKeyHintHeight),
                Mathf.RoundToInt(SlotKeyHintHeight * 0.5f));

            Text keyHint = CreateText(
                keyChip, "KeyText", BattleHud.KeyHintFor(index), SlotKeyHintFontSize,
                new Color(0.06f, 0.07f, 0.09f, 1f), TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero,
                false);

            keyHint.horizontalOverflow = HorizontalWrapMode.Overflow;
            keyHint.verticalOverflow = VerticalWrapMode.Overflow;

            slot.gameObject.SetActive(false);
        }

        // ---------- 中间 ----------

        private static void BuildCenter(Transform root, ref BattleHudParts parts)
        {
            RectTransform center = CreateRect(
                root, "Center",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -CenterTopInset), new Vector2(200f, 180f));

            RectTransform badge = CreateRect(
                center, "BellBadge",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(BadgeSize, BadgeSize));

            var badgeImage = badge.gameObject.AddComponent<Image>();
            badgeImage.color = new Color(0.93f, 0.94f, 0.96f, 1f);
            badgeImage.raycastTarget = false;

            RectTransform badgeBorder = UiBuilder.CreateRect(badge, "BellBadgeBorder");
            UiBuilder.Stretch(badgeBorder);
            var badgeBorderImage = badgeBorder.gameObject.AddComponent<Image>();
            badgeBorderImage.color = new Color(0.14f, 0.19f, 0.29f, 1f);
            badgeBorderImage.raycastTarget = false;

            Text bellValue = CreateText(
                badge, "BellValue", "30", 56, new Color(0.10f, 0.14f, 0.22f, 1f), TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, false);

            // 阶段标签：贴在底牌顶部内缘（数字 56 号居中，顶部 22 像素是空的）。
            // 文案与颜色由 BattleHud.RefreshPhase 按 MatchState 改写：收集人设=深绿字，淘汰赛=白字 + 红底。
            Text phaseLabel = CreateText(
                badge, "PhaseLabel", "收集人设", PhaseLabelFontSize,
                new Color(0.16f, 0.42f, 0.30f, 1f), TextAnchor.UpperCenter,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -2f), new Vector2(-8f, PhaseLabelHeight));

            phaseLabel.fontStyle = FontStyle.Bold;

            Text roundValue = CreateText(
                center, "RoundValue", "回合 1 / 3", 22, new Color(0.9f, 0.92f, 0.96f, 1f), TextAnchor.UpperCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -BadgeSize - 8f), new Vector2(240f, 30f));

            // 地图机制说明：贴在「回合」下面，跑起来由 BattleHud 填「当前区域 · 机制」，换图自动换字。
            Text mapInfo = CreateText(
                center, "MapInfo", string.Empty, MapInfoFontSize,
                new Color(0.86f, 0.91f, 0.98f, 0.92f), TextAnchor.UpperCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -BadgeSize - 8f - 30f - MapInfoGap), new Vector2(MapInfoWidth, MapInfoHeight));

            parts.bellBadge = badgeImage;
            parts.bellBadgeBorder = badgeBorderImage;
            parts.bellValue = bellValue;
            parts.roundValue = roundValue;
            parts.phaseLabel = phaseLabel;
            parts.mapInfo = mapInfo;
        }

        // ---------- 左下明细 ----------

        private static void BuildDetail(Transform root, ref BattleHudParts parts)
        {
            Text detail = CreateText(
                root, "Detail", string.Empty, 20, new Color(0.86f, 0.88f, 0.92f, 0.9f), TextAnchor.LowerLeft,
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0.5f, 0f),
                new Vector2(Margin, 24f), new Vector2(900f, 220f));

            detail.horizontalOverflow = HorizontalWrapMode.Wrap;
            detail.verticalOverflow = VerticalWrapMode.Overflow;
            detail.gameObject.SetActive(false);
            parts.detailLabel = detail;
        }

        // ---------- 小工具 ----------

        private static RectTransform CreateRect(
            Transform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 position,
            Vector2 size)
        {
            RectTransform rect = UiBuilder.CreateRect(parent, name);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        private static Text CreateText(
            Transform parent,
            string name,
            string content,
            int fontSize,
            Color color,
            TextAnchor alignment,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 position,
            Vector2 size,
            bool addOutline = true)
        {
            RectTransform rect = UiBuilder.CreateRect(parent, name);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;

            Text text = rect.gameObject.AddComponent<Text>();
            text.text = content;
            text.font = UiBuilder.GetFont();
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;

            if (addOutline)
            {
                var outline = rect.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
                outline.effectDistance = new Vector2(1.5f, -1.5f);
            }

            return text;
        }
    }
}
