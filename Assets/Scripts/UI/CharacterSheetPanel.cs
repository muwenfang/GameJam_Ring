using System.Collections.Generic;
using System.Text;
using Ring.Abilities;
using Ring.Characters;
using Ring.Flow;
using Ring.Inputs;
using UnityEngine;
using UnityEngine.UI;

namespace Ring.UI
{
    /// <summary>
    /// 角色面板：把玩家当前的角色摊开给人看。
    ///
    /// 显示两块内容：
    /// - 左列「基础属性」：姓名 / 人设 / 生命 / 攻击 / 攻击间隔 / 防御（减伤）/ 移速 / 跳跃 / 集齐进度；
    /// - 右列「能力」：五个槽（特质·被动 / 普攻 / 本我 / 自我 / 超我）各自属于哪个人设、
    ///   技能名与**说明文本**（<see cref="AbilityDefinition.Description"/>）。特质囤了多张时逐张列出。
    ///
    /// 分工（与 HUD 一致）：
    /// - 本组件只读 <see cref="GameFlow.Player"/> → <see cref="CharacterInstance.Loadout"/> 与
    ///   <see cref="CharacterInstance.Derived"/>，不改数值、不改钟声规则、不生成角色；
    /// - 位置与字号全部来自 RectTransform：场景里手工搭好后拖进 Inspector 即可，代码只填空；
    ///   什么都没搭时按 <see cref="autoBuildIfMissing"/> 运行时兜底搭一套（同名子物体也会被认出来）。
    ///
    /// 按钮：场景里任意 Button 命名为 CharacterSheet / CharacterSheetButton / 角色面板 / 角色（大小写不敏感）
    /// 就会被自动绑定；没有且 <see cref="autoCreateOpenButton"/> 打开时，运行时在 TopCanvas 左下角补一个。
    /// 也提供 public 的 <see cref="ToggleFromUi"/> 供 Inspector 手工拖 Button.OnClick（二选一，别同时绑）。
    ///
    /// 打开时暂停（timeScale = 0）并屏蔽战斗输入，关闭时还原到打开前的值（可与设置 / 改键面板的暂停嵌套）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/界面 角色面板 CharacterSheetPanel")]
    public sealed class CharacterSheetPanel : MonoBehaviour
    {
        private const string PanelName = "CharacterSheetPanel";
        private const string ContentName = "Content";
        private const string DimName = "Dim";
        private const string BoxName = "Box";
        private const string TitleName = "Title";
        private const string StatsHeaderName = "StatsHeader";
        private const string StatsName = "BasicStats";
        private const string AbilitiesHeaderName = "AbilityHeader";
        private const string AbilitiesName = "Abilities";
        private const string HintsName = "Hint";
        private const string CloseButtonName = "Close";
        private const string OpenButtonName = "CharacterSheet";
        private const string OpenButtonAliasName = "CharacterSheetButton";
        private const string OpenButtonLabelName = "角色";

        private const float PanelWidth = 1280f;
        private const float PanelHeight = 720f;
        private const float LeftColumnLeft = -560f;
        private const float RightColumnLeft = -140f;
        private const float ColumnTop = 232f;
        private const float ColumnTextTop = 180f;

        private static readonly Color StatsValueColor = new Color(0.93f, 0.95f, 0.98f, 1f);
        private static readonly Color DimColor = new Color(0f, 0f, 0f, 0.72f);
        private static readonly Color DividerColor = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color SlotHeadingColor = new Color(0.92f, 0.80f, 0.42f, 1f);
        private static readonly Color DescColor = new Color(0.78f, 0.81f, 0.86f, 1f);
        private static readonly Color EmptyColor = new Color(0.55f, 0.58f, 0.64f, 1f);

        [Header("引用：手搭时拖入（留空按名字自动找；全空则运行时兜底搭）")]
        [SerializeField]
        [Tooltip("面板内容的根（全屏，含 Dim + Box）。留空时找子物体 Content；再没有就按 autoBuildIfMissing 兜底搭。")]
        private RectTransform content;

        [SerializeField]
        [Tooltip("标题文本（子物体名 Title）。")]
        private Text titleText;

        [SerializeField]
        [Tooltip("左列基础属性（子物体名 BasicStats）。")]
        private Text basicStatsText;

