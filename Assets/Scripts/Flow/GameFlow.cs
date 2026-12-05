using System;
using System.Collections.Generic;
using Ring.Abilities;
using Ring.Audio;
using Ring.Bells;
using Ring.Characters;
using Ring.Combat;
using Ring.Maps;
using Ring.UI;
using UnityEngine;

namespace Ring.Flow
{
    /// <summary>
    /// 把纯流程状态机 <see cref="MatchFlow"/> 接到 Unity 上：生成角色、订阅钟声、判胜负、切面板。
    ///
    /// 分工（沿用原有分层，规则核心不放进壳里）：
    /// - 状态能不能流转、什么时候算赢，在纯 C# 的 MatchFlow；
    /// - 「六区域抽三场 / 三场 1v1 配对 / 位置钟声重匹配 / B8 死亡重分配」的纯计算在
    ///   <see cref="ArenaPlanGenerator"/>（Ring.Maps，零 UnityEngine，可离线回归）；
    /// - 本类只做副作用：生成、落位、订阅钟声、把结果转成事件；
    /// - UI 层只认 MatchState / BattleMapId / ArenaPlan 这些事件与只读数据，不反向改规则。
    ///
    /// 本轮完善的流程口径（对应文档 B3/B4/B8/B9/B14 与需求）：
    /// 1) 六个区域 = BattleMapId.Map01..Map06（= MapKit Z1..Z6）；每轮抽 3 个作为 3 场 1v1 场地；
    /// 2) 开局随机分配特质、技能（BellRuntime.DealInitialCards）与「位置 / 区域 + 对手」（ArenaPlan）；
    /// 3) 出现死亡**一定**触发位置钟声（收集与淘汰制都不例外），并重置 30 秒定时计数；
    /// 4) 无人集齐人设时（收集阶段），被杀方满血复活 + 重新分配到六区域之一 + 重新匹配，仍是 3 场 1v1；
    /// 5) 有人集齐 → 淘汰制，死亡即淘汰（卡牌进组件池），规则与之前多数一致；
    /// 6) 胜利 = 集齐完整特质与技能（合成完整人设）**且** 只剩最后一人（B14）；
    /// 7) 游戏结束点击返回、或再来一局，都会走 <see cref="InitializeGame"/> 做一次幂等清场。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/游戏流程 GameFlow")]
    public sealed class GameFlow : MonoBehaviour
    {
        private static GameFlow instance;
        private static readonly BattleMapId[] NoMaps = new BattleMapId[0];

        [SerializeField]
        [Tooltip("角色生成器；留空时自动在场景里找。")]
        private MatchSpawner spawner;

        [SerializeField]
        [Tooltip("钟声系统；留空时自动用场景里的 BellSystem。")]
        private BellSystem bellSystem;

        [Header("数值层（M1：改表不改码）")]
        [SerializeField]
        [Tooltip("技能数值总表。拖入 Assets/Data/Abilities/AbilityTuning.asset 后，25 条技能数值、effectRefs 与 Q1 减伤决策改表即生效；留空则回退代码种子。")]
        private AbilityTuningAsset abilityTuning;

        [Header("胜利条件（B14）")]
        [SerializeField]
        [Tooltip("B14：胜利需同时满足「集齐完整特质与技能、合成完整人设」与「只剩最后一人」。默认开启；关闭则只剩自己即胜。")]
        private bool requireCompleteSetForVictory = true;

        [Header("三场 1v1 与六区域")]
        [SerializeField]
        [Tooltip("并行 1v1 场次数；文档为 3 场（5 人时其中一场轮空）。")]
        [Min(1)]
        private int battleCount = ArenaPlanGenerator.DefaultBattleCount;

        [SerializeField]
        [Tooltip("是否从六区域随机抽场地；关掉则把 fixedMap 作为第一场地，其余按编号补足，方便调试单张地图。")]
        private bool randomizeMap = true;

        [SerializeField]
        [Tooltip("randomizeMap 关闭时使用的第一场地：Map01=Z1 雨夜竹林 … Map06=Z6 洞穴。")]
        private BattleMapId fixedMap = BattleMapId.Map01;

        [SerializeField]
        [Tooltip("是否把流程切换打印到 Console。")]
        private bool logFlow = true;

        [SerializeField]
        [Tooltip("是否把三场 1v1 的场地与配对打印到 Console。")]
        private bool logArenas = true;

        [Header("击杀 / 淘汰奖励（B6 / B11）")]
        [SerializeField]
        [Tooltip("击杀奖励决策点；留空时自动在场景里找，找不到就在本物体上补一个（它不是 UI，只是决策与排队）。")]
        private KillRewardGate killRewardGate;

        [SerializeField]
        [Tooltip("是否启用「击杀二选一（夺取/追踪）」与「淘汰取池牌或回血 20%」。关掉则击杀不再产生奖励。")]
        private bool enableKillRewards = true;

        // ---------- 运行时（不序列化） ----------
        private System.Random randomSource;
        private readonly List<BattleMapId> initialMaps = new List<BattleMapId>();
        private BattleMapId displayedMap = BattleMapId.Map01;
        private CharacterInstance pendingDeathVictim;

        /// <summary>12-05：击杀后先选奖励、再敲死亡钟；奖励落地前先把这次死亡暂存在这里。</summary>
        private PendingKillDeath pendingKillDeath;

        /// <summary>一次尚未敲钟的死亡：奖励面板关闭/结算后由 HandleRewardResolved 统一敲钟。</summary>
        private sealed class PendingKillDeath
        {
            public PendingKillDeath(int victimId, int killerId, bool normalPhase, CharacterInstance victim)
            {
                VictimId = victimId;
                KillerId = killerId;
                NormalPhase = normalPhase;
                Victim = victim;
            }

            public int VictimId { get; }

            public int KillerId { get; }

            public bool NormalPhase { get; }

            public CharacterInstance Victim { get; }
        }

        /// <summary>最近一次致死伤害的攻击者：victimId → killerId（B6/B11 的奖励要发给谁）。</summary>
        private readonly Dictionary<int, int> lastKillerByVictim = new Dictionary<int, int>();

        /// <summary>场景里的流程控制器。</summary>
        public static GameFlow Instance
        {
            get { return instance; }
        }

        /// <summary>纯流程状态机（离线测试用的同一个类）。</summary>
        public MatchFlow Flow { get; private set; }

        public MatchState State
        {
            get { return Flow != null ? Flow.State : MatchState.MainMenu; }
        }

        public int PlayerId
        {
            get { return Flow != null ? Flow.PlayerId : -1; }
        }

        public CharacterInstance Player
        {
            get { return spawner != null ? spawner.Player : null; }
        }

        public MatchSpawner Spawner
        {
            get { return spawner; }
        }

        public BellSystem Bells
        {
            get { return bellSystem; }
        }

        /// <summary>击杀 / 淘汰奖励的决策点；面板绑它的 ChooseA / ChooseB 与 OfferOpened 事件。</summary>
        public KillRewardGate KillReward
        {
            get { return killRewardGate; }
        }

        /// <summary>状态变化：(from, to)。UI 只订阅这一个事件即可。</summary>
        public event Action<MatchState, MatchState> StateChanged;

        /// <summary>本局结束（胜利 / 失败）。</summary>
        public event Action<MatchState> MatchFinished;

        /// <summary>
        /// 本轮三场 1v1 的场地与对手安排；主菜单 / 未开局时为 null。
        /// 这是「角色 ↔ 区域 ↔ 对手」的唯一权威映射，只在开局、位置钟声、B8 重分配时重建。
        /// </summary>
        public ArenaPlan CurrentPlan { get; private set; }

        /// <summary>本轮抽中的区域（开局 3 个）；未开局为空表。</summary>
        public IReadOnlyList<BattleMapId> ActiveMaps
        {
            get { return CurrentPlan != null ? CurrentPlan.ActiveMaps : NoMaps; }
        }

