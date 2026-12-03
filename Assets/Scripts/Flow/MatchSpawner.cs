using System;
using System.Collections.Generic;
using Ring.Bells;
using Ring.Characters;
using Ring.Inputs;
using Ring.Maps;
using UnityEngine;

namespace Ring.Flow
{
    /// <summary>
    /// 开局生成五个角色：一个玩家、四个人机；并按 <see cref="ArenaPlan"/> 把五人摆进三场 1v1（一场轮空）。
    ///
    /// 顺序固定按角色总表来（总表里第几个人设就是第几个 id），玩家由 <see cref="playerPersona"/> 指定；
    /// 这样人机与玩家的 id 稳定，钟声配对、调试与存档都好对。
    ///
    /// 三场 1v1 的**规则**（抽哪三个区域、谁跟谁打）全在纯 C# 的 ArenaPlan；本类只负责
    /// 把 <see cref="ArenaPlan"/> 翻译成世界坐标落点，不改写任何映射。
    ///
    /// 落位来源（都不自动生成 UI）：
    /// - 优先读 Inspector 里拖进来的 6 个「区域落点」Transform（对应 BattleMapId.Map01..Map06）；
    /// - 没拖时用计算布局：六个区域按 2 行 3 列排开，每场双方站在区域中心左右各 duelOffset。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/角色生成 MatchSpawner")]
    public sealed class MatchSpawner : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("五个人设的数值总表（Assets/Data/Characters/CharacterRoster.asset）。")]
        private CharacterRoster roster;

        [SerializeField]
        [Tooltip("玩家操控的人设；其余五个人设自动成为人机。")]
        private PersonaId playerPersona = PersonaId.Swordsman;

        [Header("生成站位（ApplyPlan 之前的初始站位）")]
        [SerializeField]
        [Tooltip("五个角色的圆形站位半径（世界单位）。")]
        private float spawnRadius = 3.5f;

        [Header("三场 1v1 落位")]
        [SerializeField]
        [Tooltip("可选：六个区域的落点 Transform，顺序对应 BattleMapId.Map01..Map06（= MapKit Z1..Z6）。留空则用计算布局。")]
        private Transform[] regionAnchors = new Transform[BattleMaps.Count];

        [SerializeField]
        [Tooltip("未拖区域落点时，六个计算区域之间的中心距（世界单位）。")]
        private float arenaSpacing = 14f;

        [SerializeField]
        [Tooltip("每场 1v1 中，双方相对区域中心的左右偏移（世界单位）。")]
        private float duelOffset = 2.2f;

        [SerializeField]
        [Tooltip("是否给玩家角色挂上 PlayerMotor（用 GameInput 的移动轴）与 AbilityCaster。")]
        private bool attachPlayerMotor = true;

        [SerializeField]
        [Tooltip("是否给人机角色挂 AbilityCaster 与 AIBrain（S0–S7 决策链）。")]
        private bool attachAiBrain = true;

        // ApplyPlan 算出的「当前正在打的那一场」；-1 表示不分场次，此时不限制。
        private static int aiActiveFirstId = -1;
        private static int aiActiveSecondId = -1;

        // 第一次落位之前一律不放开：生成时的六边形站位只有 3.5 格，若默认全放开，
        // 五个人机会在开镜前就互相开打。等 StagePlan 真正算出当前场次再放行。
        private static bool aiGateInitialized;

        /// <summary>该角色的场次是否正在打（AIBrain 每 tick 查一次，避免场外对局提前分胜负）。</summary>
        public static bool IsAiActive(int characterId)
        {
            if (characterId < 0 || !aiGateInitialized)
            {
                return false;
            }

            if (aiActiveFirstId < 0 && aiActiveSecondId < 0)
            {
                return true;
            }

            return characterId == aiActiveFirstId || characterId == aiActiveSecondId;
        }

        [Header("场地落位（单图切镜，25×12 坐标统一）")]
        [SerializeField]
        [Tooltip("战斗地图展示器；留空自动在场景里找。有它才能读到当前地图的场地矩形与 25×12 格换算。")]
        private BattleMapPresenter mapPresenter;

        [SerializeField]
        [Tooltip("开：只把「玩家所在那一场」摆到当前展示的地图里（切镜），其余场次停到场外。关：沿用旧的 2 行 3 列分擂台落位。")]
        private bool stageIntoCurrentMap = true;

        [SerializeField]
        [Tooltip("1v1 双方相距多少格（按 25×12 地图格算）。默认 6 格。")]
        private float duelSeparationCells = 6f;

        [SerializeField]
        [Tooltip("脚底离地面上沿的余量（世界单位），避免视觉上陷进地面。")]
        private float groundClearance = 0.02f;

        [SerializeField]
        [Tooltip("场外待机点相对地图右边界的间距（世界单位）。")]
        private float parkSpacing = 30f;

        [SerializeField]
        [Tooltip("把「一格 = 多少世界单位」同步给角色运动体 / 技能施放器 / 输入选点。关掉则保持各自 Inspector 里的值。")]
        private bool syncCellScale = true;

        [SerializeField]
        [Tooltip("是否把落位结果打印到 Console。")]
        private bool logStage = true;

        [SerializeField]
        [Tooltip("是否把生成结果打印到 Console。")]
        private bool logSpawn = true;

        [Header("无动画增益技能 · 脚下光圈")]
        [Tooltip("按「技能所属人设」取色：剑士技能=墨蓝、游侠技能=深绿、斯巴达技能=红、蒸汽技能=深黄、钟表技能=白；与施法者形象无关。")]
        public SkillRingPalette skillRingColors = new SkillRingPalette();

        private readonly List<CharacterInstance> instances = new List<CharacterInstance>(PersonaIds.Count);

        /// <summary>B12 复制体实体（不注册进钟声名册，只在场上当对手）。</summary>
        private readonly List<CharacterInstance> clones = new List<CharacterInstance>(2);

        private ArenaPlan currentPlan;
        private bool subscribedToPresenter;

        /// <summary>
        /// B12：某个复制体被击败（cloneId, 本体 id）。GameFlow 订阅它做「本轮通过」的流程处理；
        /// 复制体不是参与者，所以既不会走 NotifyDeath，也不会淘汰任何人。
        /// </summary>
        public event Action<int, int> CloneDefeated;

        private void Awake()
        {
            // 尽早订阅：GameFlow 在 Start 里就会开局，地图在 Loading→Collect 时展示。
            ResolvePresenter();
        }

        /// <summary>本局生成的角色（顺序 = 生成顺序）。</summary>
        public IReadOnlyList<CharacterInstance> Instances
        {
            get { return instances; }
        }

        /// <summary>
        /// 取光圈调色板实例。公开给表现层注入/查询，实际颜色在 Inspector 的
        /// <see cref="skillRingColors"/> 里修改；所有角色共用这一份，改完立即生效。
        /// </summary>
        public SkillRingPalette GetSkillRingPalette()
        {
            // 老场景里新增的序列化字段可能是 null；这里兜底建一份默认颜色表，
            // Inspector 里也能直接展开修改，不会把所有光圈都退化成白色。
            if (skillRingColors == null)
            {
                skillRingColors = new SkillRingPalette();
            }
            return skillRingColors;
        }

        /// <summary>按「技能所属人设」取光圈颜色；颜色不跟施法者形象走。</summary>
        public Color GetSkillRingColor(PersonaId skillPersona)
        {
            return GetSkillRingPalette().Get(skillPersona);
        }

        /// <summary>当前在场的复制体（B12）；没有落单者时为空。</summary>
        public IReadOnlyList<CharacterInstance> Clones
        {
            get { return clones; }
        }

        public int SpawnedCount
        {
            get { return instances.Count; }
        }

        /// <summary>玩家角色；未开局时为 null。</summary>
        public CharacterInstance Player { get; private set; }

        /// <summary>当前这一轮的场地与对手安排；未开局 / 清场后为 null。</summary>
        public ArenaPlan CurrentPlan
        {
            get { return currentPlan; }
        }

        public CharacterRoster Roster
        {
            get { return roster; }
            set { roster = value; }
        }

        public PersonaId PlayerPersona
        {
            get { return playerPersona; }
            set { playerPersona = value; }
        }

        /// <summary>按总表生成五个角色并注册到钟声系统；成功时返回 true，playerId 为玩家 id。</summary>
        public bool SpawnMatch(out int playerId)
        {
            playerId = -1;

            if (roster == null)
            {
                Debug.LogError("[生成] 没有指定角色总表，无法开局。", this);
                return false;
            }

            BellSystem bell = BellSystem.Instance;
            if (bell == null || bell.Runtime == null)
            {
                Debug.LogError("[生成] 场景里没有 BellSystem，无法开局。", this);
                return false;
            }

            if (roster.Characters.Count < PersonaIds.Count)
            {
                Debug.LogWarning("[生成] 角色总表只有 " + roster.Characters.Count + " 个角色，不足 5 人。", this);
            }

            DespawnAll();
            bell.Runtime.Registry.Clear();
            bell.Runtime.ResetRound();

            int count = Mathf.Min(roster.Characters.Count, PersonaIds.Count);
            for (int i = 0; i < count; i++)
            {
                CharacterBaseStats stats = roster.Characters[i];
                if (stats == null)
                {
                    Debug.LogWarning("[生成] 角色总表第 " + i + " 个槽为空，跳过。", this);
                    continue;
                }

                CharacterInstance instance = CreateInstance(i, stats, count, stats.Persona == playerPersona);
                if (!bell.Register(instance.Participant))
                {
                    Debug.LogWarning("[生成] 注册 " + stats.DisplayName + " 到钟声系统失败。", this);
                }

                instances.Add(instance);
                if (instance.IsPlayer)
                {
                    playerId = instance.Id;
                    Player = instance;
                }
            }

            if (Player == null && instances.Count > 0)
            {
                // 指定的人设没在总表里：退化成第一个人当玩家，避免整局没人可控。
                Player = instances[0];
                playerId = Player.Id;
                Player.PromoteToPlayer();
                if (attachPlayerMotor && Player.GetComponent<PlayerMotor>() == null)
                {
                    Player.gameObject.AddComponent<PlayerMotor>();
                    Player.gameObject.AddComponent<AbilityCaster>();
                }
                Debug.LogWarning("[生成] 总表里没有 " + playerPersona.ToChineseName() + "，已把 "
                    + Player.DisplayName + " 设为玩家。", this);
            }

            if (instances.Count == 0)
            {
                Debug.LogError("[生成] 一个角色都没生成出来。", this);
                return false;
            }

            // 头顶「敌人 N」编号：等玩家确定之后统一分配，避免 PromoteToPlayer 退化成玩家后
            // 留出一个空号（否则第一个 AI 会顶着「敌人 2」）。
            int enemyNo = 0;
            for (int i = 0; i < instances.Count; i++)
            {
                CharacterInstance character = instances[i];
                if (character == null || character.IsPlayer)
                {
                    continue;
                }

                character.SetEnemyNumber(++enemyNo);
            }

            // 文档 [005]：开局随机分配特质、技能（位置 / 区域由 GameFlow 随后 ApplyPlan 决定）。
            bell.Runtime.DealInitialCards();
            RefreshLoadouts();

            if (logSpawn)
            {
                Debug.Log("[生成] 已生成 " + instances.Count + " 个角色，玩家是 " + Player.DisplayName
                    + "（id " + playerId + "）。", this);
            }

            return true;
        }

        /// <summary>
        /// 把一轮 <see cref="ArenaPlan"/> 落到世界坐标。
        ///
        /// 两种口径（Inspector 的 <c>stageIntoCurrentMap</c> 切换）：
        /// - **单图切镜（默认）**：只把玩家所在那一场摆到「当前展示的地图」里，
        ///   双方站在 25×12 格的第 25 格中轴左右各 3 格、脚底落在地面上沿；
        ///   另外两场停到地图右边界之外（相机锁在场地内，永远看不到）。
        /// - **旧分擂台**：沿用 2 行 3 列 / 六个区域锚点，每场各自一块场地（需要宽相机或多相机）。
        ///
        /// 地图还没展示时（<see cref="BattleMapPresenter.MapShown"/> 尚未触发）先保持生成时的六边形站位，
        /// 等地图激活、场地几何算完后再自动重摆——所以最终状态一定是「和当前地图对齐」的。
        /// </summary>
        public void ApplyPlan(ArenaPlan plan)
        {
            currentPlan = plan;
            if (plan == null)
            {
                ClearClones();
                return;
            }

            // 先补/撤复制体，再落位：StagePlan 会按 duel.SecondId（= 复制体 id）去摆位。
            EnsureClones(plan);

            // 淘汰制下被打死的人已不在 in-play 名册里（IsInPlay=false），不会出现在任何一场对阵中。
            // 如果只依靠 StagePlan 摆位，他的 GameObject 会留在原地（通常正是玩家当前舞台），
            // 形成「一个场景三个人」。这里把所有不在本轮对阵里的实例统一移出场地。
            PruneOrphans(plan);
            StagePlan(plan);
        }

        /// <summary>
        /// 把「不在本轮对阵表里」的实例移出场地：从实例表与钟声名册里移除并销毁，
        /// 保证每个舞台上只留该场对战的双方（外加 B12 复制体）。
        /// </summary>
        private void PruneOrphans(ArenaPlan plan)
        {
            if (instances.Count == 0)
            {
                return;
            }

            BellSystem bells = BellSystem.Instance;
            for (int i = instances.Count - 1; i >= 0; i--)
            {
                CharacterInstance instance = instances[i];
                if (instance == null)
                {
                    instances.RemoveAt(i);
                    continue;
                }

                // 复制体场次（本体 vs 复制体）里，本体是以 id 出现在 FirstId 上的；只有 SecondId 是复制体号，
                // 所以除了 plan.Contains，还要认「这一场的复制体本体就是我」，否则会把本体误删、只留复制体。
                if (plan != null && (plan.Contains(instance.Id) || IsCloneSourceIn(plan, instance.Id)))
                {
                    continue;
                }

                instances.RemoveAt(i);
                if (Player == instance)
                {
                    Player = null;
                }

                if (bells != null)
                {
                    bells.Unregister(instance.Id);
                }

                if (logStage)
                {
                    Debug.Log("[落位] " + instance.DisplayName + "（" + instance.Id + "）已不在本轮对阵中，移出场地。", this);
                }

                instance.Despawn();
            }
        }

        /// <summary>
        /// 该角色是否是「本体 vs 复制体」场次里的本体：复制体占 1000+本体 id 的号，
        /// 只靠 <see cref="ArenaPlan.Contains"/> 会漏掉本体。
        /// </summary>
        private static bool IsCloneSourceIn(ArenaPlan plan, int participantId)
        {
            for (int d = 0; d < plan.Duels.Count; d++)
            {
                ArenaDuel duel = plan.Duels[d];
                if (duel == null || !duel.AgainstClone || !BellClone.IsCloneId(duel.SecondId))
                {
                    continue;
                }

                if (BellClone.SourceOf(duel.SecondId) == participantId)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>按 id 找角色实例（含复制体）；找不到返回 null。</summary>
        public CharacterInstance FindCharacter(int participantId)
        {
            return FindById(participantId);
        }

        /// <summary>重摆当前这一轮（地图切换完成、视口变化后调用）。</summary>
        public void RestageCurrentPlan()
        {
            if (currentPlan != null)
            {
                StagePlan(currentPlan);
            }
        }

        // ---------- B12 复制体 ----------

        /// <summary>
        /// 让场上的复制体与这一轮安排一致：该有的补上，不该有的撤掉。
        ///
        /// 只有在 <see cref="ArenaDuel.AgainstClone"/> 且落单者存在时才需要复制体；
        /// 复制体 id 由 <see cref="BellClone.IdOf"/> 从本体 id 推出，所以同一轮重复调用是幂等的。
        /// </summary>
        private void EnsureClones(ArenaPlan plan)
        {
            var wantedSources = new List<int>(2);
            var wantedIds = new List<int>(2);
            for (int i = 0; i < plan.Duels.Count; i++)
            {
                ArenaDuel duel = plan.Duels[i];
                if (duel == null || !duel.AgainstClone || duel.FirstId < 0)
                {
                    continue;
                }

                wantedSources.Add(duel.FirstId);
                wantedIds.Add(BellClone.IsCloneId(duel.SecondId)
                    ? duel.SecondId
                    : BellClone.IdOf(duel.FirstId));
            }

            for (int i = clones.Count - 1; i >= 0; i--)
            {
                CharacterInstance clone = clones[i];
                if (clone == null)
                {
                    clones.RemoveAt(i);
                    continue;
                }

                if (!wantedIds.Contains(clone.Id))
                {
                    clones.RemoveAt(i);
                    RemoveClone(clone);
                }
            }

            for (int i = 0; i < wantedIds.Count; i++)
            {
                if (FindClone(wantedIds[i]) == null)
                {
                    SpawnClone(wantedSources[i], wantedIds[i]);
                }
            }
        }

        /// <summary>生成一个复制体：数值打八折、卡组与本体相同、由 AI 驱动。</summary>
        private CharacterInstance SpawnClone(int sourceId, int cloneId)
        {
            CharacterInstance source = null;
            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i] != null && instances[i].Id == sourceId)
                {
                    source = instances[i];
                    break;
                }
            }

            if (source == null || source.Stats == null)
            {
                Debug.LogWarning("[落位] B12 找不到本体 " + sourceId + "，本轮不生成复制体。", this);
                return null;
            }

            var go = new GameObject("复制体_" + source.DisplayName);
            go.transform.SetParent(transform, false);
            go.transform.position = source.transform.position + Vector3.right * 0.6f;

            CharacterInstance clone = go.AddComponent<CharacterInstance>();
            // 数值在 CharacterInstance 内部按「所持特质占比」混合后再乘复制体倍率；
            // 不能在这里预先 CreateCloneStats，否则 RefreshLoadout 会用混合值覆盖掉八折。
            clone.Initialize(
                cloneId,
                source.Stats,
                false,
                roster,
                BellClone.DefaultHealthMultiplier,
                BellClone.DefaultDefenseMultiplier);
            go.name = "复制体_" + source.DisplayName;
            // 复制体与本体的敌人编号一致：它在语义上就是同一个敌人，不该另起一个号。
            clone.SetEnemyNumber(source.EnemyNumber);
            if (clone.Participant != null)
            {
                clone.Participant.DisplayName = BellClone.DisplayNameOf(source.DisplayName);
            }

            // 复制体拿本体的整套卡：不注册进名册，所以只是「同构的对手」，不会动真人的牌。
            if (source.Participant != null && clone.Participant != null)
            {
                for (int i = 0; i < source.Participant.Traits.Count; i++)
                {
                    clone.Participant.AddTrait(source.Participant.Traits[i]);
                }

                for (int i = 0; i < source.Participant.Skills.Count; i++)
                {
                    clone.Participant.AddSkill(source.Participant.Skills[i]);
                }
            }

            clone.RefreshLoadout();

            go.AddComponent<CombatBody>();
            AbilityCaster cloneCaster = go.AddComponent<AbilityCaster>();
            cloneCaster.SetSkillRingPalette(GetSkillRingPalette());
            go.AddComponent<Ring.AI.AIBrain>();

            clone.Died += HandleCloneDied;
            clones.Add(clone);

            if (logStage)
            {
                Debug.Log("[落位] B12 复制体已生成：" + clone.Participant.DisplayName
                    + "（id " + cloneId + "，生命 ×" + BellClone.DefaultHealthMultiplier.ToString("0.##")
                    + "，防御 ×" + BellClone.DefaultDefenseMultiplier.ToString("0.##") + "）", this);
            }

            return clone;
        }

        private CharacterInstance FindClone(int cloneId)
        {
            for (int i = 0; i < clones.Count; i++)
            {
                if (clones[i] != null && clones[i].Id == cloneId)
                {
                    return clones[i];
                }
            }

            return null;
        }

        private void HandleCloneDied(CharacterInstance clone)
        {
            if (clone == null)
            {
                return;
            }

            clone.Died -= HandleCloneDied;
            int cloneId = clone.Id;
            int sourceId = BellClone.SourceOf(cloneId);
            clones.Remove(clone);

            if (logStage)
            {
                Debug.Log("[落位] B12 复制体（id " + cloneId + "）被击败，本体 " + sourceId + " 本轮通过。", this);
            }

            if (CloneDefeated != null)
            {
                CloneDefeated(cloneId, sourceId);
            }

            // Destroy 是延迟执行的，在受击回调里销毁是安全的。
            clone.Despawn();
        }

        private void RemoveClone(CharacterInstance clone)
        {
            if (clone == null)
            {
                return;
            }

            clone.Died -= HandleCloneDied;
            clone.Despawn();
        }

        private void ClearClones()
        {
            for (int i = 0; i < clones.Count; i++)
            {
                RemoveClone(clones[i]);
            }

            clones.Clear();
        }

        private void StagePlan(ArenaPlan plan)
        {
            MapStage stage;
            bool hasStage = TryGetStage(out stage);

            int playerId = Player != null ? Player.Id : -1;
            int stagedIndex = -1;
            if (hasStage)
            {
                stagedIndex = playerId >= 0 ? plan.DuelIndexOf(playerId) : 0;
                if (stagedIndex < 0 && plan.Duels.Count > 0)
                {
                    stagedIndex = 0;
                }
            }
            else if (stageIntoCurrentMap && ResolvePresenter() != null)
            {
                // 展示器在、但地图还没激活（MapShown 未触发）：先保持生成时的六边形站位，
                // 等 MapShown 回来再摆。比按旧口径摆到 ±14 的镜头外更安全。
                if (logStage)
                {
                    Debug.Log("[落位] 等待当前地图场地就绪，先保持初始站位；地图展示后会自动重摆。", this);
                }

                return;
            }

            // 只让「当前这一场」的 AI 决策：其余场次停在镜头外，若也开打会提前把人对掉。
            aiGateInitialized = true;
            if (hasStage && stagedIndex >= 0 && stagedIndex < plan.Duels.Count && plan.Duels[stagedIndex] != null)
            {
                ArenaDuel active = plan.Duels[stagedIndex];
                aiActiveFirstId = active.FirstId;
                aiActiveSecondId = active.SecondId;
            }
            else
            {
                aiActiveFirstId = -1;
                aiActiveSecondId = -1;
            }

            for (int d = 0; d < plan.Duels.Count; d++)
            {
                ArenaDuel duel = plan.Duels[d];
                if (duel == null)
                {
                    continue;
                }

                if (!hasStage)
                {
                    PlaceDuelLegacy(duel);
                }
                else if (d == stagedIndex)
                {
                    StageDuel(duel, stage, playerId);
                }
                else
                {
                    ParkDuel(duel, stage, d);
                }
            }

            if (hasStage && syncCellScale)
            {
                ApplyCellScale(stage);
            }

            if (hasStage && Player != null && plan.Contains(Player.Id))
            {
                PlayerMotor motor = Player.GetComponent<PlayerMotor>();
                if (motor != null)
                {
                    // 矩形模式下这个字段不参与约束（SolveMotion 读的是 arenaRectMin/Max），
                    // 这里只保持中心信息与场地一致，供 Inspector 自检与旧逻辑兜底。
                    motor.SetArenaCenter(stage.Center);
                }
            }

            if (logStage)
            {
                Debug.Log("[落位] " + (hasStage
                        ? "切镜：" + (stagedIndex >= 0 && stagedIndex < plan.Duels.Count
                            ? plan.Duels[stagedIndex].Map.ToDisplayName()
                            : "无") + " 摆玩家场次，其余停到场外；" + stage.Describe()
                        : "已关闭切镜落位（或没有 BattleMapPresenter），按旧分擂台落位")
                    + (hasStage && syncCellScale ? "；格距 " + stage.CellSize.ToString("F3") + " 已同步" : string.Empty), this);
            }
        }

        /// <summary>把玩家这一场的双方摆进当前地图：中轴左右各半距、脚底贴地面。</summary>
        private void StageDuel(ArenaDuel duel, MapStage stage, int playerId)
        {
            float centerCol = stage.Grid.SafeColumns * 0.5f;
            float halfCells = Mathf.Max(0.5f, duelSeparationCells) * 0.5f;

            Vector3 left = stage.GroundPoint(centerCol - halfCells);
            Vector3 right = stage.GroundPoint(centerCol + halfCells);
            left.y += groundClearance;
            right.y += groundClearance;

            // 玩家固定站左侧（若玩家是 SecondId 则站右侧），镜头里始终左守右攻。
            bool playerOnLeft = playerId < 0 || duel.FirstId == playerId;

            if (duel.SecondId >= 0)
            {
                PlaceAt(duel.FirstId, playerOnLeft ? left : right);
                PlaceAt(duel.SecondId, playerOnLeft ? right : left);
                ConfigureBody(duel.FirstId, stage);
                ConfigureBody(duel.SecondId, stage);
            }
            else
            {
                // 落单（复制体对决 / 轮空）：站中轴。
                PlaceAt(duel.FirstId, stage.GroundPoint(centerCol) + Vector3.up * groundClearance);
                ConfigureBody(duel.FirstId, stage);
            }
        }

        /// <summary>其余场次停到地图右边界之外：逻辑仍在跑，但相机锁在场地内看不到。</summary>
        private void ParkDuel(ArenaDuel duel, MapStage stage, int index)
        {
            float x = stage.WorldRect.xMax + parkSpacing * (index + 1);
            float y = stage.WorldRect.yMin + stage.WorldRect.height * 0.5f;
            var park = new Vector3(x, y, 0f);

            PlaceAt(duel.FirstId, park);
            if (duel.SecondId >= 0)
            {
                PlaceAt(duel.SecondId, park + Vector3.right * 0.6f);
            }

            // 半径压到 0.5，位置钟声 / 击退也不会把场外角色带回镜头。
            ConfigureBodyAt(duel.FirstId, park, 0.5f, stage.CellSize);
            if (duel.SecondId >= 0)
            {
                ConfigureBodyAt(duel.SecondId, park + Vector3.right * 0.6f, 0.5f, stage.CellSize);
            }
        }

        private void PlaceDuelLegacy(ArenaDuel duel)
        {
            Vector3 center = GetRegionCenter(duel.Map);

            if (duel.SecondId >= 0)
            {
                PlaceAt(duel.FirstId, center + Vector3.left * duelOffset);
                PlaceAt(duel.SecondId, center + Vector3.right * duelOffset);
            }
            else
            {
                PlaceAt(duel.FirstId, center);
            }

            SetBodyArena(duel.FirstId, center);
            if (duel.SecondId >= 0)
            {
                SetBodyArena(duel.SecondId, center);
            }
        }

        private void ConfigureBody(int participantId, MapStage stage)
        {
            CharacterInstance character = FindById(participantId);
            if (character == null || character.Body == null)
            {
                return;
            }

            // 横版地面口径：左右可走区间取地图矩形，竖向锁定在地面顶面（+ 视觉余量）。
            // 角色只能在地面左右移动，跳跃由 CombatBody 的 JumpOffset 视觉偏移表现。
            character.Body.ConfigureArenaRect(stage.PlayableRectMin, stage.PlayableRectMax, stage.CellSize,
                stage.GroundSurfaceY + groundClearance);

            if (syncCellScale)
            {
                AbilityCaster caster = character.GetComponent<AbilityCaster>();
                if (caster != null)
                {
                    caster.SetUnitsPerCell(stage.CellSize);
                }
            }
        }

        private void ConfigureBodyAt(int participantId, Vector3 center, float radius, float cellSize)
        {
            CharacterInstance character = FindById(participantId);
            if (character == null || character.Body == null)
            {
                return;
            }

            character.Body.ConfigureArenaRect(
                new Vector2(center.x - radius, center.y - radius),
                new Vector2(center.x + radius, center.y + radius), cellSize, center.y);
        }

        /// <summary>把格距同步给输入选点与所有角色（运动体 / 技能 / 玩家适配层）。</summary>
        private void ApplyCellScale(MapStage stage)
        {
            GameInput input = GameInput.Instance;
            if (input != null)
            {
                // 选点格与地图格必须同源：否则鼠标点第 12 格、技能却算到第 10 格。
                input.SetGrid(stage.Grid);
            }

            for (int i = 0; i < instances.Count; i++)
            {
                CharacterInstance character = instances[i];
                if (character == null)
                {
                    continue;
                }

                if (character.Body != null)
                {
                    character.Body.SetUnitsPerCell(stage.CellSize);
                }

                PlayerMotor motor = character.GetComponent<PlayerMotor>();
                if (motor != null)
                {
                    motor.SetUnitsPerCell(stage.CellSize);
                }

                AbilityCaster caster = character.GetComponent<AbilityCaster>();
                if (caster != null)
                {
                    caster.SetUnitsPerCell(stage.CellSize);
                }
            }

            // 复制体与真人同源：格距必须一起同步，否则它的技能射程会按 1 格算。
            for (int i = 0; i < clones.Count; i++)
            {
                CharacterInstance clone = clones[i];
                if (clone == null)
                {
                    continue;
                }

                if (clone.Body != null)
                {
                    clone.Body.SetUnitsPerCell(stage.CellSize);
                }

                AbilityCaster cloneCaster = clone.GetComponent<AbilityCaster>();
                if (cloneCaster != null)
                {
                    cloneCaster.SetUnitsPerCell(stage.CellSize);
                }
            }
        }

        private bool TryGetStage(out MapStage stage)
        {
            BattleMapPresenter presenter = ResolvePresenter();
            if (stageIntoCurrentMap && presenter != null && presenter.TryGetStage(out stage))
            {
                return true;
            }

            stage = default(MapStage);
            return false;
        }

        private BattleMapPresenter ResolvePresenter()
        {
            if (mapPresenter == null)
            {
                mapPresenter = FindObjectOfType<BattleMapPresenter>();
            }

            if (mapPresenter != null && !subscribedToPresenter)
            {
                mapPresenter.MapShown += HandleMapShown;
                subscribedToPresenter = true;
            }

            return mapPresenter;
        }

        private void HandleMapShown(BattleMapId map)
        {
            // 地图刚激活、场地几何算完：把这一轮重新摆一次，保证角色站在当前这张图的地面上。
            RestageCurrentPlan();
        }

        /// <summary>销毁本局所有角色（回主菜单、重开时调用）。</summary>
        public void DespawnAll()
        {
            ClearClones();

            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i] != null)
                {
                    CharacterInstance instance = instances[i];
                    BellSystem bell = BellSystem.Instance;
                    if (bell != null && bell.Runtime != null)
                    {
                        bell.Unregister(instance.Id);
                    }

                    instance.Despawn();
                }
            }

            instances.Clear();
            Player = null;
            currentPlan = null;
        }

        /// <summary>
        /// 每次钟声换完牌之后，把每个人手上新的特质与技能同步进五个能力槽。
        /// 拆卡混装时这样做是唯一正确的同步点：钟声只改 BellParticipant 的持有列表。
        /// </summary>
        public void RefreshLoadouts()
        {
            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i] != null)
                {
                    instances[i].RefreshLoadout();
                }
            }

            for (int i = 0; i < clones.Count; i++)
            {
                if (clones[i] != null)
                {
                    clones[i].RefreshLoadout();
                }
            }
        }

        /// <summary>按区域编号取世界落点；Inspector 没拖锚点时退化成 2 行 3 列的计算布局。</summary>
        private Vector3 GetRegionCenter(BattleMapId map)
        {
            int index = BattleMaps.IndexOf(BattleMaps.ClampToValid(map));
            if (regionAnchors != null && index < regionAnchors.Length && regionAnchors[index] != null)
            {
                return regionAnchors[index].position;
            }

            int col = index % 3;
            int row = index / 3;
            return new Vector3(
                (col - 1) * arenaSpacing,
                (0.5f - row) * arenaSpacing * 0.6f,
                0f);
        }

        private void PlaceAt(int participantId, Vector3 worldPosition)
        {
            CharacterInstance character = FindById(participantId);
            if (character != null)
            {
                character.transform.position = worldPosition;
            }
        }

        private void SetBodyArena(int participantId, Vector3 center)
        {
            CharacterInstance character = FindById(participantId);
            if (character != null && character.Body != null)
            {
                character.Body.ConfigureArenaRect(
                    new Vector2(center.x - 6.5f, center.y - 6.5f),
                    new Vector2(center.x + 6.5f, center.y + 6.5f), 1f, center.y);
            }
        }

        private CharacterInstance FindById(int participantId)
        {
            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i] != null && instances[i].Id == participantId)
                {
                    return instances[i];
                }
            }

            // B12：复制体也要能被落位 / 取卡查询找到。
            for (int i = 0; i < clones.Count; i++)
            {
                if (clones[i] != null && clones[i].Id == participantId)
                {
                    return clones[i];
                }
            }

            return null;
        }

        private CharacterInstance CreateInstance(int index, CharacterBaseStats stats, int total, bool isPlayer)
        {
            var go = new GameObject("角色_" + stats.DisplayName);
            go.transform.SetParent(transform, false);

            // 六边形站位：从正上方开始顺时针。ApplyPlan 随后会按三场 1v1 重新落位。
            float angle = 90f - 360f * index / Mathf.Max(1, total);
            float radians = angle * Mathf.Deg2Rad;
            go.transform.localPosition = new Vector3(
                Mathf.Cos(radians) * spawnRadius,
                Mathf.Sin(radians) * spawnRadius,
                0f);

            CharacterInstance instance = go.AddComponent<CharacterInstance>();
            instance.Initialize(index, stats, isPlayer, roster);

            // 玩家和 AI 共用同一个运动体：AI 后续接决策时只需要写移动输入。
            go.AddComponent<CombatBody>();

            if (isPlayer && attachPlayerMotor)
            {
                go.AddComponent<PlayerMotor>();
                AbilityCaster caster = go.AddComponent<AbilityCaster>();
                caster.SetSkillRingPalette(GetSkillRingPalette());
            }
            else if (!isPlayer && attachAiBrain)
            {
                // 人机与玩家同构：同一个 AbilityCaster，只是输入来自 AIBrain 而不是 GameInput。
                AbilityCaster caster = go.AddComponent<AbilityCaster>();
                caster.SetSkillRingPalette(GetSkillRingPalette());
                go.AddComponent<Ring.AI.AIBrain>();
            }

            return instance;
        }

        private void OnDestroy()
        {
            if (mapPresenter != null && subscribedToPresenter)
            {
                mapPresenter.MapShown -= HandleMapShown;
            }

            subscribedToPresenter = false;
            instances.Clear();
            clones.Clear();
            Player = null;
            currentPlan = null;
        }

        private void OnValidate()
        {
            if (regionAnchors == null || regionAnchors.Length != BattleMaps.Count)
            {
                var resized = new Transform[BattleMaps.Count];
                if (regionAnchors != null)
                {
                    int copy = Mathf.Min(regionAnchors.Length, resized.Length);
                    for (int i = 0; i < copy; i++)
                    {
                        resized[i] = regionAnchors[i];
                    }
                }

                regionAnchors = resized;
            }
        }
    }
}
