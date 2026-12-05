using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Ring.Abilities;
using Ring.Bells;
using Ring.Characters;
using Ring.Flow;
using Ring.Inputs;
using Ring.Maps;
using UnityEngine;
using UnityEngine.UI;

namespace Ring.UI
{
    /// <summary>「对手」这一侧的取人方式。</summary>
    public enum HudOpponentPick
    {
        /// <summary>离玩家最近的在场合格者（默认，混战时最符合直觉）。</summary>
        Nearest = 0,

        /// <summary>按生成顺序第一个还活着的非玩家。</summary>
        FirstAlive = 1,

        /// <summary>固定 id（调试用；盯死某个人机看数据）。</summary>
        FixedId = 2,
    }

    /// <summary>
    /// <see cref="BattleHud"/> 的零件引用。用结构体集中传参，避免十几参的构造函数。
    /// 全部可以由用户在场景里手工搭好后拖进来；留空则按名字自动找。
    /// </summary>
    public struct BattleHudParts
    {
        public Text playerName;
        public Image playerBar;
        public Image playerBarBorder;
        public Image playerBarFill;
        public Text playerBarValue;
        public Image playerTraitBox;
        public RectTransform playerTraitRow;
        public Text playerTraitEmpty;

        public Text opponentName;
        public Image opponentBar;
        public Image opponentBarBorder;
        public Image opponentBarFill;
        public Text opponentBarValue;
        public Image opponentTraitBox;
        public RectTransform opponentTraitRow;
        public Text opponentTraitEmpty;

        public Image bellBadge;
        public Image bellBadgeBorder;
        public Text bellValue;
        public Text roundValue;

        /// <summary>倒计时底牌顶部的阶段标签（收集人设 / 淘汰赛）；可不给，运行时按 buildPhaseLabelIfMissing 补建。</summary>
        public Text phaseLabel;

        /// <summary>倒计时下方的「地图 · 机制」一行；可不给，运行时按 buildMapInfoIfMissing 补建。</summary>
        public Text mapInfo;

        public Text detailLabel;
    }

    /// <summary>
    /// 战斗 HUD：玩家 / 对手血条 + 双方「五个能力槽」 + 中央钟声倒计时与回合数。
    ///
    /// 设计约定（与设计稿一致）：
    /// - 左右各一块：名字在血条上方、血条居中、血条下方是虚线「技能槽」框，固定 5 格，
    ///   按 <see cref="AbilitySlots.All"/> 的顺序显示 **特质 / 普攻 / 本我 / 自我 / 超我**
    ///   各自装的是**哪个人设**（例：`特质 剑客`、`本我 钟表师`），空格只显示槽位名；
    /// - 中间一块：圆角底牌里是「距离下一次钟声还有几秒」，下面一行是「回合 X / Y」，
    ///   再下面一行是「地图 · 机制」的极简提示（例：`Z2 蒸汽井盖 · 井口预警 1 秒 · 喷发 5 伤害`），
    ///   地图一换（位置钟声 / B8 死亡重分配）就跟着换。
    ///
    /// 三层分工：
    /// - 本组件只管读（GameFlow → CharacterInstance.Loadout → 五个槽的人设名）和摆字，
    ///   不改钟声规则、不改数值、不生成角色；
    /// - 位置与尺寸全部来自 RectTransform，用户在场景里怎么摆就怎么显示；
    /// - 圆角 / 虚线贴图在运行时按实际像素尺寸生成（见 <see cref="HudSprites"/>），
    ///   用户自己给 Image 指定了贴图就不会被覆盖。
    ///
    /// 接法：场景里手搭 HUD 后把零件拖进 Inspector；或者用菜单「钟声 / 界面 / 生成战斗 HUD（场景）」生成一套再改。
    /// 场景里没有 HUD 时，<see cref="GameUiController"/> 会在运行时用 <see cref="BattleHudBuilder"/> 兜底搭一套。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/界面 战斗 HUD")]
    public sealed class BattleHud : MonoBehaviour
    {
        // ---------- 名字约定：留空的引用按这些名字在子物体里找 ----------
        // 槽位行保留了旧名 TraitRow，同时接受新名 SkillRow（两种都能自动找到）。
        private const string PlayerNameName = "PlayerName";
        private const string PlayerBarName = "PlayerBar";
        private const string PlayerBarBorderName = "PlayerBarBorder";
        private const string PlayerBarFillName = "PlayerBarFill";
        private const string PlayerBarValueName = "PlayerBarValue";
        private const string PlayerTraitBoxName = "PlayerTraitBox";
        private const string PlayerTraitRowName = "PlayerTraitRow";
        private const string PlayerSlotRowAliasName = "PlayerSkillRow";
        private const string PlayerTraitEmptyName = "PlayerTraitEmpty";

        private const string OpponentNameName = "OpponentName";
        private const string OpponentBarName = "OpponentBar";
        private const string OpponentBarBorderName = "OpponentBarBorder";
        private const string OpponentBarFillName = "OpponentBarFill";
        private const string OpponentBarValueName = "OpponentBarValue";
        private const string OpponentTraitBoxName = "OpponentTraitBox";
        private const string OpponentTraitRowName = "OpponentTraitRow";
        private const string OpponentSlotRowAliasName = "OpponentSkillRow";
        private const string OpponentTraitEmptyName = "OpponentTraitEmpty";

        private const string BellBadgeName = "BellBadge";
        private const string BellBadgeBorderName = "BellBadgeBorder";
        private const string BellValueName = "BellValue";
        private const string RoundValueName = "RoundValue";

        // 阶段标签：手搭时叫 PhaseLabel（也认 PhaseBadge / StageLabel）。
        private const string PhaseLabelName = "PhaseLabel";
        private const string PhaseLabelAliasName = "PhaseBadge";
        private const string PhaseLabelLabelAliasName = "StageLabel";

        // 地图机制说明：手搭时叫 MapInfo（也认 MapMechanic / MapInfoLabel）。
        private const string MapInfoName = "MapInfo";
        private const string MapInfoAliasName = "MapMechanic";
        private const string MapInfoLabelAliasName = "MapInfoLabel";

        private const string DetailName = "Detail";

        // 槽格最底一行的按键提示（留空则按这个名字自动找、再没有就运行时补建）。
        // 子物体结构 = 白底（Image，胶囊形）+ 黑字（Text），文字是底块的子物体。
        private const string KeyHintName = "KeyHint";
        private const string KeyHintAliasName = "KeyLabel";

        /// <summary>
        /// 按键提示角标的高度。槽格只有 148×32 时塞不下「人设名 + 白底键位」两行，
        /// 所以键位做成贴右下角的**长方形**小角标（宽度随文案变），人设名靠左让位，整体高度不变。
        /// </summary>
        private const float KeyHintChipHeight = 18f;

        /// <summary>角标距格子右 / 下边缘的内缩。</summary>
        private const float KeyHintChipInset = 3f;

        /// <summary>角标宽度范围：短文案（1）不缩成方块，长文案（未绑定）也不撑破格子。</summary>
        private const float KeyHintChipMinWidth = 20f;
        private const float KeyHintChipMaxWidth = 52f;

        /// <summary>角标里文字左右各留的内边距。</summary>
        private const float KeyHintTextPadding = 3f;

        // 冷却显示：槽格下的两个可选子物体（留空则按这些名字自动找、再没有就运行时补建）。
        // CooldownMask 盖在槽格上，从下往上收，负责「变灰」；Cooldown 是压在蒙版之上的剩余秒数。
        private const string CooldownLabelName = "Cooldown";
        private const string CooldownLabelAliasName = "CD";
        private const string CooldownMaskName = "CooldownMask";
        private const string CooldownMaskAliasName = "CooldownOverlay";

        [Header("数据来源")]
        [SerializeField]
        [Tooltip("游戏流程；留空时自动取 GameFlow.Instance。")]
        private GameFlow gameFlow;

        [SerializeField]
        [Tooltip("是否优先把「本场 1v1 的对手」显示在右侧；关掉则用下面的取人规则（调试旧行为时用）。")]
        private bool preferPairedOpponent = true;

        [SerializeField]
        [Tooltip("右侧「对手」取谁：离玩家最近 / 第一个活着的 / 固定 id。preferPairedOpponent 打开时先按本场配对取。")]
        private HudOpponentPick opponentPick = HudOpponentPick.Nearest;

        [SerializeField]
        [Tooltip("opponentPick = FixedId 时盯住的人机 id。")]
        private int fixedOpponentId = 1;

        [Header("文案")]
        [SerializeField]
        [Tooltip("一个槽都没到手时的占位文案（设计稿写的是「状态栏」）；正常对局里 5 个槽位总会显示槽位名。")]
        private string traitBoxEmptyText = "状态栏";


        [SerializeField]
        [Tooltip("血条上的数值格式：{0}=当前生命，{1}=最大生命。")]
        private string healthFormat = "{0} / {1}";

        [SerializeField]
        [Tooltip("是否在血条中间显示数字。")]
        private bool showHealthNumbers = true;

        [SerializeField]
        [Tooltip("左下角是否显示明细（阶段 / 在场人数 / 技能冷却）。默认关，开出来当调试信息用。")]
        private bool showDetails;

        [Header("引用：玩家一侧（留空按名字自动找；槽位行也叫 PlayerSkillRow）")]
        [SerializeField] private Text playerName;
        [SerializeField] private Image playerBar;
        [SerializeField] private Image playerBarBorder;
        [SerializeField] private Image playerBarFill;
        [SerializeField] private Text playerBarValue;
        [SerializeField] private Image playerTraitBox;
        [SerializeField] private RectTransform playerTraitRow;
        [SerializeField] private Text playerTraitEmpty;

        [Header("引用：对手一侧（留空按名字自动找；槽位行也叫 OpponentSkillRow）")]
        [SerializeField] private Text opponentName;
        [SerializeField] private Image opponentBar;
        [SerializeField] private Image opponentBarBorder;
        [SerializeField] private Image opponentBarFill;
        [SerializeField] private Text opponentBarValue;
        [SerializeField] private Image opponentTraitBox;
        [SerializeField] private RectTransform opponentTraitRow;
        [SerializeField] private Text opponentTraitEmpty;

        [Header("引用：中间与附属")]
        [SerializeField] private Image bellBadge;
        [SerializeField] private Image bellBadgeBorder;
        [SerializeField] private Text bellValue;
        [SerializeField] private Text roundValue;

        [Header("阶段区分（收集人设 / 淘汰赛）")]
        [SerializeField]
        [Tooltip("倒计时底牌顶部的阶段标签。子物体名 PhaseLabel（也认 PhaseBadge / StageLabel）；"
            + "留空时按名字找，找不到且 buildPhaseLabelIfMissing 打开就补建。")]
        private Text phaseLabel;

        [SerializeField]
        [Tooltip("场景里没有 PhaseLabel 时运行时补建（挂在倒计时底牌顶部内缘，不挪动其它元素）。")]
        private bool buildPhaseLabelIfMissing = true;

        [SerializeField]
        [Tooltip("收集阶段的标签文案。")]
        private string collectPhaseText = "收集人设";

        [SerializeField]
        [Tooltip("淘汰赛的标签文案。")]
        private string eliminationPhaseText = "淘汰赛";

        [SerializeField]
        [Tooltip("补建标签的字号；手搭的 Text 用自己的字号，不会被改。")]
        private int phaseLabelFontSize = 14;

        [SerializeField]
        [Tooltip("补建标签的高度（贴在底牌顶部内缘）。")]
        private float phaseLabelHeight = 20f;

        [SerializeField] private Color collectPhaseTextColor = new Color(0.16f, 0.42f, 0.30f, 1f);
        [SerializeField] private Color eliminationPhaseTextColor = new Color(1f, 0.93f, 0.90f, 1f);

        [SerializeField]
        [Tooltip("淘汰赛时倒计时底牌的底色（红底）。收集阶段用下面的 badgeFillColor。")]
        private Color eliminationBadgeFillColor = new Color(0.72f, 0.16f, 0.14f, 1f);

        [SerializeField]
        [Tooltip("淘汰赛时底牌边框的颜色。")]
        private Color eliminationBadgeBorderColor = new Color(0.42f, 0.08f, 0.07f, 1f);

        [SerializeField]
        [Tooltip("淘汰赛时倒计时数字的颜色（白字）。")]
        private Color eliminationBadgeTextColor = new Color(1f, 1f, 1f, 1f);

        [SerializeField]
        [Tooltip("淘汰赛倒计时进入警告秒数时数字的颜色（红底上不能用 warnColor，会看不清）。")]
        private Color eliminationWarnTextColor = new Color(1f, 0.86f, 0.42f, 1f);

        [Header("引用：地图机制说明（可留空，运行时补建）")]
        [SerializeField]
        [Tooltip("倒计时下方那行「地图 · 机制」。子物体名 MapInfo（也认 MapMechanic）；留空时按名字找，找不到就补建。")]
        private Text mapInfo;

        [SerializeField] private Text detailLabel;