        [SerializeField]
        [Tooltip("右列能力列表（子物体名 Abilities）。")]
        private Text abilityText;

        [SerializeField]
        [Tooltip("关闭按钮（子物体名 Close）。")]
        private Button closeButton;

        [Header("引用：打开面板的按钮")]
        [SerializeField]
        [Tooltip("场景里已有的按钮；留空时按名字 CharacterSheet / CharacterSheetButton / 角色面板 自动找。")]
        private Button openButton;

        [Header("行为")]
        [SerializeField]
        [Tooltip("场景里没有面板时，运行时在 TopCanvas 下兜底搭一套。手搭好之后可以关掉。")]
        private bool autoBuildIfMissing = true;

        [SerializeField]
        [Tooltip("场景里没有「角色」按钮时，运行时在 TopCanvas 左下角补一个（只在对局中显示）。")]
        private bool autoCreateOpenButton = true;

        [SerializeField]
        [Tooltip("面板打开时暂停（Time.timeScale = 0），关闭时还原到打开前的值。")]
        private bool pauseWhileOpen = true;

        [SerializeField]
        [Tooltip("快捷键：开着开关面板。填 None 表示只靠按钮。")]
        private KeyCode toggleKey = KeyCode.Tab;

        [SerializeField]
        [Tooltip("对局结束 / 回主菜单 / 重新开始时自动收起面板，避免挡住结算。")]
        private bool closeWhenLeavingMatch = true;

        [SerializeField]
        [Tooltip("是否打印面板开关日志。")]
        private bool logSheet;

        private GameFlow gameFlow;
        private bool built;
        private bool isOpen;
        private bool pausedByPanel;
        private float timeScaleBeforePause = 1f;
        private bool inputSuspended;

        /// <summary>面板是否开着。</summary>
        public bool IsOpen
        {
            get { return isOpen; }
        }


        // ---------- 生命周期 ----------

        private void Awake()
        {
            if (autoBuildIfMissing)
            {
                EnsureBuilt();
            }
            else
            {
                ResolveReferences();
            }
        }

        private void Start()
        {
            gameFlow = GameFlow.Instance;
            if (gameFlow != null)
            {
                gameFlow.StateChanged += HandleStateChanged;
                gameFlow.GameInitialized += HandleGameInitialized;
                ApplyState(gameFlow.State);
            }

            ResolveOpenButton();
            SetOpenButtonVisible(CanOpen(gameFlow != null ? gameFlow.State : MatchState.MainMenu));
        }

        private void OnDestroy()
        {
            if (gameFlow != null)
            {
                gameFlow.StateChanged -= HandleStateChanged;
                gameFlow.GameInitialized -= HandleGameInitialized;
            }

            if (isOpen)
            {
                // 退出 Play 时别把 Time.timeScale 留在 0、输入别一直压着。
                ResumePause();
                ResumeGameplayInput();
            }
        }

        private void Update()
        {
            if (toggleKey != KeyCode.None && Input.GetKeyDown(toggleKey))
            {
                Toggle();
            }
        }

        // ---------- 对外 ----------

        /// <summary>开关面板（按钮 / 快捷键都走这里）。</summary>
        public void Toggle()
        {
            if (isOpen)
            {
                Close();
            }
            else
            {
                Open();
            }
        }

        /// <summary>供 Inspector 的 Button.OnClick 直接拖绑（无参 public 方法）。</summary>
        public void ToggleFromUi()
        {
            Toggle();
        }

        /// <summary>打开面板并刷新内容。</summary>
        public void Open()
        {
            if (isOpen)
            {
                return;
            }

            if (gameFlow == null)
            {
                gameFlow = GameFlow.Instance;
            }

            // 主菜单 / 准备中 / 结算不开：那时没有可看的角色，开出来还会把时间冻住。
            if (gameFlow != null && !CanOpen(gameFlow.State))
            {
                return;
            }

            EnsureBuilt();
            if (content == null)
            {
                Debug.LogWarning(
                    "[角色面板] 没有可显示的面板内容（content 为空且 autoBuildIfMissing 关着）。"
                    + "请把面板根拖进 content，或打开 autoBuildIfMissing。", this);
                return;
            }

            Refresh();
            content.gameObject.SetActive(true);

            // 整个面板提到最上层：TopCanvas 下还有设置 / 击杀替换等界面，面板要压住它们。
            transform.SetAsLastSibling();
            content.SetAsLastSibling();

            // 打开时收起「角色」按钮：它挂在面板外面，不收起会浮在压暗层上面。
            SetOpenButtonVisible(false);

            isOpen = true;
            ApplyPause();
            SuspendGameplayInput();

            if (logSheet)
            {
                Debug.Log("[角色面板] 打开。", this);
            }
        }