        /// <summary>
        /// 玩家当前所在的区域，也就是 <see cref="BattleMapPresenter"/> 该展示的那一张地图。
        /// 未开局 / 玩家不在场时返回上一轮记录的展示区域，保证 UI 读到的永远合法。
        /// </summary>
        public BattleMapId CurrentMap
        {
            get
            {
                if (CurrentPlan != null && Flow != null && Flow.PlayerId >= 0
                    && CurrentPlan.Contains(Flow.PlayerId))
                {
                    return CurrentPlan.MapOf(Flow.PlayerId);
                }

                return displayedMap;
            }
        }

        /// <summary>本局地图在 MapKit 资源包里的静态身份；非法编号返回 null。</summary>
        public BattleMapInfo CurrentMapInfo
        {
            get { return BattleMaps.Info(CurrentMap); }
        }

        /// <summary>开局选定本局区域后、或位置钟声把玩家换到新区域时触发。UI 订阅它来切换地图场景。</summary>
        public event Action<BattleMapId> MapChanged;

        /// <summary>三场 1v1 的场地 / 对手发生变化时触发。HUD 订阅它立刻刷新「当前对手」。</summary>
        public event Action<ArenaPlan> ArenasChanged;

        /// <summary>
        /// <see cref="InitializeGame"/> 完成、上一局运行时状态已清干净时触发。
        /// 相机跟随、HUD 之类需要在重开时重新绑目标的组件订阅它。
        /// </summary>
        public event Action GameInitialized;

        private System.Random RandomSource
        {
            get
            {
                if (randomSource == null)
                {
                    randomSource = new System.Random(UnityEngine.Random.Range(0, int.MaxValue));
                }

                return randomSource;
            }
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Debug.LogWarning("[流程] 场景里已存在 GameFlow，销毁重复实例：" + name, this);
                Destroy(this);
                return;
            }

            instance = this;

            // 数值层必须在任何角色生成之前注入：这是「改表不改码」的唯一接线点。
            // 拖了资产就读资产，没拖就走代码种子（行为与改造前一致）。
            ApplyNumericLayer();

            Flow = new MatchFlow { RequireCompleteSetForVictory = requireCompleteSetForVictory };
            Flow.StateChanged += HandleFlowStateChanged;
            Flow.MatchFinished += HandleMatchFinished;
            Flow.TransitionRejected += HandleTransitionRejected;

            // 致死伤害的元数据不在 CharacterInstance.Died 里，从事件总线拿攻击者 id：
            // 击杀奖励（B6）与淘汰奖励（B11）都必须知道「谁杀的」。
            CombatEvents.OnDied -= HandleCombatDeath;
            CombatEvents.OnDied += HandleCombatDeath;
        }

        private void Start()
        {
            ResolveDependencies();
            SubscribeBells();
            SubscribeRewards();
            // 首次进场景也执行一次清场，避免编辑器里残留的运行时状态影响第一局。
            InitializeGame();
        }

        private void OnDestroy()
        {
            if (Flow != null)
            {
                Flow.StateChanged -= HandleFlowStateChanged;
                Flow.MatchFinished -= HandleMatchFinished;
                Flow.TransitionRejected -= HandleTransitionRejected;
            }

            CombatEvents.OnDied -= HandleCombatDeath;
            UnsubscribeBells();
            UnsubscribeRewards();

            if (spawner != null)
            {
                spawner.DespawnAll();
            }

            if (instance == this)
            {
                instance = null;
            }
        }

        // ---------- 对外入口（按钮 / 代码调这几个） ----------

        /// <summary>
        /// 显式初始化：把上一局的**全部运行时状态**清干净，使「返回主菜单」「再来一局」
        /// 「重开后重新 initializeGame」都从同一份干净状态出发。
        ///
        /// 幂等、无参，可直接绑到 UI 按钮的 OnClick；不会改动 MatchFlow 的状态，
        /// 状态流转仍由 <see cref="ReturnToMenu"/> / <see cref="StartMatch"/> 负责。
        /// </summary>
        public void InitializeGame()
        {
            ResolveDependencies();

            if (spawner != null)
            {
                for (int i = 0; i < spawner.Instances.Count; i++)
                {
                    CharacterInstance character = spawner.Instances[i];
                    if (character != null)
                    {
                        character.Died -= HandleCharacterDied;
                    }
                }

                spawner.DespawnAll();
            }

            if (bellSystem != null && bellSystem.Runtime != null)
            {
                BellRuntime runtime = bellSystem.Runtime;
                runtime.Registry.Clear();
                runtime.Tracking.Clear();
                runtime.Pool.Clear();
                runtime.ResetRound();
                runtime.ResetTimer();
                runtime.TimerEnabled = true;
                runtime.PlayerId = -1;
            }

            CurrentPlan = null;
            initialMaps.Clear();
            pendingDeathVictim = null;
            pendingKillDeath = null;
            lastKillerByVictim.Clear();
            randomSource = null;
            displayedMap = BattleMaps.ClampToValid(fixedMap);

            // 上一局没结算完的「二选一」直接丢弃：它们指向的角色已经不存在了。
            if (killRewardGate != null)
            {
                killRewardGate.CancelAll();
            }

            // 设置面板可能把 timeScale 留在 0；重开必须恢复正常时间流速。
            Time.timeScale = 1f;

            // 状态机自身的本局数据（玩家 id / 人数 / 拒绝原因）也一并清掉。
            if (Flow != null)
            {
                Flow.InitializeGame();
            }

            if (GameInitialized != null)
            {
                GameInitialized();
            }

            if (logFlow)
            {
                Debug.Log("[流程] InitializeGame：运行时状态已清空（角色 / 名册 / 追踪 / 组件池 / 钟声计时 / 场地配对）。", this);
            }
        }

        /// <summary>点击「开始游戏」：初始化 → 抽三区域 → 生成五人 → 三场 1v1 → 进入收集人设阶段。</summary>
        public bool StartMatch()
        {
            ResolveDependencies();

            // 先判状态再清场：避免在局中误调 StartMatch 时「清了场却没开局」，把状态卡死。
            if (Flow == null || !Flow.State.CanStartMatch())
            {
                return false;
            }

            // 需求：游戏结束后点击返回、重新开始游戏后需要 initializeGame。
            // 放在最前面，保证从主菜单 / 胜利 / 失败 / 甚至局中重开都不会带上残留状态。
            InitializeGame();

            // 先把本轮要用的三个区域定下来，Loading 阶段 UI 读 CurrentMap 就是这一局的值。
            initialMaps.Clear();
            if (randomizeMap)
            {
                initialMaps.AddRange(BattleMaps.PickDistinct(battleCount, RandomSource));
            }
            else
            {
                initialMaps.Add(BattleMaps.ClampToValid(fixedMap));
                for (int i = 0; i < BattleMaps.Count && initialMaps.Count < battleCount; i++)
                {
                    BattleMapId candidate = BattleMaps.All[i];
                    if (!initialMaps.Contains(candidate))
                    {
                        initialMaps.Add(candidate);
                    }
                }
            }

            if (initialMaps.Count > 0)
            {
                displayedMap = initialMaps[0];
            }

            if (!Flow.StartMatch())
            {
                return false;
            }

            if (bellSystem == null || spawner == null)
            {
                Debug.LogError("[流程] 缺少 BellSystem 或 MatchSpawner，无法开局。", this);
                Flow.ReturnToMenu();
                return false;
            }

            int playerId;
            if (!spawner.SpawnMatch(out playerId))
            {
                Flow.ReturnToMenu();
                return false;
            }

            for (int i = 0; i < spawner.Instances.Count; i++)
            {
                CharacterInstance character = spawner.Instances[i];
                if (character != null)
                {
                    character.Died += HandleCharacterDied;
                }
            }

            // 钟声现在按「先两两分组 → 再抽交换内容 → 最后交换」执行：
            // 把玩家 id 传给钟声，配对时避免玩家被洗到轮空位。
            if (bellSystem.Runtime != null)
            {
                bellSystem.Runtime.PlayerId = playerId;
            }

            // 开局随机分配「位置 / 区域 + 对手」，仍是 3 场 1v1。
            BattleMapId beforeMap = CurrentMap;
            RebuildArenas(null, -1, initialMaps);

            Flow.NotifyParticipantsSpawned(playerId, spawner.SpawnedCount);

            // 展示器在 Loading→Collect 时按 CurrentMap 幂等 Show；这里再补发一次，
            // 保证玩家区域与开局抽中的第一场地不一致时也能切对图。
            if (MapChanged != null && CurrentMap != beforeMap)
            {
                MapChanged(CurrentMap);
            }

            return true;
        }

