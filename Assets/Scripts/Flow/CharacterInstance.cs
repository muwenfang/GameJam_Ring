using System;
using System.Collections.Generic;
using Ring.Abilities;
using Ring.Bells;
using Ring.Characters;
using Ring.Combat;
using UnityEngine;

namespace Ring.Flow
{
    /// <summary>
    /// 场上一个角色实例：把「基础数值资产」「钟声参与者」「血量」三件事绑在一个 GameObject 上。
    ///
    /// 战斗层：伤害统一走 DamagePipeline（防御→乘区→护盾→致死拦截），
    /// Buff/姿态/护盾汇总到 CombatantState，0.1s 采样一次 CharacterSnapshot 供逆时/回溯使用。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/角色实例 CharacterInstance")]
    public sealed class CharacterInstance : MonoBehaviour
    {
        [Header("身份")]
        [SerializeField] private int participantId;
        [SerializeField] private bool isPlayer;
        [SerializeField] private PersonaId persona = PersonaId.Swordsman;
        [Tooltip("玩家头顶显示倒三角标记（区分玩家与人机/复制体）；只对 isPlayer 生效。")]
        [SerializeField] private bool showPlayerMarker = true;
        [Tooltip("人机头顶显示「敌人 N」白字标记；只对非玩家生效，编号由 MatchSpawner 分配。")]
        [SerializeField] private bool showEnemyMarker = true;

        /// <summary>人机序号（1、2、3…），0 表示还没分配，不显示标记。</summary>
        private int enemyNumber;

        /// <summary>临时技能形象：未集齐完整人设时，使用某人设技能期间临时切到那个人设。</summary>
        private bool skillVisualActive;
        private PersonaId skillVisualPersona = PersonaId.Swordsman;

        /// <summary>最近一次构建出来的常驻皮肤，用来发现「卡牌变了但形象没刷新」的过期状态。</summary>
        private VisualSkin builtSkin;
        private bool visualBuilt;

        [Header("血量（运行时）")]
        [SerializeField] private float maxHealth = 100f;
        [SerializeField] private float currentHealth = 100f;

        private bool deathRaised;

        private AbilityLoadout loadout;
        private AbilityRuntime abilities;
        private readonly CombatantState combat = new CombatantState();
        private readonly SnapshotRing snapshots = new SnapshotRing();
        private readonly DamagePipeline damagePipeline = new DamagePipeline();

        private float combatTime;
        private float invulnerableUntil;
        private float stunResistanceUntil;
        private float controlImmuneUntil;
        private float nextSnapshotTime;
        private CombatBody body;

        /// <summary>本命人设的数值资产（身份 / 平A / 闪避来源，不参与混合改写）。</summary>
        private CharacterBaseStats identityStats;

        /// <summary>按所持特质占比混合后的运行时数值副本（未集齐时才生效）。</summary>
        private CharacterBaseStats blendedStats;

        private CharacterStatAdapter statAdapter;

        /// <summary>五个人设的数值总表，混合时按 PersonaId 反查其它人设。</summary>
        private CharacterRoster roster;

        /// <summary>B12 复制体倍率：在混合值之上再乘，1 表示本体。</summary>
        private float healthMultiplier = 1f;
        private float defenseMultiplier = 1f;

        /// <summary>死亡事件（只触发一次）。</summary>
        public event Action<CharacterInstance> Died;

        /// <summary>血量变化事件，HUD 用。</summary>
        public event Action<CharacterInstance> HealthChanged;

        public int Id
        {
            get { return participantId; }
        }

        public bool IsPlayer
        {
            get { return isPlayer; }
        }

        /// <summary>人机序号（1 起）；0 = 未分配 / 玩家。复制体继承本体的序号。</summary>
        public int EnemyNumber
        {
            get { return enemyNumber; }
        }

        /// <summary>基础数值资产（生命、防御、移速等的来源）。</summary>
        public CharacterBaseStats Stats { get; private set; }

        /// <summary>
        /// 12-03 规则：未集齐人设时按所持特质占比混合后的运行时数值；
        /// 集齐时等于完整人设的数值。供 HUD / 调试读取，不要在外部改写。
        /// </summary>
        public CharacterBaseStats BlendedStats
        {
            get { return blendedStats; }
        }

        /// <summary>钟声系统的参与者视图（手上有什么牌都在这里）。</summary>
        public BellParticipant Participant { get; private set; }

        /// <summary>
        /// 五个能力槽：特质 / 普攻 / 本我 / 自我 / 超我。
        /// 钟声只管特质与三张技能卡，普攻卡在生成时直接给，但三者都落到这一张装备表里。
        /// </summary>
        public AbilityLoadout Loadout
        {
            get { return loadout; }
        }

        /// <summary>能力运行时：冷却、叠层、限时增益、生命快照。</summary>
        public AbilityRuntime Abilities
        {
            get { return abilities; }
        }

        /// <summary>Buff/护盾/姿态聚合。</summary>
        public CombatantState Combat
        {
            get { return combat; }
        }

        /// <summary>3 秒状态快照环（0.1s 采样）。</summary>
        public SnapshotRing Snapshots
        {
            get { return snapshots; }
        }

        public CombatBody Body
        {
            get
            {
                if (body == null)
                {
                    body = GetComponent<CombatBody>();
                }

                return body;
            }
        }

        /// <summary>当前派生战斗数值（已含特质被动、限时增益、Buff 与姿态）。</summary>
        public DerivedAbilityStats Derived
        {
            get { return abilities != null ? abilities.ComputeDerived() : default(DerivedAbilityStats); }
        }

        /// <summary>移动速度（格/秒），已含「过载损耗」「风之优雅」「减速」「举盾」等修正。</summary>
        public float MoveSpeedCellsPerSecond
        {
            get
            {
                if (abilities != null)
                {
                    return abilities.ComputeDerived().MoveSpeedCellsPerSecond;
                }

                return Stats != null ? Stats.MoveSpeedCellsPerSecond : 0f;
            }
        }

        /// <summary>是否处于无敌（绝对防御、闪避无敌帧等）。</summary>
        public bool IsInvulnerable
        {
            get
            {
                if (combatTime < invulnerableUntil)
                {
                    return true;
                }

                CombatBody combatBody = Body;
                if (combatBody != null && combatBody.HasDodgeInvulnerability)
                {
                    return true;
                }

                return abilities != null && abilities.ComputeDerived().Invulnerable;
            }
        }

        /// <summary>霸体：免疫眩晕/定身/减速，但不等同于无敌。</summary>
        public bool IsControlImmune => combatTime < controlImmuneUntil;

        public PersonaId Persona
        {
            get { return Stats != null ? Stats.Persona : persona; }
        }

        public string DisplayName
        {
            get { return Participant != null ? Participant.DisplayName : name; }
        }

        public float MaxHealth
        {
            get { return maxHealth; }
        }

        public float CurrentHealth
        {
            get { return currentHealth; }
        }

        public float HealthRatio
        {
            get { return maxHealth <= 0f ? 0f : Mathf.Clamp01(currentHealth / maxHealth); }
        }

        public bool IsDead
        {
            get { return currentHealth <= 0f || deathRaised; }
        }