        /// <summary>关闭面板并还原暂停 / 输入。</summary>
        public void Close()
        {
            if (!isOpen)
            {
                return;
            }

            isOpen = false;
            if (content != null)
            {
                content.gameObject.SetActive(false);
            }

            // 还在对局里就把「角色」按钮还回来；离开对局时由 ApplyState 收掉。
            SetOpenButtonVisible(CanOpen(gameFlow != null ? gameFlow.State : MatchState.MainMenu));

            ResumePause();
            ResumeGameplayInput();

            if (logSheet)
            {
                Debug.Log("[角色面板] 关闭。", this);
            }
        }

        /// <summary>
        /// 每帧由 <see cref="GameUiController"/> 调用：面板开着时吃掉 Esc（关面板）。
        /// 返回 true 表示这一帧的 Esc 归面板，调用方不要再拿去开设置。
        /// </summary>
        public bool TickInput()
        {
            if (!isOpen)
            {
                return false;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
                return true;
            }

            return false;
        }

        /// <summary>运行时 / 编辑器生成一套面板（初始隐藏）。父级一般是 TopCanvas。</summary>
        public static CharacterSheetPanel Create(Transform parent, string name = PanelName)
        {
            var host = new GameObject(name, typeof(RectTransform));

            // 先建出来保持未激活：Awake 在激活那一刻才跑，这样能先把 autoBuildIfMissing 打开，
            // 编辑器工具生成的也一定带完整子物体。
            host.SetActive(false);
            host.transform.SetParent(parent, false);

            var panel = host.AddComponent<CharacterSheetPanel>();
            panel.autoBuildIfMissing = true;
            host.SetActive(true);

            if (panel.content != null)
            {
                panel.content.gameObject.SetActive(false);
            }

            return panel;
        }

        // ---------- 状态联动 ----------

        private void HandleStateChanged(MatchState from, MatchState to)
        {
            ApplyState(to);
        }

        private void HandleGameInitialized()
        {
            Close();
            SetOpenButtonVisible(CanOpen(gameFlow != null ? gameFlow.State : MatchState.MainMenu));
        }

        private void ApplyState(MatchState state)
        {
            bool canOpen = CanOpen(state);
            SetOpenButtonVisible(canOpen);

            if (!canOpen && closeWhenLeavingMatch)
            {
                Close();
            }
        }

        /// <summary>
        /// 只有真正在对局里（收集 / 淘汰）才给打开：准备中角色还没生成，结算后角色已经不用看了。
        /// </summary>
        private static bool CanOpen(MatchState state)
        {
            return state == MatchState.Collect || state == MatchState.Elimination;
        }

        private void SetOpenButtonVisible(bool visible)
        {
            if (openButton == null)
            {
                return;
            }

            if (openButton.gameObject.activeSelf != visible)
            {
                openButton.gameObject.SetActive(visible);
            }
        }

        // ---------- 数据 ----------

        private CharacterInstance ResolvePlayer()
        {
            if (gameFlow == null)
            {
                gameFlow = GameFlow.Instance;
            }

            return gameFlow != null ? gameFlow.Player : null;
        }

        /// <summary>重算两块文本。打开面板时调用一次即可（打开即暂停，数值不会再变）。</summary>
        public void Refresh()
        {
            CharacterInstance player = ResolvePlayer();

            if (titleText != null)
            {
                titleText.text = "角色面板";
            }

            if (basicStatsText != null)
            {
                basicStatsText.text = BuildStatsText(player);
            }

            if (abilityText != null)
            {
                abilityText.text = BuildAbilityText(player);
            }
        }

