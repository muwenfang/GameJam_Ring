using Ring.Abilities;
using Ring.Combat;
using Ring.Flow;
using UnityEngine;

namespace Ring.AI
{
    /// <summary>
    /// S0 刷新评估：姿态 / 眩晕 / 定身 / 前摇 正常吗？
    /// 这是链条的闸门——不正常就只等待或解除姿态，绝不放技能。
    /// </summary>
    public sealed class RefreshStage : IAIStage
    {
        public string Id
        {
            get { return "S0"; }
        }

        public StageResult Evaluate(AIContext ctx)
        {
            CharacterInstance self = ctx.Self;
            if (self == null || self.IsDead)
            {
                return StageResult.Handled(AIAction.Wait("已阵亡"), "dead");
            }

            CombatantState combat = self.Combat;
            if (combat == null)
            {
                return StageResult.Continue("无战斗状态");
            }

            // 前摇/硬直中：这 0.1–0.5 秒不可取消，只能等。
            if (self.Abilities != null && self.Abilities.ComputeDerived().CastRemaining > 0.001f)
            {
                return StageResult.Handled(AIAction.Wait("前摇硬直"), "windup");
            }

            if (combat.Immobile)
            {
                return StageResult.Handled(AIAction.Wait("眩晕/定身"), "immobile");
            }

            if (combat.Stance.IsActive)
            {
                string stance = combat.Stance.CurrentId;
                if (stance == CombatStances.ShieldWall)
                {
                    // 举盾中：威胁很近才继续举，否则提前解除。
                    bool threatNear = ctx.Snapshot.HasThreatWithin(1.0f) || ctx.Snapshot.DistanceCells <= 2.5f;
                    if (!threatNear)
                    {
                        return StageResult.Handled(AIAction.CancelStance("举盾无威胁→解除"), "drop_shield");
                    }

                    return StageResult.Handled(AIAction.Wait("继续举盾"), "hold_shield");
                }

                return StageResult.Handled(AIAction.Wait("姿态中"), "stance");
            }

            return StageResult.Continue("状态正常");
        }
    }

    /// <summary>S1 朝向决策：脸正对着对手吗？</summary>
    public sealed class FacingStage : IAIStage
    {
        public string Id
        {
            get { return "S1"; }
        }

        public StageResult Evaluate(AIContext ctx)
        {
            PerceptionSnapshot s = ctx.Snapshot;
            if (s.ToEnemySign != 0 && s.FacingSign != s.ToEnemySign)
            {
                return StageResult.Handled(AIAction.Face(s.ToEnemySign, "转身面向对手"), "turn");
            }

            return StageResult.Continue("已正对");
        }
    }

    /// <summary>S2 感知与推算：本身不改世界，快照由 AIBrain 在链条之前算好。</summary>
    public sealed class PerceptionStage : IAIStage
    {
        public string Id
        {
            get { return "S2"; }
        }

        public StageResult Evaluate(AIContext ctx)
        {
            return StageResult.Continue("纯计算");
        }
    }

    /// <summary>
    /// S3 威胁规避：对方抬手 / 弹道飞来 / 脚下有荆棘吗？
    /// 闪避是「1 格位移」，不是无敌帧；没有在途威胁时不交，避免白扣冷却。
    /// </summary>
    public sealed class ThreatStage : IAIStage
    {
        public string Id
        {
            get { return "S3"; }
        }

        public StageResult Evaluate(AIContext ctx)
        {
            PerceptionSnapshot s = ctx.Snapshot;
            CombatBody body = ctx.Body;
            float horizon = Mathf.Max(0.35f, ctx.Profile.TickSeconds * 2f + 0.15f);

            Threat threat;
            if (!s.TryGetUrgentThreat(horizon, out threat))
            {
                return StageResult.Continue("无威胁");
            }

            bool dodgeReady = body != null && !body.IsDodging;
            bool grounded = body == null || !body.IsAirborne;

            // 预判威胁是「猜的」：只有闪避好了才值得为它交位移，否则继续走链。
            if (threat.Name == "预判" && !dodgeReady)
            {
                return StageResult.Continue("预判但无闪避");
            }

            EvasionAnswer answer = HitRules.SuggestEvasion(threat, s, dodgeReady, grounded);

            // 闪避纪律：威胁还远、且是「走过去就能躲」的类型时，不浪费闪避。
            if (threat.TimeToHit > 0.5f && answer == EvasionAnswer.DodgeBack && grounded)
            {
                answer = EvasionAnswer.WalkOut;
            }

            switch (answer)
            {
                case EvasionAnswer.Jump:
                    if (grounded)
                    {
                        return StageResult.Handled(AIAction.Jump("起跳越弹道"), "jump");
                    }

                    break;

                case EvasionAnswer.DodgeBack:
                    if (dodgeReady)
                    {
                        return StageResult.Handled(AIAction.Dodge(-s.ToEnemySign, "后闪避"), "dodge_back");
                    }

                    return StageResult.Handled(AIAction.Move(-s.ToEnemySign, "无闪避→后退"), "retreat");

                case EvasionAnswer.DodgeSide:
                    if (dodgeReady)
                    {
                        return StageResult.Handled(AIAction.Dodge(-s.ToEnemySign, "侧闪避离开锚点"), "dodge_side");
                    }

                    return StageResult.Handled(AIAction.Move(-s.ToEnemySign, "无闪避→挪位"), "sidestep");

                case EvasionAnswer.WalkOut:
                    return StageResult.Handled(AIAction.Move(-s.ToEnemySign, "退出威胁区"), "walk_out");
            }

            return StageResult.Continue("威胁无法处理");
        }
    }