        /// <summary>是否已凑出一套完整人设（B13/B14 的判定口径）。</summary>
        public bool HasCompleteSet
        {
            get { return Participant != null && Participant.HasCompleteSet; }
        }

        public PersonaId CompletedPersona
        {
            get { return Participant != null ? Participant.CompletedPersona : default; }
        }

        /// <summary>
        /// 形象的「集齐」口径：五格（特质 / 普攻 / 本我 / 自我 / 超我）必须全是同一个人设，
        /// 只有这时才常驻完整人设形象。<see cref="HasCompleteSet"/> 是钟声 B13/B14 的 4 格口径
        /// （不含普攻），两件事不要混用。
        /// 普攻槽目前无法被替换（击杀奖励只收技能/特质），所以实际只有「本命人设」能凑齐五格。
        /// </summary>
        public bool HasCompletePersonaVisual
        {
            get
            {
                PersonaId persona;
                return TryGetCompletePersonaVisual(out persona);
            }
        }

        /// <summary>
        /// 直接扫 Loadout 的五张卡，找出五格同人设的那一套。
        /// 不复用 AbilityCards.TryGetCompletePersona：那条路径每次调用都会 new List，
        /// 而这里会在每帧的形象检查里被调用，必须零分配。
        /// </summary>
        private bool TryGetCompletePersonaVisual(out PersonaId persona)
        {
            persona = PersonaId.Swordsman;
            AbilityLoadout loadout = Loadout;
            if (loadout == null)
            {
                return false;
            }

            IReadOnlyList<AbilityCard> cards = loadout.Cards;
            int count = cards == null ? 0 : cards.Count;
            for (int p = 0; p < PersonaIds.Count; p++)
            {
                persona = (PersonaId)p;
                bool hasTrait = false;
                bool hasBasic = false;
                bool hasId = false;
                bool hasEgo = false;
                bool hasSuperego = false;

                for (int i = 0; i < count; i++)
                {
                    AbilityCard card = cards[i];
                    if (card.Persona != persona)
                    {
                        continue;
                    }

                    switch (card.Slot)
                    {
                        case AbilitySlot.Trait:
                            hasTrait = true;
                            break;
                        case AbilitySlot.BasicAttack:
                            hasBasic = true;
                            break;
                        case AbilitySlot.Id:
                            hasId = true;
                            break;
                        case AbilitySlot.Ego:
                            hasEgo = true;
                            break;
                        case AbilitySlot.Superego:
                            hasSuperego = true;
                            break;
                    }
                }

                if (hasTrait && hasBasic && hasId && hasEgo && hasSuperego)
                {
                    return true;
                }
            }

            persona = PersonaId.Swordsman;
            return false;
        }

        /// <summary>
        /// 特质决定的人设：手上持有哪个人设的特质，就是哪个人设。
        /// 多张特质时取最后获得的那张（夺取别人的特质立刻改变你的身份）；
        /// 一张特质都没有时退回剑士。
        /// </summary>
        public PersonaId TraitPersona
        {
            get
            {
                if (Participant != null && Participant.Traits.Count > 0)
                {
                    return Participant.Traits[Participant.Traits.Count - 1].Persona;
                }

                return PersonaId.Swordsman;
            }
        }

        /// <summary>
        /// 当前形象实际使用的人设：临时技能形象优先，否则用常驻形象。
        /// 没有专属序列帧的人设回退为剑客 id（仅为兼容保留，看形象请用 VisualSkin）。
        /// 注意：未集齐完整人设时场上是**默认形象**（<see cref="VisualSkin.Default"/>），
        /// 它不对应任何数值人设，所以「看形象」请用 <see cref="VisualSkin"/>，不要用这个属性。
        /// </summary>
        public PersonaId VisualPersona
        {
            get { return skillVisualActive ? ResolveVisualPersona(skillVisualPersona) : BaseVisualPersona; }
        }

        /// <summary>
        /// 当前挂在 Visual 上的序列帧皮肤。未集齐完整人设 → 默认形象；集齐 → 本命；
        /// 施放别人设技能期间 → 技能所属人设（时钟师没有美术，仍是默认形象）。
        /// </summary>
        public VisualSkin VisualSkin
        {
            get
            {
                if (skillVisualActive)
                {
                    return VisualSkins.Of(skillVisualPersona);
                }

                return BaseVisualSkin;
            }
        }

        /// <summary>是否正挂着默认形象（未集齐完整人设，且没有临时切形）。</summary>
        public bool IsDefaultSkin => VisualSkin == VisualSkin.Default;

        /// <summary>
        /// 常驻形象（不施放技能时的样子）：
        /// 五格没有全同人设 → 默认形象（Assets/Resources/DefaultCharacter）；
        /// 五格全同人设 → 那套人设，使用它的全套动画资源。
        /// </summary>
        public PersonaId BaseVisualPersona
        {
            get
            {
                PersonaId persona;
                if (!TryGetCompletePersonaVisual(out persona))
                {
                    return PersonaId.Swordsman;
                }

                return ResolveVisualPersona(persona);
            }
        }

        private VisualSkin BaseVisualSkin
        {
            get
            {
                PersonaId persona;
                if (!TryGetCompletePersonaVisual(out persona))
                {
                    return VisualSkin.Default;
                }

                return VisualSkins.Of(persona);
            }
        }

        /// <summary>该人设是否已有可播放的序列帧资源（决定技能要不要临时切形象）。</summary>
        public static bool HasPersonaArt(PersonaId source)
        {
            return source == PersonaId.Swordsman
                   || source == PersonaId.Spartan
                   || source == PersonaId.Ranger
                   || source == PersonaId.SteamMechanic
                   || source == PersonaId.Clockmaker;
        }

        /// <summary>当前是否正挂着「临时技能形象」。</summary>
        public bool SkillVisualActive
        {
            get { return skillVisualActive; }
        }

        public PersonaId SkillVisualPersona
        {
            get { return skillVisualPersona; }
        }

        // ---------- 运动体驱动序列帧（玩家与 AI 共用同一条链路） ----------

        /// <summary>
        /// 由 <see cref="CombatBody"/> 在移动输入变化时调用：把「是否在移动」同步给当前形象的序列帧组件。
        ///
        /// 为什么挂在运动体而不是 PlayerMotor：AI 只调用 <c>CombatBody.SetMoveInput</c> /
        /// <c>RequestJump</c>，永远走不到玩家适配层。此前跑动/跳跃分镜只挂在 PlayerMotor 上，
        /// 结果 AI 角色移动与起跳时画面完全不动（默认形象是混装时的常驻形象，最容易被看到）。
        /// </summary>
        public void NotifyVisualMoving(bool moving)
        {
            Transform visual = GetVisualTransform();
            if (visual == null)
            {
                return;
            }

            SwordsmanSpriteAnimation sword = GetEnabledComponent<SwordsmanSpriteAnimation>(visual);
            if (sword != null)
            {
                sword.SetMoving(moving);
            }

            SpartanSpriteAnimation spartan = GetEnabledComponent<SpartanSpriteAnimation>(visual);
            if (spartan != null)
            {
                spartan.SetMoving(moving);
            }

            ElfRangerSpriteAnimation ranger = GetEnabledComponent<ElfRangerSpriteAnimation>(visual);
            if (ranger != null)
            {
                ranger.SetMoving(moving);
            }

            SteamMechanicSpriteAnimation steam = GetEnabledComponent<SteamMechanicSpriteAnimation>(visual);
            if (steam != null)
            {
                steam.SetMoving(moving);
            }

            ClockmakerSpriteAnimation clockmaker = GetEnabledComponent<ClockmakerSpriteAnimation>(visual);
            if (clockmaker != null)
            {
                clockmaker.SetMoving(moving);
            }

            DefaultCharacterSpriteAnimation fallback = GetEnabledComponent<DefaultCharacterSpriteAnimation>(visual);
            if (fallback != null)
            {
                fallback.SetMoving(moving);
            }
        }