        private static string BuildStatsText(CharacterInstance player)
        {
            if (player == null)
            {
                return "尚未开局。\n开始游戏后这里会显示你的角色。";
            }

            DerivedAbilityStats derived = player.Derived;
            var builder = new StringBuilder(220);

            // 人设只按「是否集齐」显示：特质可以混着捡，没凑满一套时装成某个人的名字会误导。
            // 集齐口径与钟声一致（特质 + 三档技能，不含普攻），即 HasCompleteSet。
            AppendStat(builder, "人设", player.HasCompleteSet
                ? PersonaIds.ToChineseName(player.CompletedPersona)
                : "未集齐");
            AppendStat(builder, "生命", Mathf.CeilToInt(player.CurrentHealth) + " / " + Mathf.CeilToInt(player.MaxHealth));
            AppendStat(builder, "攻击", AbilityMath.Number(derived.BasicAttackDamage));
            AppendStat(builder, "攻击间隔", AbilityMath.Number(derived.AttackIntervalSeconds) + " 秒");
            AppendStat(builder, "防御", Mathf.RoundToInt(derived.Defense)
                + "（减伤 " + AbilityMath.Percent(derived.DamageReduction) + "）");
            AppendStat(builder, "移速", AbilityMath.Number(derived.MoveSpeedCellsPerSecond) + " 格/秒");
            AppendStat(builder, "跳跃", AbilityMath.Number(derived.JumpHeightCells) + " 格");

            return builder.ToString();
        }

        private static string BuildAbilityText(CharacterInstance player)
        {
            if (player == null)
            {
                return "尚未开局。";
            }

            AbilityLoadout loadout = player.Loadout;
            if (loadout == null || loadout.IsEmpty)
            {
                return "能力表是空的。";
            }

            var builder = new StringBuilder(1800);

            // 特质与普攻是同一张牌，合成一节：每条特质下面挂着它绑定的那张普攻。
            AppendSlotHeading(builder, AbilitySlot.Trait);
            AppendTraitAndBasicCards(builder, loadout);

            for (int i = 0; i < AbilitySlots.Count; i++)
            {
                AbilitySlot slot = AbilitySlots.All[i];
                if (slot == AbilitySlot.Trait || slot == AbilitySlot.BasicAttack)
                {
                    continue;
                }

                builder.Append('\n');
                AppendSlotHeading(builder, slot);

                AbilityCard card;
                if (loadout.TryGet(slot, out card))
                {
                    AppendCard(builder, card);
                }
                else
                {
                    AppendEmpty(builder);
                }
            }

            return builder.ToString();
        }

        private static void AppendSlotHeading(StringBuilder builder, AbilitySlot slot)
        {
            string label = slot == AbilitySlot.Trait ? "特质 · 普攻（同一张牌）" : slot.ToLongName();
            builder.Append("<b><color=#")
                .Append(ColorUtility.ToHtmlStringRGB(SlotHeadingColor))
                .Append('>')
                .Append(label)
                .Append("</color></b>\n");
        }

        /// <summary>
        /// 特质槽可能囤了多张（夺取别人 / 被补牌），逐张列出来，每张紧跟它捆绑的普攻。
        /// 最新获得的那张是当前生效的（普攻跟它走），标「生效中」。
        /// </summary>
        private static void AppendTraitAndBasicCards(StringBuilder builder, AbilityLoadout loadout)
        {
            IReadOnlyList<AbilityCard> traits = loadout.GetTraitCards();
            if (traits.Count == 0)
            {
                AppendEmpty(builder);

                AbilityCard onlyBasic;
                if (loadout.TryGet(AbilitySlot.BasicAttack, out onlyBasic))
                {
                    AppendBoundBasicAttack(builder, onlyBasic, true);
                }

                return;
            }

            int activeIndex = traits.Count - 1;
            for (int i = 0; i < traits.Count; i++)
            {
                AppendCard(builder, traits[i]);

                AbilityCard basic;
                if (!loadout.TryGet(AbilitySlot.BasicAttack, out basic) || basic.Persona != traits[i].Persona)
                {
                    basic = new AbilityCard(traits[i].Persona, AbilitySlot.BasicAttack);
                }

                AppendBoundBasicAttack(builder, basic, i == activeIndex);
            }
        }