        /// <summary>点击「返回主菜单」：先统一清场，再回主菜单。</summary>
        public bool ReturnToMenu()
        {
            ResolveDependencies();
            InitializeGame();
            return Flow.ReturnToMenu();
        }

        /// <summary>
        /// 「开始游戏」按钮专用：Unity 的 OnClick 下拉只列出返回 void 的无参方法，
        /// bool 版 <see cref="StartMatch"/> 不会出现在列表里；此包装转成 void，并把结果打进日志。
        /// </summary>
        public void StartMatchFromUi()
        {
            if (StartMatch())
            {
                return;
            }

            string reason = Flow != null && !string.IsNullOrEmpty(Flow.LastRejection)
                ? Flow.LastRejection
                : "当前状态不允许开局";
            Debug.Log($"[流程] StartMatch 被拒绝：{reason}", this);
        }

        /// <summary>
        /// 「返回主菜单」按钮专用：理由同 <see cref="StartMatchFromUi"/>，包装 bool 版 <see cref="ReturnToMenu"/>。
        /// </summary>
        public void ReturnToMenuFromUi()
        {
            if (ReturnToMenu())
            {
                return;
            }

            string reason = Flow != null && !string.IsNullOrEmpty(Flow.LastRejection)
                ? Flow.LastRejection
                : "当前状态不允许返回主菜单";
            Debug.Log($"[流程] ReturnToMenu 被拒绝：{reason}", this);
        }

        /// <summary>把 B14 开关同步进状态机（Inspector 改动后调用）。</summary>
        public void ApplySettings()
        {
            if (Flow != null)
            {
                Flow.RequireCompleteSetForVictory = requireCompleteSetForVictory;
            }
        }

        /// <summary>
        /// 重新注入数值资产。Editor 里改完 .asset 后不重启 PlayMode 也可调用刷新；
        /// 未指定资产时回退代码种子 + 文档默认 Q1 决策，保证行为确定。
        /// </summary>
        public void ApplyNumericLayer()
        {
            if (abilityTuning != null)
            {
                abilityTuning.Apply();
            }
            else
            {
                AbilityTuningAsset.ApplyFromResourcesOrDefault();
            }
        }

        /// <summary>当前生效的技能数值资产（未拖入时为 null，此时走代码种子）。</summary>
        public AbilityTuningAsset AbilityTuning => abilityTuning;

        // ---------- 角色死亡 ----------

        private void HandleCharacterDied(CharacterInstance character)
        {
            if (character == null)
            {
                return;
            }

            MatchState state = Flow.State;
            if (state != MatchState.Collect && state != MatchState.Elimination)
            {
                return;
            }

            int killerId = TakeKillerOf(character.Id);
            bool isPlayer = character.Id == PlayerId;
            // 收集人设 = 尚无人集齐完整人设 = 普通阶段（B8 复活重分配）。
            bool normalPhase = state == MatchState.Collect;

            // 修订规则：奖励面板要展示「被击败者的五个能力槽」，必须在 NotifyDeath 收牌 / 清空
            // Loadout 之前抓快照。收集阶段和淘汰制都要快照：淘汰制的牌会立刻进组件池。
            List<KillRewardCard> rewardCards = killerId >= 0
                ? BuildKillRewardCards(character, killerId)
                : null;

            // 淘汰制玩家阵亡：没有可选项，直接敲死亡钟并判负。
            if (!normalPhase && isPlayer)
            {
                RingDeathBell(new PendingKillDeath(character.Id, killerId, false, character), -1);
                Flow.NotifyPlayerDefeated("玩家在淘汰赛阵亡");
                return;
            }

            // 12-05：这一杀若直接结束对局（淘汰制只剩 2 人），不弹奖励，
            // 立刻敲钟让 HandleBellRung / EvaluateOutcome 判胜负，避免本局结束后还在选牌。
            bool lastEliminationKill = !normalPhase
                && bellSystem != null && bellSystem.Runtime != null
                && bellSystem.Runtime.Registry.InPlayCount <= 2;

            // 12-05 需求：击杀后先选奖励，再敲死亡钟换场地。
            // 面板打开期间时停；HandleRewardResolved 在选项落地后统一敲这一次钟。
            if (!lastEliminationKill && CanOfferKillReward(killerId, character))
            {
                pendingKillDeath = new PendingKillDeath(character.Id, killerId, normalPhase, character);
                OfferKillReward(killerId, character, rewardCards);
                if (pendingKillDeath != null)
                {
                    // 面板没有真正开起来（或人机同步结算却没有回调）：兜底立刻敲钟。
                    PendingKillDeath pending = pendingKillDeath;
                    pendingKillDeath = null;
                    RingDeathBell(pending, -1);
                }

                return;
            }

            if (!normalPhase && logFlow)
            {
                Debug.Log("[流程] " + character.DisplayName + " 在淘汰赛阵亡，已离场。", this);
            }

            RingDeathBell(new PendingKillDeath(character.Id, killerId, normalPhase, character), -1);
        }

        /// <summary>
        /// 12-05：死亡钟声的唯一入口。普通阶段的被击杀者会在 HandleBellRung 里复活并重新分配区域；
        /// trackTargetId >= 0 时把追踪并进这次钟声，让追踪者与被追踪者被配到同一场地。
        /// </summary>
        private void RingDeathBell(PendingKillDeath pending, int trackTargetId)
        {
            if (pending == null || bellSystem == null)
            {
                return;
            }

            pendingDeathVictim = pending.NormalPhase ? pending.Victim : null;
            int trackerId = trackTargetId >= 0 ? pending.KillerId : -1;
            if (logFlow)
            {
                Debug.Log("[流程] 敲死亡钟：victim=" + pending.VictimId + " killer=" + pending.KillerId
                    + (trackTargetId >= 0 ? " 追踪=" + trackTargetId : string.Empty), this);
            }

            bellSystem.NotifyDeath(pending.VictimId, trackerId, trackTargetId);
        }

        /// <summary>能否给这名击杀者发奖励（人机/玩家、淘汰制最后一杀、已离场等情况都不发）。</summary>
        private bool CanOfferKillReward(int killerId, CharacterInstance victim)
        {
            if (!enableKillRewards || killRewardGate == null || bellSystem == null || bellSystem.Runtime == null)
            {
                return false;
            }

            // 复制体不是参与者，也没有牌可夺；玩家阵亡时击杀者是 AI，不需要问玩家。
            if (victim == null || killerId < 0 || killerId == victim.Id || BellClone.IsCloneId(killerId))
            {
                return false;
            }

            if (Flow.State != MatchState.Collect && Flow.State != MatchState.Elimination)
            {
                return false;
            }

            IBellParticipant killer = bellSystem.GetParticipant(killerId);
            return killer != null && killer.IsInPlay;
        }

        // ---------- B6 / B11 / 击杀替换奖励 ----------