        /// <summary>由运动体在起跳成功后调用：播当前形象自己的跳跃分镜（没有该分镜的形象自动忽略）。</summary>
        public void NotifyVisualJump()
        {
            Transform visual = GetVisualTransform();
            if (visual == null)
            {
                return;
            }

            SpartanSpriteAnimation spartan = GetEnabledComponent<SpartanSpriteAnimation>(visual);
            if (spartan != null)
            {
                spartan.PlayJump();
            }

            ElfRangerSpriteAnimation ranger = GetEnabledComponent<ElfRangerSpriteAnimation>(visual);
            if (ranger != null)
            {
                ranger.PlayJump();
            }

            SteamMechanicSpriteAnimation steam = GetEnabledComponent<SteamMechanicSpriteAnimation>(visual);
            if (steam != null)
            {
                steam.PlayJump();
            }

            ClockmakerSpriteAnimation clockmaker = GetEnabledComponent<ClockmakerSpriteAnimation>(visual);
            if (clockmaker != null)
            {
                clockmaker.PlayJump();
            }

            DefaultCharacterSpriteAnimation fallback = GetEnabledComponent<DefaultCharacterSpriteAnimation>(visual);
            if (fallback != null)
            {
                fallback.PlayJump();
            }
            // 剑士没有跳跃序列帧：保持当前帧，纵向起伏交给 JumpOffset。
        }

        /// <summary>
        /// 使用某个技能前调用：五格还没有集齐同一人设时，临时切到技能所属人设的形象，
        /// 让对应动画组件（攻击/冲刺/治疗/举盾等）能够播放。
        /// 平A 也算一次技能表现：默认形象没有攻击帧，剑士平A 同样要切成剑客。
        /// 返回是否真的发生了切换。
        /// </summary>
        /// <param name="skillPersona">技能所属人设。</param>
        public bool BeginSkillVisual(PersonaId skillPersona)
        {
            // 五格同人设后直接用本命全套动画，不再为技能切形。
            if (HasCompletePersonaVisual || !HasPersonaArt(skillPersona))
            {
                return false;
            }

            VisualSkin target = VisualSkins.Of(skillPersona);

            // 已经是目标形象（常驻或临时）：不必重建，避免白拆一次动画组件。
            if (VisualSkin == target)
            {
                return false;
            }

            // 换形会取消当前组件的动作（组件本身只是被禁用）：先把还没结算的命中补发掉，
            // 避免这一次技能损失一次伤害。
            FlushVisualActionImpact();

            skillVisualActive = true;
            skillVisualPersona = skillPersona;
            BuildVisual();
            return true;
        }

        /// <summary>技能表现结束（施法回到 Idle 且动画播完）后恢复常驻形象。</summary>
        public void EndSkillVisual()
        {
            if (!skillVisualActive)
            {
                return;
            }

            skillVisualActive = false;
            BuildVisual();
        }

        /// <summary>当前形象上是否有动作动画正在播放（攻击、举盾、治疗光晕、闪避等）。</summary>
        public bool IsVisualActionActive()
        {
            Transform visual = GetVisualTransform();
            if (visual == null)
            {
                return false;
            }

            SwordsmanSpriteAnimation sword = GetEnabledComponent<SwordsmanSpriteAnimation>(visual);
            if (sword != null && sword.IsActing)
            {
                return true;
            }

            SpartanSpriteAnimation spartan = GetEnabledComponent<SpartanSpriteAnimation>(visual);
            if (spartan != null && spartan.IsActing && !spartan.IsJumping && !spartan.IsDodging)
            {
                return true;
            }

            ElfRangerSpriteAnimation ranger = GetEnabledComponent<ElfRangerSpriteAnimation>(visual);
            if (ranger != null && (ranger.IsActing || ranger.IsHaloActive))
            {
                return true;
            }

            SteamMechanicSpriteAnimation steam = GetEnabledComponent<SteamMechanicSpriteAnimation>(visual);
            if (steam != null && steam.IsActing)
            {
                return true;
            }

            ClockmakerSpriteAnimation clockmaker = GetEnabledComponent<ClockmakerSpriteAnimation>(visual);
            if (clockmaker != null && clockmaker.IsActing)
            {
                return true;
            }

            DefaultCharacterSpriteAnimation fallback = GetEnabledComponent<DefaultCharacterSpriteAnimation>(visual);
            return fallback != null && fallback.IsActing;
        }

        /// <summary>
        /// 取当前形象上处于启用状态的动画组件。
        /// 三套组件常驻在 Visual 上，只有当前形象那一套 enabled；取用必须按启用状态过滤。
        /// </summary>
        public T GetVisualComponent<T>() where T : Component
        {
            return GetEnabledComponent<T>(GetVisualTransform());
        }

        /// <summary>
        /// 有专属序列帧的人设返回自身；没有专属美术的角色退回剑士占位。
        /// </summary>
        public static PersonaId ResolveVisualPersona(PersonaId source)
        {
            switch (source)
            {
                case PersonaId.Swordsman:
                case PersonaId.Spartan:
                case PersonaId.Ranger:
                case PersonaId.SteamMechanic:
                case PersonaId.Clockmaker:
                    return source;
                default:
                    return PersonaId.Swordsman;
            }
        }

        private Transform GetVisualTransform()
        {
            Transform jumpOffset = transform.Find("JumpOffset");
            return jumpOffset != null ? jumpOffset.Find("Visual") : null;
        }

        private static T GetEnabledComponent<T>(Transform root) where T : Component
        {
            if (root == null)
            {
                return null;
            }

            T[] components = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < components.Length; i++)
            {
                T component = components[i];
                if (component == null)
                {
                    continue;
                }

                if (component is Behaviour behaviour && !behaviour.enabled)
                {
                    continue;
                }

                return component;
            }

            return null;
        }

