using Ring.Abilities;
using Ring.Combat;
using Ring.Flow;
using UnityEngine;

namespace Ring.AI
{
    /// <summary>
    /// 唯一允许改世界的地方：把 <see cref="AIAction"/> 翻译成 CombatBody / AbilityCaster 的调用。
    /// 节点只产出意图，这里才产生副作用——所以节点可以离线单测。
    /// </summary>
    public sealed class AIActuator
    {
        private readonly CharacterInstance self;
        private readonly AbilityCaster caster;
        private readonly CombatBody body;

        /// <summary>本 tick 的朝向（-1/1），施法前写给 caster，避免它去读玩家鼠标。</summary>
        public int AimSign = 1;

        public AIActuator(CharacterInstance self, AbilityCaster caster, CombatBody body)
        {
            this.self = self;
            this.caster = caster;
            this.body = body;
        }

        public bool Execute(AIAction action)
        {
            switch (action.Kind)
            {
                case AIActionKind.Wait:
                    StopMoving();
                    return true;

                case AIActionKind.Face:
                    if (body != null)
                    {
                        body.SetFacing(new Vec2(action.Direction, 0f));
                        return true;
                    }

                    return false;

                case AIActionKind.Move:
                    if (body != null)
                    {
                        // 不在这里改朝向：S1 已经决定脸朝哪，横移/后撤要保持面向对手。
                        body.SetMoveInput(new Vec2(action.Direction, 0f), false);
                        return true;
                    }

                    return false;

                case AIActionKind.Jump:
                    return body != null && body.RequestJump();

                case AIActionKind.Dodge:
                    if (body != null && body.RequestDodge(new Vec2(action.Direction, 0f)))
                    {
                        return true;
                    }

                    // 闪避没好：降级成走位，别站着挨打。
                    if (body != null)
                    {
                        body.SetMoveInput(new Vec2(action.Direction, 0f), false);
                    }

                    return false;

                case AIActionKind.Cast:
                    return Cast(action.Slot);

                case AIActionKind.CancelStance:
                    if (self != null && self.Combat != null)
                    {
                        self.Combat.CancelStance();
                        return true;
                    }

                    return false;
            }

            return false;
        }

        public void StopMoving()
        {
            if (body != null)
            {
                body.SetMoveInput(Vec2.Zero, false);
            }
        }

        private bool Cast(AbilitySlot slot)
        {
            if (caster == null || self == null || self.Combat == null)
            {
                return false;
            }

            StopMoving();
            caster.SetAiAim(AimSign);
            if (slot == AbilitySlot.BasicAttack)
            {
                return caster.BasicAttack();
            }

            return caster.Cast(slot);
        }
    }
}