        private static void AppendBoundBasicAttack(StringBuilder builder, AbilityCard basic, bool active)
        {
            AbilityDefinition definition = basic.Definition;
            string name = definition != null && !string.IsNullOrEmpty(definition.AbilityName)
                ? definition.AbilityName
                : basic.ToDisplayName();

            builder.Append("<color=#")
                .Append(ColorUtility.ToHtmlStringRGB(DimColor))
                .Append(">　└ 普攻</color><color=#")
                .Append(ColorUtility.ToHtmlStringRGB(DescColor))
                .Append("> ")
                .Append(PersonaIds.ToChineseName(basic.Persona))
                .Append(" · ")
                .Append(name);

            if (active)
            {
                builder.Append("　<color=#")
                    .Append(ColorUtility.ToHtmlStringRGB(SlotHeadingColor))
                    .Append(">生效中</color>");
            }

            builder.Append("</color>\n");
        }

        private static void AppendCard(StringBuilder builder, AbilityCard card)
        {
            AbilityDefinition definition = card.Definition;
            string name = definition != null && !string.IsNullOrEmpty(definition.AbilityName)
                ? definition.AbilityName
                : card.ToDisplayName();

            builder.Append("<b><color=#")
                .Append(ColorUtility.ToHtmlStringRGB(CharacterInstance.GetPersonaColor(card.Persona, true)))
                .Append('>')
                .Append(PersonaIds.ToChineseName(card.Persona))
                .Append(" · ")
                .Append(name)
                .Append("</color></b>\n");

            string description = definition != null ? definition.Description : null;
            if (string.IsNullOrEmpty(description))
            {
                description = "（这条能力还没有写说明）";
            }

            builder.Append("<color=#")
                .Append(ColorUtility.ToHtmlStringRGB(DescColor))
                .Append('>')
                .Append(Sanitize(description))
                .Append("</color>\n");
        }

        private static void AppendEmpty(StringBuilder builder)
        {
            builder.Append("<color=#")
                .Append(ColorUtility.ToHtmlStringRGB(EmptyColor))
                .Append(">尚未获得</color>\n");
        }

        /// <summary>描述里若混进了 &lt; &gt;，rich text 会当成标签吞掉，转义一下。</summary>
        private static string Sanitize(string text)
        {
            return text.Replace("<", "＜").Replace(">", "＞");
        }

        /// <summary>一行「标签 + 值」，标签按半角宽度补齐，中文标签也能对齐。</summary>
        private static void AppendStat(StringBuilder builder, string label, string value)
        {
            builder.Append(label);
            int pad = 10 - DisplayWidth(label);
            for (int i = 0; i < pad; i++)
            {
                builder.Append(' ');
            }

            builder.Append("<color=#")
                .Append(ColorUtility.ToHtmlStringRGB(StatsValueColor))
                .Append('>')
                .Append(value)
                .Append("</color>");

            builder.Append('\n');
        }

        /// <summary>半角字符算 1、全角/中文算 2，用来做等宽对齐。</summary>
        private static int DisplayWidth(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            int width = 0;
            for (int i = 0; i < text.Length; i++)
            {
                width += text[i] > 0x7F ? 2 : 1;
            }

            return width;
        }

        // ---------- 搭界面 ----------

        /// <summary>把手搭 / 兜底搭的面板及引用凑齐；已在场景里搭好时只做名字解析。</summary>
        private void EnsureBuilt()
        {
            if (built)
            {
                return;
            }

            built = true;

            // 面板根必须是 UI 物体；手滑挂到普通 GameObject 上时给一条明确警告，别在 Stretch 里空引用。
            var selfRect = transform as RectTransform;
            if (selfRect == null)
            {
                Debug.LogWarning(
                    "[角色面板] 必须挂在带 RectTransform 的 UI 物体上（一般放在 TopCanvas 下）。", this);
                return;
            }

            UiBuilder.Stretch(selfRect);

            if (content == null)
            {
                content = FindRect(ContentName);
            }

            if (content == null)
            {
                if (!autoBuildIfMissing)
                {
                    return;
                }

                BuildContent();
                return;
            }

            ResolveChildren();
            ApplyLook();
        }

        /// <summary>子物体按名字补齐引用（手搭时只要名字对得上就不用拖）。</summary>
        private void ResolveReferences()
        {
            if (content == null)
            {
                content = FindRect(ContentName);
            }

            if (content != null)
            {
                ResolveChildren();
                ApplyLook();
            }
            else if (autoBuildIfMissing)
            {
                EnsureBuilt();
            }
        }