        /// <summary>换形前补发当前组件上尚未结算的命中（闪避/取消语义除外，由组件自己判断）。</summary>
        private void FlushVisualActionImpact()
        {
            Transform visual = GetVisualTransform();
            SwordsmanSpriteAnimation sword = GetEnabledComponent<SwordsmanSpriteAnimation>(visual);
            if (sword != null)
            {
                sword.FlushPendingImpact();
            }

            SpartanSpriteAnimation spartan = GetEnabledComponent<SpartanSpriteAnimation>(visual);
            if (spartan != null)
            {
                spartan.FlushPendingImpact();
            }

            ElfRangerSpriteAnimation ranger = GetEnabledComponent<ElfRangerSpriteAnimation>(visual);
            if (ranger != null)
            {
                ranger.FlushPendingImpact();
            }

            SteamMechanicSpriteAnimation steam = GetEnabledComponent<SteamMechanicSpriteAnimation>(visual);
            if (steam != null)
            {
                steam.FlushPendingImpact();
            }

            ClockmakerSpriteAnimation clockmaker = GetEnabledComponent<ClockmakerSpriteAnimation>(visual);
            if (clockmaker != null)
            {
                clockmaker.FlushPendingImpact();
            }

            DefaultCharacterSpriteAnimation fallback = GetEnabledComponent<DefaultCharacterSpriteAnimation>(visual);
            if (fallback != null)
            {
                fallback.FlushPendingImpact();
            }
        }

        /// <summary>由生成器调用：绑定 id、数值资产与是否玩家。</summary>
        /// <param name="ownerRoster">五人设总表；提供后未集齐时才能按特质占比混合其它人设的数值。</param>
        /// <param name="cloneHealthMultiplier">B12 复制体生命倍率，混合后再乘；本体为 1。</param>
        /// <param name="cloneDefenseMultiplier">B12 复制体防御倍率，混合后再乘；本体为 1。</param>
        public void Initialize(
            int id,
            CharacterBaseStats stats,
            bool player,
            CharacterRoster ownerRoster = null,
            float cloneHealthMultiplier = 1f,
            float cloneDefenseMultiplier = 1f)
        {
            participantId = id;
            Stats = stats;
            identityStats = stats;
            roster = ownerRoster;
            healthMultiplier = Mathf.Max(0.05f, cloneHealthMultiplier);
            defenseMultiplier = Mathf.Max(0f, cloneDefenseMultiplier);
            isPlayer = player;
            persona = stats != null ? stats.Persona : PersonaId.Swordsman;
            deathRaised = false;

            blendedStats = stats != null ? stats.CreateRuntimeCopy() : null;
            maxHealth = stats != null ? stats.MaxHealth : 100f;
            currentHealth = maxHealth;

            string displayName = stats != null ? stats.DisplayName : ("角色" + id);
            gameObject.name = (player ? "玩家_" : "人机_") + displayName;
            Participant = new BellParticipant(id, displayName);

            loadout = new AbilityLoadout();
            loadout.TryAdd(new AbilityCard(persona, AbilitySlot.BasicAttack), out _);
            statAdapter = new CharacterStatAdapter(blendedStats != null ? blendedStats : stats);
            abilities = new AbilityRuntime(loadout, statAdapter);
            abilities.SetHealth(currentHealth, maxHealth);
            abilities.ExternalStats = combat;
            combat.OwnerId = id;
            combat.Reset();

            // 12-04 玩家攻击力 +20%；12-05 再 +20% → 合计 +40%（常驻倍率，不随状态过期）。
            if (isPlayer)
            {
                combat.Status.BaseDamageDealtMultiplier = CharacterBalance.PlayerOutgoingDamageMultiplier;
            }
            snapshots.Clear();
            combatTime = 0f;
            invulnerableUntil = 0f;
            stunResistanceUntil = 0f;
            controlImmuneUntil = 0f;
            nextSnapshotTime = 0f;
            RefreshLoadout();

            BuildVisual();
            CaptureSnapshot();
        }

        private void Update()
        {
            if (abilities == null)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            combatTime += deltaTime;
            abilities.Tick(deltaTime);
            combat.Tick(deltaTime, HandleDotTick);
            abilities.NotifyHealth(currentHealth);

            if (!IsDead)
            {
                // 斯巴达韧性、沉腰调息这类持续回血由运行时累计，这里统一落到身上。
                float regen = abilities.ConsumeRegen();
                if (regen > 0f)
                {
                    HealSilently(regen);
                }
            }

            if (combatTime >= nextSnapshotTime)
            {
                CaptureSnapshot();
                nextSnapshotTime = combatTime + snapshots.Interval;
            }

            // 防御性重同步：卡牌变化后如果 RefreshLoadout 没跑到（或集齐判定刚好切换），
            // 常驻皮肤会停在旧形象上——每帧比一次，发现过期就重建。
            if (visualBuilt && !skillVisualActive && VisualSkin != builtSkin)
            {
                BuildVisual();
            }
        }

        // ---------------- 伤害 ----------------

        /// <summary>兼容旧调用：无攻击者、无标签的普通伤害。</summary>
        public void TakeDamage(float rawDamage)
        {
            TakeDamage(new DamageRequest
            {
                TargetId = participantId,
                RawDamage = rawDamage,
                Tags = DamageTags.None
            });
        }

        /// <summary>
        /// 统一受击入口：防御减伤 → 造成/承受乘区 → 护盾 → 致死判定（逆时在这里拦截）。
        /// </summary>
        public DamageResult TakeDamage(DamageRequest request)
        {
            var result = new DamageResult();
            if (request == null || request.RawDamage <= 0f || IsDead)
            {
                return result;
            }

            request.TargetId = participantId;
            CharacterBaseStats baseStats = blendedStats != null ? blendedStats : Stats;

            if (abilities == null)
            {
                float plain = baseStats != null ? baseStats.MitigateDamage(request.RawDamage) : request.RawDamage;
                result.HealthDamage = Mathf.Max(0f, plain);
                currentHealth = Mathf.Max(0f, currentHealth - result.HealthDamage);
                RaiseHealthChanged();
                RaiseDamagedEvent(request, result);
                if (currentHealth <= 0f)
                {
                    RaiseDied(request.AttackerId);
                }

                return result;
            }

            DerivedAbilityStats derived = abilities.ComputeDerived();

            // 资产里的 DamageReduction 只是「基础防御」的预换算值；防御被增益/削防改动后，
            // 这里按同一策略重算，并把只来自增益的额外减伤保留下来，避免重复计算。
            float baseReduction = baseStats != null
                ? CharacterBalance.ReductionFor(Persona, baseStats.Defense)
                : 0f;
            float defenseReduction = CharacterBalance.ReductionFor(Persona, derived.Defense);
            float damageReduction = Mathf.Clamp01(
                defenseReduction + derived.DamageReduction - baseReduction);

            // 举盾只挡正面 180°：背后的攻击不能吃到姿态的 0.1 倍率。
            float incomingMultiplier = derived.DamageTakenMultiplier;
            if (IsFrontalOnlyBackHit(request))
            {
                float stanceMultiplier = combat.Stance.DamageTakenMultiplier;
                if (stanceMultiplier > 0.0001f)
                {
                    incomingMultiplier /= stanceMultiplier;
                }
            }

            var stats = new DamageStats
            {
                Defense = derived.Defense,
                DamageReduction = damageReduction,
                OutgoingMultiplier = Mathf.Max(0f, request.OutgoingMultiplier),
                IncomingMultiplier = Mathf.Max(0f, incomingMultiplier),
                Shield = combat.Shield.Amount,
                Invulnerable = IsInvulnerable
            };

            result = damagePipeline.Resolve(request, stats, currentHealth, TryInterceptLethal);
            if (result.ShieldAbsorbed > 0f)
            {
                combat.Shield.Absorb(result.ShieldAbsorbed);
            }

            if (result.HealthDamage > 0f || result.ShieldAbsorbed > 0f)
            {
                // 被护盾完全吸收也算「挨打」：调息判定与受击反馈都依赖这一下。
                combat.NotifyHit();
                ApplyKnockback(request);
            }

            if (result.Blocked)
            {
                RaiseDamagedEvent(request, result);
                return result;
            }

            if (result.HealthDamage > 0f)
            {
                currentHealth = Mathf.Max(0f, currentHealth - result.HealthDamage);
                abilities.NotifyDamageTaken(result.HealthDamage);
                abilities.NotifyHealth(currentHealth);
                RaiseHealthChanged();
            }

            RaiseDamagedEvent(request, result);

            if (currentHealth <= 0f)
            {
                RaiseDied(request.AttackerId);
            }

            return result;
        }