        /// <summary>
        /// 修订规则：击杀后展示被击败者的五个能力槽，选一张替换自己的对应槽位；
        /// 不替换则恢复至满生命。面板打开期间时停（由 <see cref="KillRewardPanel"/> 负责）。
        /// 只有玩家会开面板；人机由 <see cref="KillRewardGate"/> 随机选一张。
        /// </summary>
        private void OfferKillReward(int killerId, CharacterInstance victim, List<KillRewardCard> rewardCards)
        {
            if (!CanOfferKillReward(killerId, victim))
            {
                return;
            }

            IBellParticipant killer = bellSystem.GetParticipant(killerId);
            if (killer == null)
            {
                return;
            }

            bool hasSelectable = false;
            if (rewardCards != null)
            {
                for (int i = 0; i < rewardCards.Count; i++)
                {
                    if (rewardCards[i].Selectable)
                    {
                        hasSelectable = true;
                        break;
                    }
                }
            }

            // 12-03 三次修订：即使五槽全部锁定（双方都已集齐）也要弹出面板，
            // 玩家仍可选择“不替换 · 回血”，不再静默自动结算。
            if (!hasSelectable)
            {
                Debug.LogWarning("[击杀奖励] 被击败者五槽均不可替换（可能双方都已集齐），仅保留回血选项。");
            }

            bool elimination = Flow.State == MatchState.Elimination;
            bool forPlayer = killerId == PlayerId;
            var offer = new KillRewardOffer(KillRewardKind.ReplaceOrHeal, killerId, killer.DisplayName,
                victim.Id, victim.DisplayName)
            {
                Title = (elimination ? "淘汰 " : "击败 ") + victim.DisplayName + " · 选择替换",
                Description = elimination
                    ? "时停中：任选一张替换自己对应槽位；牌已在组件池里，被选中的牌从池中移除。不替换则恢复 20% 生命。"
                    : "时停中：任选一张替换自己对应槽位；被夺方会从总池随机补一张。不替换则恢复至满生命。",
                ChoiceA = KillRewardChoice.SwapCard,
                LabelA = "确认替换",
                ChoiceB = KillRewardChoice.TrackTarget,
                LabelB = "追踪：选择目标",
                HealLabel = elimination ? "放弃替换 · 回复 20%" : "放弃替换 · 回复至 100%",
                HealHint = elimination
                    ? "时停中：特质（含普攻）/ 本我 / 自我 / 超我任选一张换到同槽位（特质与普攻是一张牌，换了普攻一起换）；牌已在组件池里。不替换则恢复 20% 生命。"
                    : "时停中：特质（含普攻）/ 本我 / 自我 / 超我任选一张换到同槽位（特质与普攻是一张牌，换了普攻一起换）；被夺方会从总池随机补一张。不替换则恢复至满生命。",
                DefaultChoice = KillRewardChoice.HealInstead
            };

            for (int i = 0; i < rewardCards.Count; i++)
            {
                offer.AddCard(rewardCards[i]);
            }

            // 追踪候选：场上其他人（不含击杀者，且跳过上一次追踪的双方，B7）。
            if (bellSystem != null && bellSystem.Runtime != null)
            {
                IReadOnlyList<IBellParticipant> inPlay = bellSystem.Runtime.Registry.GetInPlay();
                for (int i = 0; i < inPlay.Count; i++)
                {
                    IBellParticipant target = inPlay[i];
                    if (target == null || target.Id == killerId)
                    {
                        continue;
                    }

                    if (target.Id == victim.Id)
                    {
                        // 刚被击败的人马上会复活（普通阶段）或已经淘汰，不适合当追踪目标。
                        continue;
                    }

                    if (bellSystem.Runtime.Tracking.IsTrackingParty(target.Id))
                    {
                        continue;
                    }

                    var targetCards = new List<AbilityCard>(target.Traits.Count + target.Skills.Count);
                    for (int t = 0; t < target.Traits.Count; t++)
                    {
                        targetCards.Add(new AbilityCard(target.Traits[t].Persona, AbilitySlot.Trait));
                    }

                    for (int s = 0; s < target.Skills.Count; s++)
                    {
                        SkillCard skill = target.Skills[s];
                        targetCards.Add(new AbilityCard(skill.Persona, AbilitySlots.FromSkillTier(skill.Tier)));
                    }

                    offer.AddTrackTarget(new KillRewardTrackTarget(target.Id, TrackTargetLabel(target.Id), targetCards));
                }
            }

            if (logFlow)
            {
                Debug.Log("[流程] 击杀替换 " + killer.DisplayName + " 击败 " + victim.DisplayName
                    + "（killer=" + killerId + " player=" + PlayerId + " state=" + Flow.State
                    + " selectable=" + hasSelectable + " forPlayer=" + forPlayer + "）。", this);
            }

            bool opened = killRewardGate.TryOffer(offer, forPlayer);
            if (forPlayer && !opened && logFlow)
            {
                Debug.LogWarning("[流程] 击杀替换面板没有打开：TryOffer 返回 false（检查 KillRewardGate.offerToPlayer 与默认项）。", this);
            }
        }

        /// <summary>追踪页里人机统一叫「敌人N」，不提前暴露人设名。</summary>
        private string TrackTargetLabel(int participantId)
        {
            if (participantId == PlayerId)
            {
                return "玩家";
            }

            if (spawner == null)
            {
                return "敌人";
            }

            int index = 0;
            IReadOnlyList<CharacterInstance> instances = spawner.Instances;
            for (int i = 0; i < instances.Count; i++)
            {
                CharacterInstance character = instances[i];
                if (character == null || character.IsPlayer)
                {
                    continue;
                }

                index++;
                if (character.Id == participantId)
                {
                    return "敌人" + index;
                }
            }

            return "敌人";
        }