    /// <summary>
    /// S4 自我时机：血少而且安全，值得用我那 1 个自我技能吗？
    /// 先判安全窗口，再判值不值（缺口 ≥ 治疗量六成，或有护盾/减伤需求）。
    /// </summary>
    public sealed class SelfSkillStage : IAIStage
    {
        public string Id
        {
            get { return "S4"; }
        }

        public StageResult Evaluate(AIContext ctx)
        {
            CharacterInstance self = ctx.Self;
            PerceptionSnapshot s = ctx.Snapshot;
            if (self == null || self.Loadout == null || self.Abilities == null || self.Combat == null)
            {
                return StageResult.Continue("缺组件");
            }

            AbilityDefinition ego = self.Loadout.GetDefinition(AbilitySlot.Ego);
            if (ego == null || !self.Abilities.IsReady(AbilitySlot.Ego) || !self.Combat.CanCastSkill(AbilitySlot.Ego))
            {
                return StageResult.Continue("自我未就绪");
            }

            bool defensive = ego.DamageReductionBonus > 0f || ego.ShieldAmount > 0f;
            bool safe = !s.HasThreatWithin(0.6f) && !s.EnemyInMyRange;
            if (!safe && !defensive)
            {
                return StageResult.Continue("不安全");
            }

            float missing = Mathf.Max(0f, self.MaxHealth - self.CurrentHealth);
            float heal = ego.HealAmount + ego.HealPerSecond * Mathf.Max(0f, ego.DurationSeconds) + ego.ShieldAmount * 0.5f;
            if (heal <= 0f)
            {
                return StageResult.Continue("非治疗型自我");
            }

            if (missing >= heal * ctx.Profile.HealGapRatio || s.SelfHealthRatio <= 0.55f)
            {
                return StageResult.Handled(AIAction.Cast(AbilitySlot.Ego, "血少且安全→自我"), "ego");
            }

            return StageResult.Continue("缺口不够");
        }
    }

    /// <summary>
    /// S5 走位管理：距离和高度合适吗？
    /// 劣势拉开、强势找人、对手在天上就等落地；差一点够不到时用 forward 闪避贴脸。
    /// </summary>
    public sealed class PositioningStage : IAIStage
    {
        public string Id
        {
            get { return "S5"; }
        }

        public StageResult Evaluate(AIContext ctx)
        {
            PerceptionSnapshot s = ctx.Snapshot;
            CombatBody body = ctx.Body;

            if (s.EnemyAirborne)
            {
                return StageResult.Handled(AIAction.Wait("对手在天上→等落地"), "wait_land");
            }

            float ideal = IdealRange(s);
            bool dodgeReady = body != null && !body.IsDodging && !body.IsAirborne;

            // 差一点够不到：射程上限 + 容差内，且闪避好了 → forward 贴脸。
            if (dodgeReady &&
                s.DistanceCells > ideal &&
                s.DistanceCells <= ideal + ctx.Profile.RangeTolerance &&
                ctx.Profile.Aggressiveness >= 0.5f)
            {
                return StageResult.Handled(AIAction.Dodge(s.ToEnemySign, "差一点→前闪贴近"), "close_gap");
            }

            if (s.DistanceCells > ideal + 0.5f)
            {
                return StageResult.Handled(AIAction.Move(s.ToEnemySign, "太远→走近"), "approach");
            }

            if (s.DistanceCells < ideal - 1.5f && ideal > 3f)
            {
                return StageResult.Handled(AIAction.Move(-s.ToEnemySign, "太近→拉开"), "back_off");
            }

            return StageResult.Continue("距离合适");
        }