        private bool TryInterceptLethal()
        {
            if (abilities == null)
            {
                return false;
            }

            float restored;
            if (!abilities.TryConsumeLethalHit(out restored))
            {
                return false;
            }

            if (Persona == PersonaId.Clockmaker)
            {
                GetVisualComponent<ClockmakerSpriteAnimation>()?.PlayLethalRewindFx();
            }

            if (!Rewind(abilities.RewindSeconds, StateRestoreMode.Full))
            {
                ApplyRestoredHealth(restored);
            }

            return true;
        }

        private bool IsFrontalOnlyBackHit(DamageRequest request)
        {
            if (combat == null || !combat.Stance.IsActive)
            {
                return false;
            }

            CombatStanceSpec stance = combat.Stance.Current;
            if (stance == null || !stance.FrontalOnly)
            {
                return false;
            }

            if (request.Direction.SqrMagnitude <= CombatMath.Epsilon)
            {
                return false;
            }

            Vec2 facing = Body != null ? Body.FacingVector : Vec2.Right;
            Vec2 toSource = new Vec2(-request.Direction.X, -request.Direction.Y);
            return Vec2.Dot(toSource.Normalized, facing) < 0f;
        }

        private void ApplyKnockback(DamageRequest request)
        {
            if (request.KnockbackCells <= 0f || combat.KnockbackImmune)
            {
                return;
            }

            CombatBody combatBody = Body;
            if (combatBody == null)
            {
                return;
            }

            Vec2 direction = request.Direction;
            if (direction.SqrMagnitude <= CombatMath.Epsilon)
            {
                direction = -combatBody.FacingVector;
            }

            combatBody.ApplyKnockback(direction, request.KnockbackCells);
        }

        private void RaiseDamagedEvent(DamageRequest request, DamageResult result)
        {
            CombatEvents.RaiseDamaged(new DamageEvent(
                request.AttackerId,
                participantId,
                result.HealthDamage,
                result.ShieldAbsorbed,
                request.Tags,
                result.Killed || result.LethalIntercepted,
                result.Blocked));
        }

        private void HandleDotTick(float amount, int sourceId)
        {
            if (IsDead || amount <= 0f)
            {
                return;
            }

            TakeDamage(new DamageRequest
            {
                AttackerId = sourceId,
                TargetId = participantId,
                RawDamage = amount,
                Tags = DamageTags.DamageOverTime,
                Source = "持续伤害"
            });
        }

        // ---------------- 控制/状态 ----------------

        public bool ApplyStatus(CombatStatusSpec spec)
        {
            if (IsDead || spec == null)
            {
                return false;
            }

            combat.ApplyStatus(spec);
            return true;
        }

        /// <summary>眩晕；抗性窗口内的眩晕无效。返回是否真的晕住。</summary>
        public bool ApplyStun(float seconds, float resistanceSeconds = 1.5f)
        {
            if (seconds <= 0f || IsDead)
            {
                return false;
            }

            if (combatTime < stunResistanceUntil || IsControlImmune)
            {
                return false;
            }

            combat.ApplyStatus(CombatStatusSpec.Stun(seconds, 0));
            if (resistanceSeconds > 0f)
            {
                // 抗性窗口从眩晕结束才开始算：「眩晕后 1.5s 抗性」。
                stunResistanceUntil = combatTime + seconds + resistanceSeconds;
            }

            return true;
        }

