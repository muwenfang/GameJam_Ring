using Ring.Abilities;
using Ring.Flow;

namespace Ring.AI
{
    /// <summary>
    /// 决策产物的种类。全部是「意图」，由 <see cref="AIActuator"/> 唯一负责落地，
    /// 这样节点本身保持无副作用，才能离线单测。
    /// </summary>
    public enum AIActionKind
    {
        None,
        Wait,
        Face,
        Move,
        Jump,
        Dodge,
        Cast,
        CancelStance,
    }

    /// <summary>一条动作意图：纯数据，不持有任何场景对象。</summary>
    public readonly struct AIAction
    {
        public readonly AIActionKind Kind;

        /// <summary>左右方向，只取 -1 / 0 / 1；Move 与 Dodge 使用。</summary>
        public readonly float Direction;

        /// <summary>Cast 时有效。</summary>
        public readonly AbilitySlot Slot;

        /// <summary>写进决策日志的原因，便于回放时对账。</summary>
        public readonly string Reason;

        public AIAction(AIActionKind kind, float direction, AbilitySlot slot, string reason)
        {
            Kind = kind;
            Direction = direction;
            Slot = slot;
            Reason = reason;
        }

        public static AIAction Wait(string reason)
        {
            return new AIAction(AIActionKind.Wait, 0f, AbilitySlot.Trait, reason);
        }

        public static AIAction Face(float direction, string reason)
        {
            return new AIAction(AIActionKind.Face, direction, AbilitySlot.Trait, reason);
        }

        public static AIAction Move(float direction, string reason)
        {
            return new AIAction(AIActionKind.Move, direction, AbilitySlot.Trait, reason);
        }

        public static AIAction Jump(string reason)
        {
            return new AIAction(AIActionKind.Jump, 0f, AbilitySlot.Trait, reason);
        }

        public static AIAction Dodge(float direction, string reason)
        {
            return new AIAction(AIActionKind.Dodge, direction, AbilitySlot.Trait, reason);
        }

        public static AIAction Cast(AbilitySlot slot, string reason)
        {
            return new AIAction(AIActionKind.Cast, 0f, slot, reason);
        }

        public static AIAction CancelStance(string reason)
        {
            return new AIAction(AIActionKind.CancelStance, 0f, AbilitySlot.Ego, reason);
        }

        public override string ToString()
        {
            return Kind + "(" + Reason + ")";
        }
    }

    public enum StageVerdict
    {
        /// <summary>本节点不接管，继续沿链往下走。</summary>
        Continue,

        /// <summary>本节点接管：执行动作并结束本 tick。</summary>
        Handled,
    }

    /// <summary>节点返回值。Handled 必须带动作。</summary>
    public readonly struct StageResult
    {
        public readonly StageVerdict Verdict;
        public readonly AIAction Action;
        public readonly string Reason;

        private StageResult(StageVerdict verdict, AIAction action, string reason)
        {
            Verdict = verdict;
            Action = action;
            Reason = reason;
        }

        public static StageResult Continue(string reason)
        {
            return new StageResult(StageVerdict.Continue, default(AIAction), reason);
        }

        public static StageResult Handled(AIAction action, string reason)
        {
            return new StageResult(StageVerdict.Handled, action, reason);
        }
    }

    /// <summary>
    /// 主链上的一个节点。约定：
    ///   · 只读 <see cref="AIContext"/>，绝不产生副作用；
    ///   · 返回 Continue 表示「本节点没有要做的」，链条继续；
    ///   · 返回 Handled 表示「本节点接管」，本 tick 到此结束并回到 S0。
    /// </summary>
    public interface IAIStage
    {
        string Id { get; }

        StageResult Evaluate(AIContext ctx);
    }

    /// <summary>一次 tick 的只读上下文。所有节点共享同一份快照，避免同一 tick 内数据不一致。</summary>
    public sealed class AIContext
    {
        public readonly CharacterInstance Self;
        public readonly CharacterInstance Enemy;
        public readonly PerceptionSnapshot Snapshot;
        public readonly AIProfile Profile;
        public readonly AbilityCaster Caster;
        public readonly CombatBody Body;
        public readonly float Now;

        public AIContext(
            CharacterInstance self,
            CharacterInstance enemy,
            PerceptionSnapshot snapshot,
            AIProfile profile,
            AbilityCaster caster,
            CombatBody body,
            float now)
        {
            Self = self;
            Enemy = enemy;
            Snapshot = snapshot;
            Profile = profile;
            Caster = caster;
            Body = body;
            Now = now;
        }
    }
}