        [Header("布局：五个能力槽")]
        [SerializeField]
        [Tooltip("补建槽格时的兜底宽度。手搭的槽格够 5 个时完全不看这里，新格子还会沿用相邻格子的实际尺寸。\n"
            + "默认 148：单行式最长的「特质 蒸汽机械师」在 17 号字下约 136 像素，112 的内宽（减去左右各 4）会溢出，"
            + "被右边那格的底色盖住，看起来就像字缺了一截。5 格 ×148 + 4 ×8 间距 = 772，仍在 796 的槽位行（血条 817）以内。")]
        private float traitSlotWidth = 148f;

        [SerializeField]
        [Tooltip("补建「单行式」槽格时的兜底高度（与手搭格子同风格）。")]
        private float traitSlotHeight = 32f;

        [SerializeField]
        [Tooltip("补建「单行式」槽格时的字号（`特质 剑客` 一行显示）。")]
        private int traitSlotFontSize = 17;

        [SerializeField] private float traitSlotSpacing = 8f;

        [SerializeField]
        [Tooltip("补建「两行式」槽格时的兜底高度（上行槽位名、中间人设名、底部按键提示三行）。")]
        private float slotChipHeight = 68f;

        [SerializeField]
        [Tooltip("两行式槽格的上行（槽位名）字号。")]
        private int slotCaptionFontSize = 13;

        [SerializeField]
        [Tooltip("两行式槽格的下行（人设名）字号。")]
        private int slotValueFontSize = 20;

        [SerializeField]
        [Tooltip("槽格文字超宽时自动缩字号（以你在场景里设的字号为上限）。")]
        private bool fitSlotText = true;

        [SerializeField] private int fitSlotTextMinFontSize = 11;

        [Header("按键提示")]
        [SerializeField]
        [Tooltip("在每格最底一行显示该槽对应的玩家按键（读当前键位表，改键后自动跟着变）。")]
        private bool showSlotKeyHints = true;

        [SerializeField]
        [Tooltip("格子里没有 KeyHint 子物体时运行时补建；关掉则完全用你手搭的那个。")]
        private bool buildKeyHintIfMissing = true;

        [SerializeField]
        [Tooltip("调试：打印按键提示角标与人设名的实际布局数值。")]
        private bool debugKeyHintLayout;

        [SerializeField]
        [Tooltip("【已废弃，仅保留兼容】按键提示字号现在按角标高度自动推导（11~14），此项不再参与计算。")]
        private int slotKeyFontSize = 13;

        [SerializeField]
        [Tooltip("按键提示的文字色：白底上用黑字，对比度最高。")]
        private Color slotKeyHintColor = new Color(0.06f, 0.07f, 0.09f, 1f);

        [SerializeField]
        [Tooltip("空格或未拿到牌时的按键文字色：比正常色淡，但仍要一眼能看清。")]
        private Color emptySlotKeyHintColor = new Color(0.38f, 0.41f, 0.46f, 1f);

        [SerializeField]
        [Tooltip("按键提示的底块颜色（白底）。")]
        private Color keyHintChipColor = new Color(0.97f, 0.98f, 1f, 1f);

        [SerializeField]
        [Tooltip("空格或未拿到牌时的底块颜色：稍灰一点，和「已可用」区分开。")]
        private Color emptyKeyHintChipColor = new Color(0.78f, 0.81f, 0.86f, 0.9f);

        /// <summary>
        /// 白底黑字这套方案要求文字足够深。场景里存着的旧值（0.28,0.33,0.4,0.78）是
        /// 「深色格子上淡色字」时代的配色，用在这里会糊成灰。运行时只在这类明显偏亮/偏透时校正，
        /// 用户主动调过的深色不受影响。
        /// </summary>
        private Color ResolvedKeyHintTextColor
        {
            get
            {
                bool tooLight = slotKeyHintColor.grayscale > 0.35f;
                bool tooFaint = slotKeyHintColor.a < 0.9f;
                return (tooLight || tooFaint) ? new Color(0.06f, 0.07f, 0.09f, 1f) : slotKeyHintColor;
            }
        }

        /// <summary>空格子用的文字色，同样做一次「是否偏亮/偏透」的校正。</summary>
        private Color ResolvedEmptyKeyHintTextColor
        {
            get
            {
                bool tooLight = emptySlotKeyHintColor.grayscale > 0.65f;
                bool tooFaint = emptySlotKeyHintColor.a < 0.75f;
                return (tooLight || tooFaint) ? new Color(0.38f, 0.41f, 0.46f, 1f) : emptySlotKeyHintColor;
            }
        }

        [Header("文案：技能槽")]
        [SerializeField]
        [Tooltip("两行式槽格「没人设」时下行显示的占位文案；单行式格子只显示槽位名。")]
        private string emptySlotValue = "—";

        [Header("冷却显示")]
        [SerializeField]
        [Tooltip("释放技能后对应槽位变灰并显示剩余冷却，冷却结束自动复原。")]
        private bool showCooldown = true;

        [SerializeField]
        [Tooltip("槽格里没有 Cooldown / CooldownMask 子物体时，运行时自动补建；关掉则完全用你手搭的那两个物体。")]
        private bool buildCooldownIfMissing = true;

        [SerializeField]
        [Tooltip("冷却蒙版颜色（覆盖在槽格上，约 60% 不透明度的深色即可「变灰」）。")]
        private Color cooldownMaskColor = new Color(0.05f, 0.07f, 0.10f, 0.64f);

        [SerializeField]
        [Tooltip("冷却剩余秒数的文字颜色。")]
        private Color cooldownTextColor = new Color(1f, 0.95f, 0.80f, 1f);

        [SerializeField]
        [Tooltip("冷却剩余秒数的字号。")]
        private int cooldownFontSize = 18;

        [SerializeField]
        [Tooltip("冷却总时长短于这个秒数时不显示数字（普攻这类高频技能只走蒙版，避免数字一直闪）。")]
        private float cooldownNumberMinSeconds = 1.5f;

        [SerializeField]
        [Tooltip("普攻槽是否也走这套冷却表现。普攻间隔通常不到 1 秒，会频繁闪一下，默认关。")]
        private bool cooldownIncludeBasicAttack;

        [Header("地图机制说明")]
        [SerializeField]
        [Tooltip("在倒计时下方显示「当前地图 · 机制一句话」。关掉则整行不显示，也不补建。")]
        private bool showMapInfo = true;

        [SerializeField]
        [Tooltip("场景里没有 MapInfo 文本时，运行时在倒计时下方补建一行；关掉则完全用你手搭的那个（没搭就不显示）。")]
        private bool buildMapInfoIfMissing = true;

        [SerializeField]
        [Tooltip("格式：{0}=地图名（含 Z 编号），{1}=机制极简提示。")]
        private string mapInfoFormat = "{0} · {1}";

        [SerializeField]
        [Tooltip("补建时的字号。手搭的 Text 用自己的字号，不会被改。")]
        private int mapInfoFontSize = 15;

        [SerializeField]
        [Tooltip("补建时的宽度。1920 参考分辨率下左右技能槽框各占 845、中间空带只有约 230，"
            + "所以默认取 230：超长会在中间空带里折成两行，不会压到两侧的虚线框。手搭的 Text 用自己的尺寸。")]
        private float mapInfoWidth = 230f;

        [SerializeField]
        [Tooltip("补建时的高度；默认按两行留（中间空带里折行用）。")]
        private float mapInfoHeight = 44f;

        [SerializeField]
        [Tooltip("补建时与底牌（或回合行）之间的间距。")]
        private float mapInfoGap = 4f;

        [SerializeField] private Color mapInfoColor = new Color(0.86f, 0.91f, 0.98f, 0.92f);

        [Header("外观")]
        [SerializeField]
        [Tooltip("运行时按实际像素尺寸生成圆角 / 虚线贴图；关掉则完全用你在 Inspector 里指定的贴图。")]
        private bool autoGenerateSprites = true;

        [SerializeField] private float cornerRadius = 8f;
        [SerializeField] private float badgeCornerRadius = 14f;
        [SerializeField] private float borderThickness = 2f;
        [SerializeField] private float barInset = 3f;
        [SerializeField] private float dashPeriod = 12f;
        [SerializeField] private float dashRatio = 0.55f;

        [Header("外观：颜色")]
        [SerializeField] private Color healthTrackColor = new Color(0.9f, 0.92f, 0.95f, 0.94f);
        [SerializeField] private Color borderColor = new Color(0.14f, 0.19f, 0.29f, 1f);
        [SerializeField] private Color playerHealthColor = new Color(0.28f, 0.75f, 0.51f, 1f);
        [SerializeField] private Color opponentHealthColor = new Color(0.88f, 0.35f, 0.31f, 1f);
        [SerializeField] private Color healthTextColor = Color.white;
        [SerializeField] private Color nameColor = new Color(0.96f, 0.97f, 0.99f, 1f);
        [SerializeField] private Color textOutlineColor = new Color(0f, 0f, 0f, 0.85f);
        [SerializeField] private Color badgeFillColor = new Color(0.93f, 0.94f, 0.96f, 1f);
        [SerializeField] private Color badgeTextColor = new Color(0.10f, 0.14f, 0.22f, 1f);
        [SerializeField] private Color roundColor = new Color(0.9f, 0.92f, 0.96f, 1f);
        [SerializeField] private Color traitBoxBorderColor = new Color(0.85f, 0.88f, 0.93f, 0.55f);
        [SerializeField] private Color completeSetColor = new Color(0.92f, 0.80f, 0.42f, 0.95f);
        [SerializeField] private Color traitChipTextColor = new Color(0.10f, 0.13f, 0.17f, 1f);
        [SerializeField] private Color emptySlotFillColor = new Color(0.55f, 0.60f, 0.68f, 0.22f);
        [SerializeField] private Color emptySlotTextColor = new Color(0.80f, 0.84f, 0.90f, 0.55f);
        [SerializeField] private Color warnColor = new Color(0.94f, 0.42f, 0.32f, 1f);

        [SerializeField]
        [Tooltip("倒计时进入这个秒数时数字变色（0 表示不变色）。")]
        private int countdownWarnSeconds = 5;

        [SerializeField]
        [Tooltip("血条追赶速度（每秒填满的比例），数值越大越硬。")]
        private float healthSmoothing = 2.5f;

        // ---------- 运行时 ----------
        /// <summary>一排技能槽的运行时引用。frames / labels / captions 三个列表按下标一一对应。</summary>
        private sealed class SlotRowView
        {
            public Image box;
            public RectTransform row;
            public Text placeholder;

            /// <summary>槽格底色（手搭没给 Image 时为 null，只靠文字显形）。</summary>
            public readonly List<Image> frames = new List<Image>(AbilitySlots.Count);

            /// <summary>人设名（单行式的唯一一行 / 两行式的下行）。</summary>
            public readonly List<Text> labels = new List<Text>(AbilitySlots.Count);

            /// <summary>槽位名（两行式的上行）；单行式格子为 null。</summary>
            public readonly List<Text> captions = new List<Text>(AbilitySlots.Count);

            /// <summary>最底一行的按键提示；手搭没给且禁止补建时为 null。</summary>
            public readonly List<Text> keyHints = new List<Text>(AbilitySlots.Count);

            /// <summary>按键提示的白底块（胶囊）；手搭只给了 Text、没有底块时由代码补建。</summary>
            public readonly List<Image> keyHintChips = new List<Image>(AbilitySlots.Count);

            /// <summary>冷却剩余秒数（压在蒙版之上）；手搭没给且禁止补建时为 null。</summary>
            public readonly List<Text> cooldownLabels = new List<Text>(AbilitySlots.Count);

            /// <summary>冷却蒙版（负责变灰，Filled 纵向自下而上收）。</summary>
            public readonly List<Image> cooldownMasks = new List<Image>(AbilitySlots.Count);

            /// <summary>每格这一次冷却的总时长，用来算蒙版填充比例。</summary>
            public readonly float[] cooldownTotals = new float[AbilitySlots.Count];

            /// <summary>每格当前是否处于冷却表现中（只在切换时改 SetActive，避免每帧刷）。</summary>
            public readonly bool[] coolingDown = new bool[AbilitySlots.Count];

            public string signature = string.Empty;
        }

        private readonly SlotRowView playerRow = new SlotRowView();
        private readonly SlotRowView opponentRow = new SlotRowView();

        private CharacterInstance player;
        private CharacterInstance opponent;
        private MatchSpawner spawner;

        private float playerFillShown = 1f;
        private float opponentFillShown = 1f;
        private float dataTimer;
        private float lookTimer;
        private string mapInfoSignature = string.Empty;
        private string lookSignature = string.Empty;
        private string keyHintSignature = string.Empty;
        private bool warnedNoFlow;

        /// <summary>上一次刷新用的阶段；只在阶段切换时改底牌 / 标签的外观，不每帧刷 UI。</summary>
        private MatchState phaseState = (MatchState)(-1);

        /// <summary>玩家当前血量比例（0~1），血条实际显示值（带追赶）。</summary>
        public float PlayerHealthFill
        {
            get { return playerFillShown; }
        }

        /// <summary>当前 HUD 认定的对手；没开局时为 null。</summary>
        public CharacterInstance Opponent
        {
            get { return opponent; }
        }