        private void ResolveChildren()
        {
            if (content == null)
            {
                return;
            }

            Transform root = content.transform;
            if (titleText == null) titleText = FindText(root, TitleName);
            if (basicStatsText == null) basicStatsText = FindText(root, StatsName);
            if (abilityText == null) abilityText = FindText(root, AbilitiesName);
            if (closeButton == null) closeButton = FindComponent<Button>(root, CloseButtonName);
        }

        private void ApplyLook()
        {
            EnsureFont(titleText);
            EnsureFont(basicStatsText);
            EnsureFont(abilityText);

            if (titleText != null)
            {
                titleText.text = "角色面板";
            }

            if (closeButton != null && closeButton.onClick.GetPersistentEventCount() == 0)
            {
                closeButton.onClick.RemoveListener(Close);
                closeButton.onClick.AddListener(Close);
            }

            if (basicStatsText == null || abilityText == null)
            {
                Debug.LogWarning(
                    "[角色面板] " + ContentName + " 下找不到 BasicStats / Abilities 文本，面板会是空的。"
                    + "手搭时请把两块 Text 命名为 " + StatsName + " 与 " + AbilitiesName + "，或拖进 Inspector。", this);
            }

            if (content != null)
            {
                content.gameObject.SetActive(false);
            }
        }

        private void BuildContent()
        {
            content = UiBuilder.CreateFullScreenPanel(transform, ContentName, Color.clear);
            var contentImage = content.GetComponent<Image>();
            if (contentImage != null)
            {
                // 纯容器：本身不画也不挡点击，压暗交给下面的 Dim。
                contentImage.color = new Color(0f, 0f, 0f, 0f);
                contentImage.raycastTarget = false;
            }

            var dim = UiBuilder.CreateFullScreenPanel(content, DimName, DimColor);
            dim.SetAsFirstSibling();

            // 点空白处（压暗层）也关面板，不用非去按「关闭」。
            var dimButton = dim.gameObject.AddComponent<Button>();
            dimButton.transition = Selectable.Transition.None;
            dimButton.onClick.AddListener(Close);

            RectTransform box = UiBuilder.CreateRect(content, BoxName);
            UiBuilder.Place(box, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(PanelWidth, PanelHeight));

            var boxImage = box.gameObject.AddComponent<Image>();
            boxImage.color = UiBuilder.PanelColor;
            boxImage.raycastTarget = true;

            titleText = UiBuilder.CreateText(box, TitleName, "角色面板", 40, UiBuilder.AccentColor,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0f, 306f), new Vector2(900f, 54f));

            CreateDivider(box, "TitleDivider", new Vector2(0f, 268f), new Vector2(1180f, 2f));

            CreateColumnHeader(box, StatsHeaderName, "基础属性", LeftColumnLeft);

            basicStatsText = CreateColumnText(box, StatsName, LeftColumnLeft, 20, 380f);

            CreateDivider(box, "ColumnDivider", new Vector2(-160f, -30f), new Vector2(2f, 500f));

            CreateColumnHeader(box, AbilitiesHeaderName, "能力（特质＋普攻 / 三档技能）", RightColumnLeft);

            abilityText = CreateAbilityScroller(box, RightColumnLeft, 700f);

            RectTransform hint = UiBuilder.CreateRect(box, HintsName);
            hint.anchorMin = new Vector2(0.5f, 0.5f);
            hint.anchorMax = new Vector2(0.5f, 0.5f);
            hint.pivot = new Vector2(0f, 0.5f);
            hint.anchoredPosition = new Vector2(LeftColumnLeft, -296f);
            hint.sizeDelta = new Vector2(760f, 30f);
            var hintText = hint.gameObject.AddComponent<Text>();
            hintText.text = "按 Tab 开关；Esc 或点「关闭」收起。面板打开期间游戏暂停。";
            hintText.font = UiBuilder.GetFont();
            hintText.fontSize = 18;
            hintText.color = new Color(0.62f, 0.65f, 0.70f, 1f);
            hintText.alignment = TextAnchor.MiddleLeft;
            hintText.horizontalOverflow = HorizontalWrapMode.Overflow;
            hintText.verticalOverflow = VerticalWrapMode.Overflow;
            hintText.raycastTarget = false;

            closeButton = UiBuilder.CreateButton(box, "关闭", new Vector2(0.5f, 0.5f),
                new Vector2(500f, -296f), new Vector2(160f, 56f), null, 26);