        /// <summary>清除全部持续伤害，但保留减速/定身等其它负面（钟表师「回溯」）。</summary>
        public int CleanseDamageOverTime()
        {
            if (combat == null)
            {
                return 0;
            }

            List<string> ids = null;
            var all = combat.Status.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Kind == StatusKind.DamageOverTime)
                {
                    ids ??= new List<string>();
                    ids.Add(all[i].Id);
                }
            }

            if (ids == null)
            {
                return 0;
            }

            for (int i = 0; i < ids.Count; i++)
            {
                combat.Status.Remove(ids[i]);
            }

            return ids.Count;
        }

        public bool ApplyRoot(float seconds)
        {
            if (seconds <= 0f || IsDead || IsControlImmune)
            {
                return false;
            }

            combat.ApplyStatus(CombatStatusSpec.Root(seconds, 0));
            return true;
        }

        public bool ApplySlow(float percent, float seconds)
        {
            if (percent <= 0f || seconds <= 0f || IsDead || IsControlImmune)
            {
                return false;
            }

            combat.ApplyStatus(CombatStatusSpec.Slow(percent, seconds, 0));
            return true;
        }

        public bool ApplyVulnerability(float percent, float seconds)
        {
            if (percent <= 0f || seconds <= 0f || IsDead)
            {
                return false;
            }

            combat.ApplyStatus(CombatStatusSpec.Vulnerability(percent, seconds, 0));
            return true;
        }

        public bool ApplyDamageOverTime(string id, float tickDamage, float tickInterval, float duration, int sourceId)
        {
            if (IsDead || tickDamage <= 0f || tickInterval <= 0f || duration <= 0f)
            {
                return false;
            }

            combat.ApplyStatus(CombatStatusSpec.DamageOverTime(id, tickDamage, tickInterval, duration, sourceId));
            return true;
        }

        public int CleanseDebuffs(int max = 0)
        {
            return combat.CleanseDebuffs(max);
        }

        public void AddShield(float amount, float seconds)
        {
            if (amount <= 0f || IsDead)
            {
                return;
            }

            combat.AddShield(amount, seconds);
        }

        public void GrantInvulnerability(float seconds)
        {
            if (seconds <= 0f)
            {
                return;
            }

            invulnerableUntil = Mathf.Max(invulnerableUntil, combatTime + seconds);
        }

        public void GrantControlImmunity(float seconds)
        {
            if (seconds <= 0f)
            {
                return;
            }

            controlImmuneUntil = Mathf.Max(controlImmuneUntil, combatTime + seconds);
        }

        // ---------------- 快照/回滚 ----------------

        public CharacterSnapshot CaptureSnapshot()
        {
            var snapshot = new CharacterSnapshot
            {
                Time = combatTime,
                Health = currentHealth,
                X = transform.position.x,
                Y = transform.position.y,
                Shield = combat.Shield.Amount,
                ShieldRemaining = combat.Shield.TimeRemaining,
                Statuses = combat.Status.Capture(),
                Stance = combat.Stance.Capture(),
                Modifiers = abilities != null ? abilities.CaptureModifiers() : Array.Empty<AbilityModifierState>(),
                Valid = true
            };

            snapshots.Push(snapshot);
            return snapshot;
        }

        /// <summary>按快照回滚。PhysiologicalOnly 只回生命/Buff/护盾，Full 连坐标一起回。</summary>
        public bool Rewind(float secondsAgo, StateRestoreMode mode, float maxHeal = 0f, bool noBackslide = false)
        {
            RewindPlan plan;
            if (!RewindPlanner.TryBuild(snapshots, combatTime, secondsAgo, mode, currentHealth, maxHealth,
                    maxHeal, noBackslide, out plan))
            {
                return false;
            }

            CharacterSnapshot snapshot = plan.Snapshot;
            currentHealth = Mathf.Clamp(plan.HealthToApply, 1f, maxHealth);
            deathRaised = false;
            if (Participant != null)
            {
                Participant.IsAlive = true;
            }

            combat.Status.Restore(snapshot.Statuses);
            combat.Stance.Restore(snapshot.Stance);
            combat.Shield.Clear();
            if (snapshot.Shield > 0f)
            {
                combat.Shield.Add(snapshot.Shield, Mathf.Max(0.05f, snapshot.ShieldRemaining));
            }

            if (abilities != null)
            {
                abilities.RestoreModifiers(snapshot.Modifiers);
                abilities.SetHealth(currentHealth, maxHealth);
            }

            if (plan.RestorePosition)
            {
                transform.position = new Vector3(snapshot.X, snapshot.Y, transform.position.z);
                CombatBody combatBody = Body;
                if (combatBody != null)
                {
                    combatBody.Teleport(new Vec2(snapshot.X, snapshot.Y));
                }
            }

            RaiseHealthChanged();
            CombatEvents.RaiseStateRestored(new StateRestoredEvent(participantId, mode, secondsAgo, currentHealth));
            return true;
        }

        /// <summary>自己造成一次伤害后调用（剑意叠层等）。</summary>
        public void NotifyDamageDealt()
        {
            if (abilities != null)
            {
                abilities.NotifyDamageDealt();
            }
        }

        /// <summary>
        /// 平A 命中一个目标：结算风之优雅 / 重箭、力量眩晕计数、过载损耗蓄势击退。
        /// 返回的 BonusDamage / KnockbackCells / Stunned 由战斗层消费。
        /// </summary>
        public BasicAttackHitResult NotifyBasicAttackHit(int targetId)
        {
            return abilities != null ? abilities.NotifyBasicAttackHit(targetId) : default(BasicAttackHitResult);
        }

        /// <summary>
        /// 钟声换牌之后把「手上持有的特质与技能卡」同步进五个能力槽。
        /// 普攻槽不受影响，会在同步里保留下来；血量/位置/Buff 不重置。
        /// </summary>
        public void RefreshLoadout()
        {
            if (loadout == null || Participant == null)
            {
                return;
            }

            List<AbilityCard> rejected;
            loadout.SyncFromBellCards(Participant.Traits, Participant.Skills, out rejected);

            // 特质与普攻是同一张牌：不管上面同步下来的是哪张特质，普攻都跟着最新那张走。
            SyncBasicAttackFromTraits();

            if (rejected != null && rejected.Count > 0)
            {
                var builder = new System.Text.StringBuilder();
                for (int i = 0; i < rejected.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append('、');
                    }

                    builder.Append(rejected[i].ToDisplayName());
                }

                Debug.LogWarning("[" + DisplayName + "] 有 " + rejected.Count + " 张卡放不进能力槽：" + builder, this);
            }

            RefreshBaseStats();

            // 特质/技能变化或集齐切换都可能改变生命上限：按原血量比例同步。
            float nextMax = Mathf.Max(1f, blendedStats != null
                ? blendedStats.MaxHealth
                : (Stats != null ? Stats.MaxHealth : 100f));
            if (!Mathf.Approximately(nextMax, maxHealth))
            {
                float ratio = maxHealth > 0f ? currentHealth / maxHealth : 1f;
                maxHealth = nextMax;
                currentHealth = Mathf.Clamp(ratio * maxHealth, 1f, maxHealth);
            }

            if (abilities != null)
            {
                // 能力运行时缓存了 maxHealthOverride；不重新 SetHealth 会一直用旧的生命上限。
                abilities.SetHealth(currentHealth, maxHealth);
                abilities.NotifyHealth(currentHealth);
            }

            // 特质可能刚被夺取/重新分配：形象跟着「特质所属人设」走，这里统一刷新。
            BuildVisual();
        }

        /// <summary>
        /// 当前这张普攻属于哪个人设：跟着「最新获得的特质」走。没有特质时退回本命人设。
        /// 已经集齐完整人设时以集齐的人设为准（否则捡了别家特质会把形象/普攻从集齐人设上拽下来）。
        /// </summary>
        public PersonaId CurrentBasicAttackPersona
        {
            get
            {
                if (HasCompleteSet)
                {
                    return CompletedPersona;
                }

                if (Participant != null && Participant.Traits.Count > 0)
                {
                    return Participant.Traits[Participant.Traits.Count - 1].Persona;
                }

                return persona;
            }
        }

        /// <summary>
        /// 特质与普攻捆绑成同一张牌：普攻槽始终等于「最新特质的那张普攻」。
        /// 抢到别人的特质 → 普攻一起变成别人的；特质被夺走 → 普攻退回剩下的最新一张。
        /// </summary>
        private void SyncBasicAttackFromTraits()
        {
            if (loadout == null)
            {
                return;
            }

            PersonaId desired = CurrentBasicAttackPersona;
            AbilityCard current;
            bool hasCurrent = loadout.TryGet(AbilitySlot.BasicAttack, out current);
            if (hasCurrent && current.Persona == desired)
            {
                return;
            }

            var next = new AbilityCard(desired, AbilitySlot.BasicAttack);
            if (!next.IsValid)
            {
                return;
            }

            loadout.RemoveSlot(AbilitySlot.BasicAttack);
            if (!loadout.TryAdd(next, out _) && hasCurrent)
            {
                loadout.TryAdd(current, out _);
            }
        }

        /// <summary>
        /// 12-03 规则：未集齐人设时，基础属性 = 所持各人设特质的数量占比加权和。
        /// 集齐完整人设（B13 四格）时改用完整人设的原值；没有特质时回退本命人设。
        /// 只改数值，不改身份 / 形象 / 普攻。
        /// </summary>
        private void RefreshBaseStats()
        {
            if (blendedStats == null || Participant == null)
            {
                return;
            }

            CharacterBaseStats identity = identityStats != null ? identityStats : Stats;
            PersonaId fallbackPersona = identity != null ? identity.Persona : persona;
            CharacterStatBlock fallback = identity != null
                ? ToStatBlock(identity)
                : CharacterStatBlock.FromDocument(fallbackPersona);

            var blocks = new List<CharacterStatBlock>(PersonaIds.Count);
            var weights = new List<float>(PersonaIds.Count);

            if (Participant.HasCompleteSet)
            {
                CharacterBaseStats completed = ResolvePersonaStats(Participant.CompletedPersona);
                if (completed != null)
                {
                    blocks.Add(ToStatBlock(completed));
                    weights.Add(1f);
                }
            }
            else
            {
                IReadOnlyList<TraitCard> traits = Participant.Traits;
                for (int i = 0; i < traits.Count; i++)
                {
                    CharacterBaseStats source = ResolvePersonaStats(traits[i].Persona);
                    if (source == null)
                    {
                        continue;
                    }

                    blocks.Add(ToStatBlock(source));
                    weights.Add(1f);
                }
            }

            if (blocks.Count == 0)
            {
                blocks.Add(fallback);
                weights.Add(1f);
            }

            CharacterStatBlock mixed = CharacterStatBlock.Blend(blocks, weights, fallback);
            float mixedDefense = mixed.Defense * defenseMultiplier;
            float mixedReduction = mixed.DamageReduction;
            if (!Mathf.Approximately(defenseMultiplier, 1f))
            {
                // 复制体防御打折后减伤要按折扣后的防御重算，不能沿用本体的折算值。
                mixedReduction = CharacterBalance.ReductionFor(mixed.Persona, mixedDefense);
            }

            blendedStats.ApplyBlendedValues(
                mixed.MaxHealth * healthMultiplier,
                mixedDefense,
                mixedReduction,
                mixed.Speed,
                mixed.MoveSpeedCellsPerSecond,
                mixed.JumpHeightCells,
                mixed.AttackIntervalSeconds);

            if (statAdapter != null)
            {
                statAdapter.SetSource(blendedStats);
            }
        }

        /// <summary>按人设反查数值资产：优先总表，其次本命人设自己的资产。</summary>
        private CharacterBaseStats ResolvePersonaStats(PersonaId target)
        {
            CharacterBaseStats found;
            if (roster != null && roster.TryGet(target, out found) && found != null)
            {
                return found;
            }

            if (identityStats != null && identityStats.Persona == target)
            {
                return identityStats;
            }

            return null;
        }

        private static CharacterStatBlock ToStatBlock(CharacterBaseStats stats)
        {
            return new CharacterStatBlock(
                stats.Persona,
                stats.MaxHealth,
                stats.Defense,
                stats.DamageReduction,
                stats.Speed,
                stats.MoveSpeedCellsPerSecond,
                stats.JumpHeightCells,
                stats.AttackIntervalSeconds);
        }

        /// <summary>发放当前该有的普攻卡（特质与普攻捆绑：跟着最新特质 / 集齐人设走，不一定是本命）。</summary>
        public void GrantBasicAttack()
        {
            if (loadout == null)
            {
                return;
            }

            loadout.RemoveSlot(AbilitySlot.BasicAttack);
            loadout.TryAdd(new AbilityCard(CurrentBasicAttackPersona, AbilitySlot.BasicAttack), out _);
        }

        private void ApplyRestoredHealth(float restored)
        {
            currentHealth = Mathf.Clamp(restored, 1f, maxHealth);
            deathRaised = false;
            if (Participant != null)
            {
                Participant.IsAlive = true;
            }

            if (abilities != null)
            {
                abilities.NotifyHealth(currentHealth);
            }

            RaiseHealthChanged();
        }

        private void HealSilently(float amount)
        {
            if (IsDead || amount <= 0f)
            {
                return;
            }

            float next = Mathf.Min(maxHealth, currentHealth + amount);
            if (Mathf.Abs(next - currentHealth) < 0.01f)
            {
                currentHealth = next;
                return;
            }

            currentHealth = next;
            if (abilities != null)
            {
                abilities.NotifyHealth(currentHealth);
            }

            RaiseHealthChanged();
        }

        public void Heal(float amount)
        {
            if (IsDead || amount <= 0f)
            {
                return;
            }

            float before = currentHealth;
            currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
            abilities?.NotifyHealth(currentHealth);
            RaiseHealthChanged();
            CombatEvents.RaiseHealed(new HealEvent(0, participantId, currentHealth - before));
        }

        /// <summary>直接判死（B11 回血、演示脚本、剧情处决都用这个）。</summary>
        public void Kill()
        {
            if (IsDead)
            {
                return;
            }

            currentHealth = 0f;
            RaiseHealthChanged();
            RaiseDied(0);
        }

        /// <summary>总表里没有指定人设时，把已经生成的角色提升为玩家（换色 + 改名）。</summary>
        public void PromoteToPlayer()
        {
            if (isPlayer)
            {
                return;
            }

            isPlayer = true;
            gameObject.name = "玩家_" + DisplayName;
            BuildVisual();
        }

        /// <summary>
        /// B8：普通阶段阵亡只是「被重新分配到某个区域并恢复满血」，不是淘汰。
        /// </summary>
        public void Revive()
        {
            currentHealth = maxHealth;
            deathRaised = false;
            if (Participant != null)
            {
                Participant.IsAlive = true;
                Participant.IsInPlay = true;
            }

            combat.Reset();
            snapshots.Clear();
            combatTime = 0f;
            invulnerableUntil = 0f;
            stunResistanceUntil = 0f;
            controlImmuneUntil = 0f;
            nextSnapshotTime = 0f;

            if (abilities != null)
            {
                // 满血重新分配：冷却、增益、叠层、计数与生命快照一起清掉。
                abilities.Reset(maxHealth, maxHealth);
            }

            RefreshLoadout();
            RaiseHealthChanged();
            CaptureSnapshot();
        }

        public void Despawn()
        {
            if (Application.isPlaying)
            {
                Destroy(gameObject);
            }
            else
            {
                DestroyImmediate(gameObject);
            }
        }

        private void RaiseDied(int killerId)
        {
            if (deathRaised)
            {
                return;
            }

            deathRaised = true;
            if (Participant != null)
            {
                Participant.IsAlive = false;
            }

            CombatEvents.RaiseDied(new DeathEvent(participantId, killerId));
            if (Died != null)
            {
                Died(this);
            }
        }

        private void RaiseHealthChanged()
        {
            if (HealthChanged != null)
            {
                HealthChanged(this);
            }
        }

        // ---------- 视觉构建（集齐前默认形象 → 技能临时形象；集齐后本命全套） ----------

        private void BuildVisual()
        {
            // 跳跃需要一个单独的父节点做纵向偏移：SwordsmanSpriteAnimation 会每帧覆写
            // Visual.localPosition 做脚底对齐，直接改 Visual 会被它顶掉。
            Transform jumpOffset = transform.Find("JumpOffset");
            if (jumpOffset == null)
            {
                var offsetGo = new GameObject("JumpOffset");
                offsetGo.transform.SetParent(transform, false);
                jumpOffset = offsetGo.transform;
            }

            Transform visual = jumpOffset.Find("Visual");
            GameObject go;
            if (visual == null)
            {
                go = new GameObject("Visual");
                go.transform.SetParent(jumpOffset, false);
            }
            else
            {
                go = visual.gameObject;
            }

            var renderer = go.GetComponent<SpriteRenderer>();
            if (renderer == null)
            {
                renderer = go.AddComponent<SpriteRenderer>();
            }

            renderer.sortingOrder = isPlayer ? 10 : 5;

            // 形象规则：
            // 1) 五格（特质/普攻/本我/自我/超我）没有全同人设：常驻默认形象（DefaultCharacter，
            //    待机/移动/跳跃/闪避），放技能时由 BeginSkillVisual 临时切形；
            // 2) 五格全同人设：常驻该人设，直接使用全套动画资源。
            // 颜色、尺寸与脚底对齐全部交给动画组件接管，这里不能再套占位色块。
            VisualSkin target = VisualSkin;
            RefreshVisualAnimation(go, target);
            builtSkin = target;
            visualBuilt = true;

            // 头顶标记要等 Visual 建好之后再挂：PlayerMarker 建子物体、载入 Sprite 都依赖 Visual 已就位。
            RefreshMarker();
        }

        /// <summary>
        /// 由 MatchSpawner 在开局统一编号：非玩家按出场顺序拿 1、2、3…。
        /// 复制体由 SpawnClone 直接继承本体序号。
        /// </summary>
        public void SetEnemyNumber(int number)
        {
            enemyNumber = Mathf.Max(0, number);
            RefreshMarker();
        }

        /// <summary>
        /// 头顶标记：玩家挂倒三角（<see cref="PlayerMarker"/>），人机挂「敌人 N」白字（<see cref="EnemyMarker"/>），
        /// 两者共用同一高度。形象重建 / 身份变化（PromoteToPlayer）后调用一次，让标记重新抓引用。
        /// </summary>
        private void RefreshMarker()
        {
            bool wantPlayer = isPlayer && showPlayerMarker;
            bool wantEnemy = !isPlayer && showEnemyMarker && enemyNumber > 0;

            PlayerMarker playerMarker = GetComponent<PlayerMarker>();
            if (!wantPlayer)
            {
                if (playerMarker != null)
                {
                    playerMarker.enabled = false;
                }
            }
            else
            {
                if (playerMarker == null)
                {
                    playerMarker = gameObject.AddComponent<PlayerMarker>();
                }

                playerMarker.enabled = true;
                playerMarker.Rebind();
            }

            EnemyMarker enemyMarker = GetComponent<EnemyMarker>();
            if (!wantEnemy)
            {
                if (enemyMarker != null)
                {
                    enemyMarker.enabled = false;
                }
            }
            else
            {
                if (enemyMarker == null)
                {
                    enemyMarker = gameObject.AddComponent<EnemyMarker>();
                }

                enemyMarker.enabled = true;
                enemyMarker.Configure(enemyNumber);
                enemyMarker.Rebind();
            }
        }

        /// <summary>
        /// 让 Visual 上只有目标形象的序列帧组件处于启用状态，并刷新它的当前帧。
        /// 组件不销毁、只切换 enabled：
        /// 1) 同一帧内连续换形（技能连发）不会撞上 DisallowMultipleComponent 的延迟销毁；
        /// 2) 不必每次换形都重新 AddComponent（会重新 Load 帧资源），换形开销只剩状态切换。
        /// </summary>
        private void RefreshVisualAnimation(GameObject visual, VisualSkin target)
        {
            Transform visualTransform = visual.transform;
            var sword = visualTransform.GetComponent<SwordsmanSpriteAnimation>();
            var spartan = visualTransform.GetComponent<SpartanSpriteAnimation>();
            var ranger = visualTransform.GetComponent<ElfRangerSpriteAnimation>();
            var steam = visualTransform.GetComponent<SteamMechanicSpriteAnimation>();
            var clockmaker = visualTransform.GetComponent<ClockmakerSpriteAnimation>();
            var fallback = visualTransform.GetComponent<DefaultCharacterSpriteAnimation>();

            if (sword != null && target != VisualSkin.Swordsman)
            {
                // 先停动作再禁用：禁用组件不会停协程，旧动作仍会继续写渲染器。
                sword.CancelAction();
                sword.enabled = false;
            }

            if (spartan != null && target != VisualSkin.Spartan)
            {
                spartan.CancelAction();
                spartan.enabled = false;
            }

            if (ranger != null && target != VisualSkin.Ranger)
            {
                ranger.StopHalo();
                ranger.CancelAction();
                ranger.enabled = false;
            }

            if (steam != null && target != VisualSkin.SteamMechanic)
            {
                steam.CancelAction();
                steam.enabled = false;
            }

            if (clockmaker != null && target != VisualSkin.Clockmaker)
            {
                clockmaker.CancelAction();
                clockmaker.enabled = false;
            }

            if (fallback != null && target != VisualSkin.Default)
            {
                fallback.CancelAction();
                fallback.enabled = false;
            }

            switch (target)
            {
                case VisualSkin.Spartan:
                    if (spartan == null)
                    {
                        // AddComponent 会立即触发 Awake，由组件自己加载帧并套用脚底对齐。
                        visual.AddComponent<SpartanSpriteAnimation>();
                    }
                    else
                    {
                        spartan.enabled = true;
                        spartan.RefreshVisual();
                    }

                    return;

                case VisualSkin.Ranger:
                    if (ranger == null)
                    {
                        visual.AddComponent<ElfRangerSpriteAnimation>();
                    }
                    else
                    {
                        ranger.enabled = true;
                        ranger.RefreshVisual();
                    }

                    return;

                case VisualSkin.SteamMechanic:
                    if (steam == null)
                    {
                        visual.AddComponent<SteamMechanicSpriteAnimation>();
                    }
                    else
                    {
                        steam.enabled = true;
                        steam.RefreshVisual();
                    }

                    return;

                case VisualSkin.Clockmaker:
                    if (clockmaker == null)
                    {
                        visual.AddComponent<ClockmakerSpriteAnimation>();
                    }
                    else
                    {
                        clockmaker.enabled = true;
                        clockmaker.RefreshVisual();
                    }

                    return;

                case VisualSkin.Swordsman:
                    if (sword == null)
                    {
                        visual.AddComponent<SwordsmanSpriteAnimation>();
                    }
                    else
                    {
                        sword.enabled = true;
                        sword.RefreshVisual();
                    }

                    return;

                default:
                    if (fallback == null)
                    {
                        visual.AddComponent<DefaultCharacterSpriteAnimation>();
                    }
                    else
                    {
                        fallback.enabled = true;
                        fallback.RefreshVisual();
                    }

                    return;
            }
        }

        /// <summary>各人设一个辨识色，玩家额外加亮。</summary>
        public static Color GetPersonaColor(PersonaId persona, bool player)
        {
            Color color;
            switch (persona)
            {
                case PersonaId.Swordsman: color = new Color(0.42f, 0.60f, 0.86f); break;
                case PersonaId.SteamMechanic: color = new Color(0.85f, 0.55f, 0.25f); break;
                case PersonaId.Spartan: color = new Color(0.78f, 0.30f, 0.28f); break;
                case PersonaId.Ranger: color = new Color(0.40f, 0.72f, 0.44f); break;
                case PersonaId.Clockmaker: color = new Color(0.62f, 0.45f, 0.80f); break;
                default: color = Color.gray; break;
            }

            return player ? Color.Lerp(color, Color.white, 0.35f) : color;
        }
    }
}