        // ---------- 生命周期 ----------

        private void Awake()
        {
            ResolveReferences();
            PrepareRows();
            PrepareMapInfo();
            PreparePhaseLabel();
        }

        private void OnEnable()
        {
            dataTimer = 0f;
            lookTimer = 0f;
            playerFillShown = player != null ? player.HealthRatio : 0f;
            opponentFillShown = opponent != null ? opponent.HealthRatio : 0f;
            EnsureFonts();
            ApplyLook();
            RefreshNow();
        }

        /// <summary>
        /// 场景里存下来的 Text 可能丢了字体引用（代码里创建的系统字体对象无法被序列化），
        /// 那样中文会显示成方框；这里统一补一个能显示中文的字体。
        /// </summary>
        private void EnsureFonts()
        {
            EnsureFont(playerName);
            EnsureFont(playerBarValue);
            EnsureFont(playerTraitEmpty);
            EnsureFont(opponentName);
            EnsureFont(opponentBarValue);
            EnsureFont(opponentTraitEmpty);
            EnsureFont(bellValue);
            EnsureFont(roundValue);
            EnsureFont(mapInfo);
            EnsureFont(detailLabel);

            EnsureFontsIn(playerRow);
            EnsureFontsIn(opponentRow);
        }

        private static void EnsureFontsIn(SlotRowView view)
        {
            for (int i = 0; i < view.labels.Count; i++)
            {
                EnsureFont(view.labels[i]);
            }

            for (int i = 0; i < view.captions.Count; i++)
            {
                EnsureFont(view.captions[i]);
            }

            for (int i = 0; i < view.cooldownLabels.Count; i++)
            {
                EnsureFont(view.cooldownLabels[i]);
            }

            for (int i = 0; i < view.keyHints.Count; i++)
            {
                EnsureFont(view.keyHints[i]);
            }
        }

        private static void EnsureFont(Text text)
        {
            if (text != null && text.font == null)
            {
                text.font = UiBuilder.GetFont();
            }
        }

        private void Update()
        {
            if (!IsHudState())
            {
                return;
            }

            dataTimer -= Time.deltaTime;
            if (dataTimer <= 0f)
            {
                dataTimer = 0.12f;
                RefreshData();
            }

            RefreshDynamic();

            lookTimer -= Time.deltaTime;
            if (lookTimer <= 0f)
            {
                lookTimer = 0.5f;
                ApplyLookIfSizeChanged();
            }
        }

        /// <summary>立即重算一遍（切换阶段、钟声敲响后由 GameUiController 调用）。</summary>
        public void RefreshNow()
        {
            if (gameFlow == null)
            {
                gameFlow = GameFlow.Instance;
            }

            RefreshData();
            RefreshDynamic();

            if (autoGenerateSprites)
            {
                ApplyLookIfSizeChanged();
            }
        }

        // ---------- 引用解析 ----------

        /// <summary>把场景里搭好的零件凑齐；每项留空时按名字递归查找。</summary>
        private void ResolveReferences()
        {
            if (gameFlow == null)
            {
                gameFlow = GameFlow.Instance;
            }

            if (playerName == null) playerName = FindText(PlayerNameName);
            if (playerBar == null) playerBar = FindImage(PlayerBarName);
            if (playerBarBorder == null) playerBarBorder = FindImage(PlayerBarBorderName);
            if (playerBarFill == null) playerBarFill = FindImage(PlayerBarFillName);
            if (playerBarValue == null) playerBarValue = FindText(PlayerBarValueName);
            if (playerTraitBox == null) playerTraitBox = FindImage(PlayerTraitBoxName);
            if (playerTraitRow == null) playerTraitRow = FindRect(PlayerTraitRowName);
            if (playerTraitRow == null) playerTraitRow = FindRect(PlayerSlotRowAliasName);
            if (playerTraitEmpty == null) playerTraitEmpty = FindText(PlayerTraitEmptyName);

            if (opponentName == null) opponentName = FindText(OpponentNameName);
            if (opponentBar == null) opponentBar = FindImage(OpponentBarName);
            if (opponentBarBorder == null) opponentBarBorder = FindImage(OpponentBarBorderName);
            if (opponentBarFill == null) opponentBarFill = FindImage(OpponentBarFillName);
            if (opponentBarValue == null) opponentBarValue = FindText(OpponentBarValueName);
            if (opponentTraitBox == null) opponentTraitBox = FindImage(OpponentTraitBoxName);
            if (opponentTraitRow == null) opponentTraitRow = FindRect(OpponentTraitRowName);
            if (opponentTraitRow == null) opponentTraitRow = FindRect(OpponentSlotRowAliasName);
            if (opponentTraitEmpty == null) opponentTraitEmpty = FindText(OpponentTraitEmptyName);

            if (bellBadge == null) bellBadge = FindImage(BellBadgeName);
            if (bellBadgeBorder == null) bellBadgeBorder = FindImage(BellBadgeBorderName);
            if (bellValue == null) bellValue = FindText(BellValueName);
            if (roundValue == null) roundValue = FindText(RoundValueName);
            if (phaseLabel == null) phaseLabel = FindText(PhaseLabelName);
            if (phaseLabel == null) phaseLabel = FindText(PhaseLabelAliasName);
            if (phaseLabel == null) phaseLabel = FindText(PhaseLabelLabelAliasName);
            if (mapInfo == null) mapInfo = FindText(MapInfoName);
            if (mapInfo == null) mapInfo = FindText(MapInfoAliasName);
            if (mapInfo == null) mapInfo = FindText(MapInfoLabelAliasName);
            if (detailLabel == null) detailLabel = FindText(DetailName);

            playerRow.box = playerTraitBox;
            playerRow.row = playerTraitRow;
            playerRow.placeholder = playerTraitEmpty;

            opponentRow.box = opponentTraitBox;
            opponentRow.row = opponentTraitRow;
            opponentRow.placeholder = opponentTraitEmpty;
        }

        private Text FindText(string name)
        {
            Transform found = FindTransform(transform, name);
            return found != null ? found.GetComponent<Text>() : null;
        }

        private Image FindImage(string name)
        {
            Transform found = FindTransform(transform, name);
            return found != null ? found.GetComponent<Image>() : null;
        }

        private RectTransform FindRect(string name)
        {
            Transform found = FindTransform(transform, name);
            return found as RectTransform;
        }

        private static Transform FindTransform(Transform root, string name)
        {
            if (root == null)
            {
                return null;
            }

            if (root.name == name)
            {
                return root;
            }

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindTransform(root.GetChild(i), name);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        // ---------- 五个能力槽 ----------

        private void PrepareRows()
        {
            PrepareRow(playerRow);
            PrepareRow(opponentRow);
        }

        /// <summary>
        /// 把一排技能槽准备好。手搭的格子两种形态都认：
        /// - 一个子物体只有 1 个 Text：**单行式**，显示「特质 剑客」；
        /// - 一个子物体有 2 个 Text：**两行式**，第一个当槽位名（上行），第二个当人设名（下行）。
        ///
        /// 子物体不足 <see cref="AbilitySlots.Count"/>（5）个时按需补建，补出来的格子沿用第 0 格的
        /// 尺寸与形态，保证和手搭的格子长得一样；一格都没有时才用 Inspector 上的兜底尺寸。
        /// </summary>
        private void PrepareRow(SlotRowView view)
        {
            if (view.row == null)
            {
                return;
            }

            if (view.frames.Count == 0)
            {
                CollectHandmadeSlots(view);
            }

            // 形态跟随第一格：有槽位名 Text 就是两行式，否则单行式。
            bool twoLine = view.captions.Count == 0 || view.captions[0] != null;
            for (int i = view.frames.Count; i < AbilitySlots.Count; i++)
            {
                CreateSlotChip(view, i, twoLine);
            }

            EnsureCooldownWidgets(view);
            EnsureKeyHintWidgets(view);

            if (!fitSlotText)
            {
                return;
            }

            for (int i = 0; i < view.labels.Count; i++)
            {
                ApplySlotTextFit(view.labels[i]);
            }

            for (int i = 0; i < view.captions.Count; i++)
            {
                ApplySlotTextFit(view.captions[i]);
            }
        }

        /// <summary>把行里已有的子物体认成槽位（没有 Text 的子物体——比如纯装饰——会跳过并提示）。</summary>
        private void CollectHandmadeSlots(SlotRowView view)
        {
            int skipped = 0;
            for (int i = 0; i < view.row.childCount; i++)
            {
                Transform child = view.row.GetChild(i);

                // 冷却显示是可选的：手搭了 Cooldown / CooldownMask 就沿用，没有后面再补。
                // 认槽位时必须把 Cooldown 这个 Text 排除，否则「单行式 + 冷却秒数」会被误判成两行式。
                // 按键提示（KeyHint）同理：它是最底一行，绝不能算进「槽位名 / 人设名」。
                Text cooldownLabel = FindChildText(child, CooldownLabelName, CooldownLabelAliasName);
                Image cooldownMask = FindChildImage(child, CooldownMaskName, CooldownMaskAliasName);
                Text keyHint = FindChildText(child, KeyHintName, KeyHintAliasName);
                Image keyHintChip = FindChildImage(child, KeyHintName, KeyHintAliasName);
                if (keyHintChip == null && keyHint != null)
                {
                    keyHintChip = keyHint.transform.parent != child
                        ? keyHint.transform.parent.GetComponent<Image>()
                        : null;
                }

                Text[] allTexts = child.GetComponentsInChildren<Text>(true);
                var texts = new List<Text>(2);
                for (int t = 0; t < allTexts.Length; t++)
                {
                    if (allTexts[t] != null && allTexts[t] != cooldownLabel && allTexts[t] != keyHint)
                    {
                        texts.Add(allTexts[t]);
                    }
                }

                if (texts.Count == 0)
                {
                    skipped++;
                    continue;
                }

                view.frames.Add(child.GetComponent<Image>());
                if (texts.Count >= 2)
                {
                    view.captions.Add(texts[0]);
                    view.labels.Add(texts[1]);
                }
                else
                {
                    view.captions.Add(null);
                    view.labels.Add(texts[0]);
                }

                view.cooldownLabels.Add(cooldownLabel);
                view.cooldownMasks.Add(cooldownMask);
                view.keyHints.Add(keyHint);
                view.keyHintChips.Add(keyHintChip);
            }

            var group = view.row.GetComponent<HorizontalLayoutGroup>();
            if (group != null)
            {
                group.spacing = traitSlotSpacing;
            }

            if (skipped > 0)
            {
                Debug.LogWarning(
                    "[HUD] " + view.row.name + " 下有 " + skipped + " 个子物体没有 Text，已跳过；"
                    + "槽位格需要 Image（底色）+ Text（槽位名 / 人设名）。", view.row);
            }
        }

        /// <summary>补建一个槽位格。twoLine=true 时上「槽位名」下「人设名」，否则一行「特质 剑客」。</summary>
        private void CreateSlotChip(SlotRowView view, int index, bool twoLine)
        {
            Vector2 size = ReferenceChipSize(view, twoLine);
            RectTransform slot = UiBuilder.CreateRect(view.row, "Slot_" + index);
            slot.sizeDelta = size;

            var frame = slot.gameObject.AddComponent<Image>();
            frame.raycastTarget = false;
            frame.color = emptySlotFillColor;

            if (autoGenerateSprites)
            {
                frame.sprite = HudSprites.RoundedFill(
                    Mathf.Max(2, Mathf.RoundToInt(size.x)),
                    Mathf.Max(2, Mathf.RoundToInt(size.y)),
                    Mathf.RoundToInt(Mathf.Min(cornerRadius, size.y * 0.4f)));
                frame.type = Image.Type.Simple;
            }

            Text caption = null;
            Text label;

            if (twoLine)
            {
                caption = UiBuilder.CreateText(
                    slot, "Caption", string.Empty, slotCaptionFontSize, emptySlotTextColor,
                    TextAnchor.UpperCenter, new Vector2(0.5f, 0.5f), Vector2.zero, size);
                var captionRect = (RectTransform)caption.transform;
                captionRect.anchorMin = new Vector2(0f, 1f);
                captionRect.anchorMax = new Vector2(1f, 1f);
                captionRect.pivot = new Vector2(0.5f, 1f);
                captionRect.anchoredPosition = new Vector2(0f, -3f);
                captionRect.sizeDelta = new Vector2(-6f, slotCaptionFontSize + 4f);

                label = UiBuilder.CreateText(
                    slot, "Label", string.Empty, slotValueFontSize, traitChipTextColor,
                    TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), Vector2.zero, size);
                var labelRect = (RectTransform)label.transform;
                labelRect.anchorMin = Vector2.zero;
                labelRect.anchorMax = Vector2.one;
                labelRect.pivot = new Vector2(0.5f, 0.5f);
                // 角标贴右下角，人设名右侧让出角标宽度即可，纵向不需要额外让位。
                // 这里先用最宽值兜底，运行时会由 ApplyKeyHints 按实际文案宽度收紧。
                labelRect.offsetMin = new Vector2(3f, 2f);
                labelRect.offsetMax = new Vector2(-KeyHintReserveWidth, -(slotCaptionFontSize + 7f));

            }
            else
            {
                label = UiBuilder.CreateText(
                    slot, "Label", string.Empty, traitSlotFontSize, traitChipTextColor,
                    TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), Vector2.zero, size);
                UiBuilder.Stretch((RectTransform)label.transform);
                label.rectTransform.offsetMin = new Vector2(4f, 0f);
                label.rectTransform.offsetMax = new Vector2(-4f, 0f);
            }