            // 绑定与字体统一走 ApplyLook：UiBuilder.CreateButton 内部是用 lambda 包了一层回调，
            // RemoveListener 删不掉，所以这里先不挂，避免「一次点击触发两次关闭 / 两次开关」。
            ApplyLook();
        }

        /// <summary>列标题：左对齐，pivot 固定在左上角，改字号也不会顶到别处。</summary>
        private static void CreateColumnHeader(RectTransform parent, string name, string label, float left)
        {
            RectTransform rect = UiBuilder.CreateRect(parent, name);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(left, ColumnTop);
            rect.sizeDelta = new Vector2(700f, 34f);

            var text = rect.gameObject.AddComponent<Text>();
            text.text = label;
            text.font = UiBuilder.GetFont();
            text.fontSize = 24;
            text.color = UiBuilder.AccentColor;
            text.alignment = TextAnchor.MiddleLeft;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
        }

        /// <summary>左 / 右两列正文：锚在面板中心，pivot 在左上角，宽度固定、高度自动换行。</summary>
        private static Text CreateColumnText(RectTransform parent, string name, float left, int fontSize, float width)
        {
            RectTransform rect = UiBuilder.CreateRect(parent, name);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(left, ColumnTextTop);
            rect.sizeDelta = new Vector2(width, 440f);

            var text = rect.gameObject.AddComponent<Text>();
            text.text = string.Empty;
            text.font = UiBuilder.GetFont();
            text.fontSize = fontSize;
            text.color = StatsValueColor;
            text.alignment = TextAnchor.UpperLeft;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.supportRichText = true;
            text.raycastTarget = false;

            // 内容变多（特质囤了好几张）时自动缩字号，不撑破卡片。
            text.resizeTextForBestFit = true;
            text.resizeTextMaxSize = fontSize;
            text.resizeTextMinSize = Mathf.Max(11, fontSize - 5);

            return text;
        }

        /// <summary>
        /// 右侧能力栏：内容最多是「5 张特质（每张带捆绑普攻）+ 4 条技能」，远超一屏高度。
        /// 这里用 ScrollRect 让它滚起来，而不是靠 Truncate 截断（原来内容一多就被吃掉）。
        /// </summary>
        private static Text CreateAbilityScroller(RectTransform parent, float left, float width)
        {
            RectTransform viewport = UiBuilder.CreateRect(parent, AbilitiesName + "Viewport");
            viewport.anchorMin = new Vector2(0.5f, 0.5f);
            viewport.anchorMax = new Vector2(0.5f, 0.5f);
            viewport.pivot = new Vector2(0f, 1f);
            viewport.anchoredPosition = new Vector2(left, ColumnTextTop);
            viewport.sizeDelta = new Vector2(width, 440f);

            // 透明 Image 只为接收滚轮/拖拽：ScrollRect 需要指针下有 raycast 目标才会响应事件。
            var hitArea = viewport.gameObject.AddComponent<Image>();
            hitArea.color = new Color(0f, 0f, 0f, 0f);
            hitArea.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();

            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;
            scroll.inertia = false;
            scroll.viewport = viewport;

            RectTransform content = UiBuilder.CreateRect(viewport, AbilitiesName + "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, 0f);

            var text = content.gameObject.AddComponent<Text>();
            text.text = string.Empty;
            text.font = UiBuilder.GetFont();
            text.fontSize = 18;
            text.color = StatsValueColor;
            text.alignment = TextAnchor.UpperLeft;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.supportRichText = true;
            text.raycastTarget = false;

            // Text 自身是 ILayoutElement：由 VerticalLayoutGroup 撑高，再用 ContentSizeFitter 量出内容高度。
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(0, 8, 0, 0);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.content = content;
            return text;
        }

        private static void CreateDivider(RectTransform parent, string name, Vector2 position, Vector2 size)
        {
            RectTransform rect = UiBuilder.CreateRect(parent, name);
            UiBuilder.Place(rect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), position, size);

            var image = rect.gameObject.AddComponent<Image>();
            image.color = DividerColor;
            image.raycastTarget = false;
        }

        // ---------- 打开按钮 ----------

