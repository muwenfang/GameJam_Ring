using System.Collections;
using System.Collections.Generic;
using Ring.Abilities;
using Ring.Audio;
using Ring.Bells;
using Ring.Characters;
using Ring.Combat;
using Ring.Inputs;
using Ring.Maps;
using UnityEngine;

namespace Ring.Flow
{
    /// <summary>
    /// 把按键接到五个能力槽，并用统一的格坐标命中判定结算：
    /// 矩形/扇形/圆即时判定、直线弹道、折返弹、冲刺、状态与姿态。
    /// 数值仍由 <see cref="AbilityRuntime"/> 派生，本类不自己改任何属性。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterInstance))]
    [AddComponentMenu("钟声/玩家技能 AbilityCaster")]
    public sealed class AbilityCaster : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("一格对应多少世界单位。当前战斗核心按 1 格 = 1 世界单位。")]
        private float unitsPerCell = 1f;

        [SerializeField]
        [Tooltip("是否允许鼠标左键打出一次平A。")]
        private bool enableBasicAttack = true;

        [SerializeField]
        [Tooltip("是否把施放与命中结果打印到 Console。")]
        private bool logCasts = true;

        /// <summary>
        /// 无动画增益技能的光圈调色板。由 MatchSpawner 注入同一份实例，
        /// 因此运行中在 Inspector 改 MatchSpawner 的颜色会立刻作用到所有角色。
        /// </summary>
        private SkillRingPalette skillRingColors;

        /// <summary>注入光圈调色板；颜色按「技能所属人设」查，不按施法者形象查。</summary>
        public void SetSkillRingPalette(SkillRingPalette palette)
        {
            skillRingColors = palette;
        }

        /// <summary>
        /// 一格对应的世界单位。地图按 25×12 铺满视口时由落位层写入（约 0.83）；
        /// 射程、命中形状、弹道距离都吃这个值，必须和 CombatBody 保持一致。
        /// </summary>
        public void SetUnitsPerCell(float units)
        {
            unitsPerCell = units > 0f ? units : 1f;
        }

        // ---- AI 瞄准覆盖 ----
        // 玩家施法的方向来自角色朝向（不读鼠标）；AI 没有玩家那套 A/D 朝向，
        // 因此由大脑显式指定一个左右方向。
        private bool hasAiAim;
        private float aiAimSign = 1f;

        /// <summary>AI 专用：把技能方向锁成左右单位向量（玩家方向来自角色朝向）。</summary>
        public void SetAiAim(float sign)
        {
            hasAiAim = true;
            aiAimSign = sign >= 0f ? 1f : -1f;
        }

        public void ClearAiAim()
        {
            hasAiAim = false;
        }

        public bool HasAiAim
        {
            get { return hasAiAim; }
        }

        private CharacterInstance instance;
        private CombatBody body;
        private readonly ProjectileWorld projectiles = new ProjectileWorld();
        private readonly List<CombatTargetInfo> targetBuffer = new List<CombatTargetInfo>(8);
        private readonly List<int> hitBuffer = new List<int>(8);

        private SwordsmanSpriteAnimation swordAnimation;
        private SpartanSpriteAnimation spartanAnimation;
        private ElfRangerSpriteAnimation rangerAnimation;
        private SteamMechanicSpriteAnimation steamAnimation;
        private ClockmakerSpriteAnimation clockmakerAnimation;
        private DefaultCharacterSpriteAnimation defaultAnimation;
        private SwordsmanSwordDomain swordDomain;
        private readonly List<int> resolvedTargets = new List<int>(8);
        private Sprite[] arrowFrames;
        private bool arrowFramesLoaded;
        private float projectileTime;
        private readonly Dictionary<ProjectileState, ProjectileView> projectileViews =
            new Dictionary<ProjectileState, ProjectileView>();

        public int ActiveProjectileCount => projectiles.Count;

        // ---------------- 施法时序（前摇 → 生效 → 后摇） ----------------
        // 以前 WindupSeconds 只用于推算状态时长：有序列帧的人设按命中帧结算，
        // 没有对应动画的人设（或纯自身增益）在按下第 0 帧就结算，且前摇期间还能自由走位。
        // 这里把「前摇 / 生效 / 后摇」变成统一门控，动画命中帧只是前摇的一种表现方式。

        private const float CastRecoverySeconds = 0.2f;
        private const float InterruptedRecoverySeconds = 0.15f;

        private enum CastPhase
        {
            Idle = 0,
            Windup = 1,
            Recovery = 2
        }

        private CastPhase castPhase;
        private int castSerial;
        private float castWindupSeconds;
        private float castElapsed;
        private float recoveryRemaining;
        private Coroutine windupRoutine;
        private AbilitySlot activeCastSlot = AbilitySlot.Id;
        private string activeCastName = string.Empty;
        private bool castEffectResolved;
        private bool castInterruptible;
        private bool subscribedToDamage;

        /// <summary>是否挂着「逆时」回滚事件（致死一击被撤销时的音效）。</summary>
        private AbilityRuntime rewoundSource;

        /// <summary>本组件是否正握着移动锁（用于动画播完后精确释放）。</summary>
        private bool castMovementLocked;

        /// <summary>这一轮施法是否点亮了游侠治疗光晕（光晕比治疗分镜长，必须一起等完）。</summary>
        private bool castWaitsForHalo;

        /// <summary>移动锁已经握了多久；超过 CastLockWatchdogSeconds 就强制解锁，防止动画卡死把人永久钉住。</summary>
        private float castLockHeldSeconds;

        private const float CastLockWatchdogSeconds = 2.5f;

        /// <summary>小到这个量级的帧时长只可能是暂停（timeScale=0），不能用来推进冲刺位移。</summary>
        private const float MinDashStepSeconds = 0.0001f;

        /// <summary>前摇中：输入已锁、伤害尚未落地。</summary>
        public bool IsCasting => castPhase == CastPhase.Windup;

        /// <summary>后摇中：伤害已结算，但还不能接下一个动作。</summary>
        public bool IsRecovering => castPhase == CastPhase.Recovery;

        /// <summary>前摇或后摇中，平A / 技能都应被拒绝。</summary>
        public bool IsActionLocked => castPhase != CastPhase.Idle;

        /// <summary>当前动作名，供 HUD / 调试读取。</summary>
        public string ActiveCastName => activeCastName;

        /// <summary>前摇进度（0-1），已按攻速缩放。</summary>
        public float CastProgress01 => castPhase == CastPhase.Windup && castWindupSeconds > 0.0001f
            ? Mathf.Clamp01(castElapsed / castWindupSeconds)
            : 0f;

        private void Awake()
        {
            instance = GetComponent<CharacterInstance>();
            body = GetComponent<CombatBody>();
        }

        private void OnEnable()
        {
            if (instance == null)
            {
                instance = GetComponent<CharacterInstance>();
            }

            // 「逆时」是特质，不经过 Cast()：致死一击被撤销的那一刻在这里发声。
            EnsureRewindSubscription();
        }

        /// <summary>
        /// 订阅「逆时」回滚事件。能力运行时由 <c>CharacterInstance.Initialize</c> 在 Awake 之后才创建，
        /// 所以不能只在 OnEnable 里订阅一次；Update 里比对引用，换了运行时（重开局/重建）会重新挂上。
        /// </summary>
        private void EnsureRewindSubscription()
        {
            AbilityRuntime current = instance != null ? instance.Abilities : null;
            if (current == rewoundSource)
            {
                return;
            }

            if (rewoundSource != null)
            {
                rewoundSource.Rewound -= HandleRewound;
            }

            rewoundSource = current;
            if (rewoundSource != null)
            {
                rewoundSource.Rewound += HandleRewound;
            }
        }

        /// <summary>逆时抵消致死一击：表盘回拨音。</summary>
        private void HandleRewound()
        {
            SfxPlayer.Play(SfxCue.SkillClockReverse, instance != null && instance.IsPlayer ? 0.9f : 0.6f);
        }

        private void Update()
        {
            if (instance == null)
            {
                return;
            }

            EnsureRewindSubscription();

            // 弹道属于世界，不随施法者死亡而冻结。
            if (projectiles.Count > 0)
            {
                FollowOwnerForReturningProjectiles();
                projectileTime += Time.deltaTime;
                projectiles.Tick(Time.deltaTime, BuildTargetInfos(), HandleProjectileHit);
            }

            SyncProjectileViews();

            if (instance.IsDead)
            {
                AbortCastOnDeath();
                return;
            }

            TickCastState(Time.deltaTime);
            TickSkillVisual();
            TickCastMovementLock();

            GameInput input = GameInput.Instance;
            // AbilityCaster 也可能被场景里的旧对象或 AI 挂载；全局玩家输入只由玩家消费。
            // 非玩家仍会在上方推进自己已有的弹道与持续效果。
            if (input == null || !instance.IsPlayer)
            {
                return;
            }

            if (input.SkillPressed((int)SkillTier.Id))
            {
                Cast(AbilitySlot.Id);
            }

            if (input.SkillPressed((int)SkillTier.Ego))
            {
                Cast(AbilitySlot.Ego);
            }

            if (input.SkillPressed((int)SkillTier.Superego))
            {
                Cast(AbilitySlot.Superego);
            }

            if (enableBasicAttack && input.AttackPressed)
            {
                BasicAttack();
            }
        }

        // ---------------- 施法时序 ----------------

        /// <summary>前摇开始：锁住玩家输入并登记这一轮施法的序号。</summary>
        private void BeginCastSession(AbilityActivation activation, AbilitySlot slot)
        {
            castSerial++;
            castPhase = CastPhase.Windup;
            activeCastSlot = slot;
            activeCastName = activation.Definition != null
                ? activation.Definition.ToDisplayName()
                : slot.ToDisplayName();
            castEffectResolved = false;
            castInterruptible = true;
            castWindupSeconds = EffectiveWindup(activation);
            castElapsed = 0f;
            recoveryRemaining = 0f;
            castWaitsForHalo = false;

            // 移动锁一直持续到整段施法动画播完（见 TickCastMovementLock），
            // 命中帧只结束前摇，不能在收招动作还在播时就恢复走位。
            LockMovementForCast();

            EnsureDamageSubscription();
        }

        /// <summary>前摇时长按攻速缩放；0 表示这一招没有前摇（纯自身增益）。</summary>
        private float EffectiveWindup(AbilityActivation activation)
        {
            float windup = Mathf.Max(0f, activation.WindupSeconds);
            float actionSpeed = instance != null ? instance.Derived.ActionSpeedMultiplier : 1f;
            return actionSpeed > 0.01f ? windup / actionSpeed : windup;
        }

        /// <summary>
        /// 给「生效」加一道序号与阶段校验：前摇被打断后，动画命中帧 / 计时协程即使晚到也会被丢弃。
        /// 校验通过时先标记已结算，再执行效果，避免效果自身反弹的伤害把这一招打断。
        /// </summary>
        private System.Action GuardEffect(int serial, System.Action effect)
        {
            return () =>
            {
                if (serial != castSerial || castPhase != CastPhase.Windup || castEffectResolved)
                {
                    return;
                }

                castEffectResolved = true;
                try
                {
                    effect?.Invoke();
                }
                finally
                {
                    FinishCastSession(serial);
                }
            };
        }

        /// <summary>没有可用动画命中帧时，用 WindupSeconds 计时结算（仍受攻速缩放）。</summary>
        private void ScheduleTimedResolve(int serial, float windupSeconds, System.Action action)
        {
            float seconds = Mathf.Max(0f, windupSeconds);
            float actionSpeed = instance != null ? instance.Derived.ActionSpeedMultiplier : 1f;
            if (actionSpeed > 0.01f)
            {
                seconds /= actionSpeed;
            }

            if (seconds <= 0.0001f)
            {
                action?.Invoke();
                return;
            }

            windupRoutine = StartCoroutine(WindupRoutine(serial, seconds, action));
        }

        private IEnumerator WindupRoutine(int serial, float seconds, System.Action action)
        {
            yield return new WaitForSeconds(seconds);
            windupRoutine = null;
            if (serial != castSerial || castPhase != CastPhase.Windup)
            {
                yield break;
            }

            action?.Invoke();
        }

        /// <summary>生效 → 后摇。只处理当前这一轮施法，旧轮次的回调直接忽略。</summary>
        private void FinishCastSession(int serial)
        {
            if (serial != castSerial || castPhase != CastPhase.Windup)
            {
                return;
            }

            if (windupRoutine != null)
            {
                StopCoroutine(windupRoutine);
                windupRoutine = null;
            }

            castEffectResolved = true;
            castPhase = CastPhase.Recovery;
            recoveryRemaining = CastRecoverySeconds;
            UnsubscribeDamage();
            // 这里不释放移动锁：生效帧通常只是动作中段，收招动画播完才由
            // TickCastMovementLock 放行，避免边走边取消收招姿态。
        }

        /// <summary>受击打断：前摇作废、命中不落地、冷却不返还。</summary>
        private void InterruptCast()
        {
            if (castPhase != CastPhase.Windup || !castInterruptible || castEffectResolved)
            {
                return;
            }

            string interruptedName = activeCastName;
            castSerial++; // 让在途的动画命中帧 / 计时回调全部作废
            if (windupRoutine != null)
            {
                StopCoroutine(windupRoutine);
                windupRoutine = null;
            }

            CancelCasterAction();
            castEffectResolved = true;
            castPhase = CastPhase.Recovery;
            recoveryRemaining = InterruptedRecoverySeconds;
            UnsubscribeDamage();
            // 受击打断会 CancelCasterAction()，动画已不存在，可以立刻恢复移动。
            ReleaseMovementLock();

            instance.Abilities?.CancelCast();

            if (logCasts)
            {
                Debug.Log("[技能] " + interruptedName + " 被受击打断（前摇作废，冷却不返还）", this);
            }
        }

        private void HandleDamaged(DamageEvent evt)
        {
            if (instance == null || evt.TargetId != instance.Id)
            {
                return;
            }

            if (castPhase != CastPhase.Windup || !castInterruptible || castEffectResolved)
            {
                return;
            }

            // 持续伤害不打断读条，避免中一发毒就永远放不出技能。
            if (DamageTags.Has(evt.Tags, DamageTags.DamageOverTime))
            {
                return;
            }

            // 完全免疫且没有消耗护盾：这次受击不构成打断。
            if (evt.Blocked && evt.Absorbed <= 0f)
            {
                return;
            }

            if (evt.Amount <= 0f && evt.Absorbed <= 0f)
            {
                return;
            }

            InterruptCast();
        }

        private void TickCastState(float deltaTime)
        {
            if (castPhase == CastPhase.Windup)
            {
                castElapsed += deltaTime;
                return;
            }

            if (castPhase != CastPhase.Recovery)
            {
                return;
            }

            recoveryRemaining -= deltaTime;
            if (recoveryRemaining <= 0f)
            {
                castPhase = CastPhase.Idle;
                castEffectResolved = false;
                activeCastName = string.Empty;
            }
        }

        private void LockMovementForCast()
        {
            castMovementLocked = true;
            castLockHeldSeconds = 0f;
            if (body != null)
            {
                body.SetMovementLocked(true);
            }
        }

        private void ReleaseMovementLock()
        {
            if (!castMovementLocked)
            {
                return;
            }

            castMovementLocked = false;
            castWaitsForHalo = false;
            if (body != null)
            {
                body.SetMovementLocked(false);
            }
        }

        /// <summary>
        /// 整段施法动画播完才恢复移动：命中帧只结束前摇，收招帧仍属于这次施法。
        /// 后摇计时只限制「不能接下一个动作」，不提前放行移动。
        /// 解锁条件依赖序列帧动画自然播完，所以额外加看门狗：动画协程万一卡住，
        /// 玩家会永远动不了也放不出技能（只能靠死亡解锁），这里兜底强制恢复。
        /// </summary>
        private void TickCastMovementLock()
        {
            if (!castMovementLocked)
            {
                return;
            }

            castLockHeldSeconds += Time.deltaTime;

            if (castLockHeldSeconds < CastLockWatchdogSeconds)
            {
                if (castPhase == CastPhase.Windup)
                {
                    return;
                }

                if (IsCastAnimationPlaying())
                {
                    return;
                }

                ReleaseMovementLock();
                return;
            }

            Debug.LogWarning("[技能] 移动锁超过 " + CastLockWatchdogSeconds + "s 未释放，强制解锁：" + activeCastName, this);
            if (windupRoutine != null)
            {
                StopCoroutine(windupRoutine);
                windupRoutine = null;
            }

            castPhase = CastPhase.Idle;
            castEffectResolved = false;
            CancelCasterAction();
            ReleaseMovementLock();
        }

        /// <summary>
        /// 是否有属于这次施法的序列帧动作还在播。
        /// 游侠「自然恩赐」的治疗分镜只有 0.8s，但光晕会亮 1.5s；这轮施法点亮了光晕时
        /// 必须把光晕也算进动作，否则分镜一结束就会提前解锁。
        /// 斯巴达举满盾后是可移动的持续姿态，不把角色钉在原地（抬盾阶段仍算动作）。
        /// </summary>
        private bool IsCastAnimationPlaying()
        {
            SwordsmanSpriteAnimation swordsman = SwordAnimation;
            if (swordsman != null && swordsman.IsActing)
            {
                return true;
            }

            SpartanSpriteAnimation spartan = SpartanAnimation;
            if (spartan != null)
            {
                if (spartan.IsShielding)
                {
                    // 抬盾 → 举满期间不能走；举满后按姿态移速（0.5×）缓慢移动。
                    return !spartan.IsShieldRaised;
                }

                if (spartan.IsActing)
                {
                    return true;
                }
            }

            ElfRangerSpriteAnimation ranger = RangerAnimation;
            if (ranger != null && (ranger.IsActing || (castWaitsForHalo && ranger.IsHaloActive)))
            {
                return true;
            }

            SteamMechanicSpriteAnimation steam = SteamAnimation;
            if (steam != null && steam.IsActing)
            {
                return true;
            }

            ClockmakerSpriteAnimation clockmaker = ClockmakerAnimation;
            if (clockmaker != null && clockmaker.IsActing)
            {
                return true;
            }

            DefaultCharacterSpriteAnimation fallback = DefaultAnimation;
            return fallback != null && fallback.IsActing;
        }

        private void OnDestroy()
        {
            ClearProjectileViews();

            // 剑域是独立根节点，不随角色销毁；角色退场 / 重开局时由这里收尾。
            if (swordDomain != null)
            {
                Destroy(swordDomain.gameObject);
                swordDomain = null;
            }
        }

        /// <summary>
        /// 清掉本施法者持有的全部弹道视觉。视图挂在角色节点下，角色销毁时理论上会一起走；
        /// 但重开局是「帧末 Destroy」，同帧内旧视图仍会被同步一遍，显式清理可以避免跨局闪一帧残影。
        /// </summary>
        private void ClearProjectileViews()
        {
            foreach (KeyValuePair<ProjectileState, ProjectileView> pair in projectileViews)
            {
                if (pair.Value != null) Destroy(pair.Value.gameObject);
            }

            projectileViews.Clear();
        }

        private void AbortCastOnDeath()
        {
            if (castPhase == CastPhase.Idle && !subscribedToDamage)
            {
                // 后摇已结束、但收招动画可能还没播完：死亡也必须把移动锁放掉，
                // 否则尸体 / 复活后的角色会一直保持锁定。
                ReleaseMovementLock();
                instance?.EndSkillVisual();
                return;
            }

            castSerial++;
            if (windupRoutine != null)
            {
                StopCoroutine(windupRoutine);
                windupRoutine = null;
            }

            CancelCasterAction();
            UnsubscribeDamage();
            castPhase = CastPhase.Idle;
            castEffectResolved = false;
            recoveryRemaining = 0f;
            ReleaseMovementLock();

            // 死亡后立即回到常驻形象：否则尸体会一直停在被临时换上的技能人设上。
            instance?.EndSkillVisual();
        }

        /// <summary>
        /// 未集齐完整人设时，技能结束后恢复常驻形象。
        /// 必须等施法回到 Idle 且当前动画（举盾/治疗光晕/攻击）播完，否则动画会被拦腰截断。
        /// </summary>
        private void TickSkillVisual()
        {
            if (instance == null || !instance.SkillVisualActive)
            {
                return;
            }

            if (castPhase != CastPhase.Idle || instance.IsVisualActionActive())
            {
                return;
            }

            instance.EndSkillVisual();
        }

        private void CancelCasterAction()
        {
            SwordAnimation?.CancelAction();
            SpartanAnimation?.CancelAction();
            RangerAnimation?.CancelAction();
            SteamAnimation?.CancelAction();
            ClockmakerAnimation?.CancelAction();
            DefaultAnimation?.CancelAction();
        }

        private void EnsureDamageSubscription()
        {
            // 先减后加：即使上一轮打断/死亡没来得及退订，也不会重复回调。
            CombatEvents.OnDamaged -= HandleDamaged;
            CombatEvents.OnDamaged += HandleDamaged;
            subscribedToDamage = true;
        }

        private void UnsubscribeDamage()
        {
            if (!subscribedToDamage)
            {
                return;
            }

            CombatEvents.OnDamaged -= HandleDamaged;
            subscribedToDamage = false;
        }

        private void OnDisable()
        {
            UnsubscribeDamage();
            if (rewoundSource != null)
            {
                rewoundSource.Rewound -= HandleRewound;
                rewoundSource = null;
            }

            if (windupRoutine != null)
            {
                StopCoroutine(windupRoutine);
                windupRoutine = null;
            }

            castPhase = CastPhase.Idle;
            castEffectResolved = false;
            ReleaseMovementLock();

            // 施法者被停用 / 销毁时，挂在自己节点下的弹道视觉一并回收，
            // 否则「帧末 Destroy」的间隙里旧飞刃 / 旧箭会被同步一帧，跨局留下残影。
            ClearProjectileViews();
        }

        // ---------------- UI 按钮入口 ----------------
        // 想让「点击技能卡」也能施放：在 Inspector 里给按钮的 OnClick 拖本组件，
        // 选下面三个无参方法即可（不需要写任何额外的 UI 代码）。

        /// <summary>本我技能（1 号槽）。</summary>
        public void CastIdSkill()
        {
            Cast(AbilitySlot.Id);
        }

        /// <summary>自我技能（2 号槽）。</summary>
        public void CastEgoSkill()
        {
            Cast(AbilitySlot.Ego);
        }

        /// <summary>超我技能（3 号槽）。</summary>
        public void CastSuperegoSkill()
        {
            Cast(AbilitySlot.Superego);
        }

        /// <summary>施放一个技能槽；返回是否真的放出去了。</summary>
        public bool Cast(AbilitySlot slot)
        {
            if (instance == null || instance.Abilities == null || instance.IsDead)
            {
                return false;
            }

            AbilityDefinition definition = instance.Loadout != null ? instance.Loadout.GetDefinition(slot) : null;
            if (definition == null)
            {
                // 这里以前是静默 return：槽位空时按键完全没反馈，最难排查的一类「技能没反应」。
                if (logCasts)
                {
                    Debug.LogWarning("[技能] " + slot.ToDisplayName() + " 槽没有技能卡（Loadout 为空），"
                        + "按键 " + (int)slot.ToSkillTier() + " 不会生效。", this);
                }

                return false;
            }

            // 前摇/后摇期间不接任何新动作（包括自我提前解除，避免把姿态收掉却不放招）。
            if (castPhase != CastPhase.Idle)
            {
                if (logCasts)
                {
                    Debug.Log("[技能] " + (IsCasting ? "前摇" : "后摇") + "中，暂时无法施放 "
                        + definition.ToDisplayName(), this);
                }

                return false;
            }

            // 后摇结束但施法动画还没播完时，移动锁仍然握着；此时也不接新技能，
            // 否则新动作会打断/覆盖当前收招，移动锁的释放时机就跟着乱掉。
            if (castMovementLocked)
            {
                if (logCasts)
                {
                    Debug.Log("[技能] 施法动画未播完，暂时无法施放 " + definition.ToDisplayName(), this);
                }

                return false;
            }

            // 举盾/调息这类可提前解除的姿态：再按一次自我键直接收势。
            if (slot == AbilitySlot.Ego
                && instance.Combat.Stance.IsActive
                && instance.Combat.Stance.CurrentId == ResolveStanceId(definition, slot)
                && definition.CanCancelEarly)
            {
                instance.Combat.CancelStance();
                instance.Abilities.CancelModifiers(slot);
                // 提前解除自我：让斯巴达立刻收盾，而不是等 2s 计时走完。
                SpartanAnimation?.EndShield();
                if (logCasts)
                {
                    Debug.Log("[技能] 提前解除 " + definition.ToDisplayName(), this);
                }

                return true;
            }

            if (slot != AbilitySlot.BasicAttack && !instance.Combat.CanCastSkill(slot))
            {
                if (logCasts)
                {
                    Debug.Log("[技能] 姿态中无法施放 " + definition.ToDisplayName(), this);
                }

                return false;
            }

            AbilityActivation activation = instance.Abilities.TryActivate(slot);
            if (!activation.Success)
            {
                if (logCasts)
                {
                    Debug.Log("[技能] " + activation.FailureReason, this);
                }

                return false;
            }

            // 未集齐完整人设时：临时切到技能所属人设的形象，才能播到对应的攻击/冲刺/治疗动画。
            instance.BeginSkillVisual(definition.Persona);

            // 钟表师「回溯」：回复上限 25 由快照回滚统一结算，不能再叠加一次通用治疗。
            bool isClockmakerRewind = definition.Persona == PersonaId.Clockmaker
                                      && slot == AbilitySlot.Ego;
            if (!isClockmakerRewind && activation.HealAmount > 0f)
            {
                instance.Heal(activation.HealAmount);
            }

            if (isClockmakerRewind)
            {
                if (!instance.Rewind(definition.DurationSeconds, StateRestoreMode.PhysiologicalOnly,
                        activation.HealAmount, true))
                {
                    instance.Heal(activation.HealAmount);
                }

                instance.CleanseDamageOverTime();
            }

            if (activation.ShieldAmount > 0f)
            {
                instance.AddShield(activation.ShieldAmount, activation.ShieldSeconds);
            }

            if (definition.EffectRefs != null)
            {
                for (int i = 0; i < definition.EffectRefs.Count; i++)
                {
                    if (definition.EffectRefs[i].EffectId == AbilityEffectId.Cleanse)
                    {
                        instance.CleanseDebuffs();
                    }
                }
            }

            ApplyStance(definition, slot);
            PlaySkillCue(definition, slot);
            BeginCastSession(activation, slot);
            ExecuteAbility(activation, slot, castSerial);

            // 斯巴达表现：本我横扫在 ExecuteAbility 内以「命中帧回调」播放（见 TryPlayCasterAction），
            // 这里只补 ExecuteAbility 不会走到动画的两个槽位——自我举盾、超我投矛。
            // 判断依据用姿态 id 而不是人设：拆卡混装时施法者身上的姿态才是准的。
            SpartanSpriteAnimation spartan = SpartanAnimation;
            if (spartan != null && ResolveStanceId(definition, slot) == CombatStances.ShieldWall)
            {
                // 抬盾 0.5s → 保持到姿态结束（DurationSeconds 默认 2s）→ 倒序收盾。
                // 再次点击提前解除由上方 cancel 分支调用 EndShield()。
                spartan.BeginShield(definition.DurationSeconds);
            }
            else if (spartan != null && slot == AbilitySlot.Superego)
            {
                // 投矛复用突刺分镜：伤害由弹道自身结算，这里只做动作表现。
                spartan.PlayThrust(null);
            }

            Vec2 aim = GetAimDirection();
            CombatEvents.RaiseSkillCast(new SkillCastEvent(instance.Id, slot, definition.ToDisplayName(), aim, HasAim()));
            if (logCasts)
            {
                Debug.Log("[技能] 施放 " + definition.ToDisplayName()
                    + "（冷却 " + AbilityMath.Number(activation.CooldownSeconds) + "s）", this);
            }

            return true;
        }

        private static string ResolveStanceId(AbilityDefinition definition, AbilitySlot slot)
        {
            if (definition.Persona == PersonaId.Spartan && slot == AbilitySlot.Ego)
            {
                return CombatStances.ShieldWall;
            }

            if (definition.Persona == PersonaId.Spartan && slot == AbilitySlot.Superego)
            {
                return CombatStances.Berserk;
            }

            return null;
        }

        private void ApplyStance(AbilityDefinition definition, AbilitySlot slot)
        {
            string stanceId = ResolveStanceId(definition, slot);
            if (stanceId == null)
            {
                return;
            }

            if (!instance.Combat.BeginStance(stanceId))
            {
                return;
            }

            // 举盾的移速与受伤倍率由姿态表统一提供，撤掉技能定义里重复注册的同类修正。
            // 狂战还需要定义里的防御/攻击间隔/普攻伤害修正，因此不能整槽清空。
            if (stanceId == CombatStances.ShieldWall)
            {
                instance.Abilities.CancelModifiers(slot);
            }
        }

        /// <summary>
        /// 技能起手的动作音效。槽位由 <see cref="AbilitySfxMap"/> 按「技能所属人设 + 槽位」决定，
        /// 没配到的（剑意/敛息/绝对防御/狂战/自然恩赐/缚地荆棘/高性能模式）保持安静：
        /// 增益与防御招式配音反而分不清这一下是打人还是加 buff。
        /// </summary>
        private void PlaySkillCue(AbilityDefinition definition, AbilitySlot slot)
        {
            if (definition == null)
            {
                return;
            }

            SfxCue cue = AbilitySfxMap.ForSkill(definition.Persona, slot);
            if (cue == SfxCue.None)
            {
                return;
            }

            // 技能音量比平A 略低：技能动画本身更长，起手音太重会盖住命中反馈。
            SfxPlayer.Play(cue, instance != null && instance.IsPlayer ? 0.85f : 0.55f);
        }

        /// <summary>命中帧补音：只有配了第二段的招式（钟表师催龄：扔表 → 命中时表盘狂转）才响。</summary>
        private void PlayImpactCue(AbilityDefinition definition, AbilitySlot slot)
        {
            if (definition == null)
            {
                return;
            }

            SfxCue cue = AbilitySfxMap.ForImpact(definition.Persona, slot);
            if (cue == SfxCue.None)
            {
                return;
            }

            SfxPlayer.Play(cue, instance != null && instance.IsPlayer ? 0.85f : 0.6f);
        }

        private void ExecuteAbility(AbilityActivation activation, AbilitySlot slot, int serial)
        {
            AbilityDefinition definition = activation.Definition;
            if (definition == null)
            {
                FinishCastSession(serial);
                return;
            }

            if (definition.Shape == AbilityShape.Self || definition.Shape == AbilityShape.None)
            {
                // 游侠「自然恩赐」：治疗由 activation 在施法瞬间结算，这里只补表现。
                // 光晕（减伤 1.5s）与治疗分镜一起点亮，玩家才看得出自己进了减伤状态。
                // 只有「游侠自己的治疗技能」才播游侠光晕；游侠借到钟表回溯时不能套绿色治疗分镜，
                // 否则技能归属的颜色会被施法者形象带偏。
                bool playedRangerHeal = false;
                ElfRangerSpriteAnimation ranger = RangerAnimation;
                if (ranger != null
                    && definition.Persona == PersonaId.Ranger
                    && slot == AbilitySlot.Ego
                    && definition.HealAmount > 0f)
                {
                    playedRangerHeal = ranger.PlayHeal(definition.DurationSeconds);
                    if (playedRangerHeal)
                    {
                        // 光晕从命中帧开始、持续 DurationSeconds，比 0.8s 的治疗分镜长，
                        // 施法锁要等光晕也收起才释放，否则玩家会在光晕还亮着时就能走位/平A。
                        castWaitsForHalo = true;
                    }
                }

                // 蒸汽机械师的「紧急排气 / 高性能模式」：有专属排气与增压分镜，命中帧之后再补光圈。
                // 数值（回血 / 减伤 / 提速）都在 activation 里结算，动画只负责表现。
                bool playedSteamSelf = false;
                SteamMechanicSpriteAnimation steamSelf = SteamAnimation;
                if (steamSelf != null && definition.Persona == PersonaId.SteamMechanic)
                {
                    if (slot == AbilitySlot.Ego)
                    {
                        playedSteamSelf = steamSelf.PlayEgo();
                    }
                    else if (slot == AbilitySlot.Superego)
                    {
                        playedSteamSelf = steamSelf.PlaySuperego();
                    }
                }

                bool playedClockmakerSelf = false;
                ClockmakerSpriteAnimation clockmakerSelf = ClockmakerAnimation;
                if (clockmakerSelf != null && definition.Persona == PersonaId.Clockmaker
                    && slot == AbilitySlot.Ego)
                {
                    playedClockmakerSelf = clockmakerSelf.PlayEgo();
                }

                // 其余自我增益（剑士敛息、钟表回溯……）
                // 没有专属施法动画，统一在脚下点一圈「技能所属人设」色光圈。
                // 斯巴达举盾会在 ExecuteAbility 之后播抬盾分镜，属于「已有动画」，不再叠光圈。
                bool willPlayShieldAnim = definition.Persona == PersonaId.Spartan
                    && SpartanAnimation != null
                    && ResolveStanceId(definition, slot) == CombatStances.ShieldWall;
                if (!playedRangerHeal && !playedSteamSelf && !playedClockmakerSelf && !willPlayShieldAnim)
                {
                    SpawnSkillRing(definition);
                }

                FinishCastSession(serial);
                return;
            }

            if (slot == AbilitySlot.Id && definition.DashCells > 0f)
            {
                // 冲刺方向在按下瞬间按角色朝向锁定，前摇期间走位也不能改道。
                Vec2 dashDirection = GetAimDirection();
                StartCoroutine(ExecuteDashRoutine(definition, activation, serial, dashDirection));
                return;
            }

            // 游侠「缚地荆棘」：沿角色朝向前方生成地形，本身不造成伤害，
            // 由 ElfRangerBrambleZone 负责长出 / 保持 / 消散与「离开即缠绕」。
            if (definition.Shape == AbilityShape.Ground)
            {
                float reach = definition.RangeCells > 0f ? definition.RangeCells : 4f;
                Vec2 center = GetAimWorldPoint(reach);
                Vec2 direction = GetAimDirection();
                System.Action spawn = GuardEffect(serial, () => SpawnBrambleZone(definition, center, direction));
                ElfRangerSpriteAnimation ranger = RangerAnimation;
                if (ranger != null && ranger.PlayHeavy(spawn))
                {
                    return;
                }

                ScheduleTimedResolve(serial, activation.WindupSeconds, spawn);
                return;
            }

            if (definition.ProjectileSpeed > 0f &&
                (definition.Shape == AbilityShape.Line || definition.Shape == AbilityShape.Fan))
            {
                // 方向在按下瞬间锁定，撒放帧只负责「离弦」。
                Vec2 direction = GetAimDirection();
                System.Action release = GuardEffect(serial, () => SpawnProjectiles(definition, slot, direction));

                // 游侠的箭要等「撒放帧」才离弦：破甲重箭用重箭分镜，其余弹道用短弓分镜。
                ElfRangerSpriteAnimation ranger = RangerAnimation;
                if (ranger != null)
                {
                    bool heavyShot = slot == AbilitySlot.Id;
                    if (heavyShot ? ranger.PlayHeavy(release) : ranger.PlayAttack(release))
                    {
                        return;
                    }
                }

                // 蒸汽机械师：本我「高压喷射」在喷射帧（0.30s）出弹，其余弹道用蒸汽铳分镜（0.20s）。
                SteamMechanicSpriteAnimation steam = SteamAnimation;
                if (steam != null && definition.Persona == PersonaId.SteamMechanic)
                {
                    bool sprayed = slot == AbilitySlot.Id ? steam.PlayId(release) : steam.PlayAttack(release);
                    if (sprayed)
                    {
                        return;
                    }
                }

                ScheduleTimedResolve(serial, activation.WindupSeconds, release);
                return;
            }

            // 朝向在「按下瞬间」锁定：结算要等前摇结束，届时走位可能已经改了朝向。
            Vec2 aimedDirection = GetAimDirection();

            // 钟表师本我「催龄」：Rect（前方 2×4 格）。它不是 Self 也不是弹道，
            // 以前只落到 TryPlayCasterAction 播一遍普通挥砍，画面上完全看不出区域效果。
            // 这里把「区域特效」挂到结算那一刻，和伤害/减速/削防同时出现。
            ClockmakerSpriteAnimation clockmaker = ClockmakerAnimation;
            bool agingField = definition.Persona == PersonaId.Clockmaker
                && slot == AbilitySlot.Id
                && definition.Shape == AbilityShape.Rect;
            System.Action resolve = GuardEffect(serial, () =>
            {
                PlayImpactCue(definition, slot);
                if (agingField && clockmaker != null)
                {
                    SpawnAgingField(definition, clockmaker, aimedDirection);
                }

                ResolveShape(definition, aimedDirection,
                    definition.Damage, DamageTags.Skill,
                    definition.KnockbackCells, definition.SlowPercent, definition.SlowSeconds,
                    definition.StunSeconds, definition.RootSeconds, definition.DamageTakenBonusPercent,
                    EffectDuration(definition));
            });

            if (clockmaker != null && definition.Persona == PersonaId.Clockmaker)
            {
                if (slot == AbilitySlot.Id && clockmaker.PlayId(resolve))
                {
                    return;
                }

                if (slot == AbilitySlot.Superego)
                {
                    System.Action fieldResolve = GuardEffect(serial, () =>
                    {
                        clockmaker.PlayTimeField(Mathf.Max(unitsPerCell, definition.RadiusCells * unitsPerCell),
                            definition.DurationSeconds);
                        ResolveShape(definition, aimedDirection, definition.Damage, DamageTags.Skill,
                            definition.KnockbackCells, definition.SlowPercent, definition.SlowSeconds,
                            definition.StunSeconds, definition.RootSeconds, definition.DamageTakenBonusPercent,
                            EffectDuration(definition));
                    });
                    if (clockmaker.PlaySuperego(fieldResolve)) return;
                }
            }

            if (definition.Persona == PersonaId.Swordsman && slot == AbilitySlot.Superego
                && definition.Shape == AbilityShape.Circle)
            {
                // 先展开领域，再让剑士出手：领域是技能本体，挥砍只是随后的一刀。
                SpawnSwordDomain(definition);
                System.Action fieldResolve = GuardEffect(serial, () =>
                {
                    ResolveShape(definition, aimedDirection, definition.Damage, DamageTags.Skill,
                        definition.KnockbackCells, definition.SlowPercent, definition.SlowSeconds,
                        definition.StunSeconds, definition.RootSeconds, definition.DamageTakenBonusPercent,
                        EffectDuration(definition));
                });
                if (TryPlayCasterAction(fieldResolve))
                {
                    return;
                }

                ScheduleTimedResolve(serial, activation.WindupSeconds, fieldResolve);
                return;
            }

            // 与平A一致：非位移、非弹道的技能也要有挥砍/出拳表现，
            // 否则伤害在第 0 帧就结算，画面上人物纹丝不动 —— 玩家会当成「技能没生效」。
            if (TryPlayCasterAction(resolve))
            {
                return;
            }

            ScheduleTimedResolve(serial, activation.WindupSeconds, resolve);
        }

        /// <summary>
        /// 自我增益技能没有专属施法动画时的通用反馈：脚下生成光圈。
        /// 直径按当前格距换算；颜色取「技能所属人设」，而不是施法者形象。
        /// </summary>
        private void SpawnSkillRing(AbilityDefinition definition)
        {
            if (definition == null || definition.Shape != AbilityShape.Self)
            {
                return;
            }

            Color ringColor = skillRingColors != null
                ? skillRingColors.Get(definition.Persona)
                : Color.white;
            if (ringColor.a <= 0.001f)
            {
                return;
            }

            // 直径比之前放大到 2.8 格，站在人物脚下也能清楚看见一圈外沿。
            float diameter = Mathf.Max(1.2f, unitsPerCell * 2.8f);
            float duration = definition.DurationSeconds > 0f
                ? Mathf.Clamp(definition.DurationSeconds, 1.6f, 2.4f)
                : 1.8f;

            SkillGroundRing.Spawn(transform, ringColor, diameter, duration);
        }

        /// <summary>
        /// 钟表师本我「催龄」的区域表现：在 Rect 判定区（前方 AreaLengthCells × AreaWidthCells 格）
        /// 的几何中心铺一层加速流失的钟面，并沿区域长边补一条地面光带。
        ///
        /// 坐标口径与 <see cref="ResolveShape"/> 完全一致：起点是角色脚底、
        /// 沿 <paramref name="direction"/> 前推，因此视觉区域与命中区域是同一块地方。
        /// </summary>
        private void SpawnAgingField(AbilityDefinition definition, ClockmakerSpriteAnimation clockmaker,
            Vec2 direction)
        {
            float cell = Mathf.Max(0.01f, unitsPerCell);
            float lengthCells = definition.AreaLengthCells > 0f ? definition.AreaLengthCells : 2f;
            float widthCells = definition.AreaWidthCells > 0f ? definition.AreaWidthCells : 2f;

            // Rect 的矩形是「从施法者沿朝向伸出」的，中心落在半程处。
            float forward = lengthCells * 0.5f * cell;
            float side = direction.X >= 0f ? 1f : -1f;
            float centerY = widthCells * 0.5f * cell;

            clockmaker.PlayAgingField(side * forward, centerY,
                lengthCells * cell, widthCells * cell,
                Mathf.Max(0.8f, EffectDuration(definition)));

            // 再补一条压在地面的光带，让「这一整块区域」的边界在暗背景上也读得出来。
            // 光带挂在角色节点下、随角色销毁，长度直接取区域长边。
            Color bandColor = new Color(1f, 0.84f, 0.48f, 1f);
            SkillGroundRing.Spawn(transform, bandColor, lengthCells * cell * 0.9f,
                Mathf.Max(0.9f, EffectDuration(definition)));
        }

        // ---------------- 弹道 ----------------

        private void SpawnProjectiles(AbilityDefinition definition, AbilitySlot slot, Vec2 direction,
            float rangeOverrideCells = 0f)
        {
            // 普攻只在精灵游侠造型下走到这里（近战人设在 ResolveBasicAttack 里已走瞬时判定），
            // 技能槽的弹道（投矛 / 破甲重箭 / 时钟飞刃）与之共用同一套生成逻辑。
            Vec2 origin = ToVec2(transform.position);
            float width = definition.AreaWidthCells > 0f ? definition.AreaWidthCells : 0.5f;
            float distance = definition.RangeCells > 0f ? definition.RangeCells : Mathf.Max(1f, definition.AreaLengthCells);
            // 平A 的射程还会被卡牌/姿态抬高（DerivedAbilityStats.AttackRangeCells）；
            // 弹道必须跟着变，否则箭会在 8 格外凭空消失。
            if (rangeOverrideCells > distance)
            {
                distance = rangeOverrideCells;
            }
            int tags = (slot == AbilitySlot.BasicAttack ? DamageTags.BasicAttack : DamageTags.Skill)
                | DamageTags.Projectile;

            // 箭矢是精灵游侠专属表现：不仅要求「技能来自游侠」，
            // 还要求施法者本人确实挂着游侠的序列帧（拆卡/复制体/其他角色借卡时不会射箭）。
            bool arrowVisual = definition.Persona == PersonaId.Ranger && RangerAnimation != null;
            bool clockBladeVisual = definition.Persona == PersonaId.Clockmaker && definition.Returns;

            // 蒸汽铳弹丸：判据同样看「技能归属 + 施法者是否挂着蒸汽师序列帧」。
            // 贴图由 ProjectileView 程序化生成，没有资源可缺，所以只要有分镜就画成弹丸。
            bool steamPelletVisual = definition.Persona == PersonaId.SteamMechanic && SteamAnimation != null;

            // 蒸汽铳的弹丸从枪口出膛，不从脚底中心出膛：把弹道起点沿朝向推到身体边缘。
            // 判定的「飞行距离」同步扣掉这段位移，弹丸的落点才与射程一致。
            if (steamPelletVisual)
            {
                float muzzleForward = unitsPerCell * 0.45f;
                origin += direction * muzzleForward;
                distance = Mathf.Max(0.5f, distance - muzzleForward / Mathf.Max(0.0001f, unitsPerCell));
            }

            if (definition.Shape == AbilityShape.Fan && definition.PelletCount > 1)
            {
                var template = new ProjectileSpec
                {
                    OwnerId = instance.Id,
                    OpponentFilter = PairedOpponentId(),
                    Origin = origin,
                    Direction = direction,
                    Speed = Mathf.Max(0.1f, definition.ProjectileSpeed),
                    MaxDistance = distance,
                    Width = Mathf.Max(0.2f, width),
                    Damage = definition.PelletDamage > 0f ? definition.PelletDamage : definition.Damage,
                    Lifetime = 4f,
                    Returns = false,
                    StopOnFirst = true,
                    Tags = tags,
                    KnockbackCells = definition.KnockbackCells,
                    SlowPercent = definition.SlowPercent,
                    SlowSeconds = definition.SlowSeconds,
                    StunSeconds = definition.StunSeconds,
                    RootSeconds = definition.RootSeconds,
                    VulnerabilityPercent = definition.DamageTakenBonusPercent,
                    VulnerabilitySeconds = EffectDuration(definition),
                    Slot = (int)slot,
                    ArrowVisual = arrowVisual,
                    ClockBladeVisual = clockBladeVisual,
                    SteamPelletVisual = steamPelletVisual
                };
                projectiles.SpawnFan(template, definition.PelletCount, definition.SpreadDegrees);
                return;
            }

            projectiles.Spawn(new ProjectileSpec
            {
                OwnerId = instance.Id,
                OpponentFilter = PairedOpponentId(),
                Origin = origin,
                Direction = direction,
                Speed = Mathf.Max(0.1f, definition.ProjectileSpeed),
                MaxDistance = distance,
                Width = Mathf.Max(0.2f, width),
                Damage = definition.Damage,
                SecondaryDamage = definition.SecondaryDamage,
                Lifetime = 4f,
                Returns = definition.Returns,
                StopOnFirst = true,
                Tags = tags,
                KnockbackCells = definition.KnockbackCells,
                SlowPercent = definition.SlowPercent,
                SlowSeconds = definition.SlowSeconds,
                StunSeconds = definition.StunSeconds,
                RootSeconds = definition.RootSeconds,
                VulnerabilityPercent = definition.DamageTakenBonusPercent,
                VulnerabilitySeconds = EffectDuration(definition),
                Slot = (int)slot,
                ArrowVisual = arrowVisual,
                ClockBladeVisual = clockBladeVisual,
                SteamPelletVisual = steamPelletVisual
            });
        }

        /// <summary>
        /// 时钟飞刃：把普攻槽冷却抬到「去程 + 回程」的飞行时间，
        /// 让冷却环读数、AI 判断与 <see cref="BasicAttack"/> 的拒绝口径保持一致。
        /// </summary>
        private void LockBasicAttackUntilBladeReturns(AbilityDefinition definition)
        {
            if (instance == null || instance.Abilities == null)
            {
                return;
            }

            float speed = Mathf.Max(0.1f, definition.ProjectileSpeed);
            float distance = Mathf.Max(1f, definition.RangeCells);
            if (instance.Derived.AttackRangeCells > distance)
            {
                distance = instance.Derived.AttackRangeCells;
            }

            instance.Abilities.LockSlot(AbilitySlot.BasicAttack, 2f * distance / speed);
        }

        /// <summary>
        /// 折返弹（时钟飞刃）的归位点跟着持有者走：否则人一边走一边接刀，刀会飞回发射瞬间的坐标。
        /// 只改 Origin，去程的判定（MaxDistance）不受影响。
        /// </summary>
        private void FollowOwnerForReturningProjectiles()
        {
            IReadOnlyList<ProjectileState> all = projectiles.All;
            if (all.Count == 0)
            {
                return;
            }

            Vec2 origin = ToVec2(transform.position);
            for (int i = 0; i < all.Count; i++)
            {
                ProjectileState state = all[i];
                if (state == null || state.Finished || !state.Spec.Returns)
                {
                    continue;
                }

                if (state.Spec.OwnerId == instance.Id)
                {
                    state.Spec.Origin = origin;
                }
            }
        }

        /// <summary>普攻折返弹是否仍在场上（还没回到持有者手里）。</summary>
        private bool HasReturningBasicAttackInFlight()
        {
            IReadOnlyList<ProjectileState> all = projectiles.All;
            for (int i = 0; i < all.Count; i++)
            {
                ProjectileState state = all[i];
                if (state == null || state.Finished)
                {
                    continue;
                }

                if (state.Spec.Returns
                    && state.Spec.Slot == (int)AbilitySlot.BasicAttack
                    && state.Spec.OwnerId == instance.Id)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 游侠「缚地荆棘」：在以瞄准点为中心的位置生成 3×1 荆棘地形。
        /// 地形本身不结算伤害，缠绕由 <see cref="ElfRangerBrambleZone"/> 在目标离开时施加。
        /// </summary>
        private void SpawnBrambleZone(AbilityDefinition definition, Vec2 center, Vec2 direction)
        {
            float duration = definition.DurationSeconds > 0f ? definition.DurationSeconds : 2f;

            ElfRangerBrambleZone.Spawn(
                new Vector3(center.X, center.Y, 0f),
                new Vector2(direction.X, direction.Y),
                Mathf.Max(1f, definition.AreaLengthCells),
                Mathf.Max(0.5f, definition.AreaWidthCells),
                duration,
                instance.Id,
                unitsPerCell);

            if (logCasts)
            {
                Debug.Log("[技能] 缚地荆棘 生成于 " + AbilityMath.Number(center.X) + "," + AbilityMath.Number(center.Y), this);
            }
        }

        /// <summary>
        /// 技能落点：从角色出发，沿当前朝向前伸 <paramref name="maxDistanceCells"/> 格。
        /// 不再读取鼠标位置 —— 施放技能的方向与落点都由角色朝向决定。
        /// </summary>
        private Vec2 GetAimWorldPoint(float maxDistanceCells)
        {
            float max = Mathf.Max(0.5f, maxDistanceCells) * unitsPerCell;
            return ToVec2(transform.position) + GetAimDirection() * max;
        }

        private void HandleProjectileHit(ProjectileState projectile, CombatTargetInfo target, Vec2 point, float damage)
        {
            CharacterInstance victim = FindInstance(target.Id);
            if (victim == null || victim.IsDead)
            {
                return;
            }

            float finalDamage = damage;
            BasicAttackHitResult basicHit = default;
            if (projectile.Spec.Slot == (int)AbilitySlot.BasicAttack)
            {
                // 散弹的伤害口径是「整发 = PelletDamage × PelletCount」，不是「每枚 = 全额」。
                // 4 枚弹丸会各自飞到目标身上（这正是要的视觉），但同一次开火的同一目标只结算一次，
                // 否则正对目标时 4 枚全中会打出 4 倍伤害，等于把散弹变成处决技。
                if (projectile.Spec.SteamPelletVisual
                    && resolvedTargets.Contains(victim.Id))
                {
                    return;
                }

                basicHit = instance.NotifyBasicAttackHit(victim.Id);
                finalDamage += basicHit.BonusDamage;
            }

            DamageResult result = victim.TakeDamage(new DamageRequest
            {
                AttackerId = instance.Id,
                OutgoingMultiplier = instance.Derived.DamageDealtMultiplier,
                TargetId = victim.Id,
                RawDamage = finalDamage,
                Tags = projectile.Spec.Tags,
                Direction = projectile.Spec.Direction,
                HitPoint = point,
                KnockbackCells = projectile.Spec.KnockbackCells + basicHit.KnockbackCells,
                Source = "弹道"
            });

            if (HitLanded(result))
            {
                ApplyStatuses(victim, projectile.Spec.BuildStatuses());
                if (projectile.Spec.Slot == (int)AbilitySlot.BasicAttack && basicHit.Stunned)
                {
                    victim.ApplyStun(basicHit.StunSeconds, basicHit.StunResistanceSeconds);
                }

                if (!result.Killed)
                {
                    instance.NotifyDamageDealt();
                }

                // 记下本发已结算的目标：同一批散弹里后到的弹丸只留白汽、不再扣血。
                if (projectile.Spec.SteamPelletVisual)
                {
                    resolvedTargets.Add(victim.Id);
                }

                // 蒸汽弹丸命中：在命中点补一小簇白汽，让「打中了」这件事在画面上有交代。
                // 纯表现，不参与判定；生成后自行销毁，不挂在角色节点下。
                if (projectile.Spec.SteamPelletVisual)
                {
                    ProjectileView.SpawnSteamPuff(
                        new Vector3(point.X, point.Y + 0.85f, 0f),
                        Mathf.Max(0.18f, unitsPerCell * 0.42f));
                }
            }
        }

        // ---------------- 即时形状 ----------------

        private void ResolveShape(AbilityDefinition definition, Vec2 direction, float damage, int tags,
            float knockback, float slowPercent, float slowSeconds, float stunSeconds, float rootSeconds,
            float vulnerabilityPercent, float effectDuration)
        {
            HitShape shape = HitShape.FromDefinition(definition);
            if (shape == null)
            {
                return;
            }

            BuildTargetInfos();
            hitBuffer.Clear();
            resolvedTargets.Clear();
            shape.Query(ToVec2(transform.position), direction, targetBuffer, hitBuffer, instance.Id);

            for (int i = 0; i < hitBuffer.Count; i++)
            {
                CharacterInstance victim = FindInstance(hitBuffer[i]);
                if (victim == null || victim.IsDead)
                {
                    continue;
                }

                Vec2 victimPosition = ToVec2(victim.transform.position);
                DamageResult result = victim.TakeDamage(new DamageRequest
                {
                    AttackerId = instance.Id,
                    OutgoingMultiplier = instance.Derived.DamageDealtMultiplier,
                    TargetId = victim.Id,
                    RawDamage = damage,
                    Tags = tags,
                    Direction = (victimPosition - ToVec2(transform.position)).Normalized,
                    HitPoint = victimPosition,
                    KnockbackCells = knockback,
                    Source = definition.AbilityName
                });

                if (HitLanded(result))
                {
                    if (slowPercent > 0f && slowSeconds > 0f)
                    {
                        victim.ApplySlow(slowPercent, slowSeconds);
                    }

                    if (stunSeconds > 0f)
                    {
                        victim.ApplyStun(stunSeconds, definition.StunResistanceSeconds > 0f
                            ? definition.StunResistanceSeconds
                            : 1.5f);
                    }

                    if (rootSeconds > 0f)
                    {
                        victim.ApplyRoot(rootSeconds);
                    }

                    if (vulnerabilityPercent > 0f && effectDuration > 0f)
                    {
                        victim.ApplyVulnerability(vulnerabilityPercent, effectDuration);
                    }

                    ApplyAreaActionSpeed(definition, victim, effectDuration);

                    if (!result.Killed)
                    {
                        instance.NotifyDamageDealt();
                    }

                    resolvedTargets.Add(victim.Id);
                }
            }

            // 剑域描述是「其攻击转化为全领域剑气」，不限于剑士自己的技能。
            if (damage > 0f)
            {
                TrySwordDomainAura(damage, tags, definition.AbilityName);
            }
        }

        private void ApplyStatuses(CharacterInstance victim, CombatStatusSpec[] statuses)
        {
            if (statuses == null)
            {
                return;
            }

            for (int i = 0; i < statuses.Length; i++)
            {
                victim.ApplyStatus(statuses[i]);
            }
        }

        /// <summary>
        /// 范围技能的目标侧动作速度修正（钟表师「慢摆」×0.6、「催龄」各 −20%）。
        /// 定义为倍率，状态里存增量，故 0.6 → Value = -0.4；防御走「削防」而不是负的防御增益。
        /// 时长优先取 SlowSeconds（催龄的 2s 是「三条减益同时生效」），没有再退回技能时长。
        /// </summary>
        private void ApplyAreaActionSpeed(AbilityDefinition definition, CharacterInstance victim, float duration)
        {
            if (victim == null || duration <= 0f)
            {
                return;
            }

            if (definition.SlowSeconds > duration)
            {
                duration = definition.SlowSeconds;
            }

            // 状态 id 带上「人设 + 槽位」，催龄与慢摆各自独立计时；
            // 名字取技能名，状态栏里直接显示「催龄·移速 / 慢摆·攻速」。
            string idPrefix = "area." + (int)definition.Persona + "." + (int)definition.Slot + ".";
            string namePrefix = string.IsNullOrEmpty(definition.AbilityName) ? "范围" : definition.AbilityName;

            ApplyActionSpeedStatus(victim, idPrefix + "move", namePrefix + "·移速",
                StatusKind.MoveSpeed, definition.MoveSpeedMultiplier, duration);
            ApplyActionSpeedStatus(victim, idPrefix + "attack", namePrefix + "·攻速",
                StatusKind.AttackSpeed, definition.AttackSpeedMultiplier, duration);
            ApplyDefenseShredStatus(victim, definition, idPrefix + "defense", namePrefix + "·削防", duration);
        }

        /// <summary>防御倍率 → 削防状态（0.8 → 防御 −20%）。</summary>
        private void ApplyDefenseShredStatus(CharacterInstance victim, AbilityDefinition definition,
            string id, string displayName, float duration)
        {
            if (victim == null || definition == null || duration <= 0f)
            {
                return;
            }

            float multiplier = definition.DefenseMultiplier;
            if (multiplier <= 0f || CombatMath.Approximately(multiplier, 1f))
            {
                return;
            }

            float shred = Mathf.Clamp01(1f - multiplier);
            if (shred <= 0.0001f)
            {
                return;
            }

            victim.ApplyStatus(new CombatStatusSpec
            {
                Id = id,
                DisplayName = displayName,
                Kind = StatusKind.DefenseShred,
                Value = shred,
                Duration = duration,
                SourceId = instance.Id,
                IsDebuff = true
            });
        }

        private void ApplyActionSpeedStatus(CharacterInstance victim, string id, string displayName,
            StatusKind kind, float multiplier, float duration)
        {
            if (multiplier <= 0f || CombatMath.Approximately(multiplier, 1f))
            {
                return;
            }

            victim.ApplyStatus(new CombatStatusSpec
            {
                Id = id,
                DisplayName = displayName,
                Kind = kind,
                Value = multiplier - 1f,
                Duration = duration,
                SourceId = instance.Id,
                IsDebuff = multiplier < 1f
            });
        }

        private float EffectDuration(AbilityDefinition definition)
        {
            if (definition.DurationSeconds > 0f)
            {
                return definition.DurationSeconds;
            }

            return Mathf.Max(0.5f, definition.WindupSeconds + 0.5f);
        }

        // ---------------- 突进 ----------------

        /// <summary>
        /// 突进：前摇结束后按 DashSpeedCellsPerSecond 分段推进。
        /// 以前是 MoveInstant 一次性瞬移，位移与突刺分镜的时长完全对不上。
        /// 现在每帧走一小步，撞墙就停，命中判定等「位移结束 + 动画命中帧」都满足后再结算一次。
        /// </summary>
        private IEnumerator ExecuteDashRoutine(AbilityDefinition definition, AbilityActivation activation, int serial,
            Vec2 direction)
        {
            float windup = EffectiveWindup(activation);
            if (windup > 0.0001f)
            {
                yield return new WaitForSeconds(windup);
            }

            if (serial != castSerial || castPhase != CastPhase.Windup)
            {
                yield break;
            }

            Vec2 start = ToVec2(transform.position);
            float distanceCells = Mathf.Max(0f, definition.DashCells);
            float speedCells = definition.DashSpeedCellsPerSecond > 0.01f
                ? definition.DashSpeedCellsPerSecond
                : (distanceCells > 0f ? distanceCells / 0.3f : 1f);
            float duration = speedCells > 0.0001f ? distanceCells / speedCells : 0f;
            float units = body != null && body.UnitsPerCell > 0f ? body.UnitsPerCell : unitsPerCell;
            float maxWorld = distanceCells * units;

            // 冲刺开始即霸体：位移途中受伤不打断（受伤照常结算），只靠撞墙/跑满停下。
            castInterruptible = false;
            instance.GrantControlImmunity(duration + 0.1f);

            bool animationImpact = false;
            bool moveDone = false;
            bool resolved = false;
            float travelled = 0f;

            System.Action tryResolve = () =>
            {
                if (resolved || serial != castSerial || castPhase != CastPhase.Windup)
                {
                    return;
                }

                // 位移与动画都完成才结算：动画命中帧早于位移结束也不会提前截断冲刺距离。
                if (!moveDone || !animationImpact)
                {
                    return;
                }

                resolved = true;
                ResolveDashHit(definition, start, direction, travelled);
                FinishCastSession(serial);
            };

            bool playing = TryPlayCasterDash(() =>
            {
                animationImpact = true;
                tryResolve();
            });
            if (!playing)
            {
                animationImpact = true;
            }

            float elapsed = 0f;
            Vec2 position = start;
            // 绝对上限：不管撞上什么异常（暂停没恢复、位移算不出、回合一结束），
            // 冲刺协程都必须收尾并走结算，否则 castPhase 会永远停在 Windup。
            float guard = duration + 2f;
            while (elapsed < duration && travelled < maxWorld - 0.0001f)
            {
                if (instance == null || instance.IsDead)
                {
                    yield break;
                }

                // 被死亡 / 看门狗 / 其他路径取消后立刻收手，别在后台空转。
                if (serial != castSerial || castPhase != CastPhase.Windup)
                {
                    yield break;
                }

                // 暂停（时停奖励面板 / 设置）不算超时，恢复后继续跑完这一段。
                if (Time.timeScale > 0f)
                {
                    guard -= Time.unscaledDeltaTime;
                    if (guard <= 0f)
                    {
                        Debug.LogWarning("[技能] 冲刺位移超时，强制结算：" + definition.AbilityName, this);
                        break;
                    }
                }

                // 只有真的暂停（timeScale=0，Time.deltaTime 为 0）才等一帧：
                // 此时既不能推进位移，也不能立刻结算。
                if (Time.deltaTime <= MinDashStepSeconds)
                {
                    yield return null;
                    continue;
                }

                // 剩余时间可能只剩 0.1ms 级的浮点残差：直接收尾。
                // 这里若让 dt 退化成 0 再 continue，elapsed 永不增长 —— 协程会永久空转、
                // moveDone 永远为 false、FinishCastSession 永不执行，玩家被移动锁钉死。
                float remaining = duration - elapsed;
                if (remaining <= MinDashStepSeconds)
                {
                    break;
                }

                float dt = Mathf.Min(Time.deltaTime, remaining);
                float stepCells = Mathf.Min(speedCells * dt, distanceCells);
                Vec2 next = body != null
                    ? body.MoveInstant(direction, stepCells)
                    : position + direction * (stepCells * units);
                float moved = Vec2.Distance(position, next);
                if (moved <= 0.0001f)
                {
                    // 撞墙：按实际位移结算，不能穿过去。
                    break;
                }

                position = next;
                travelled += moved;
                elapsed += dt;
                yield return null;
            }

            moveDone = true;
            tryResolve();

            // 动画命中帧可能晚于位移结束（例如冲刺的最后一帧）；等它，但加硬上限防卡死。
            float timeout = 0.8f;
            while (!resolved && timeout > 0f && serial == castSerial)
            {
                timeout -= Time.deltaTime;
                yield return null;
            }

            if (!resolved)
            {
                animationImpact = true;
                tryResolve();
            }
        }

        private void ResolveDashHit(AbilityDefinition definition, Vec2 start, Vec2 direction, float travelled)
        {
            if (instance == null || instance.IsDead)
            {
                return;
            }

            HitShape shape = HitShape.Rect(Mathf.Max(0.5f, travelled + definition.AreaLengthCells),
                Mathf.Max(0.5f, definition.AreaWidthCells));
            BuildTargetInfos();
            hitBuffer.Clear();
            Vec2 center = start + direction * (travelled * 0.5f);
            shape.Query(center, direction, targetBuffer, hitBuffer, instance.Id);
            bool anyHit = false;
            resolvedTargets.Clear();

            for (int i = 0; i < hitBuffer.Count; i++)
            {
                CharacterInstance victim = FindInstance(hitBuffer[i]);
                if (victim == null || victim.IsDead)
                {
                    continue;
                }

                anyHit = true;
                resolvedTargets.Add(victim.Id);
                Vec2 victimPosition = ToVec2(victim.transform.position);
                float damage = definition.Damage;
                float knockback = definition.KnockbackCells;
                float stun = definition.StunSeconds;

                DamageResult result = victim.TakeDamage(new DamageRequest
                {
                    AttackerId = instance.Id,
                    OutgoingMultiplier = instance.Derived.DamageDealtMultiplier,
                    TargetId = victim.Id,
                    RawDamage = damage,
                    Tags = DamageTags.Skill,
                    Direction = direction,
                    HitPoint = victimPosition,
                    KnockbackCells = knockback,
                    Source = definition.AbilityName
                });

                if (HitLanded(result) && !result.Killed)
                {
                    instance.NotifyDamageDealt();
                }

                if (HitLanded(result) && stun > 0f)
                {
                    victim.ApplyStun(stun, definition.StunResistanceSeconds);
                }
            }

            if (definition.Damage > 0f)
            {
                TrySwordDomainAura(definition.Damage, DamageTags.Skill, definition.AbilityName);
            }

            if (!anyHit && logCasts)
            {
                Debug.Log("[技能] " + definition.AbilityName + " 冲刺未命中", this);
            }
        }

        // ---------------- 平A ----------------

        public bool BasicAttack()
        {
            if (instance == null || instance.Abilities == null || instance.IsDead)
            {
                return false;
            }

            // 后摇结束但施法动画还没播完时，移动锁仍然握着；此时若允许多打一下平A，
            // 平A 动画会接在施法动作后面，移动锁就会被错误地延长到平A 结束。
            if (castPhase != CastPhase.Idle || castMovementLocked)
            {
                return false;
            }

            if (!instance.Combat.CanBasicAttack)
            {
                return false;
            }

            // 时钟飞刃「未回归前不能发出第二次攻击」：冷却已按飞行时间抬过一次，这里兜底，
            // 覆盖「射程被卡牌抬高、实际飞行时间比表内更长」以及弹丸没被回收的情况。
            if (HasReturningBasicAttackInFlight())
            {
                if (logCasts)
                {
                    Debug.Log("[技能] 时钟飞刃尚未回归，无法再次攻击", this);
                }

                return false;
            }

            AbilityActivation activation = instance.Abilities.TryActivate(AbilitySlot.BasicAttack);
            if (!activation.Success)
            {
                return false;
            }

            AbilityDefinition definition = activation.Definition;
            if (definition == null)
            {
                return false;
            }

            // 未集齐完整人设时：平A 也临时切到攻击卡所属人设的形象。
            // 默认形象只有待机/移动/跳跃/闪避，剑士平A 也要切成剑客才能挥砍。
            instance.BeginSkillVisual(definition.Persona);

            // 平A 起手即发音：按攻击卡所属人设选（剑挥 / 蒸汽铳 / 长矛 / 短弓 / 飞刃）。
            // 声音跟着「起手」而不是命中判定，挥空也要有风声。
            SfxPlayer.Play(AbilitySfxMap.ForBasicAttack(definition.Persona), instance.IsPlayer ? 0.9f : 0.6f);

            // 点击只负责「通知释放攻击」：挥砍方向沿用角色当前朝向（A/D 决定的左右），
            // 鼠标在另一侧也不转身。结算要等动画命中帧，这里把方向锁在按下瞬间。
            Vec2 aimedDirection = GetFacingDirection();

            // 平A 也发施法事件：AI 靠「起手名」反推角色，并把平A当成一条在途威胁。
            CombatEvents.RaiseSkillCast(new SkillCastEvent(
                instance.Id,
                AbilitySlot.BasicAttack,
                definition.ToDisplayName(),
                aimedDirection,
                HasAim()));

            System.Action resolve = () => ResolveBasicAttack(definition, aimedDirection);

            SwordsmanSpriteAnimation animation = SwordAnimation;
            if (animation != null && animation.PlayAttack(resolve))
            {
                return true;
            }

            // 斯巴达长矛突刺：6 帧 15fps，命中帧 3 = 0.200s，正好是规格里的前摇 0.2s。
            SpartanSpriteAnimation spartan = SpartanAnimation;
            if (spartan != null && spartan.PlayThrust(resolve))
            {
                return true;
            }

            // 游侠短弓：10 帧 20fps，撒放帧 6 = 0.30s，箭在抬手之后才离弦。
            ElfRangerSpriteAnimation ranger = RangerAnimation;
            if (ranger != null && ranger.PlayAttack(resolve))
            {
                return true;
            }

            // 蒸汽机械师蒸汽铳：4 帧 10fps，开火帧 2 = 0.20s，与技能表前摇一致。
            SteamMechanicSpriteAnimation steam = SteamAnimation;
            if (steam != null && steam.PlayAttack(resolve))
            {
                return true;
            }

            ClockmakerSpriteAnimation clockmaker = ClockmakerAnimation;
            if (clockmaker != null && clockmaker.PlayAttack(resolve))
            {
                return true;
            }

            // 默认形象的匕首突刺（借 Dodge 的突进分镜，素材没有攻击帧）。
            DefaultCharacterSpriteAnimation fallback = DefaultAnimation;
            if (fallback != null && fallback.PlayAttack(resolve))
            {
                return true;
            }

            // 无专属序列帧的远程平A（时钟飞刃）：不能按下的同一帧就出膛，
            // 用一段短延迟还原表里的 0.2s 前摇。
            if (definition.ProjectileSpeed > 0f && definition.WindupSeconds > 0.0001f)
            {
                StartCoroutine(DeferredBasicAttackRelease(definition.WindupSeconds, resolve));
                return true;
            }

            resolve();
            return true;
        }

        /// <summary>把「按下 → 出膛」之间补回前摇时长（攻速会缩短它，与技能前摇同口径）。</summary>
        private IEnumerator DeferredBasicAttackRelease(float windup, System.Action resolve)
        {
            float actionSpeed = instance != null ? instance.Derived.ActionSpeedMultiplier : 1f;
            float seconds = actionSpeed > 0.01f ? windup / actionSpeed : windup;
            yield return new WaitForSeconds(seconds);
            resolve?.Invoke();
        }

        private void ResolveBasicAttack(AbilityDefinition definition, Vec2 aimedDirection)
        {
            if (instance == null || instance.IsDead)
            {
                return;
            }

            // 近战平A 不生成飞行物：动画命中帧一响就按朝向做瞬时判定，伤害立刻落在目标身上。
            // （2026-11-28 曾把**所有**人设的平A 都改成瞬时判定，连带把游侠的箭也删掉了。）
            //
            // 精灵游侠是唯一的远程平A 人设，箭必须重新走真实弹道：
            // 撒放帧离弦 → 飞行 → 在首个目标处结算（见 HandleProjectileHit）。
            // 判据用**施法者当前形象**（挂了 ElfRangerSpriteAnimation），不用技能归属，
            // 否则玩家把游侠短弓装到剑士造型上时，又会退化成「所有角色都在射箭」。
            if (RangerAnimation != null
                && definition.ProjectileSpeed > 0f
                && (definition.Shape == AbilityShape.Line || definition.Shape == AbilityShape.Fan))
            {
                SpawnProjectiles(definition, AbilitySlot.BasicAttack, aimedDirection,
                    instance.Derived.AttackRangeCells);
                return;
            }

            // 时钟飞刃（Returns = 折返弹）：必须有真实弹道，否则「去程 4 + 回程 4」与
            // 「回归前禁止二次攻击」两条规格都落不了地 —— 以前它会退化成 5 格瞬发单体伤害。
            // 施法者挂着游侠箭矢素材与否只影响画成箭还是画成光点，不影响判定。
            bool rangedBasic = definition.ProjectileSpeed > 0f
                && (definition.Shape == AbilityShape.Line || definition.Shape == AbilityShape.Fan);
            if (rangedBasic && definition.Returns)
            {
                SpawnProjectiles(definition, AbilitySlot.BasicAttack, aimedDirection,
                    instance.Derived.AttackRangeCells);
                LockBasicAttackUntilBladeReturns(definition);
                return;
            }

            // 蒸汽铳（散弹）：4 枚弹丸各自飞出去、各自结算，才算得上「铳」。
            // 以前这里被合并成一次瞬时判定，画面上只有角色开火动作、没有任何弹丸。
            // 施法者没挂蒸汽师分镜时仍退回下面的瞬时判定，避免无图时飞白点。
            if (rangedBasic && definition.Persona == PersonaId.SteamMechanic && SteamAnimation != null)
            {
                resolvedTargets.Clear();
                SpawnProjectiles(definition, AbilitySlot.BasicAttack, aimedDirection,
                    instance.Derived.AttackRangeCells);
                return;
            }

            DerivedAbilityStats derived = instance.Derived;
            CharacterInstance target = FindBasicAttackTarget(definition, aimedDirection,
                Mathf.Max(0.5f, derived.AttackRangeCells));
            if (target == null)
            {
                if (logCasts)
                {
                    Debug.Log("[技能] 平A 挥空（" + AbilityMath.Number(derived.AttackRangeCells) + " 格内没有人）", this);
                }

                return;
            }

            BasicAttackHitResult hit = instance.NotifyBasicAttackHit(target.Id);

            // 散弹类（蒸汽铳 4 枚 × 2）原本靠 4 条弹道各算一次；改成瞬时判定后，
            // 多枚弹片在同一个锥形里必然一起命中，这里直接合并成一次结算，
            // 否则派生伤害只有 PelletDamage（2 点），等于把散弹削成单发。
            float damage = derived.BasicAttackDamage;
            if (definition.Shape == AbilityShape.Fan
                && definition.PelletCount > 1
                && definition.PelletDamage > 0f)
            {
                damage = definition.PelletDamage * definition.PelletCount;
            }

            damage += hit.BonusDamage;
            Vec2 direction = (ToVec2(target.transform.position) - ToVec2(transform.position)).Normalized;
            DamageResult result = target.TakeDamage(new DamageRequest
            {
                AttackerId = instance.Id,
                OutgoingMultiplier = instance.Derived.DamageDealtMultiplier,
                TargetId = target.Id,
                RawDamage = damage,
                Tags = DamageTags.BasicAttack,
                Direction = direction,
                KnockbackCells = hit.KnockbackCells,
                Source = definition.AbilityName
            });

            if (HitLanded(result))
            {
                instance.NotifyDamageDealt();
                if (hit.Stunned)
                {
                    target.ApplyStun(hit.StunSeconds, hit.StunResistanceSeconds);
                }

                resolvedTargets.Clear();
                resolvedTargets.Add(target.Id);
            }

            if (definition.Persona == PersonaId.Swordsman)
            {
                TrySwordDomainAura(damage, DamageTags.BasicAttack, definition.AbilityName);
            }

            if (logCasts)
            {
                Debug.Log("[技能] 平A 命中 " + target.DisplayName + "，伤害 " + AbilityMath.Number(damage)
                    + "（" + hit + "）", this);
            }
        }

        // ---------------- 工具 ----------------

        private List<CombatTargetInfo> BuildTargetInfos()
        {
            targetBuffer.Clear();
            ArenaPlan plan = GameFlow.Instance != null ? GameFlow.Instance.CurrentPlan : null;
            int paired = PairedOpponentId();
            CharacterInstance[] all = FindObjectsOfType<CharacterInstance>();
            for (int i = 0; i < all.Length; i++)
            {
                CharacterInstance candidate = all[i];
                if (candidate == null || candidate == instance || candidate.IsDead)
                {
                    continue;
                }

                if (candidate.Participant != null && !candidate.Participant.IsInPlay)
                {
                    continue;
                }

                if (paired >= 0 && candidate.Id != paired)
                {
                    continue;
                }

                targetBuffer.Add(new CombatTargetInfo
                {
                    Id = candidate.Id,
                    OpponentId = paired,
                    Position = ToVec2(candidate.transform.position),
                    Radius = 0.3f,
                    IsAlive = !candidate.IsDead,
                    IsInPlay = candidate.Participant == null || candidate.Participant.IsInPlay
                });
            }

            return targetBuffer;
        }

        private int PairedOpponentId()
        {
            ArenaPlan plan = GameFlow.Instance != null ? GameFlow.Instance.CurrentPlan : null;
            return plan != null && plan.Contains(instance.Id) ? plan.OpponentOf(instance.Id) : -1;
        }

        private CharacterInstance FindInstance(int id)
        {
            CharacterInstance[] all = FindObjectsOfType<CharacterInstance>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].Id == id)
                {
                    return all[i];
                }
            }

            return null;
        }

        /// <summary>
        /// 平A 选目标。技能表给近战平A 写的是「正前方 N 格长 × M 格宽矩形」
        /// （斯巴达长矛是 2×1、剑客 1×2），所以矩形/扇形必须按朝向选目标：
        /// 只打正前方，挥空就是挥空，不能退化成「射程内最近的人」——
        /// 否则长矛会穿到身后，与技能表脱节。
        /// 没有形状信息（弹道类在更早的分支处理）时退回旧的「射程内最近单体」。
        /// </summary>
        private CharacterInstance FindBasicAttackTarget(AbilityDefinition definition, Vec2 direction,
            float rangeWorld)
        {
            HitShape shape = null;
            // 近战平A 按形状沿朝向做一次瞬时判定。远程平A（游侠短弓）已在
            // ResolveBasicAttack 顶部的弹道分支里返回，走不到这里；
            // 但 Line/Fan 仍然保留，供混装远程技能卡的近战造型按直线判定。
            if (definition.Shape == AbilityShape.Rect
                || definition.Shape == AbilityShape.Line
                || definition.Shape == AbilityShape.Fan)
            {
                shape = HitShape.FromDefinition(definition);
            }

            // 姿态可以把平A 改短：狂战「单刀」把长矛 2 格压成 1 格（见 CombatStances.BerserkSpec）。
            CombatStanceSpec stance = instance.Combat != null && instance.Combat.Stance.IsActive
                ? instance.Combat.Stance.Current
                : null;
            if (stance != null && stance.BasicAttackRangeOverride > 0f)
            {
                shape = HitShape.Rect(stance.BasicAttackRangeOverride, 1f);
            }

            if (shape != null)
            {
                BuildTargetInfos();
                int id = shape.QueryFirst(ToVec2(transform.position), direction, targetBuffer, instance.Id);
                if (id >= 0)
                {
                    CharacterInstance shaped = FindInstance(id);
                    if (shaped != null && !shaped.IsDead)
                    {
                        return shaped;
                    }
                }

                return null;
            }

            return FindNearestTarget(rangeWorld);
        }

        private CharacterInstance FindNearestTarget(float rangeWorld)
        {
            CharacterInstance[] all = FindObjectsOfType<CharacterInstance>();
            CharacterInstance best = null;
            float bestDistance = float.MaxValue;
            int paired = PairedOpponentId();

            for (int i = 0; i < all.Length; i++)
            {
                CharacterInstance candidate = all[i];
                if (candidate == null || candidate == instance || candidate.IsDead)
                {
                    continue;
                }

                if (candidate.Participant != null && !candidate.Participant.IsInPlay)
                {
                    continue;
                }

                if (paired >= 0 && candidate.Id != paired)
                {
                    continue;
                }

                float distance = Vector3.Distance(transform.position, candidate.transform.position);
                if (distance <= rangeWorld && distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }

            return best;
        }

        /// <summary>
        /// 技能方向：一律由角色当前朝向决定（A/D 决定的左右），**不读取鼠标位置**。
        /// 鼠标/按键只负责「通知释放」，点在另一侧也不会让施法者转身或改道。
        /// AI 施法时用 <see cref="aiAimSign"/> 指定左右。
        /// </summary>
        private Vec2 GetAimDirection()
        {
            if (!hasAiAim)
            {
                return GetFacingDirection();
            }

            Vec2 direction = new Vec2(aiAimSign >= 0f ? 1f : -1f, 0f);
            body?.SetFacing(direction);
            return direction;
        }

        /// <summary>
        /// 角色当前朝向，统一压成左右单位向量（横版只有左右两个朝向：
        /// 素材靠 SpriteRenderer.flipX 翻转，朝上/朝下没有对应姿势）。
        /// 平A 与技能都只用它：鼠标/按键是「通知释放」，不参与左右朝向的决定。
        /// </summary>
        private Vec2 GetFacingDirection()
        {
            Vec2 direction = body != null ? body.FacingVector : Vec2.Right;
            return new Vec2(direction.X >= 0f ? 1f : -1f, 0f);
        }

        /// <summary>
        /// 施法事件里的「是否带明确选点」标记。技能方向已改为角色朝向，玩家施法不读鼠标；
        /// 只有 AI 会带一个由 <see cref="aiAimSign"/> 指定的方向，因此这里只反映 AI 施法。
        /// </summary>
        private bool HasAim()
        {
            return hasAiAim;
        }

        private void SyncProjectileViews()
        {
            IReadOnlyList<ProjectileState> all = projectiles.All;
            for (int i = 0; i < all.Count; i++)
            {
                ProjectileState state = all[i];
                ProjectileView view;
                if (!projectileViews.TryGetValue(state, out view) || view == null)
                {
                    view = ProjectileView.Create(transform, ProjectileColor(state.Spec), state.Spec.VisualSize);

                    // 游侠的箭用 ElfRanger_Arrow_* 序列帧做弹道视觉（12 帧 30fps 循环），
                    // 其他人设的弹道保持默认白点。视觉看「这一发弹道属于谁」：
                    // 来自游侠的弓（ArrowVisual）就画成箭，与施法者当前造型无关。
                    // （普攻是否走弹道另由 ResolveBasicAttack 按施法者造型决定。）
                    if (state.Spec.ArrowVisual)
                    {
                        Sprite[] arrow = ArrowFrames();
                        if (arrow != null && arrow.Length > 0)
                        {
                            view.ApplyFrames(arrow, 30f, 1.25f, state.Spec.Direction.X < 0f);
                            // 箭自带木杆/绿羽/灰箭头，染色会把原画压成一片淡黄，这里还原为原色。
                            view.SetTint(Color.white);

                            // 判定线在角色根节点（脚底），视觉抬到胸口并沿朝向挪出半个箭身，
                            // 让箭看起来是从手里射出去的，而不是贴地滑行。判定不变。
                            float side = state.Spec.Direction.X < 0f ? -1f : 1f;
                            view.SetVisualOffset(new Vector2(side * 0.45f, 1.0f));
                        }
                    }
                    else if (state.Spec.ClockBladeVisual)
                    {
                        // 贴图按名缓存，加载失败时 ProjectileView 会退到程序化表盘，不会只剩白点。
                        view.ApplyClockBlade(ProjectileView.ClockBladeSprite(), 0.52f);
                        view.SetTint(Color.white);
                        view.SetVisualOffset(new Vector2(0f, 0.9f));
                    }
                    else if (state.Spec.SteamPelletVisual)
                    {
                        // 弹丸贴图自带黄铜色与尾焰，染色会把它压成一片淡黄，这里还原为原色。
                        // 尺寸按格距换算：1 格宽的地面大约放得下 9 枚弹丸，不至于糊成一团光。
                        view.ApplySteamPellet(Mathf.Max(0.10f, unitsPerCell * 0.30f));
                        view.SetTint(Color.white);

                        // 枪口高度 ≈ 角色胸口（蒸汽师身高 1.45，铳管抬到约 1.0）。
                        // 横向偏移不再重复叠加：弹道起点本身已经推到枪口前方（见 SpawnProjectiles），
                        // 这里再往外推会让弹丸在离膛瞬间「跳」一下。
                        float pitch = Mathf.Clamp(state.Spec.Direction.Y, -0.6f, 0.6f);
                        view.SetVisualOffset(new Vector2(0f, 1.0f + pitch * 0.5f));
                    }

                    projectileViews[state] = view;
                }

                view.SetWorldPosition(new Vector3(state.Position.X, state.Position.Y, 0f));
                view.SetReturning(state.Returning);
            }

            List<ProjectileState> stale = null;
            foreach (KeyValuePair<ProjectileState, ProjectileView> pair in projectileViews)
            {
                bool alive = false;
                for (int i = 0; i < all.Count; i++)
                {
                    if (ReferenceEquals(all[i], pair.Key))
                    {
                        alive = true;
                        break;
                    }
                }

                if (alive)
                {
                    continue;
                }

                if (stale == null)
                {
                    stale = new List<ProjectileState>();
                }

                stale.Add(pair.Key);
                if (pair.Value != null)
                {
                    Destroy(pair.Value.gameObject);
                }
            }

            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    projectileViews.Remove(stale[i]);
                }
            }
        }

        private static Color ProjectileColor(ProjectileSpec spec)
        {
            if (DamageTags.Has(spec.Tags, DamageTags.BasicAttack))
            {
                return new Color(1f, 0.93f, 0.55f, 1f);
            }

            switch (spec.Slot)
            {
                case (int)AbilitySlot.Id:
                    return new Color(0.45f, 0.9f, 1f, 1f);
                case (int)AbilitySlot.Ego:
                    return new Color(0.55f, 1f, 0.6f, 1f);
                case (int)AbilitySlot.Superego:
                    return new Color(1f, 0.55f, 0.9f, 1f);
                default:
                    return Color.white;
            }
        }

        /// <summary>命中是否落地：即使伤害被护盾完全吸收，也算命中（用于叠层、控制与特质）。</summary>
        private static bool HitLanded(DamageResult result)
        {
            return result != null && (!result.Blocked || result.ShieldAbsorbed > 0f);
        }

        private static Vec2 ToVec2(Vector2 value) => new Vec2(value.x, value.y);
        private static Vec2 ToVec2(Vector3 value) => new Vec2(value.x, value.y);

        // 形象会随技能/集齐状态切换，旧序列帧组件会先被 disabled、帧末销毁：
        // 缓存只在「仍然启用」时复用，否则重新找当前形象上启用的组件。
        private SwordsmanSpriteAnimation SwordAnimation
        {
            get
            {
                if (swordAnimation == null || !swordAnimation.enabled)
                {
                    swordAnimation = instance != null
                        ? instance.GetVisualComponent<SwordsmanSpriteAnimation>()
                        : GetComponentInChildren<SwordsmanSpriteAnimation>();
                }

                return swordAnimation;
            }
        }

        private SpartanSpriteAnimation SpartanAnimation
        {
            get
            {
                if (spartanAnimation == null || !spartanAnimation.enabled)
                {
                    spartanAnimation = instance != null
                        ? instance.GetVisualComponent<SpartanSpriteAnimation>()
                        : GetComponentInChildren<SpartanSpriteAnimation>();
                }

                return spartanAnimation;
            }
        }

        private ElfRangerSpriteAnimation RangerAnimation
        {
            get
            {
                if (rangerAnimation == null || !rangerAnimation.enabled)
                {
                    rangerAnimation = instance != null
                        ? instance.GetVisualComponent<ElfRangerSpriteAnimation>()
                        : GetComponentInChildren<ElfRangerSpriteAnimation>();
                }

                return rangerAnimation;
            }
        }

        private SteamMechanicSpriteAnimation SteamAnimation
        {
            get
            {
                if (steamAnimation == null || !steamAnimation.enabled)
                {
                    steamAnimation = instance != null
                        ? instance.GetVisualComponent<SteamMechanicSpriteAnimation>()
                        : GetComponentInChildren<SteamMechanicSpriteAnimation>();
                }

                return steamAnimation;
            }
        }

        private ClockmakerSpriteAnimation ClockmakerAnimation
        {
            get
            {
                if (clockmakerAnimation == null || !clockmakerAnimation.enabled)
                {
                    clockmakerAnimation = instance != null
                        ? instance.GetVisualComponent<ClockmakerSpriteAnimation>()
                        : GetComponentInChildren<ClockmakerSpriteAnimation>();
                }

                return clockmakerAnimation;
            }
        }

        private DefaultCharacterSpriteAnimation DefaultAnimation
        {
            get
            {
                if (defaultAnimation == null || !defaultAnimation.enabled)
                {
                    defaultAnimation = instance != null
                        ? instance.GetVisualComponent<DefaultCharacterSpriteAnimation>()
                        : GetComponentInChildren<DefaultCharacterSpriteAnimation>();
                }

                return defaultAnimation;
            }
        }

        /// <summary>弹道视觉用的箭矢序列帧（只加载一次，全角色共用）。</summary>
        private Sprite[] ArrowFrames()
        {
            if (arrowFramesLoaded)
            {
                return arrowFrames;
            }

            arrowFramesLoaded = true;
            Sprite[] all = Resources.LoadAll<Sprite>("ElfRanger");
            if (all == null || all.Length == 0)
            {
                return null;
            }

            var picked = new List<Sprite>(12);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].name.StartsWith("ElfRanger_Arrow_", System.StringComparison.Ordinal))
                {
                    picked.Add(all[i]);
                }
            }

            picked.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            arrowFrames = picked.ToArray();
            return arrowFrames;
        }

        private void SpawnSwordDomain(AbilityDefinition definition)
        {
            if (swordDomain != null)
            {
                Destroy(swordDomain.gameObject);
            }

            float radius = Mathf.Max(0.5f, definition.RadiusCells * Mathf.Max(0.01f, unitsPerCell));
            float life = Mathf.Max(0.5f, definition.DurationSeconds);
            swordDomain = SwordsmanSwordDomain.Spawn(transform.position, instance, radius, life,
                definition.SlowPercent, definition.SlowSeconds,
                definition.DamageTakenBonusPercent, EffectDuration(definition), PairedOpponentId());
            if (logCasts)
            {
                Debug.Log("[剑域] 剑气领域展开 " + AbilityMath.Number(radius) + " 格，持续 "
                    + AbilityMath.Number(life) + " 秒", this);
            }
        }

        /// <summary>剑士在领域内出手时，把这一击的伤害向域内其他对手再扫一遍。</summary>
        private void TrySwordDomainAura(float damage, int tags, string sourceName)
        {
            if (swordDomain != null)
            {
                swordDomain.ApplySwordAura(instance, damage, tags, resolvedTargets, sourceName);
            }
        }

        // ---------------- 动作表现（与判定对齐） ----------------

        /// <summary>
        /// 用「施法者当前形象」的序列帧播一次攻击表现，命中帧再回调结算。
        ///
        /// 未集齐完整人设时，Cast/BasicAttack 已先调 BeginSkillVisual 把形象临时切到
        /// 技能所属人设（无美术的蒸汽机械师/钟表师保持默认剑士占位），所以这里播到的
        /// 就是技能人设的动画；集齐完整人设时形象常驻本命，按本命全套动画播。
        /// 拆卡混装机制不变：决定临时形象的是技能归属，而不是施法者原本的形象。
        /// </summary>
        private bool TryPlayCasterAction(System.Action onImpact)
        {
            SwordsmanSpriteAnimation swordsman = SwordAnimation;
            if (swordsman != null && swordsman.PlayAttack(onImpact))
            {
                return true;
            }

            // 斯巴达：本我「战阵横扫」等矩形技能走横扫分镜，命中帧 = 弧光帧（3 / 12fps = 0.25s）。
            // 放进来之后，这类技能不再是「按下瞬间第 0 帧结算、人物纹丝不动」。
            SpartanSpriteAnimation spartan = SpartanAnimation;
            if (spartan != null && spartan.PlaySweep(onImpact))
            {
                return true;
            }

            // 游侠：混装别的近战技能时用「重箭抬手」顶一段动作，避免血条掉了人不动。
            ElfRangerSpriteAnimation ranger = RangerAnimation;
            if (ranger != null && ranger.PlayHeavy(onImpact))
            {
                return true;
            }

            // 蒸汽机械师：混装近战技能时用蒸汽铳开火分镜顶替。
            SteamMechanicSpriteAnimation steam = SteamAnimation;
            if (steam != null && steam.PlayAttack(onImpact))
            {
                return true;
            }

            ClockmakerSpriteAnimation clockmaker = ClockmakerAnimation;
            if (clockmaker != null && clockmaker.PlayAttack(onImpact))
            {
                return true;
            }

            // 默认形象：没有专属技能分镜，用匕首突刺顶一下，保证「按下 → 有动作 → 结算」。
            DefaultCharacterSpriteAnimation fallback = DefaultAnimation;
            return fallback != null && fallback.PlayAttack(onImpact);
        }

        /// <summary>同 <see cref="TryPlayCasterAction"/>，但走突刺分镜。</summary>
        private bool TryPlayCasterDash(System.Action onImpact)
        {
            SwordsmanSpriteAnimation swordsman = SwordAnimation;
            if (swordsman != null && swordsman.PlayDash(onImpact))
            {
                return true;
            }

            // 游侠没有位移序列帧，用前闪分镜顶替。
            ElfRangerSpriteAnimation ranger = RangerAnimation;
            if (ranger != null && ranger.PlayDodge(true))
            {
                onImpact?.Invoke();
                return true;
            }

            return false;
        }
    }
}