        private static float IdealRange(PerceptionSnapshot s)
        {
            float ideal = 1.5f;
            for (int i = 0; i < s.Candidates.Count; i++)
            {
                AbilityDefinition def = s.Candidates[i].Definition;
                if (def == null || def.IsPassive || def.Damage <= 0f)
                {
                    continue;
                }

                ideal = Mathf.Max(ideal, def.RangeCells * 0.85f);
            }

            return ideal;
        }
    }

    /// <summary>
    /// S6 命中预判：我带的 3 个攻击技能里，现在有真能打中的吗？
    /// 一个都打不中时按强弱决定前压/后撤/等冷却。
    /// </summary>
    public sealed class HitPredictStage : IAIStage
    {
        public string Id
        {
            get { return "S6"; }
        }

        public StageResult Evaluate(AIContext ctx)
        {
            PerceptionSnapshot s = ctx.Snapshot;
            if (s.AnyCandidateCanHit())
            {
                return StageResult.Continue("有可命中技能");
            }

            switch (s.Strength)
            {
                case Strength.Strong:
                    return StageResult.Handled(AIAction.Move(s.ToEnemySign, "强势→前压找人"), "press");

                case Strength.Weak:
                    return StageResult.Handled(AIAction.Move(-s.ToEnemySign, "劣势→后退避战"), "retreat_weak");

                default:
                {
                    CombatBody body = ctx.Body;
                    if (body != null && !body.IsDodging && !body.IsAirborne && s.DistanceCells > 4f)
                    {
                        return StageResult.Handled(AIAction.Dodge(s.ToEnemySign, "均势→位移接敌"), "reposition");
                    }

                    return StageResult.Handled(AIAction.Wait("等冷却"), "wait_cd");
                }
            }
        }
    }

    /// <summary>
    /// S7 技能选择执行：按 超我 → 本我 → 平A → 特质改主意 挑一个。
    /// 关键：放不放必须在出手前用 S3 的威胁表算清——前摇 0.1–0.5 秒不可取消。
    /// </summary>
    public sealed class ExecuteStage : IAIStage
    {
        private static readonly AbilitySlot[] Order =
        {
            AbilitySlot.Superego,
            AbilitySlot.Id,
            AbilitySlot.BasicAttack,
        };

        public string Id
        {
            get { return "S7"; }
        }

        public StageResult Evaluate(AIContext ctx)
        {
            PerceptionSnapshot s = ctx.Snapshot;

            // ④ 特质改主意优先级最高：它是「真的换技能」。
            AIAction overrideAction;
            if (TraitOverrides.TryOverride(ctx, out overrideAction) && IsSafeToCommit(ctx, SlotDefinition(ctx, overrideAction.Slot)))
            {
                return StageResult.Handled(overrideAction, "trait_override");
            }

            for (int i = 0; i < Order.Length; i++)
            {
                AbilitySlot slot = Order[i];
                Candidate candidate;
                if (!s.TryGetCandidate(slot, out candidate) || !candidate.Ready || !candidate.CanHit)
                {
                    continue;
                }

                if (!IsSafeToCommit(ctx, candidate.Definition))
                {
                    continue;
                }

                return StageResult.Handled(AIAction.Cast(slot, "命中窗口"), "cast");
            }

            return StageResult.Handled(AIAction.Wait("挑不中→等0.1秒"), "no_target");
        }

        private static AbilityDefinition SlotDefinition(AIContext ctx, AbilitySlot slot)
        {
            return ctx.Self != null && ctx.Self.Loadout != null ? ctx.Self.Loadout.GetDefinition(slot) : null;
        }

        /// <summary>
        /// commit check：在前摇结束前，会不会被一条已知威胁打到超过容忍值。
        /// 会，就不放——因为放出去也躲不了。
        /// </summary>
        private static bool IsSafeToCommit(AIContext ctx, AbilityDefinition def)
        {
            if (ctx.Self == null)
            {
                return false;
            }

            float windup = def != null ? Mathf.Max(0f, def.WindupSeconds) : 0.2f;
            float limit = windup + ctx.Profile.TickSeconds + 0.02f;
            float tolerance = ctx.Self.MaxHealth * ctx.Profile.CommitDamageRatio;

            for (int i = 0; i < ctx.Snapshot.Threats.Count; i++)
            {
                Threat t = ctx.Snapshot.Threats[i];
                if (t.TimeToHit > limit)
                {
                    continue;
                }

                float weight = t.Name == "预判" ? 0.5f : 1f;
                if (t.Damage * weight > tolerance)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