        /// <summary>找场景里的「角色」按钮；没有且允许时在顶层画布左下角补一个。</summary>
        private void ResolveOpenButton()
        {
            if (openButton == null)
            {
                openButton = FindOpenButton();
            }

            if (openButton == null && autoCreateOpenButton)
            {
                openButton = CreateOpenButton();
            }

            if (openButton == null)
            {
                if (logSheet)
                {
                    Debug.Log("[角色面板] 没有打开按钮，只能靠快捷键 " + toggleKey + "。", this);
                }

                return;
            }

            // 场景里的按钮若已经在 Inspector 里挂了持久回调（比如手工拖了 ToggleFromUi），就不再自动绑，
            // 否则一次点击会开关两次。
            if (openButton.onClick.GetPersistentEventCount() == 0)
            {
                openButton.onClick.RemoveListener(ToggleFromUi);
                openButton.onClick.AddListener(ToggleFromUi);
            }

            Text label = openButton.GetComponentInChildren<Text>(true);
            EnsureFont(label);
        }

        private static Button FindOpenButton()
        {
            Button[] buttons = FindObjectsByType<Button>(FindObjectsInactive.Include);
            for (int i = 0; i < buttons.Length; i++)
            {
                Button button = buttons[i];
                if (button == null)
                {
                    continue;
                }

                if (MatchesOpenButtonName(button.name))
                {
                    return button;
                }
            }

            return null;
        }

        private static bool MatchesOpenButtonName(string name)
        {
            return string.Equals(name, OpenButtonName, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, OpenButtonAliasName, System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "角色面板", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "角色", System.StringComparison.OrdinalIgnoreCase);
        }

        private Button CreateOpenButton()
        {
            Transform parent = ResolveButtonParent();
            if (parent == null)
            {
                return null;
            }

            Button button = UiBuilder.CreateButton(parent, OpenButtonLabelName,
                Vector2.zero, Vector2.zero, new Vector2(150f, 54f), null, 24);

            button.name = OpenButtonName;
            var rect = (RectTransform)button.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(32f, 32f);

            var image = button.GetComponent<Image>();
            if (image != null)
            {
                image.color = new Color(0.16f, 0.20f, 0.28f, 0.94f);
            }

            button.gameObject.SetActive(false);
            return button;
        }

        /// <summary>按钮挂到顶层画布下（1000 置顶）；没有顶层画布就跟着面板自己走。</summary>
        private Transform ResolveButtonParent()
        {
            Canvas own = GetComponentInParent<Canvas>();
            if (own != null)
            {
                Canvas root = own.rootCanvas;
                if (root != null)
                {
                    return root.transform;
                }

                return own.transform;
            }

            return transform;
        }

        // ---------- 暂停 / 输入 ----------

        private void ApplyPause()
        {
            if (!pauseWhileOpen || pausedByPanel)
            {
                return;
            }

            pausedByPanel = true;
            timeScaleBeforePause = Time.timeScale;
            Time.timeScale = 0f;
        }

        private void ResumePause()
        {
            if (!pausedByPanel)
            {
                return;
            }

            pausedByPanel = false;
            Time.timeScale = timeScaleBeforePause;
        }

        private void SuspendGameplayInput()
        {
            if (inputSuspended)
            {
                return;
            }

            GameInput input = GameInput.Instance;
            if (input == null)
            {
                return;
            }

            input.PushGameplaySuspension();
            inputSuspended = true;
        }

        private void ResumeGameplayInput()
        {
            if (!inputSuspended)
            {
                return;
            }

            inputSuspended = false;
            GameInput input = GameInput.Instance;
            if (input != null)
            {
                input.PopGameplaySuspension();
            }
        }

        // ---------- 小工具 ----------

        private static void EnsureFont(Text text)
        {
            if (text != null && text.font == null)
            {
                text.font = UiBuilder.GetFont();
            }
        }

        private Text FindText(Transform root, string name)
        {
            Transform found = FindTransform(root, name);
            return found != null ? found.GetComponent<Text>() : null;
        }

        private RectTransform FindRect(string name)
        {
            Transform found = FindTransform(transform, name);
            return found as RectTransform;
        }

        private static T FindComponent<T>(Transform root, string name) where T : Component
        {
            Transform found = FindTransform(root, name);
            return found != null ? found.GetComponent<T>() : null;
        }

        private static Transform FindTransform(Transform root, string name)
        {
            if (root == null)
            {
                return null;
            }

            if (string.Equals(root.name, name, System.StringComparison.OrdinalIgnoreCase))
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
    }
}
