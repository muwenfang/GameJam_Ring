using System.Collections.Generic;
using Ring.Abilities;
using Ring.Combat;
using Ring.Flow;
using UnityEngine;

namespace Ring.AI
{
    /// <summary>
    /// 人机大脑：每 0.1 秒把 S0→S7 这条守卫链走一遍，第一个 Handled 的节点结束本 tick。
    ///
    /// 这不是经典行为树（没有选择器/序列器/黑板），而是「线性责任链 + 优先级」：
    /// 列序就是优先级，S3 的威胁永远压在 S7 的出手之前。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/AI/行为树 AIBrain")]
    public sealed class AIBrain : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("行为树配置（难度/激进程度/误差档）。留空则运行时创建默认配置。")]
        private AIProfile profile;

        [SerializeField]
        [Tooltip("可选：强制指定对手。留空则由 ArenaPlan 的 1v1 配对决定。")]
        private CharacterInstance enemyOverride;

        [SerializeField]
        [Tooltip("关掉后 AI 只站桩，不再决策（用于暂停/非当前场次）。")]
        private bool aiEnabled = true;

        private static readonly IAIStage[] Stages =
        {
            new RefreshStage(),
            new FacingStage(),
            new PerceptionStage(),
            new ThreatStage(),
            new SelfSkillStage(),
            new PositioningStage(),
            new HitPredictStage(),
            new ExecuteStage(),
        };

        private CharacterInstance self;
        private AbilityCaster caster;
        private CombatBody body;
        private AIActuator actuator;
        private readonly CastMemory memory = new CastMemory();
        private readonly List<CharacterInstance> instanceCache = new List<CharacterInstance>(12);

        private float nextTickTime;
        private float nextCacheTime;
        private int tickIndex;

        public AIProfile Profile
        {
            get { return profile; }
        }

        public string LastStage { get; private set; }

        public string LastReason { get; private set; }

        public AIAction LastAction { get; private set; }

        private void Awake()
        {
            self = GetComponent<CharacterInstance>();
            caster = GetComponent<AbilityCaster>();
            body = GetComponent<CombatBody>();
            actuator = new AIActuator(self, caster, body);

            if (profile == null)
            {
                profile = AIProfile.CreateDefault();
            }
        }

        private void OnEnable()
        {
            CombatEvents.OnSkillCast += HandleSkillCast;
            nextTickTime = Time.time + Random.Range(0f, 0.1f);
        }

        private void OnDisable()
        {
            CombatEvents.OnSkillCast -= HandleSkillCast;
            if (actuator != null)
            {
                actuator.StopMoving();
            }

            if (caster != null)
            {
                caster.ClearAiAim();
            }
        }

        private void Update()
        {
            if (!aiEnabled || self == null || self.IsDead)
            {
                return;
            }

            if (!MatchSpawner.IsAiActive(self.Id))
            {
                if (actuator != null)
                {
                    actuator.StopMoving();
                }

                return;
            }

            if (Time.time < nextTickTime)
            {
                return;
            }

            float tick = profile != null ? Mathf.Max(0.02f, profile.TickSeconds) : 0.1f;
            nextTickTime = Time.time + tick;
            tickIndex++;

            if (profile != null && profile.ReactionDelayTicks > 0 && tickIndex % (profile.ReactionDelayTicks + 1) != 0)
            {
                return;
            }

            Tick();
        }

        private void Tick()
        {
            memory.Prune(Time.time);
            CharacterInstance enemy = ResolveEnemy();
            if (enemy == null || enemy.IsDead)
            {
                actuator.StopMoving();
                LastStage = "S0";
                LastReason = "无对手";
                return;
            }

            PerceptionSnapshot snapshot = Perception.Build(self, enemy, caster, profile, memory, Time.time);
            AIContext ctx = new AIContext(self, enemy, snapshot, profile, caster, body, Time.time);
            if (actuator != null)
            {
                actuator.AimSign = snapshot.ToEnemySign;
            }

            for (int i = 0; i < Stages.Length; i++)
            {
                StageResult result = Stages[i].Evaluate(ctx);
                if (result.Verdict != StageVerdict.Handled)
                {
                    continue;
                }

                LastStage = Stages[i].Id;
                LastReason = result.Reason;
                LastAction = result.Action;
                actuator.Execute(result.Action);

                if (profile != null && profile.LogActions && result.Action.Kind != AIActionKind.Wait)
                {
                    Debug.Log("[AI] " + self.DisplayName + " " + Stages[i].Id + " → " + result.Action, this);
                }

                return;
            }

            // 理论上 S7 一定会 Handled；兜底避免站桩。
            actuator.StopMoving();
            LastStage = "S7";
            LastReason = "链条走完";
        }

        private void HandleSkillCast(SkillCastEvent evt)
        {
            if (self == null || evt.CasterId == self.Id)
            {
                return;
            }

            memory.Record(evt, Time.time);
        }

        private CharacterInstance ResolveEnemy()
        {
            if (enemyOverride != null && !enemyOverride.IsDead)
            {
                return enemyOverride;
            }

            // 只读 ArenaPlan 的公开配对，不碰对方的运行时状态。
            var plan = GameFlow.Instance != null ? GameFlow.Instance.CurrentPlan : null;
            if (plan != null)
            {
                int opponentId = plan.OpponentOf(self.Id);
                if (opponentId >= 0)
                {
                    CharacterInstance paired = FindById(opponentId);
                    if (paired != null && !paired.IsDead)
                    {
                        return paired;
                    }
                }

                // 有对局计划时绝不跨场次就近抓人：场外两人只隔 0.6 格停着，
                // 一旦对手死了就转头打邻居，会把没上场的人对掉。
                return null;
            }

            // 没有对局计划的场景（单角色试玩/测试）才退回就近选敌。
            return FindNearest();
        }

        private CharacterInstance FindById(int id)
        {
            RefreshCache();
            for (int i = 0; i < instanceCache.Count; i++)
            {
                if (instanceCache[i] != null && instanceCache[i].Id == id)
                {
                    return instanceCache[i];
                }
            }

            return null;
        }

        private CharacterInstance FindNearest()
        {
            RefreshCache();
            CharacterInstance best = null;
            float bestDistance = float.MaxValue;
            Vector3 origin = transform.position;
            for (int i = 0; i < instanceCache.Count; i++)
            {
                CharacterInstance other = instanceCache[i];
                if (other == null || other == self || other.IsDead)
                {
                    continue;
                }

                float distance = (other.transform.position - origin).sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = other;
                }
            }

            return best;
        }

        private void RefreshCache()
        {
            if (Time.time < nextCacheTime && instanceCache.Count > 0)
            {
                return;
            }

            nextCacheTime = Time.time + 1f;
            instanceCache.Clear();
            CharacterInstance[] found = FindObjectsByType<CharacterInstance>(FindObjectsInactive.Exclude);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null)
                {
                    instanceCache.Add(found[i]);
                }
            }
        }

        /// <summary>场次切换/暂停时由 MatchSpawner 调用：只让当前那一场 tick。</summary>
        public void SetEnabled(bool value)
        {
            aiEnabled = value;
            if (!value && actuator != null)
            {
                actuator.StopMoving();
            }
        }

        public void SetProfile(AIProfile value)
        {
            if (value != null)
            {
                profile = value;
            }
        }

        public void SetEnemy(CharacterInstance value)
        {
            enemyOverride = value;
        }

        public void SetCaster(AbilityCaster value)
        {
            caster = value;
            actuator = new AIActuator(self, caster, body);
        }

        private void OnDrawGizmosSelected()
        {
            if (self == null || profile == null || !profile.DrawOverlay)
            {
                return;
            }

            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(transform.position, 0.4f);
        }
    }
}