            label.raycastTarget = false;
            view.frames.Add(frame);
            view.captions.Add(caption);
            view.labels.Add(label);
            view.cooldownLabels.Add(null);
            view.cooldownMasks.Add(null);
            view.keyHints.Add(null);
            view.keyHintChips.Add(null);
            slot.gameObject.SetActive(false);
        }

        /// <summary>补建格子的尺寸：优先抄已有格子的 sizeDelta，没有才用 Inspector 兜底值。</summary>
        private Vector2 ReferenceChipSize(SlotRowView view, bool twoLine)
        {
            if (view.frames.Count > 0)
            {
                RectTransform reference = null;
                Image frame = view.frames[0];
                if (frame != null)
                {
                    reference = frame.rectTransform;
                }
                else if (view.labels.Count > 0 && view.labels[0] != null)
                {
                    reference = view.labels[0].rectTransform;
                }

                if (reference != null)
                {
                    Vector2 size = reference.sizeDelta;
                    if (size.x > 4f && size.y > 4f)
                    {
                        return size;
                    }
                }
            }

            return new Vector2(traitSlotWidth, twoLine ? slotChipHeight : traitSlotHeight);
        }

        // ---------- 冷却显示 ----------

        /// <summary>
        /// 给每一格准备好「蒙版 + 秒数」。手搭的槽格里已经放了 Cooldown / CooldownMask 就沿用，
        /// 没放的按 <see cref="buildCooldownIfMissing"/> 决定是否补建。
        /// </summary>
        private void EnsureCooldownWidgets(SlotRowView view)
        {
            while (view.cooldownLabels.Count < view.frames.Count)
            {
                view.cooldownLabels.Add(null);
            }

            while (view.cooldownMasks.Count < view.frames.Count)
            {
                view.cooldownMasks.Add(null);
            }

            for (int i = 0; i < view.frames.Count; i++)
            {
                bool missing = view.cooldownLabels[i] == null || view.cooldownMasks[i] == null;
                if (missing && buildCooldownIfMissing)
                {
                    BuildCooldownWidgets(view, i);
                }

                ApplyCooldownMaskLook(view.cooldownMasks[i]);
            }
        }

        /// <summary>
        /// 补建一格的冷却表现：
        /// 1. `CooldownMask`（Image，铺满整格、纵向 Filled）负责把格子压暗；
        /// 2. `Cooldown`（Text，铺满整格、居中）压在蒙版之上显示剩余秒数。
        /// 蒙版必须排在秒数前面、秒数必须排在 Caption / Label 后面，否则要么数字被压暗、要么盖不住人设名。
        /// </summary>
        private void BuildCooldownWidgets(SlotRowView view, int index)
        {
            RectTransform chip = SlotRect(view, index);
            if (chip == null)
            {
                return;
            }

            Text label = index < view.cooldownLabels.Count ? view.cooldownLabels[index] : null;

            Image mask = index < view.cooldownMasks.Count ? view.cooldownMasks[index] : null;
            if (mask == null)
            {
                RectTransform maskRect = UiBuilder.CreateRect(chip, CooldownMaskName);
                UiBuilder.Stretch(maskRect);

                // 已经手搭了秒数文本时，蒙版要插在它前面，不能直接 append（append 会盖住数字）。
                if (label != null)
                {
                    maskRect.SetSiblingIndex(label.transform.GetSiblingIndex());
                }

                mask = maskRect.gameObject.AddComponent<Image>();
                mask.raycastTarget = false;
                mask.color = cooldownMaskColor;
                view.cooldownMasks[index] = mask;
            }

            if (label == null)
            {
                label = UiBuilder.CreateText(
                    chip, CooldownLabelName, string.Empty, cooldownFontSize, cooldownTextColor,
                    TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
                UiBuilder.Stretch((RectTransform)label.transform);
                label.raycastTarget = false;

                if (label.GetComponent<Outline>() == null)
                {
                    var outline = label.gameObject.AddComponent<Outline>();
                    outline.effectColor = textOutlineColor;
                    outline.effectDistance = new Vector2(1.5f, -1.5f);
                }

                view.cooldownLabels[index] = label;
            }

            mask.gameObject.SetActive(false);
            label.gameObject.SetActive(false);
        }

        /// <summary>蒙版统一改成「纵向填充、从下往上收」；自动生成贴图时给一张和格子同尺寸的圆角图。</summary>
        private void ApplyCooldownMaskLook(Image mask)
        {
            if (mask == null)
            {
                return;
            }

            mask.type = Image.Type.Filled;
            mask.fillMethod = Image.FillMethod.Vertical;
            mask.fillOrigin = (int)Image.OriginVertical.Bottom;
            mask.fillClockwise = true;
            mask.raycastTarget = false;

            if (!autoGenerateSprites)
            {
                return;
            }

            Vector2 size = mask.rectTransform.rect.size;
            int w = Mathf.RoundToInt(size.x);
            int h = Mathf.RoundToInt(size.y);
            if (w <= 4 || h <= 4)
            {
                return;
            }

            if (mask.sprite == null || HudSprites.IsGenerated(mask.sprite))
            {
                mask.sprite = HudSprites.RoundedFill(w, h, Mathf.RoundToInt(Mathf.Min(cornerRadius, h * 0.4f)));
            }
        }

        // ---------- 按键提示 ----------

        /// <summary>槽位 → 玩家可绑定的动作。特质是被动、没有按键，返回 null。</summary>
        private static InputActionId? ActionForSlot(AbilitySlot slot)
        {
            switch (slot)
            {
                case AbilitySlot.BasicAttack: return InputActionId.Attack;
                case AbilitySlot.Id: return InputActionId.Skill1;
                case AbilitySlot.Ego: return InputActionId.Skill2;
                case AbilitySlot.Superego: return InputActionId.Skill3;
                default: return null;
            }
        }

        /// <summary>某一槽的按键文案（不依赖场景，<see cref="BattleHudBuilder"/> 补建格子时也用这个）。</summary>
        public static string KeyHintFor(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= AbilitySlots.Count)
            {
                return string.Empty;
            }

            InputActionId? action = ActionForSlot(AbilitySlots.All[slotIndex]);
            return action.HasValue ? DescribeActionKeys(action.Value) : PassiveSlotHint;
        }

        /// <summary>特质格子的固定说明（被动没有键位）。</summary>
        private const string PassiveSlotHint = "被动";

        /// <summary>
        /// 读当前键位表，把某个动作绑定的键拼成一行。
        /// 优先取 <see cref="GameInput.Instance.Bindings"/>（已套用玩家改键），没有实例时退回
        /// 设计期 <see cref="InputSettings"/> 的默认表，再不济用代码里的文档默认值。
        /// </summary>
        private static string DescribeActionKeys(InputActionId action)
        {
            var keys = new List<string>(2);
            InputBindingTable table = ResolveBindingTable();

            if (table != null)
            {
                foreach (InputKey key in table.EnumerateKeys(action))
                {
                    keys.Add(ShortKeyName(key));
                }
            }

            return keys.Count == 0 ? "未绑定" : string.Join(" / ", keys);
        }

        private static InputBindingTable ResolveBindingTable()
        {
            GameInput input = GameInput.Instance;
            if (input != null && input.Bindings != null)
            {
                return input.Bindings;
            }

            if (input != null && input.Settings != null)
            {
                return input.Settings.CreateTable();
            }

            // 没有输入系统实例时（只在编辑器或 UI 预览里可能发生）给一份文档默认表，
            // 至少能显示「空格 / 鼠标左键」这种默认提示，而不是空白。
            return new InputBindingTable();
        }

        /// <summary>
        /// 按键缩写：`鼠标左键` 这类太长的在 148 宽的格子里放不下，统一压成 `左键`；
        /// 其余（空格、1、Esc、Tab、Shift）直接沿用 <see cref="InputKeyCatalog"/> 的显示名。
        /// </summary>
        public static string ShortKeyName(InputKey key)
        {
            switch (key)
            {
                case InputKey.MouseLeft: return "左键";
                case InputKey.MouseRight: return "右键";
                case InputKey.MouseMiddle: return "中键";
                case InputKey.None: return "未绑定";
            }

            return InputKeyCatalog.ToDisplayName(key);
        }

        /// <summary>
        /// 确保每格都有「白底 + 黑字」的按键提示角标。
        ///
        /// 三条路径：
        /// 1. 格子里完全没有 KeyHint → 按 <see cref="buildKeyHintIfMissing"/> 补建（右下角角标 + 黑字）；
        /// 2. 手搭的是「白底 Image + 子 Text」→ 沿用，只校正尺寸、颜色与层级；
        /// 3. 手搭的是「旧版纯 Text」（铺满整格 / 居中）→ 补一块白底并**强制搬到右下角**。
        ///
        /// 第 3 条是关键：旧版 KeyHint 是铺满整格的 LowerCenter 文字，若照抄它的矩形，
        /// 白底就会落在格子正中间、压在人设名上。所以这里一律按「右下角 + 内缩」重新摆位，
        /// 与 <see cref="BuildKeyHint"/> 完全同口径。
        /// </summary>
        private void EnsureKeyHintWidgets(SlotRowView view)
        {
            while (view.keyHints.Count < view.frames.Count)
            {
                view.keyHints.Add(null);
            }

            while (view.keyHintChips.Count < view.keyHints.Count)
            {
                view.keyHintChips.Add(null);
            }

            for (int i = 0; i < view.frames.Count; i++)
            {
                if (view.keyHints[i] == null && buildKeyHintIfMissing)
                {
                    BuildKeyHint(view, i);
                }

                Text hint = view.keyHints[i];
                if (hint == null)
                {
                    continue;
                }

                hint.raycastTarget = false;
                hint.alignment = TextAnchor.MiddleCenter;
                hint.horizontalOverflow = HorizontalWrapMode.Overflow;
                hint.verticalOverflow = VerticalWrapMode.Overflow;

                // 字号不在这里设：由 PinKeyHintToBottom 按槽格真实高度统一推导，
                // 否则场景里存着的旧值 11 会把字压成一个点。
                // 颜色一律走 Resolved*：场景里存的旧淡色在白底上读不出来。
                hint.color = ResolvedKeyHintTextColor;

                // 白底黑字不需要描边：深色描边会把黑字糊成一团。
                RemoveRedundantOutline(hint);

                Image chip = view.keyHintChips[i];
                if (chip == null)
                {
                    chip = EnsureKeyHintBackdrop(view, i, hint);
                    view.keyHintChips[i] = chip;
                }

                // 兜底：无论走哪条路径，都让文字与白底贴在格子右下角（幂等，重复调用结果一致）。
                if (chip != null)
                {
                    chip.transform.SetAsLastSibling();
                    hint.transform.SetAsLastSibling();
                    PinKeyHintToBottom(view, i, chip, hint);
                }
            }
        }

        /// <summary>
        /// 把「白底 + 文字」这一对钉到槽格**右下角**：白底是长方形小角标，文字铺满它。
        /// 槽格只有 148×32 时，纵向塞不下「人设名 + 键位」两行，所以键位走角标方案，
        /// 人设名靠左让位（由 <see cref="ReserveRightForKeyHint"/> 按实际角标宽度收紧）。
        /// </summary>
        private void PinKeyHintToBottom(SlotRowView view, int index, Image chip, Text hint)
        {
            RectTransform slot = SlotRect(view, index);
            if (slot == null || chip == null)
            {
                return;
            }

            RectTransform rect = chip.rectTransform;

            // 白底若还不是文字的父级（旧版手搭是兄弟关系），把文字挪进白底，保证一起动。
            if (hint != null && hint.transform.parent != rect)
            {
                hint.transform.SetParent(rect, false);
            }

            float height = KeyHintHeightFor(slot);
            int fontSize = KeyHintFontFor(height);
            string content = hint != null ? hint.text : string.Empty;
            float width = KeyHintWidthFor(content, fontSize);

            // 锚在右下角、以右下角为轴，向格子内侧内缩。
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-KeyHintChipInset, KeyHintChipInset);
            rect.sizeDelta = new Vector2(width, height);

