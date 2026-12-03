using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Ring.Abilities;
using Ring.Bells;
using Ring.Characters;
using Ring.Flow;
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
        [Tooltip("补建「两行式」槽格时的兜底高度（上行槽位名、下行人设名）。")]
        private float slotChipHeight = 58f;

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
                Text cooldownLabel = FindChildText(child, CooldownLabelName, CooldownLabelAliasName);
                Image cooldownMask = FindChildImage(child, CooldownMaskName, CooldownMaskAliasName);

                Text[] allTexts = child.GetComponentsInChildren<Text>(true);
                var texts = new List<Text>(2);
                for (int t = 0; t < allTexts.Length; t++)
                {
                    if (allTexts[t] != null && allTexts[t] != cooldownLabel)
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
                labelRect.offsetMin = new Vector2(3f, 2f);
                labelRect.offsetMax = new Vector2(-3f, -(slotCaptionFontSize + 7f));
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