        private static bool HasTrait(IBellParticipant participant, PersonaId persona)        {
            if (participant == null)
            {
                return false;
            }

            IReadOnlyList<TraitCard> traits = participant.Traits;
            for (int i = 0; i < traits.Count; i++)
            {
                if (traits[i].Persona == persona)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 在收牌 / 清空 Loadout 之前，把被击败者的能力槽拷成面板行。
        /// 特质与普攻是同一张牌，只出一行；已有同人设特质或特质已满的行置灰。
        /// </summary>
        private List<KillRewardCard> BuildKillRewardCards(CharacterInstance victim, int killerId)
        {
            var rows = new List<KillRewardCard>(AbilitySlots.Count);
            IBellParticipant killer = bellSystem != null ? bellSystem.GetParticipant(killerId) : null;
            bool traitsFull = killer != null && killer.Traits.Count >= AbilityLoadout.MaxTraits;

            for (int i = 0; i < AbilitySlots.Count; i++)
            {
                AbilitySlot slot = AbilitySlots.All[i];

                // 特质与普攻是同一张牌（抢到特质，普攻跟着一起变），面板只出一行「特质·普攻」。
                if (slot == AbilitySlot.BasicAttack)
                {
                    continue;
                }

                AbilityCard card = default;
                bool hasCard = victim != null
                    && victim.Loadout != null
                    && victim.Loadout.TryGet(slot, out card)
                    && card.IsValid;

                // 已经有这个人设的特质（或特质已满）时，这一行选了也只是白选：置灰。
                bool locked = false;
                if (hasCard && slot == AbilitySlot.Trait && killer != null)
                {
                    PersonaId traitPersona = card.Persona;
                    locked = traitsFull || HasTrait(killer, traitPersona);
                }

                rows.Add(new KillRewardCard(slot, hasCard ? card : default, hasCard, locked));
            }

            return rows;
        }

        /// <summary>B11：淘汰对手后，胜者从组件池取 1 张牌；池空或放弃则恢复 20% 生命。</summary>
        private void OfferEliminationReward(int killerId, CharacterInstance victim)
        {
            // 最后一个对手被击杀时 EvaluateOutcome 可能已经判了胜负，本局结束后不再发奖励。
            if (Flow.State != MatchState.Elimination)
            {
                return;
            }

            if (killerId < 0 || killerId == victim.Id || BellClone.IsCloneId(killerId))
            {
                return;
            }

            if (bellSystem == null || bellSystem.Runtime == null)
            {
                return;
            }

            IBellParticipant killer = bellSystem.GetParticipant(killerId);
            if (killer == null || !killer.IsInPlay)
            {
                return;
            }

            if (!enableKillRewards || killRewardGate == null)
            {
                return;
            }

            string card = PreviewPoolCard();
            if (string.IsNullOrEmpty(card))
            {
                // 组件池空：B11 的兜底分支就是回血，不必再问。
                HealKiller(killerId);
                return;
            }

            float heal = HealAmountFor(killerId);
            bool forPlayer = killerId == PlayerId;

            var offer = new KillRewardOffer(KillRewardKind.PoolOrHeal, killerId, killer.DisplayName,
                victim.Id, victim.DisplayName)
            {
                Title = "淘汰 " + victim.DisplayName + " · 奖励二选一",
                Description = "取牌：从组件池拿走一张（对手的技能/特质都已在池里）；放弃：恢复生命。",
                ChoiceA = KillRewardChoice.TakeFromPool,
                LabelA = "从组件池取走：" + card,
                ChoiceB = KillRewardChoice.HealInstead,
                LabelB = "放弃取牌，回复 " + Mathf.RoundToInt(heal) + " 生命",
                DefaultChoice = KillRewardChoice.TakeFromPool
            };

            if (logFlow)
            {
                Debug.Log("[流程] B11 " + killer.DisplayName + " 淘汰 " + victim.DisplayName
                    + "，可取 " + card + " 或回血 " + Mathf.RoundToInt(heal) + "。", this);
            }

            killRewardGate.TryOffer(offer, forPlayer);
        }

        /// <summary>面板选择落地：所有效果都在这里统一施加，决策点本身不碰规则。</summary>
        private void HandleRewardResolved(KillRewardOffer offer, KillRewardChoice choice)
        {
            if (offer == null || bellSystem == null || bellSystem.Runtime == null)
            {
                return;
            }

            // 面板可能开在本局结束之前、点在本局结束之后：已经结算完的局不再改数值。
            if (!Flow.State.IsRunning() || Flow.State == MatchState.Loading)
            {
                return;
            }

            // 12-05：先选后换场地。面板已经关闭（OfferClosed），选项落地，此刻才敲死亡钟；
            // 淘汰制的牌在死亡钟里才进组件池，所以钟要先于「替换 / 取池」结算。
            int trackTargetId = choice == KillRewardChoice.TrackTarget ? offer.TrackTargetId : -1;
            bool deferredDeathBell = false;
            PendingKillDeath pending = pendingKillDeath;
            if (pending != null && pending.VictimId == offer.VictimId && pending.KillerId == offer.KillerId)
            {
                pendingKillDeath = null;
                deferredDeathBell = true;
                RingDeathBell(pending, trackTargetId);
            }

            switch (choice)
            {
                case KillRewardChoice.StealCard:
                    if (bellSystem.TryStealOneCard(offer.KillerId, offer.VictimId))
                    {
                        if (spawner != null)
                        {
                            spawner.RefreshLoadouts();
                        }

                        // 夺取可能让胜者当场集齐完整人设 → 立刻转入淘汰制（B9）。
                        bellSystem.Runtime.UpdatePhaseFromCompleteSets();

                        if (logFlow)
                        {
                            Debug.Log("[流程] B6 " + offer.KillerName + " 夺取了 " + offer.VictimName + " 的一张牌。", this);
                        }
                    }
                    else if (logFlow)
                    {
                        Debug.Log("[流程] B6 投降：对手已经无牌可夺。", this);
                    }

                    break;

                case KillRewardChoice.TrackTarget:
                    // 12-05：追踪已经并进这次死亡钟声（见上面的 deferredDeathBell），
                    // 钟声响起时追踪双方就会被配到同一场地，不再额外多敲一次钟。
                    if (!deferredDeathBell)
                    {
                        bellSystem.NotifyTracking(offer.KillerId, offer.TrackTargetId);
                    }
                    else if (trackTargetId < 0)
                    {
                        Debug.LogWarning("[流程] 追踪目标无效，本次追踪未登记。");
                    }

                    if (logFlow)
                    {
                        Debug.Log("[流程] B6 " + offer.KillerName + " 追踪了参与者 " + offer.TrackTargetId + "。", this);
                    }

                    break;

                case KillRewardChoice.TakeFromPool:
                    if (bellSystem.TryTakeCardFromPool(offer.KillerId))
                    {
                        if (spawner != null)
                        {
                            spawner.RefreshLoadouts();
                        }

                        bellSystem.Runtime.UpdatePhaseFromCompleteSets();

                        if (logFlow)
                        {
                            Debug.Log("[流程] B11 " + offer.KillerName + " 从组件池取走一张牌。", this);
                        }
                    }
                    else
                    {
                        HealKiller(offer.KillerId);
                    }

                    break;

                case KillRewardChoice.SwapCard:
                    if (TryApplyReplacement(offer))
                    {
                        if (spawner != null)
                        {
                            spawner.RefreshLoadouts();
                        }

                        // 替换可能让胜者当场集齐完整人设 → 立刻转入淘汰制（B9）。
                        bellSystem.Runtime.UpdatePhaseFromCompleteSets();

                        if (logFlow)
                        {
                            Debug.Log("[流程] 替换 " + offer.KillerName + " 拿走了 " + offer.VictimName
                                + " 的一张牌（" + offer.Cards[offer.SelectedCardIndex].Describe() + "）。", this);
                        }
                    }
                    else
                    {
                        if (logFlow)
                        {
                            Debug.Log("[流程] 替换失败：目标槽位已不可用，改为回血（玩家满生命 / 人机 10%）。", this);
                        }

                        HealKillerReward(offer.KillerId);
                    }

                    break;

                case KillRewardChoice.HealInstead:
                    if (offer.Kind == KillRewardKind.ReplaceOrHeal)
                    {
                        HealKillerReward(offer.KillerId);
                    }
                    else
                    {
                        HealKiller(offer.KillerId);
                    }

                    break;
            }

            EvaluateOutcome();
        }

        /// <summary>
        /// 修订规则的替换落地：从被击败者身上移除选中的牌，放到胜者的同一槽位；
        /// 技能会顶掉胜者该档位的旧技能（真正的“替换”），特质受 5 张上限限制。
        /// 任何一步失败都回滚并返回 false（调用方改走回满生命兜底）。
        /// </summary>
        private bool TryApplyReplacement(KillRewardOffer offer)
        {
            if (offer == null || bellSystem == null)
            {
                return false;
            }

            int index = offer.SelectedCardIndex;
            if (index < 0 || index >= offer.Cards.Count)
            {
                return false;
            }

            KillRewardCard row = offer.Cards[index];
            if (!row.Selectable)
            {
                if (logFlow)
                {
                    Debug.LogWarning("[击杀替换] 结算失败：第 " + index + " 行不可选（hasCard=" + row.HasCard
                        + " valid=" + row.Card.IsValid + "）。");
                }

                return false;
            }

            AbilityCard card = row.Card;
            bool elimination = Flow.State == MatchState.Elimination;

            // 特质与普攻是同一张牌：面板只出「特质」行，普攻由 RefreshLoadout 跟着特质一起换。
            // 这里保留一个兜底，避免旧存档 / 其它入口塞进来一张孤立的普攻行。
            if (card.Slot == AbilitySlot.BasicAttack)
            {
                if (logFlow)
                {
                    Debug.LogWarning("[击杀替换] 普攻不再单独替换（已与特质捆绑），请改选特质行。");
                }

                return false;
            }

            IBellParticipant killer = bellSystem.GetParticipant(offer.KillerId);
            if (killer == null || !killer.IsInPlay)
            {
                if (logFlow)
                {
                    Debug.LogWarning("[击杀替换] 结算失败：找不到胜者或胜者已不在场（killer=" + offer.KillerId + "）。");
                }

                return false;
            }

            IBellParticipant victim = bellSystem.GetParticipant(offer.VictimId);
            bool hasVictim = victim != null && victim != killer;

            // 12-03 六次修订：淘汰制下被击败者可能已经移出场地并从名册注销（或对象被销毁），
            // 此时牌早已进组件池，仍然允许结算；收集阶段必须找到被击败者才能把牌从对方身上移走。
            if (!elimination && !hasVictim)
            {
                if (logFlow)
                {
                    Debug.LogWarning("[击杀替换] 结算失败：收集阶段找不到被击败者（victim=" + offer.VictimId + "）。");
                }

                return false;
            }

            if (card.Slot == AbilitySlot.Trait)
            {
                if (killer.Traits.Count >= AbilityLoadout.MaxTraits)
                {
                    return false;
                }

                var trait = new TraitCard(card.Persona);

                // 淘汰制的牌已经进了组件池，从池里取对应那张；收集阶段从被击败者身上取。
                if (elimination)
                {
                    if (!bellSystem.Runtime.Pool.TryTakeTrait(trait, out _))
                    {
                        return false;
                    }

                    if (killer.AddTrait(trait))
                    {
                        return true;
                    }

                    bellSystem.Runtime.Pool.AddTrait(trait);
                    return false;
                }

                if (!victim.RemoveTrait(trait))
                {
                    return false;
                }

                if (killer.AddTrait(trait))
                {
                    GrantVictimReplacement(victim, AbilitySlot.Trait, card.Persona);
                    return true;
                }

                victim.AddTrait(trait);
                return false;
            }

            if (!card.Slot.IsSkill())
            {
                return false;
            }

            SkillTier tier = card.Slot.ToSkillTier();
            var skill = new SkillCard(card.Persona, tier);

            SkillCard displaced = default;
            bool hasDisplaced = false;
            for (int i = 0; i < killer.Skills.Count; i++)
            {
                if (killer.Skills[i].Tier == tier)
                {
                    displaced = killer.Skills[i];
                    hasDisplaced = true;
                    break;
                }
            }

            if (elimination)
            {
                if (!bellSystem.Runtime.Pool.TryTakeSkill(skill, out _))
                {
                    return false;
                }
            }
            else if (!victim.RemoveSkill(skill))
            {
                return false;
            }

            if (hasDisplaced && !killer.RemoveSkill(displaced))
            {
                ReturnSkillToSender(victim, elimination, skill);
                return false;
            }

            if (killer.AddSkill(skill))
            {
                if (!elimination)
                {
                    GrantVictimReplacement(victim, card.Slot, card.Persona);
                }

                return true;
            }

            // 回滚：先把旧技能还给胜者，再把牌还给被击败者 / 组件池。
            if (hasDisplaced)
            {
                killer.AddSkill(displaced);
            }

            ReturnSkillToSender(victim, elimination, skill);
            return false;
        }

        /// <summary>替换失败时把技能卡放回来源（组件池或原持有者）。</summary>
        private void ReturnSkillToSender(IBellParticipant victim, bool elimination, SkillCard skill)
        {
            if (elimination)
            {
                if (bellSystem != null && bellSystem.Runtime != null)
                {
                    bellSystem.Runtime.Pool.AddSkill(skill);
                }

                return;
            }

            victim.AddSkill(skill);
        }

        /// <summary>
        /// 牌被夺走后，被夺方从总池随机补一张同槽位、不同人设的牌（特质 / 技能 / 普攻）。
        /// 这样击杀替换是真正的「交换」，被击败者不会越打越空。
        /// </summary>
        private void GrantVictimReplacement(IBellParticipant victim, AbilitySlot slot, PersonaId takenPersona)
        {
            if (victim == null)
            {
                return;
            }

            int start = RandomSource.Next(PersonaIds.Count);
            for (int i = 0; i < PersonaIds.Count; i++)
            {
                PersonaId persona = PersonaIds.All[(start + i) % PersonaIds.Count];
                if (persona == takenPersona)
                {
                    continue;
                }

                if (slot == AbilitySlot.Trait)
                {
                    if (victim.AddTrait(new TraitCard(persona)))
                    {
                        return;
                    }
                }
                else if (slot.IsSkill())
                {
                    if (victim.AddSkill(new SkillCard(persona, slot.ToSkillTier())))
                    {
                        return;
                    }
                }
            }
        }

        private PersonaId PickPersonaExcept(PersonaId excluded)
        {
            int start = RandomSource.Next(PersonaIds.Count);
            for (int i = 0; i < PersonaIds.Count; i++)
            {
                PersonaId persona = PersonaIds.All[(start + i) % PersonaIds.Count];
                if (persona != excluded)
                {
                    return persona;
                }
            }

            return excluded;
        }

        /// <summary>
        /// 修订规则的回血分支：收集阶段玩家回满、人机回 10%；
        /// 淘汰赛玩家按 B11 的 20%、人机按 5%（12-04 修订）。
        /// </summary>
        private void HealKillerReward(int killerId)
        {
            if (spawner == null)
            {
                return;
            }

            CharacterInstance killer = spawner.FindCharacter(killerId);
            if (killer == null || killer.IsDead)
            {
                return;
            }

            bool isPlayer = killerId == PlayerId;
            bool elimination = Flow.State == MatchState.Elimination;
            float ratio = elimination
                ? EliminationHealRatio(killerId)
                : (isPlayer ? 1f : 0.10f);
            float amount = killer.MaxHealth * Mathf.Clamp01(ratio);
            killer.Heal(amount);
            if (logFlow)
            {
                Debug.Log("[流程] " + killer.DisplayName + " 放弃替换，恢复 "
                    + Mathf.RoundToInt(amount) + " 生命（"
                    + (elimination ? "淘汰赛：" + Mathf.RoundToInt(ratio * 100f) + "%" : isPlayer ? "玩家：满生命" : "人机：10%")
                    + "）。", this);
            }
        }

        /// <summary>B11 的回血分支：玩家按 EliminationHealPercent（默认 20%）、人机按 EliminationAiHealPercent（默认 5%）恢复生命。</summary>
        private void HealKiller(int killerId)
        {
            if (bellSystem == null || spawner == null)
            {
                return;
            }

            CharacterInstance killer = spawner.FindCharacter(killerId);
            if (killer == null || killer.IsDead)
            {
                return;
            }

            float amount = HealAmountFor(killerId);
            if (amount <= 0f)
            {
                return;
            }

            killer.Heal(amount);
            if (logFlow)
            {
                Debug.Log("[流程] B11 " + killer.DisplayName + " 放弃取牌，恢复 "
                    + Mathf.RoundToInt(amount) + " 生命（" + Mathf.RoundToInt(EliminationHealRatio(killerId) * 100f) + "%）。", this);
            }
        }

        /// <summary>
        /// B11 淘汰制的回血比例：玩家取 <see cref="BellSystem.EliminationHealPercent"/>（20%），
        /// 人机取 <see cref="BellSystem.EliminationAiHealPercent"/>（12-04 修订为 5%）。
        /// </summary>
        private float EliminationHealRatio(int killerId)
        {
            bool isPlayer = killerId == PlayerId;
            if (bellSystem == null)
            {
                return isPlayer ? BellRules.DefaultEliminationHealPercent : BellRules.DefaultEliminationAiHealPercent;
            }

            return isPlayer ? bellSystem.EliminationHealPercent : bellSystem.EliminationAiHealPercent;
        }

        private float HealAmountFor(int killerId)
        {
            if (bellSystem == null || spawner == null)
            {
                return 0f;
            }

            CharacterInstance killer = spawner.FindCharacter(killerId);
            if (killer == null)
            {
                return 0f;
            }

            return killer.MaxHealth * Mathf.Clamp01(EliminationHealRatio(killerId));
        }

        /// <summary>B6 面板上的「夺取：」要显示具体哪张牌——按 BellRuntime 的实际顺序预览（特质优先）。</summary>
        private static string PreviewStealCard(IBellParticipant victim)
        {
            if (victim == null)
            {
                return null;
            }

            if (victim.Traits.Count > 0)
            {
                return victim.Traits[0].ToDisplayName();
            }

            return victim.Skills.Count > 0 ? victim.Skills[0].ToDisplayName() : null;
        }

        /// <summary>B11 面板上的「取走：」同理，预览组件池里的第一张。</summary>
        private string PreviewPoolCard()
        {
            if (bellSystem == null || bellSystem.Runtime == null)
            {
                return null;
            }

            BellComponentPool pool = bellSystem.Runtime.Pool;
            if (pool.Traits.Count > 0)
            {
                return pool.Traits[0].ToDisplayName();
            }

            return pool.Skills.Count > 0 ? pool.Skills[0].ToDisplayName() : null;
        }

        private void HandleCombatDeath(DeathEvent evt)
        {
            if (evt.VictimId == evt.KillerId)
            {
                return;
            }

            lastKillerByVictim[evt.VictimId] = evt.KillerId;
        }

        private int TakeKillerOf(int victimId)
        {
            int killerId;
            if (lastKillerByVictim.TryGetValue(victimId, out killerId))
            {
                lastKillerByVictim.Remove(victimId);
                return killerId;
            }

            return -1;
        }

        /// <summary>B12：复制体被击败 → 落单者本轮通过（复制体不是参与者，不淘汰、不发牌）。</summary>
        private void HandleCloneDefeated(int cloneId, int sourceId)
        {
            if (logFlow)
            {
                Debug.Log("[流程] B12 复制体（id " + cloneId + "）被击败，本体 "
                    + sourceId + " 本轮通过，等待下一次位置钟声重新配对。", this);
            }

            EvaluateOutcome();
        }

        // ---------- 钟声 ----------

        private void SubscribeBells()
        {
            if (bellSystem == null)
            {
                Debug.LogWarning("[流程] 场景里没有 BellSystem，钟声不会推进。", this);
                return;
            }

            bellSystem.BellRung += HandleBellRung;
            bellSystem.PhaseChanged += HandleBellPhaseChanged;
        }

        private void UnsubscribeBells()
        {
            if (bellSystem == null)
            {
                return;
            }

            bellSystem.BellRung -= HandleBellRung;
            bellSystem.PhaseChanged -= HandleBellPhaseChanged;
        }

        private void SubscribeRewards()
        {
            if (killRewardGate != null)
            {
                killRewardGate.Resolved -= HandleRewardResolved;
                killRewardGate.Resolved += HandleRewardResolved;
                killRewardGate.OfferOpened -= HandleRewardOfferOpened;
                killRewardGate.OfferOpened += HandleRewardOfferOpened;
                killRewardGate.OfferClosed -= HandleRewardOfferClosed;
                killRewardGate.OfferClosed += HandleRewardOfferClosed;
            }

            if (spawner != null)
            {
                spawner.CloneDefeated -= HandleCloneDefeated;
                spawner.CloneDefeated += HandleCloneDefeated;
            }
        }

        private void UnsubscribeRewards()
        {
            if (killRewardGate != null)
            {
                killRewardGate.Resolved -= HandleRewardResolved;
                killRewardGate.OfferOpened -= HandleRewardOfferOpened;
                killRewardGate.OfferClosed -= HandleRewardOfferClosed;
            }

            if (spawner != null)
            {
                spawner.CloneDefeated -= HandleCloneDefeated;
            }
        }

        /// <summary>替换奖励排队 → 打开运行时面板（时停 + 屏蔽战斗输入）。</summary>
        private void HandleRewardOfferOpened(KillRewardOffer offer)
        {
            if (offer != null && offer.Kind == KillRewardKind.ReplaceOrHeal)
            {
                KillRewardPanel.Open(killRewardGate, offer);
            }
        }

        /// <summary>选择完毕 / 超时 / 重开取消 → 关闭面板并恢复时间。</summary>
        private void HandleRewardOfferClosed(KillRewardOffer offer)
        {
            KillRewardPanel.Close(offer);
        }

        private void HandleBellPhaseChanged(BellPhase phase)
        {
            if (phase == BellPhase.Elimination)
            {
                // B9：有人集齐完整人设 → 进入淘汰制。规则与之前多数一致（B10~B12 由钟声系统处理）。
                Flow.NotifyEliminationStarted();
            }
        }

        private void HandleBellRung(BellResult result)
        {
            if (result == null)
            {
                return;
            }

            // 钟声本体：只有真正执行的结果才响。「条件不满足未执行」不该有钟声，
            // 否则玩家会听到声音却什么也没发生（尤其是位置钟声人数不足时）。
            if (result.Executed)
            {
                SfxPlayer.Play(SfxCue.Bell, 0.9f);
            }

            int relocateId = pendingDeathVictim != null ? pendingDeathVictim.Id : -1;

            // 位置钟声（B1/B3/B5）：消费 Swaps 重新匹配对手，并按需重抽场地。
            if (result.Kind == BellKind.Position && result.Executed)
            {
                RebuildArenas(result.Swaps, relocateId, null);
            }

            // 钟声刚换过牌：把新的特质 / 技能同步进每个人的五个能力槽。
            if (spawner != null)
            {
                spawner.RefreshLoadouts();
            }

            // B8：普通阶段被杀的一方恢复至满生命，并已被重新分配到六区域之一。
            if (pendingDeathVictim != null)
            {
                CharacterInstance victim = pendingDeathVictim;
                pendingDeathVictim = null;
                victim.Revive();

                if (logFlow)
                {
                    BattleMapId map = CurrentPlan != null ? CurrentPlan.MapOf(victim.Id) : displayedMap;
                    Debug.Log("[流程] B8：" + victim.DisplayName
                        + " 已恢复满生命并重新分配到 " + map.ToDisplayName()
                        + "，本轮仍是 " + (CurrentPlan != null ? CurrentPlan.Duels.Count : 0) + " 场 1v1。", this);
                }
            }

            EvaluateOutcome();
        }

        /// <summary>按「在场人数 + 是否集齐」判胜负（B14）：只剩玩家且集齐 → 胜利；只剩人机 → 失败。</summary>
        private void EvaluateOutcome()
        {
            if (Flow.State != MatchState.Collect && Flow.State != MatchState.Elimination)
            {
                return;
            }

            if (bellSystem == null || bellSystem.Runtime == null)
            {
                return;
            }

            IReadOnlyList<IBellParticipant> inPlay = bellSystem.Runtime.Registry.GetInPlay();
            if (inPlay.Count != 1)
            {
                return;
            }

            IBellParticipant survivor = inPlay[0];
            if (survivor.Id != PlayerId)
            {
                Flow.NotifyOpponentWon(survivor.Id);
                return;
            }

            bool complete = Player != null && Player.HasCompleteSet;
            if (complete || !requireCompleteSetForVictory)
            {
                Flow.NotifyPlayerLastStanding(complete);
                return;
            }

            // B14 的兜底：活到最后但没集齐完整人设，胜利条件缺一。
            // 场上已无对手、也不再可能通过钟声凑齐，直接结算失败，避免无法结束的死局。
            Flow.NotifyPlayerDefeated("B14：活到最后但未集齐完整特质与技能，无法合成完整人设。");
        }

        // ---------- 三场 1v1 / 六区域 ----------

        /// <summary>
        /// 重建一轮三场 1v1 的场地与对手，并把角色落到对应区域。
        /// </summary>
        /// <param name="swaps">位置钟声的配对结果；null 表示开局重新洗牌配对。</param>
        /// <param name="relocateId">B8 需要重新分配区域的被杀者 id；-1 表示只是普通位置钟声。</param>
        /// <param name="preferredMaps">开局抽中的三个区域；null 表示沿用当前区域或重抽。</param>
        private void RebuildArenas(
            IReadOnlyList<BellPositionSwap> swaps,
            int relocateId,
            IReadOnlyList<BattleMapId> preferredMaps)
        {
            if (bellSystem == null || bellSystem.Runtime == null)
            {
                return;
            }

            IReadOnlyList<IBellParticipant> inPlay = bellSystem.Runtime.Registry.GetInPlay();
            var ids = new List<int>(inPlay.Count);
            for (int i = 0; i < inPlay.Count; i++)
            {
                ids.Add(inPlay[i].Id);
            }

            List<int> ordered = swaps != null && swaps.Count > 0
                ? ExpandSwaps(swaps, ids)
                : ArenaPlanGenerator.ShuffleIds(ids, RandomSource);

            // 奇数人时最后一位轮空（可能被 B12 复制体填充）。玩家轮空会让开局看不到敌人，
            // 所以把玩家从末位换到倒数第二位，让轮空始终落在 AI 身上。
            KeepPlayerOutOfBye(ordered);

            bool allowClone = Flow.State == MatchState.Elimination;
            ArenaPlan previous = CurrentPlan;
            BattleMapId previousPlayerMap = CurrentMap;

            // 死亡触发（B8）：重抽场地，保证被杀者被重新分配到六区域之一；
            // 其它位置钟声：只换对手，场地沿用当前这一轮。
            bool relocate = relocateId >= 0;
            IReadOnlyList<BattleMapId> mapsForBuild = relocate
                ? null
                : (preferredMaps ?? (previous != null ? previous.ActiveMaps : null));

            ArenaPlan plan = ArenaPlanGenerator.Create(
                ordered, mapsForBuild, battleCount, RandomSource, allowClone, BellClone.IdOf);

            // B8 语义加强：若重抽后仍落在原区域，再抽几次，尽量让「重新分配」看得出来。
            if (relocate && previous != null)
            {
                BattleMapId oldMap = previous.MapOf(relocateId);
                for (int attempt = 0; attempt < 3 && plan.MapOf(relocateId) == oldMap; attempt++)
                {
                    plan = ArenaPlanGenerator.Create(
                        ordered, null, battleCount, RandomSource, allowClone, BellClone.IdOf);
                }
            }

            CurrentPlan = plan;
            if (spawner != null)
            {
                spawner.ApplyPlan(plan);
            }

            if (ArenasChanged != null)
            {
                ArenasChanged(plan);
            }

            if (CurrentMap != previousPlayerMap && MapChanged != null)
            {
                MapChanged(CurrentMap);
            }

            if (logArenas)
            {
                Debug.Log("[流程] 三场 1v1：" + plan.Describe()
                    + (relocate ? "（B8 死亡重分配）" : string.Empty), this);
            }
        }

        /// <summary>
        /// 奇数人时最后一位会轮空。玩家如果被洗到末位，开局就只剩自己、看不到敌人；
        /// 这里把玩家与倒数第二位交换，保证轮空名额落在 AI 身上。
        /// </summary>
        private void KeepPlayerOutOfBye(List<int> ordered)
        {
            if (ordered == null || ordered.Count < 3 || (ordered.Count & 1) == 0)
            {
                return;
            }

            int playerId = PlayerId;
            // 开局时 Flow.NotifyParticipantsSpawned 还没执行，Flow.PlayerId 仍是 -1；
            // 此时以已经生成好的玩家实例为准，否则轮空保护会在最需要它的开局静默跳过。
            if (playerId < 0 && spawner != null && spawner.Player != null)
            {
                playerId = spawner.Player.Id;
            }
            if (playerId < 0)
            {
                return;
            }

            int playerIndex = ordered.IndexOf(playerId);
            int byeIndex = ordered.Count - 1;
            if (playerIndex != byeIndex)
            {
                return;
            }

            int swapIndex = byeIndex - 1;
            ordered[playerIndex] = ordered[swapIndex];
            ordered[swapIndex] = playerId;

            if (logArenas)
            {
                Debug.Log("[流程] 轮空保护：玩家 " + playerId + " 与 " + ordered[playerIndex]
                    + " 交换位置，轮空交给 AI。", this);
            }
        }

        /// <summary>把 BellResult.Swaps 展开成「0-1 一对、2-3 一对」的有序 id 列表。</summary>
        private static List<int> ExpandSwaps(
            IReadOnlyList<BellPositionSwap> swaps, IReadOnlyList<int> inPlayIds)
        {
            var ordered = new List<int>(inPlayIds.Count);
            var used = new HashSet<int>();

            for (int i = 0; i < swaps.Count; i++)
            {
                AddIfInPlay(swaps[i].ParticipantAId, inPlayIds, used, ordered);
                AddIfInPlay(swaps[i].ParticipantBId, inPlayIds, used, ordered);
            }

            // B7 排除者、落单者一律追加到末尾，保证每个人都被安排进某一场。
            for (int i = 0; i < inPlayIds.Count; i++)
            {
                AddIfInPlay(inPlayIds[i], inPlayIds, used, ordered);
            }

            return ordered;
        }

        private static void AddIfInPlay(
            int id, IReadOnlyList<int> inPlayIds, HashSet<int> used, List<int> ordered)
        {
            if (!used.Add(id))
            {
                return;
            }

            for (int i = 0; i < inPlayIds.Count; i++)
            {
                if (inPlayIds[i] == id)
                {
                    ordered.Add(id);
                    return;
                }
            }
        }

        // ---------- 内部 ----------

        private void ResolveDependencies()
        {
            if (spawner == null)
            {
                spawner = FindObjectOfType<MatchSpawner>();
            }

            if (bellSystem == null)
            {
                bellSystem = BellSystem.Instance;
                if (bellSystem == null)
                {
                    bellSystem = FindObjectOfType<BellSystem>();
                }
            }

            ResolveKillReward();
        }

        /// <summary>
        /// 决策点不是 UI：场景里漏挂时在流程物体上补一个，保证击杀二选一不会因为漏拖引用而消失。
        /// 面板本身仍由用户手工搭建，绑 <see cref="KillRewardGate.ChooseA"/> / <see cref="KillRewardGate.ChooseB"/>。
        /// </summary>
        private void ResolveKillReward()
        {
            if (killRewardGate == null)
            {
                killRewardGate = KillRewardGate.Instance;
            }

            if (killRewardGate == null)
            {
                killRewardGate = FindObjectOfType<KillRewardGate>();
            }

            if (killRewardGate == null && enableKillRewards && Application.isPlaying)
            {
                killRewardGate = gameObject.AddComponent<KillRewardGate>();
                if (logFlow)
                {
                    Debug.Log("[流程] 场景里没有 KillRewardGate，已在流程物体上补建（只做决策与排队，不含 UI）。", this);
                }
            }
        }

        private void HandleFlowStateChanged(MatchState from, MatchState to)
        {
            if (logFlow)
            {
                Debug.Log("[流程] " + from.ToDisplayName() + " → " + to.ToDisplayName(), this);
            }

            // 12-05：离开对局（胜利/失败/返回菜单）时，尚未敲出的死亡钟直接作废。
            if (pendingKillDeath != null && to != MatchState.Collect && to != MatchState.Elimination)
            {
                pendingKillDeath = null;
            }

            if (StateChanged != null)
            {
                StateChanged(from, to);
            }
        }

        private void HandleMatchFinished(MatchState result)
        {
            if (logFlow)
            {
                Debug.Log("[流程] 本局结束：" + result.ToDisplayName(), this);
            }

            if (MatchFinished != null)
            {
                MatchFinished(result);
            }
        }

        private void HandleTransitionRejected(string reason)
        {
            if (logFlow)
            {
                Debug.Log("[流程] 流转被拒绝：" + reason, this);
            }
        }
    }
}