            if (hint != null)
            {
                // 字号必须与角标同口径：场景里 slotKeyFontSize 被存成 11，直接沿用会缩成一个小点。
                if (hint.fontSize != fontSize)
                {
                    hint.fontSize = fontSize;
                }

                hint.resizeTextForBestFit = false;
                UiBuilder.Stretch(hint.rectTransform);
            }
        }

        /// <summary>按键提示底块距格子右 / 下边缘的内缩（与角标内缩同源）。</summary>
        private const float KeyHintBottomInset = KeyHintChipInset;

        /// <summary>
        /// 按槽格真实高度算出角标高度：格子矮（32 高）时角标也不能超过格子内高，
        /// 否则会戳出边界。取「格子高度 − 上下内缩」，并夹在 14~18 之间。
        /// </summary>
        private static float KeyHintHeightFor(RectTransform slot)
        {
            float slotHeight = slot != null ? slot.rect.height : 0f;
            if (slotHeight <= 1f)
            {
                return KeyHintChipHeight;
            }

            return Mathf.Clamp(slotHeight - (KeyHintChipInset * 2f), 14f, KeyHintChipHeight);
        }

        /// <summary>
        /// 按角标高度算出可读字号：高度扣掉 2 像素留白后的 0.82 倍，夹在 11~14。
        /// 18 高的角标得到 13 号字。
        /// </summary>
        private static int KeyHintFontFor(float chipHeight)
        {
            int fit = Mathf.RoundToInt((chipHeight - 2f) * 0.82f);
            return Mathf.Clamp(fit, 11, 14);
        }

        /// <summary>
        /// 按文案算出角标宽度：文字宽度 + 左右内边距，夹在 20~52 之间。
        /// 这样「1」是个窄条、「未绑定」是个宽条，都不会撑破 148 宽的格子。
        /// </summary>
        private static float KeyHintWidthFor(string content, int fontSize)
        {
            float text = MeasureKeyText(content, fontSize);
            return Mathf.Clamp(text + (KeyHintTextPadding * 2f), KeyHintChipMinWidth, KeyHintChipMaxWidth);
        }

        /// <summary>人设名右侧要给角标让出的宽度上限（最宽角标 + 右内缩 + 间隙）。</summary>
        private const float KeyHintReserveWidth = KeyHintChipMaxWidth + KeyHintChipInset + 2f;

        /// <summary>低于这个字号的按键提示在实际画面里基本认不出（1920 参考分辨率再缩放一次只剩几像素）。</summary>
        private const int MinReadableKeyFontSize = 11;

        /// <summary>
        /// 去掉按键提示上多余的描边：白底黑字已经够对比，深色描边只会让字变脏。
        /// 手搭时可能顺手挂了 Outline / Shadow，这里只在「描边色也很深」时移除。
        /// </summary>
        private static void RemoveRedundantOutline(Text hint)
        {
            Outline outline = hint.GetComponent<Outline>();
            if (outline != null && outline.effectColor.a > 0.5f && outline.effectColor.grayscale < 0.35f)
            {
                Object.Destroy(outline);
            }

            Shadow shadow = hint.GetComponent<Shadow>();
            if (shadow != null && shadow.effectColor.a > 0.5f && shadow.effectColor.grayscale < 0.35f)
            {
                Object.Destroy(shadow);
            }
        }

        /// <summary>
        /// 给「手搭时只有 Text、没有白底」的按键提示补一块底。
        /// 底块挂在槽格下（不是文字的原父级），位置由 <see cref="PinKeyHintToBottom"/> 统一钉到右下角；
        /// 这里只负责建出来并给初始尺寸，不复制旧文字的矩形（那正是白底跑到中间的原因）。
        /// </summary>
        private Image EnsureKeyHintBackdrop(SlotRowView view, int index, Text hint)
        {
            RectTransform slot = SlotRect(view, index);
            if (slot == null)
            {
                return null;
            }

            float height = KeyHintHeightFor(slot);
            int fontSize = KeyHintFontFor(height);
            float width = KeyHintWidthFor(hint != null ? hint.text : string.Empty, fontSize);

            RectTransform rect = UiBuilder.CreateRect(slot, KeyHintName);
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-KeyHintChipInset, KeyHintChipInset);
            rect.sizeDelta = new Vector2(width, height);

            var image = rect.gameObject.AddComponent<Image>();
            image.color = keyHintChipColor;
            image.raycastTarget = false;
            image.type = Image.Type.Simple;
            image.sprite = HudSprites.RoundedFill(
                Mathf.Max(2, Mathf.RoundToInt(width)),
                Mathf.Max(2, Mathf.RoundToInt(height)),
                Mathf.RoundToInt(Mathf.Min(width, height) * 0.5f));

            // 文字挪进白底（PinKeyHintToBottom 也会兜一次），保证两者一起贴角、一起缩。
            if (hint != null && hint.transform.parent != rect)
            {
                hint.transform.SetParent(rect, false);
                UiBuilder.Stretch(hint.rectTransform);
            }

            return image;
        }

        /// <summary>找某个按键提示所属的槽格底色 Image（用于判断父级是不是槽格本体）。</summary>
        private Image SlotOf(Text hint)
        {
            for (int i = 0; i < playerRow.keyHints.Count; i++)
            {
                if (playerRow.keyHints[i] == hint)
                {
                    return i < playerRow.frames.Count ? playerRow.frames[i] : null;
                }
            }

            for (int i = 0; i < opponentRow.keyHints.Count; i++)
            {
                if (opponentRow.keyHints[i] == hint)
                {
                    return i < opponentRow.frames.Count ? opponentRow.frames[i] : null;
                }
            }

            return null;
        }

        /// <summary>
        /// 补建一格的按键提示：贴槽格右下角的小方块角标，白底 + 黑字。
        /// 槽格只有 148×32 时放不下「人设名 + 键位」两行，所以键位走角标，人设名靠左让位。
        /// </summary>
        private void BuildKeyHint(SlotRowView view, int index)
        {
            RectTransform slot = SlotRect(view, index);
            if (slot == null)
            {
                return;
            }

            float height = KeyHintHeightFor(slot);
            int fontSize = KeyHintFontFor(height);
            string content = KeyHintFor(index);
            float width = KeyHintWidthFor(content, fontSize);

            RectTransform rect = UiBuilder.CreateRect(slot, KeyHintName);
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-KeyHintChipInset, KeyHintChipInset);
            rect.sizeDelta = new Vector2(width, height);

            var chip = rect.gameObject.AddComponent<Image>();
            chip.color = keyHintChipColor;
            chip.raycastTarget = false;
            chip.type = Image.Type.Simple;
            chip.sprite = HudSprites.RoundedFill(
                Mathf.Max(2, Mathf.RoundToInt(width)),
                Mathf.Max(2, Mathf.RoundToInt(height)),
                Mathf.RoundToInt(Mathf.Min(width, height) * 0.5f));

            RectTransform textRect = UiBuilder.CreateRect(rect, KeyHintTextName);
            UiBuilder.Stretch(textRect);

            Text text = textRect.gameObject.AddComponent<Text>();
            text.text = content;
            text.font = UiBuilder.GetFont();
            text.fontSize = fontSize;
            text.color = slotKeyHintColor;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;

            view.keyHintChips[index] = chip;
            view.keyHints[index] = text;
        }

        /// <summary>按键提示的文字子物体名（白底块下的那一层）。</summary>
        private const string KeyHintTextName = "KeyText";

        /// <summary>
        /// 角标外观收尾：尺寸已由 <see cref="PinKeyHintToBottom"/> 按文案算好，
        /// 这里只按当前宽高重新生成圆角贴图，让角标始终是圆角矩形而不是拉伸变形的图。
        /// </summary>
        private void FitKeyHintChip(Image chip, Text hint, string content)
        {
            if (chip == null)
            {
                return;
            }

            if (!autoGenerateSprites)
            {
                return;
            }

            Vector2 size = chip.rectTransform.sizeDelta;
            int w = Mathf.Max(2, Mathf.RoundToInt(size.x));
            int h = Mathf.Max(2, Mathf.RoundToInt(size.y));
            if (chip.sprite == null || HudSprites.IsGenerated(chip.sprite))
            {
                chip.sprite = HudSprites.RoundedFill(w, h, Mathf.RoundToInt(Mathf.Min(w, h) * 0.5f));
            }
        }

        /// <summary>估算一段键位文案在给定字号下的像素宽度：中文按整字宽，英文/数字按 0.62 字宽。</summary>
        private static float MeasureKeyText(string content, int fontSize)
        {
            if (string.IsNullOrEmpty(content))
            {
                return 0f;
            }

            float width = 0f;
            for (int i = 0; i < content.Length; i++)
            {
                width += content[i] > 0x7f ? fontSize : fontSize * 0.62f;
            }

            return width;
        }

        /// <summary>
        /// 刷新两侧所有格子的按键提示。
        ///
        /// 文案（签名）变了才重写字；但**布局校准每帧都要跑**——首帧时槽格可能还没完成布局
        /// （rect.height 为 0），若只在签名变化时钉一次，角标尺寸会永远停在错误值上。
        /// 校准本身幂等（值不变就不写），不会引起抖动。
        /// </summary>
        private void RefreshKeyHints()
        {
            if (!showSlotKeyHints)
            {
                return;
            }

            string signature = BuildKeyHintSignature();
            bool textChanged = signature != keyHintSignature;
            if (textChanged)
            {
                keyHintSignature = signature;
            }

            ApplyKeyHints(playerRow, true, textChanged);
            ApplyKeyHints(opponentRow, false, textChanged);
        }

        /// <summary>五个槽的按键文案拼成的指纹（改键后自动变化）。</summary>
        private static string BuildKeyHintSignature()
        {
            var builder = new StringBuilder(64);
            for (int i = 0; i < AbilitySlots.Count; i++)
            {
                builder.Append(KeyHintFor(i)).Append('|');
            }

            return builder.ToString();
        }

        /// <summary>
        /// 把五个槽的按键提示写进格子。空格子（还没拿到这张牌）用更淡的颜色，
        /// 但只要格子在显示，提示就保留——玩家能提前知道「拿到之后按哪个键」。
        /// </summary>
        /// <param name="textChanged">文案是否变化。变了才重写文字与颜色，其余每帧只做幂等的布局校准。</param>
        private void ApplyKeyHints(SlotRowView view, bool playerSide, bool textChanged)
        {
            int count = Mathf.Min(view.keyHints.Count, AbilitySlots.Count);
            for (int i = 0; i < count; i++)
            {
                Text hint = view.keyHints[i];
                if (hint == null)
                {
                    continue;
                }

                if (hint.gameObject.activeSelf != showSlotKeyHints)
                {
                    hint.gameObject.SetActive(showSlotKeyHints);
                }

                AbilitySlot slot = AbilitySlots.All[i];
                bool hasKey = ActionForSlot(slot).HasValue;
                string content = KeyHintFor(i);

                // 特质永远是被动；其余槽在「这一格还没牌」时用淡色，避免看着像已可用。
                bool filled = playerSide ? IsSlotFilled(player, slot) : IsSlotFilled(opponent, slot);
                bool dim = hasKey && !filled;

                if (textChanged)
                {
                    hint.text = content;
                    hint.color = dim ? ResolvedEmptyKeyHintTextColor : ResolvedKeyHintTextColor;
                }

                Image chip = i < view.keyHintChips.Count ? view.keyHintChips[i] : null;
                if (chip != null)
                {
                    chip.color = dim ? emptyKeyHintChipColor : keyHintChipColor;

                    // 每帧都重新钉一次位置与尺寸（幂等）：首帧槽格可能还没布局完，
                    // 之后容器尺寸变化（分辨率、布局组重排）也要能跟上。
                    PinKeyHintToBottom(view, i, chip, hint);
                    FitKeyHintChip(chip, hint, content);

                    // 角标占右下角，人设名要在右侧让出这块宽度，否则会被压住。
                    ReserveRightForKeyHint(view, i, chip.rectTransform.sizeDelta.x);
                }
            }
        }

        /// <summary>
        /// 让人设名在右侧让出角标的位置：把 label 的右边界收到「角标左边」。
        ///
        /// 这里以**槽格宽度**为基准算绝对位置，而不是在 label 现有 offsetMax 上叠加，
        /// 所以反复调用结果恒定（幂等）；角标变宽/变窄时也能正确跟随。
        /// 只处理「横向铺满」的 label（手搭的单行式就是这个形态），两行式由 CreateSlotChip 负责。
        /// </summary>
        private void ReserveRightForKeyHint(SlotRowView view, int index, float chipWidth)
        {
            if (index < 0 || index >= view.labels.Count)
            {
                return;
            }

            Text label = view.labels[index];
            RectTransform slot = SlotRect(view, index);
            if (label == null || slot == null)
            {
                return;
            }

            RectTransform labelRect = label.rectTransform;

            // 只处理「横向铺满」的 label。
            bool stretched = Mathf.Abs(labelRect.anchorMin.x) < 0.01f
                             && Mathf.Abs(labelRect.anchorMax.x - 1f) < 0.01f;
            if (!stretched)
            {
                return;
            }

            // 角标左边到槽格右边的距离 = 内缩 + 角标宽；label 右边再留 3 像素间隙。
            float reserved = chipWidth + KeyHintChipInset + 3f;

            // 目标 offsetMax.x 恒为 -reserved（不叠加），只在值有变化时才写，避免每帧 SetLayoutDirty。
            if (!Mathf.Approximately(labelRect.offsetMax.x, -reserved))
            {
                labelRect.offsetMax = new Vector2(-reserved, labelRect.offsetMax.y);
            }

            // 手搭的 Label 是居中（MiddleCenter）对齐：收窄后文字仍在剩余区域居中，
            // 视觉重心偏右、紧贴角标，看着像被压住。角标存在时统一改左对齐，文字自然远离右侧。
            if (label.alignment != TextAnchor.MiddleLeft)
            {
                label.alignment = TextAnchor.MiddleLeft;
                labelRect.offsetMin = new Vector2(6f, labelRect.offsetMin.y);
            }

            if (debugKeyHintLayout)
            {
                Debug.Log(string.Format(
                    "[HUD][KeyHint] {0}[{1}] slot={2:F0}x{3:F0} chipW={4:F1} reserved={5:F1} "
                    + "labelOffsetMax={6} labelRectW={7:F1}",
                    view.row != null ? view.row.name : "?", index,
                    slot.rect.width, slot.rect.height, chipWidth, reserved,
                    labelRect.offsetMax, labelRect.rect.width), this);
            }
        }

        private static bool IsSlotFilled(CharacterInstance character, AbilitySlot slot)
        {
            if (character == null || character.Loadout == null)
            {
                return false;
            }

            AbilityCard card;
            int extra;
            return TryGetDisplayCard(character.Loadout, slot, out card, out extra);
        }

        /// <summary>某一格的根 RectTransform（优先用底色 Image，没有就用文字所在的那一层）。</summary>
        private static RectTransform SlotRect(SlotRowView view, int index)
        {
            if (index < 0 || index >= view.frames.Count)
            {
                return null;
            }

            Image frame = view.frames[index];
            if (frame != null)
            {
                return frame.rectTransform;
            }

            Text label = index < view.labels.Count ? view.labels[index] : null;
            return label != null ? label.transform.parent as RectTransform : null;
        }

        private static Text FindChildText(Transform root, string name, string alias)
        {
            Transform found = FindTransform(root, name);
            if (found == null && !string.IsNullOrEmpty(alias))
            {
                found = FindTransform(root, alias);
            }

            return found != null ? found.GetComponent<Text>() : null;
        }

        private static Image FindChildImage(Transform root, string name, string alias)
        {
            Transform found = FindTransform(root, name);
            if (found == null && !string.IsNullOrEmpty(alias))
            {
                found = FindTransform(root, alias);
            }

            return found != null ? found.GetComponent<Image>() : null;
        }

        /// <summary>文字超宽时自动缩字号；以 Text 当前字号为上限，不会把用户放大过的字又压回去。</summary>
        private void ApplySlotTextFit(Text text)
        {
            if (text == null || text.resizeTextForBestFit)
            {
                return;
            }

            int max = Mathf.Max(1, text.fontSize);
            int min = Mathf.Clamp(fitSlotTextMinFontSize, 1, max);
            text.resizeTextForBestFit = true;
            text.resizeTextMaxSize = max;
            text.resizeTextMinSize = min;
        }

        /// <summary>
        /// 把一侧的五个能力槽填满：每个槽显示「装的是哪个人设」，空格只显示槽位名。
        /// 只在「槽内容变了」时重排文字，避免每帧刷 UI。
        /// </summary>
        private void FillSlotRow(SlotRowView view, CharacterInstance character, bool playerSide)
        {
            if (view.row == null)
            {
                return;
            }

            // 集齐一套时整框变金色；这个状态可能因为抢牌 / 被抢而变，所以每次都重设颜色。
            if (view.box != null)
            {
                bool complete = character != null && character.HasCompleteSet;
                view.box.color = complete ? completeSetColor : traitBoxBorderColor;
            }

            string signature = BuildSlotSignature(character);
            if (signature == view.signature)
            {
                return;
            }

            view.signature = signature;

            AbilityLoadout loadout = character != null ? character.Loadout : null;
            bool usable = loadout != null && !loadout.IsEmpty;

            // 还没生成角色：整排收起，退回占位文案，避免一排空框显得像坏了。
            // 有角色但某个槽空着：照常显示该槽的槽位名（灰色），玩家能看出「这里还缺一张」。
            if (view.placeholder != null)
            {
                view.placeholder.gameObject.SetActive(character == null);
                view.placeholder.text = traitBoxEmptyText;
            }

            int count = Mathf.Min(view.frames.Count, AbilitySlots.Count);
            for (int i = 0; i < view.frames.Count; i++)
            {
                GameObject go = SlotObject(view, i);
                bool shown = character != null && i < count;
                if (go != null)
                {
                    go.SetActive(shown);
                }

                if (!shown)
                {
                    continue;
                }

                AbilitySlot slot = AbilitySlots.All[i];
                AbilityCard card = default;
                int extraTraits = 0;
                bool filled = usable && TryGetDisplayCard(loadout, slot, out card, out extraTraits);

                string caption = slot.ToDisplayName();
                string value = filled
                    ? PersonaIds.ToChineseName(card.Persona) + (extraTraits > 0 ? "+" + extraTraits : string.Empty)
                    : emptySlotValue;

                SetSlot(
                    view, i,
                    filled ? CharacterInstance.GetPersonaColor(card.Persona, playerSide) : emptySlotFillColor,
                    filled ? traitChipTextColor : emptySlotTextColor,
                    caption, value, filled);
            }
        }

        /// <summary>
        /// 某个槽该显示哪张卡：技能槽直接取槽里的卡；特质槽可以囤多张，
        /// 取**最后获得**的那张（与「形象跟随特质」一致），余下的显示成「+N」。
        /// </summary>
        private static bool TryGetDisplayCard(AbilityLoadout loadout, AbilitySlot slot, out AbilityCard card, out int extraTraits)
        {
            extraTraits = 0;
            card = default;

            if (loadout == null)
            {
                return false;
            }

            if (slot == AbilitySlot.Trait)
            {
                IReadOnlyList<AbilityCard> traits = loadout.GetTraitCards();
                if (traits.Count == 0)
                {
                    return false;
                }

                card = traits[traits.Count - 1];
                extraTraits = traits.Count - 1;
                return true;
            }

            return loadout.TryGet(slot, out card);
        }

        private static GameObject SlotObject(SlotRowView view, int index)
        {
            if (index < 0 || index >= view.frames.Count)
            {
                return null;
            }

            Image frame = view.frames[index];
            if (frame != null)
            {
                return frame.gameObject;
            }

            Text label = view.labels[index];
            return label != null ? label.gameObject : null;
        }

        private static void SetSlot(SlotRowView view, int index, Color fill, Color ink, string caption, string value, bool filled)
        {
            if (index < view.frames.Count && view.frames[index] != null)
            {
                view.frames[index].color = fill;
            }

            Text captionLabel = index < view.captions.Count ? view.captions[index] : null;
            Text valueLabel = index < view.labels.Count ? view.labels[index] : null;

            if (captionLabel != null)
            {
                captionLabel.text = caption;
                captionLabel.color = ink;
                if (valueLabel != null)
                {
                    valueLabel.text = value;
                    valueLabel.color = ink;
                }

                return;
            }

            if (valueLabel != null)
            {
                // 单行式：有内容时「特质 剑客」，空格只留槽位名。
                valueLabel.text = filled ? caption + " " + value : caption;
                valueLabel.color = ink;
            }
        }

        /// <summary>槽内容的指纹：任一槽的人设 / 附加特质数变了才重排。</summary>
        private static string BuildSlotSignature(CharacterInstance character)
        {
            AbilityLoadout loadout = character != null ? character.Loadout : null;
            if (loadout == null)
            {
                return "none";
            }

            var builder = new StringBuilder(AbilitySlots.Count * 4);
            for (int i = 0; i < AbilitySlots.Count; i++)
            {
                AbilityCard card;
                int extraTraits;
                bool filled = TryGetDisplayCard(loadout, AbilitySlots.All[i], out card, out extraTraits);
                builder.Append(filled ? (int)card.Persona : -1);
                builder.Append(filled ? extraTraits : 0).Append(',');
            }

            return builder.ToString();
        }

        // ---------- 刷新 ----------

        /// <summary>只在这些阶段才读数据，避免主菜单/结算时摸到已销毁的角色。</summary>
        private bool IsHudState()
        {
            if (gameFlow == null)
            {
                gameFlow = GameFlow.Instance;
                if (gameFlow == null)
                {
                    return false;
                }
            }

            MatchState state = gameFlow.State;
            return state == MatchState.Loading || state == MatchState.Collect || state == MatchState.Elimination;
        }

        private void RefreshData()
        {
            if (gameFlow == null)
            {
                gameFlow = GameFlow.Instance;
                if (gameFlow == null)
                {
                    if (!warnedNoFlow)
                    {
                        warnedNoFlow = true;
                        Debug.LogWarning("[HUD] 场景里没有 GameFlow，HUD 不会显示数值。", this);
                    }

                    return;
                }
            }

            spawner = gameFlow.Spawner;
            player = gameFlow.Player;

            if (player == null && spawner != null && spawner.Instances.Count > 0)
            {
                player = spawner.Instances[0];
            }

            opponent = PickOpponent();

            RefreshBar(playerBarFill, playerBarValue, player, true, false);
            RefreshBar(opponentBarFill, opponentBarValue, opponent, false, false);

            FillSlotRow(playerRow, player, true);
            FillSlotRow(opponentRow, opponent, false);

            RefreshRound();
            RefreshMapInfo();
            RefreshDetail();
        }

        private void RefreshName(Text label, string title, CharacterInstance character)
        {
            if (label == null)
            {
                return;
            }

            if (label.GetComponent<Outline>() == null)
            {
                var outline = label.gameObject.AddComponent<Outline>();
                outline.effectColor = textOutlineColor;
                outline.effectDistance = new Vector2(1.5f, -1.5f);
            }
        }

        private void RefreshBar(Image fill, Text value, CharacterInstance character, bool playerSide, bool force)
        {
            if (fill == null && value == null)
            {
                return;
            }

            if (value != null)
            {
                if (!showHealthNumbers || character == null)
                {
                    value.text = string.Empty;
                }
                else
                {
                    value.text = string.Format(
                        healthFormat,
                        Mathf.CeilToInt(character.CurrentHealth),
                        Mathf.CeilToInt(character.MaxHealth));
                }

                value.color = healthTextColor;
            }

            if (playerSide)
            {
                playerFillShown = force ? TargetFill(character) : playerFillShown;
            }
            else
            {
                opponentFillShown = force ? TargetFill(character) : opponentFillShown;
            }
        }

        private static float TargetFill(CharacterInstance character)
        {
            return character != null ? character.HealthRatio : 0f;
        }

        /// <summary>每帧的轻量部分：倒计时数字与血条追赶。</summary>
        private void RefreshDynamic()
        {
            float speed = Mathf.Max(0.01f, healthSmoothing) * Time.deltaTime;
            playerFillShown = Mathf.MoveTowards(playerFillShown, TargetFill(player), speed);
            opponentFillShown = Mathf.MoveTowards(opponentFillShown, TargetFill(opponent), speed);

            if (playerBarFill != null)
            {
                playerBarFill.fillAmount = playerFillShown;
            }

            if (opponentBarFill != null)
            {
                opponentBarFill.fillAmount = opponentFillShown;
            }

            RefreshCooldowns(playerRow, player);
            RefreshCooldowns(opponentRow, opponent);
            RefreshKeyHints();

            MatchState state = gameFlow != null ? gameFlow.State : MatchState.MainMenu;
            bool elimination = state == MatchState.Elimination;
            bool countdownPhase = state == MatchState.Collect || elimination;

            // 阶段外观（底牌红底/浅底、标签文案）只在阶段切换时刷一次，不在每帧里改颜色。
            // 放在 bellValue 判空之前：即使这套 HUD 没有倒计时数字，阶段标识也要能切。
            RefreshPhase(state);

            if (bellValue == null)
            {
                return;
            }

            BellSystem bells = gameFlow != null ? gameFlow.Bells : null;
            Color color = elimination ? eliminationBadgeTextColor : badgeTextColor;
            string text;

            if (bells == null || bells.Runtime == null || !countdownPhase || !bells.Runtime.TimerRunning)
            {
                text = "—";
            }
            else
            {
                int seconds = Mathf.Max(0, Mathf.CeilToInt(bells.SecondsUntilNextBell));
                text = seconds.ToString();
                if (countdownWarnSeconds > 0 && seconds <= countdownWarnSeconds)
                {
                    // 淘汰赛已经是红底，再用 warnColor（红）会糊成一片，改亮黄。
                    color = elimination ? eliminationWarnTextColor : warnColor;
                }
            }

            bellValue.text = text;
            bellValue.color = color;
        }

        // ---------- 阶段区分：收集人设 / 淘汰赛 ----------

        /// <summary>当前是否处于淘汰赛（决定倒计时底牌是红底白字还是浅底深字）。</summary>
        private bool EliminationActive
        {
            get { return gameFlow != null && gameFlow.State == MatchState.Elimination; }
        }

        /// <summary>
        /// 阶段切换时刷新：底牌底色 / 边框、顶部标签的文案与颜色。
        /// 收集阶段与淘汰赛都显示标签；主菜单、胜负结算这些阶段把标签收起来。
        /// </summary>
        private void RefreshPhase(MatchState state)
        {
            if (state == phaseState)
            {
                return;
            }

            phaseState = state;

            bool elimination = state == MatchState.Elimination;

            if (bellBadge != null)
            {
                bellBadge.color = elimination ? eliminationBadgeFillColor : badgeFillColor;
            }

            if (bellBadgeBorder != null)
            {
                bellBadgeBorder.color = elimination ? eliminationBadgeBorderColor : borderColor;
            }

            if (phaseLabel == null)
            {
                return;
            }

            bool visible = elimination || state == MatchState.Collect;
            if (phaseLabel.gameObject.activeSelf != visible)
            {
                phaseLabel.gameObject.SetActive(visible);
            }

            if (!visible)
            {
                return;
            }

            phaseLabel.text = elimination ? eliminationPhaseText : collectPhaseText;
            phaseLabel.color = elimination ? eliminationPhaseTextColor : collectPhaseTextColor;
        }

        /// <summary>
        /// 五个槽的冷却表现：技能一放出去，对应格子被蒙版压暗并显示剩余秒数，冷却结束自动复原。
        /// 每帧都算（只做几次查表 + 一次 fillAmount 赋值），所以能连续看到秒数在跳。
        /// </summary>
        private void RefreshCooldowns(SlotRowView view, CharacterInstance character)
        {
            if (view.frames.Count == 0)
            {
                return;
            }

            AbilityRuntime abilities = character != null ? character.Abilities : null;
            AbilityLoadout loadout = character != null ? character.Loadout : null;
            int count = Mathf.Min(view.frames.Count, AbilitySlots.Count);

            for (int i = 0; i < count; i++)
            {
                Text label = i < view.cooldownLabels.Count ? view.cooldownLabels[i] : null;
                Image mask = i < view.cooldownMasks.Count ? view.cooldownMasks[i] : null;
                if (label == null && mask == null)
                {
                    continue;
                }

                AbilitySlot slot = AbilitySlots.All[i];
                float remaining = 0f;
                float total = 0f;

                bool trackable = abilities != null && loadout != null && loadout.Has(slot);
                if (trackable && slot.IsBasicAttack() && !cooldownIncludeBasicAttack)
                {
                    trackable = false;
                }

                if (trackable)
                {
                    remaining = abilities.GetCooldownRemaining(slot);
                    if (remaining <= 0f)
                    {
                        view.cooldownTotals[i] = 0f;
                    }
                    else if (view.cooldownTotals[i] <= 0f || remaining > view.cooldownTotals[i])
                    {
                        // 刚进冷却：记下这一次的总时长，蒙版比例才有分母；
                        // 「逆时」这类由特质触发的冷却也会走到这里，不需要额外特殊处理。
                        float defined = abilities.GetCooldownSeconds(slot);
                        view.cooldownTotals[i] = Mathf.Max(remaining, defined);
                    }

                    total = view.cooldownTotals[i];
                }
                else
                {
                    // 槽被抢空 / 这一槽不跟踪时把分母清掉，免得下次换了一张短冷却的卡还沿用旧比例。
                    view.cooldownTotals[i] = 0f;
                }

                bool cooling = remaining > 0f && showCooldown;
                if (cooling != view.coolingDown[i])
                {
                    view.coolingDown[i] = cooling;
                    if (mask != null)
                    {
                        mask.gameObject.SetActive(cooling);
                    }

                    if (label != null)
                    {
                        label.gameObject.SetActive(cooling && total >= cooldownNumberMinSeconds);
                    }
                }

                if (!cooling)
                {
                    continue;
                }

                if (mask != null)
                {
                    mask.color = cooldownMaskColor;
                    mask.fillAmount = total <= 0f ? 1f : Mathf.Clamp01(remaining / total);
                }

                if (label != null && label.gameObject.activeSelf)
                {
                    label.color = cooldownTextColor;
                    label.text = FormatCooldown(remaining, total);
                }
            }
        }

        /// <summary>剩余秒数：3 秒以上取整（12），3 秒以内保留一位小数（1.4），读起来更跟手。</summary>
        private static string FormatCooldown(float remaining, float total)
        {
            if (total >= 3f)
            {
                return Mathf.CeilToInt(Mathf.Max(0f, remaining)).ToString();
            }

            float tenths = Mathf.CeilToInt(Mathf.Max(0f, remaining) * 10f) / 10f;
            return tenths.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private void RefreshRound()
        {
            if (roundValue == null)
            {
                return;
            }

            BellSystem bells = gameFlow != null ? gameFlow.Bells : null;
            int current = bells != null && bells.Runtime != null ? bells.Runtime.SequenceNumber + 1 : 1;

            roundValue.color = roundColor;
            if (roundValue.GetComponent<Outline>() == null)
            {
                var outline = roundValue.gameObject.AddComponent<Outline>();
                outline.effectColor = textOutlineColor;
                outline.effectDistance = new Vector2(1.5f, -1.5f);
            }
        }

        // ---------- 地图机制说明 ----------

        /// <summary>
        /// 倒计时底牌顶部的阶段标签。手搭了名为 PhaseLabel 的 Text 就沿用它的位置 / 字号；
        /// 没搭且 <see cref="buildPhaseLabelIfMissing"/> 打开时补建一条贴在底牌顶部内缘
        /// （底牌 112 高、数字 56 号居中，顶部 22 像素是空的，塞得下且不挤）。
        /// </summary>
        private void PreparePhaseLabel()
        {
            if (phaseLabel == null && buildPhaseLabelIfMissing)
            {
                phaseLabel = BuildPhaseLabel();
            }

            if (phaseLabel != null)
            {
                ApplyPhaseLabelLook();
            }

            // 强制刷一次：phaseState 先置成「不可能的值」，避免首帧与初始值撞上而跳过外观设置。
            phaseState = (MatchState)(-2);
            RefreshPhase(gameFlow != null ? gameFlow.State : MatchState.MainMenu);
        }

        private Text BuildPhaseLabel()
        {
            Transform parent = bellBadge != null ? bellBadge.transform : transform;

            RectTransform rect = UiBuilder.CreateRect(parent, PhaseLabelName);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(4f, 0f);
            rect.offsetMax = new Vector2(-4f, 0f);
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, Mathf.Max(14f, phaseLabelHeight));
            rect.anchoredPosition = new Vector2(0f, -2f);

            var text = rect.gameObject.AddComponent<Text>();
            text.text = collectPhaseText;
            text.font = UiBuilder.GetFont();
            text.fontSize = phaseLabelFontSize;
            text.fontStyle = FontStyle.Bold;
            text.color = collectPhaseTextColor;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;

            return text;
        }

        private void ApplyPhaseLabelLook()
        {
            if (phaseLabel == null)
            {
                return;
            }

            if (phaseLabel.font == null)
            {
                phaseLabel.font = UiBuilder.GetFont();
            }

            if (phaseLabel.GetComponent<Outline>() == null)
            {
                var outline = phaseLabel.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0f, 0f, 0f, 0.35f);
                outline.effectDistance = new Vector2(1f, -1f);
            }
        }

        /// <summary>
        /// 倒计时下方的「地图 · 机制」。手搭了名为 MapInfo 的 Text 就沿用它的位置 / 字号 / 颜色；
        /// 没搭且 <see cref="buildMapInfoIfMissing"/> 打开时补建一行贴在回合行（没有回合行就贴底牌）下面。
        /// </summary>
        private void PrepareMapInfo()
        {
            if (!showMapInfo)
            {
                if (mapInfo != null)
                {
                    mapInfo.gameObject.SetActive(false);
                }

                return;
            }

            if (mapInfo == null && buildMapInfoIfMissing)
            {
                mapInfo = BuildMapInfoLabel();
            }

            if (mapInfo == null)
            {
                return;
            }

            ApplyMapInfoLook();
            RefreshMapInfo(true);
        }

        /// <summary>
        /// 补建地图说明那一行。挂在「底牌所在的那一层」（默认是 `Center`）下，
        /// 这样倒计时整体挪位时它会跟着走；纵向位置先看有没有回合行，没有就贴底牌下沿。
        /// </summary>
        private Text BuildMapInfoLabel()
        {
            Transform parent = bellBadge != null && bellBadge.transform.parent != null
                ? bellBadge.transform.parent
                : transform;

            RectTransform rect = UiBuilder.CreateRect(parent, MapInfoName);
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(mapInfoWidth, Mathf.Max(20f, mapInfoHeight));
            rect.anchoredPosition = new Vector2(0f, MapInfoTop(parent));

            var text = rect.gameObject.AddComponent<Text>();
            text.text = string.Empty;
            text.font = UiBuilder.GetFont();
            text.fontSize = mapInfoFontSize;
            text.color = mapInfoColor;
            text.alignment = TextAnchor.UpperCenter;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;

            return text;
        }

        /// <summary>补建时的纵向位置（上层锚点，向下为负）：回合行下面，没有回合行就底牌下面。</summary>
        private float MapInfoTop(Transform parent)
        {
            RectTransform roundRect = roundValue != null ? roundValue.rectTransform : null;
            if (roundRect != null && roundRect.parent == parent)
            {
                return roundRect.anchoredPosition.y - roundRect.sizeDelta.y - mapInfoGap;
            }

            RectTransform badgeRect = bellBadge != null ? bellBadge.rectTransform : null;
            if (badgeRect != null && badgeRect.parent == parent)
            {
                return badgeRect.anchoredPosition.y - badgeRect.sizeDelta.y - mapInfoGap;
            }

            return -(112f + mapInfoGap);
        }

        private void ApplyMapInfoLook()
        {
            if (mapInfo == null)
            {
                return;
            }

            if (mapInfo.font == null)
            {
                mapInfo.font = UiBuilder.GetFont();
            }

            if (mapInfo.GetComponent<Outline>() == null)
            {
                var outline = mapInfo.gameObject.AddComponent<Outline>();
                outline.effectColor = textOutlineColor;
                outline.effectDistance = new Vector2(1.5f, -1.5f);
            }
        }

        /// <summary>
        /// 按玩家**当前所在区域**刷新这一行。地图一换（位置钟声换场地、B8 死亡重分配）就跟着换；
        /// 只在「地图编号或文案变了」时重写文本，不每帧刷 UI。
        /// </summary>
        private void RefreshMapInfo(bool force = false)
        {
            if (mapInfo == null)
            {
                return;
            }

            if (!showMapInfo)
            {
                mapInfo.gameObject.SetActive(false);
                return;
            }

            BattleMapInfo info = gameFlow != null ? gameFlow.CurrentMapInfo : null;
            if (info == null)
            {
                // 还没开局 / 地图表里查不到：整行收起，别在倒计时下面挂一句「未知地图」。
                mapInfo.gameObject.SetActive(false);
                mapInfoSignature = string.Empty;
                return;
            }

            string mechanic = info.MechanicShort;
            string signature = ((int)info.Id).ToString(CultureInfo.InvariantCulture) + "|" + mechanic;
            if (!force && signature == mapInfoSignature)
            {
                return;
            }

            mapInfoSignature = signature;
            mapInfo.gameObject.SetActive(true);
            mapInfo.color = mapInfoColor;
            mapInfo.text = string.IsNullOrEmpty(mechanic)
                ? info.DisplayName
                : string.Format(mapInfoFormat, info.DisplayName, mechanic);
        }

        private void RefreshDetail()
        {
            if (detailLabel == null)
            {
                return;
            }

            if (!showDetails)
            {
                detailLabel.gameObject.SetActive(false);
                return;
            }

            detailLabel.gameObject.SetActive(true);

            var builder = new StringBuilder();
            builder.Append("阶段：").Append(gameFlow.State.ToDisplayName());

            if (spawner != null && spawner.Instances.Count > 0)
            {
                int alive = 0;
                for (int i = 0; i < spawner.Instances.Count; i++)
                {
                    CharacterInstance character = spawner.Instances[i];
                    if (character == null || character.IsDead)
                    {
                        continue;
                    }

                    if (character.Participant == null || character.Participant.IsInPlay)
                    {
                        alive++;
                    }
                }

                builder.Append("　在场 ").Append(alive).Append('/').Append(spawner.SpawnedCount);
            }

            if (player != null)
            {
                DerivedAbilityStats derived = player.Derived;
                builder.Append('\n').Append('：').Append(player.DisplayName)
                    .Append("　生命 ").Append(Mathf.CeilToInt(player.CurrentHealth)).Append('/')
                    .Append(Mathf.CeilToInt(player.MaxHealth))
                    .Append("　防御 ").Append(Mathf.RoundToInt(derived.Defense))
                    .Append("（减伤 ").Append(AbilityMath.Percent(derived.DamageReduction)).Append("）");
                builder.Append('\n').Append(DescribeAbilities(player));
            }

            detailLabel.text = builder.ToString();
        }

        /// <summary>五个能力槽：特质（被动）、普攻、本我/自我/超我，带冷却状态。</summary>
        private static string DescribeAbilities(CharacterInstance character)
        {
            if (character == null || character.Loadout == null || character.Loadout.IsEmpty)
            {
                return "能力：—";
            }

            var builder = new StringBuilder("能力：");
            builder.Append(character.Loadout.Describe());

            IReadOnlyList<AbilityCard> cards = character.Loadout.Cards;
            for (int i = 0; i < cards.Count; i++)
            {
                AbilityCard card = cards[i];
                AbilityDefinition definition = card.Definition;
                builder.Append('\n').Append("　").Append(card.Slot.ToDisplayName()).Append('：');
                builder.Append(definition != null ? definition.AbilityName : "（缺少数值）");

                if (card.Slot.IsBasicAttack())
                {
                    builder.Append("　伤害 ").Append(AbilityMath.Number(character.Derived.BasicAttackDamage))
                        .Append("　间隔 ").Append(AbilityMath.Number(character.Derived.AttackIntervalSeconds)).Append("s");
                }
                else if (card.Slot.IsSkill())
                {
                    float cooldown = character.Abilities != null ? character.Abilities.GetCooldownRemaining(card.Slot) : 0f;
                    builder.Append(cooldown > 0f
                        ? "　冷却 " + Mathf.CeilToInt(cooldown) + "s"
                        : "　就绪");
                }
                else
                {
                    builder.Append("　被动");
                }
            }

            return builder.ToString();
        }

        // ---------- 对手 ----------

        private CharacterInstance PickOpponent()
        {
            if (spawner == null || spawner.Instances.Count == 0)
            {
                return null;
            }

            // 三场并行 1v1：HUD 右侧应该显示「玩家本场的对手」，而不是全图最近的人机。
            // 位置钟声 / B8 重分配后配对会变，GameUiController 订阅 ArenasChanged 催这里立刻重算。
            if (preferPairedOpponent && gameFlow != null && player != null)
            {
                ArenaPlan plan = gameFlow.CurrentPlan;
                if (plan != null)
                {
                    int pairedId = plan.OpponentOf(player.Id);
                    if (pairedId >= 0)
                    {
                        for (int i = 0; i < spawner.Instances.Count; i++)
                        {
                            CharacterInstance paired = spawner.Instances[i];
                            if (paired != null && paired.Id == pairedId && IsCandidate(paired))
                            {
                                return paired;
                            }
                        }
                    }
                }
            }

            if (opponentPick == HudOpponentPick.FixedId)
            {
                for (int i = 0; i < spawner.Instances.Count; i++)
                {
                    CharacterInstance character = spawner.Instances[i];
                    if (character != null && character.Id == fixedOpponentId && IsCandidate(character))
                    {
                        return character;
                    }
                }
            }

            CharacterInstance best = null;
            float bestDistance = float.MaxValue;
            Vector3 origin = player != null ? player.transform.position : Vector3.zero;

            for (int i = 0; i < spawner.Instances.Count; i++)
            {
                CharacterInstance character = spawner.Instances[i];
                if (!IsCandidate(character))
                {
                    continue;
                }

                if (opponentPick == HudOpponentPick.FirstAlive)
                {
                    return character;
                }

                float distance = (character.transform.position - origin).sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = character;
                }
            }

            return best;
        }

        /// <summary>可当对手的人：不是玩家、没死、还在场上。</summary>
        private bool IsCandidate(CharacterInstance character)
        {
            if (character == null || character == player || character.IsDead)
            {
                return false;
            }

            return character.Participant == null || character.Participant.IsInPlay;
        }

        // ---------- 外观 ----------

        /// <summary>尺寸变了才重新生成贴图（Canvas 缩放不影响 rect 尺寸，只有真正改布局时才需要重建）。</summary>
        private void ApplyLookIfSizeChanged()
        {
            if (!autoGenerateSprites)
            {
                return;
            }

            string signature = BuildLookSignature();
            if (signature == lookSignature)
            {
                return;
            }

            lookSignature = signature;
            ApplyLook();
        }

        private string BuildLookSignature()
        {
            var builder = new StringBuilder();
            AppendSize(builder, playerBar);
            AppendSize(builder, playerTraitBox);
            AppendChipSizes(builder, playerRow);
            AppendSize(builder, opponentBar);
            AppendSize(builder, opponentTraitBox);
            AppendChipSizes(builder, opponentRow);
            AppendSize(builder, bellBadge);
            return builder.ToString();
        }

        private static void AppendChipSizes(StringBuilder builder, SlotRowView view)
        {
            for (int i = 0; i < view.frames.Count; i++)
            {
                AppendSize(builder, view.frames[i]);
            }
        }

        private static void AppendSize(StringBuilder builder, Graphic graphic)
        {
            if (graphic == null)
            {
                builder.Append("0x0;");
                return;
            }

            Vector2 size = ((RectTransform)graphic.transform).rect.size;
            builder.Append(Mathf.RoundToInt(size.x)).Append('x').Append(Mathf.RoundToInt(size.y)).Append(';');
        }

        /// <summary>按当前像素尺寸生成圆角 / 虚线贴图。用户自己指定的贴图不动。</summary>
        private void ApplyLook()
        {
            if (!autoGenerateSprites)
            {
                return;
            }

            int radius = Mathf.RoundToInt(Mathf.Max(0f, cornerRadius));
            int thickness = Mathf.RoundToInt(Mathf.Max(1f, borderThickness));
            int inset = Mathf.RoundToInt(Mathf.Max(1f, barInset));

            ApplyBarLook(playerBar, playerBarBorder, playerBarFill, playerHealthColor, radius, thickness, inset, true);
            ApplyBarLook(opponentBar, opponentBarBorder, opponentBarFill, opponentHealthColor, radius, thickness, inset, false);

            ApplyBoxLook(playerTraitBox, radius, thickness);
            ApplyBoxLook(opponentTraitBox, radius, thickness);

            ApplyChipLook(playerRow, radius);
            ApplyChipLook(opponentRow, radius);

            if (bellBadge != null)
            {
                Vector2 size = bellBadge.rectTransform.rect.size;
                int w = Mathf.RoundToInt(size.x);
                int h = Mathf.RoundToInt(size.y);
                if (w > 4 && h > 4 && HudSprites.IsGenerated(bellBadge.sprite))
                {
                    bellBadge.sprite = HudSprites.RoundedFill(w, h, Mathf.RoundToInt(badgeCornerRadius));
                    bellBadge.type = Image.Type.Simple;
                }

                // 淘汰赛的红底 / 深红边框由阶段决定，这里必须用阶段色，
                // 否则窗口尺寸变化触发 ApplyLook 时会把红底刷回浅色。
                bellBadge.color = EliminationActive ? eliminationBadgeFillColor : badgeFillColor;
            }

            if (bellBadgeBorder != null)
            {
                Vector2 size = bellBadgeBorder.rectTransform.rect.size;
                int w = Mathf.RoundToInt(size.x);
                int h = Mathf.RoundToInt(size.y);
                if (w > 4 && h > 4 && HudSprites.IsGenerated(bellBadgeBorder.sprite))
                {
                    bellBadgeBorder.sprite = HudSprites.RoundedOutline(
                        w, h, Mathf.RoundToInt(badgeCornerRadius), thickness);
                    bellBadgeBorder.type = Image.Type.Simple;
                }

                bellBadgeBorder.color = EliminationActive ? eliminationBadgeBorderColor : borderColor;
            }
        }

        private void ApplyBarLook(
            Image bar, Image border, Image fill, Color fillColor, int radius, int thickness, int inset, bool fillFromLeft)
        {
            if (bar == null)
            {
                return;
            }

            Vector2 size = bar.rectTransform.rect.size;
            int w = Mathf.RoundToInt(size.x);
            int h = Mathf.RoundToInt(size.y);
            if (w <= 4 || h <= 4)
            {
                return;
            }

            if (HudSprites.IsGenerated(bar.sprite))
            {
                bar.sprite = HudSprites.RoundedFill(w, h, radius);
                bar.type = Image.Type.Simple;
            }

            bar.color = healthTrackColor;

            if (border != null && HudSprites.IsGenerated(border.sprite))
            {
                border.sprite = HudSprites.RoundedOutline(w, h, radius, thickness);
                border.type = Image.Type.Simple;
                border.color = borderColor;
            }

            if (fill == null)
            {
                return;
            }

            // 填充条必须内缩，贴图才能和边框留出间隙；用户手搭时也顺手对齐一下。
            if (fill.transform.parent == bar.transform)
            {
                var fillRect = fill.rectTransform;
                fillRect.anchorMin = Vector2.zero;
                fillRect.anchorMax = Vector2.one;
                fillRect.offsetMin = new Vector2(inset, inset);
                fillRect.offsetMax = new Vector2(-inset, -inset);
            }

            int innerW = Mathf.Max(2, w - (inset * 2));
            int innerH = Mathf.Max(2, h - (inset * 2));
            int innerRadius = Mathf.Max(0, radius - inset);

            if (HudSprites.IsGenerated(fill.sprite))
            {
                fill.sprite = HudSprites.RoundedFill(innerW, innerH, innerRadius);
            }

            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = fillFromLeft ? (int)Image.OriginHorizontal.Left : (int)Image.OriginHorizontal.Right;
            fill.color = fillColor;
        }

        /// <summary>槽格底色也走圆角贴图（手搭的格子 sprite 为空时补上；自己指定过贴图的不动）。</summary>
        private void ApplyChipLook(SlotRowView view, int radius)
        {
            for (int i = 0; i < view.frames.Count; i++)
            {
                // 冷却蒙版铺满整格，自己的 rect 就是格子尺寸；先处理它，格子没 Image 时也能对齐。
                ApplyCooldownMaskLook(i < view.cooldownMasks.Count ? view.cooldownMasks[i] : null);

                Image frame = view.frames[i];
                if (frame == null)
                {
                    continue;
                }

                Vector2 size = frame.rectTransform.rect.size;
                int w = Mathf.RoundToInt(size.x);
                int h = Mathf.RoundToInt(size.y);
                if (w <= 4 || h <= 4)
                {
                    continue;
                }

                if (frame.sprite == null || HudSprites.IsGenerated(frame.sprite))
                {
                    frame.sprite = HudSprites.RoundedFill(w, h, Mathf.RoundToInt(Mathf.Min(radius, h * 0.4f)));
                    frame.type = Image.Type.Simple;
                }
            }
        }

        private void ApplyBoxLook(Image box, int radius, int thickness)
        {
            if (box == null)
            {
                return;
            }

            Vector2 size = box.rectTransform.rect.size;
            int w = Mathf.RoundToInt(size.x);
            int h = Mathf.RoundToInt(size.y);
            if (w <= 4 || h <= 4)
            {
                return;
            }

            if (HudSprites.IsGenerated(box.sprite))
            {
                box.sprite = HudSprites.DashedRoundedOutline(
                    w, h, radius, thickness, dashPeriod, dashRatio);
                box.type = Image.Type.Simple;
            }

            // 颜色由 FillTraitRow 负责（要区分「已集齐」的金色），这里不覆盖。
        }

        /// <summary>给 Inspector 用：改完参数想立刻看效果时点一下（Play 模式下才有意义）。</summary>
        [ContextMenu("立即刷新 HUD 外观")]
        private void RefreshLookFromContextMenu()
        {
            lookSignature = string.Empty;
            ApplyLookIfSizeChanged();
        }

        /// <summary>由 <see cref="BattleHudBuilder"/> / 编辑器工具在生成后回填引用。</summary>
        public void AssignParts(BattleHudParts parts)
        {
            playerName = parts.playerName;
            playerBar = parts.playerBar;
            playerBarBorder = parts.playerBarBorder;
            playerBarFill = parts.playerBarFill;
            playerBarValue = parts.playerBarValue;
            playerTraitBox = parts.playerTraitBox;
            playerTraitRow = parts.playerTraitRow;
            playerTraitEmpty = parts.playerTraitEmpty;

            opponentName = parts.opponentName;
            opponentBar = parts.opponentBar;
            opponentBarBorder = parts.opponentBarBorder;
            opponentBarFill = parts.opponentBarFill;
            opponentBarValue = parts.opponentBarValue;
            opponentTraitBox = parts.opponentTraitBox;
            opponentTraitRow = parts.opponentTraitRow;
            opponentTraitEmpty = parts.opponentTraitEmpty;

            bellBadge = parts.bellBadge;
            bellBadgeBorder = parts.bellBadgeBorder;
            bellValue = parts.bellValue;
            roundValue = parts.roundValue;
            phaseLabel = parts.phaseLabel;
            mapInfo = parts.mapInfo;
            detailLabel = parts.detailLabel;

            playerRow.box = playerTraitBox;
            playerRow.row = playerTraitRow;
            playerRow.placeholder = playerTraitEmpty;

            opponentRow.box = opponentTraitBox;
            opponentRow.row = opponentTraitRow;
            opponentRow.placeholder = opponentTraitEmpty;

            // 生成器在 Awake 之后才回填引用，这里补一次槽位准备。
            PrepareRows();
            PrepareMapInfo();
            PreparePhaseLabel();
            lookSignature = string.Empty;
        }
    }
}
