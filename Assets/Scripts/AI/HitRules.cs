using Ring.Abilities;
using Ring.Combat;
using Ring.Flow;
using UnityEngine;

namespace Ring.AI
{
    /// <summary>
    /// S6 的「现在能不能打中」判定。只看形状与相对位置，不看对手意图。
    /// 数据全部来自 AbilityDefinition（公开技能表），不写死技能名。
    /// </summary>
    public static class HitRules
    {
        /// <summary>高度对齐容差，按形状分。</summary>
        public static float HeightTolerance(AbilityShape shape)
        {
            switch (shape)
            {
                case AbilityShape.Line:
                case AbilityShape.Fan:
                    return 0.6f;
                case AbilityShape.Rect:
                    return 1.0f;
                case AbilityShape.Circle:
                case AbilityShape.Ground:
                    return 1.2f;
                default:
                    return 1.0f;
            }
        }

        /// <summary>
        /// 这个技能在「现在」这个位置关系下能不能打到对手。
        /// note 会写进决策日志，方便对着录像查「为什么没放」。
        /// </summary>
        public static bool CanHit(
            AbilityDefinition def,
            PerceptionSnapshot s,
            AbilityCaster caster,
            out string note)
        {
            note = string.Empty;
            if (def == null)
            {
                note = "无技能定义";
                return false;
            }

            if (def.IsPassive)
            {
                note = "被动";
                return false;
            }

            float dist = s.DistanceCells;
            float height = Mathf.Abs(s.HeightDeltaCells);

            // 飞刃类：没回来就不能再放。
            if (def.Returns && caster != null && caster.ActiveProjectileCount > 0)
            {
                note = "在途未归";
                return false;
            }

            // 冲刺类：落点在射程 + 0.5 格内。
            if (def.DashCells > 0f)
            {
                float reach = Mathf.Max(def.RangeCells, 0f) + def.DashCells + 0.5f;
                bool okDash = dist <= reach && height <= HeightTolerance(def.Shape);
                note = okDash ? "冲刺够到" : "冲刺够不到";
                return okDash;
            }

            float range = Mathf.Max(def.RangeCells, 0f);

            switch (def.Shape)
            {
                case AbilityShape.Self:
                {
                    bool ok = dist <= 1.5f;
                    note = ok ? "贴脸" : "自身技能，距离过远";
                    return ok;
                }

                case AbilityShape.Rect:
                {
                    bool ok = dist <= range + 0.2f && height <= HeightTolerance(def.Shape);
                    note = ok ? "矩形够到" : "矩形差距离/高度";
                    return ok;
                }

                case AbilityShape.Line:
                {
                    bool ok = dist <= range && height <= 0.6f;
                    note = ok ? "直线对齐" : "直线差距离/高度";
                    return ok;
                }

                case AbilityShape.Fan:
                {
                    // 散弹只要有一片能扫到。
                    bool ok = dist <= range && height <= 0.8f && (def.PelletCount > 0 || def.Damage > 0f);
                    note = ok ? "散弹覆盖" : "散弹够不到";
                    return ok;
                }

                case AbilityShape.Circle:
                {
                    float r = Mathf.Max(range, def.RadiusCells);
                    bool ok = dist <= r && height <= HeightTolerance(def.Shape);
                    note = ok ? "领域在半径内" : "领域够不到";
                    return ok;
                }

                case AbilityShape.Ground:
                {
                    float r = Mathf.Max(range, def.RadiusCells, Mathf.Max(def.AreaLengthCells, def.AreaWidthCells));
                    bool ok = dist <= r && height <= HeightTolerance(def.Shape);
                    note = ok ? "地面区域够到" : "地面区域够不到";
                    return ok;
                }

                default:
                {
                    bool ok = dist <= range && height <= 1.0f;
                    note = ok ? "默认射程够到" : "默认射程够不到";
                    return ok;
                }
            }
        }

        /// <summary>S3：按招式形状选躲法。返回 None 表示「站着吃」或「没答案」。</summary>
        public static EvasionAnswer SuggestEvasion(Threat threat, PerceptionSnapshot s, bool dodgeReady, bool grounded)
        {
            switch (threat.Kind)
            {
                case ThreatKind.MeleeRect:
                case ThreatKind.Dash:
                    // 近身矩形/冲刺：有闪避就后撤，没有就纯后退。
                    return dodgeReady ? EvasionAnswer.DodgeBack : EvasionAnswer.WalkOut;

                case ThreatKind.Line:
                case ThreatKind.Spread:
                    // 水平弹道横向闪不掉，必须改高度；来不及才闪避。
                    if (grounded)
                    {
                        return EvasionAnswer.Jump;
                    }

                    return dodgeReady ? EvasionAnswer.DodgeSide : EvasionAnswer.None;

                case ThreatKind.DelayedLock:
                    return dodgeReady ? EvasionAnswer.DodgeSide : EvasionAnswer.WalkOut;

                case ThreatKind.Zone:
                    // 领域：水平退出半径。
                    return dodgeReady ? EvasionAnswer.DodgeBack : EvasionAnswer.WalkOut;

                default:
                    return EvasionAnswer.None;
            }
        }
    }
}
