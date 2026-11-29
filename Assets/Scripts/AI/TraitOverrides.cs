using Ring.Abilities;
using Ring.Characters;
using Ring.Flow;

namespace Ring.AI
{
    /// <summary>
    /// S7 的 ④「我带的 1 条特质改主意」。
    /// 注意：这里是真的换技能，不是写日志——返回 true 时 S7 优先执行这条，
    /// 而不是继续按 超我 → 本我 → 平A 的默认顺序挑。
    /// </summary>
    public static class TraitOverrides
    {
        public static bool TryOverride(AIContext ctx, out AIAction action)
        {
            action = default(AIAction);
            CharacterInstance self = ctx.Self;
            PerceptionSnapshot s = ctx.Snapshot;
            if (self == null || self.Abilities == null || self.Loadout == null)
            {
                return false;
            }

            switch (self.Persona)
            {
                case PersonaId.Swordsman:
                    // 剑意满 → 剑域（超我）。
                    if (self.Abilities.SwordIntentStacks >= StackNeed(self, 3) && IsHittable(s, AbilitySlot.Superego))
                    {
                        action = AIAction.Cast(AbilitySlot.Superego, "剑意满→剑域");
                        return true;
                    }

                    break;

                case PersonaId.SteamMechanic:
                    // 过载损耗蓄势 → 贴脸平A。
                    if (self.Abilities.ChargeReady && IsHittable(s, AbilitySlot.BasicAttack) && s.DistanceCells <= 2.5f)
                    {
                        action = AIAction.Cast(AbilitySlot.BasicAttack, "蓄势→贴脸平A");
                        return true;
                    }

                    break;

                case PersonaId.Spartan:
                    // 斯巴达韧性半血 → 稳住，用平A换血，不硬丢超我。
                    if (self.Abilities.HitsTaken >= 2 && s.SelfHealthRatio <= 0.55f && IsHittable(s, AbilitySlot.BasicAttack))
                    {
                        action = AIAction.Cast(AbilitySlot.BasicAttack, "韧性半血→稳平A");
                        return true;
                    }

                    break;

                case PersonaId.Ranger:
                    // 精灵之目满 → 重箭（超我）。
                    if (self.Abilities.HeavyArrowReady && IsHittable(s, AbilitySlot.Superego))
                    {
                        action = AIAction.Cast(AbilitySlot.Superego, "精灵之目满→重箭");
                        return true;
                    }

                    break;

                case PersonaId.Clockmaker:
                    // 逆时 CD 好 → 敢换血：本我好了就压上去。
                    if (self.Abilities.IsReady(AbilitySlot.Id) && IsHittable(s, AbilitySlot.Id) && s.Strength != Strength.Weak)
                    {
                        action = AIAction.Cast(AbilitySlot.Id, "逆时好→敢换血");
                        return true;
                    }

                    break;

                case PersonaId.Strongman:
                    // 力量 2 层 → 眩晕平A。
                    if (self.Abilities.WindGraceStacks >= StackNeed(self, 2) && IsHittable(s, AbilitySlot.BasicAttack))
                    {
                        action = AIAction.Cast(AbilitySlot.BasicAttack, "力量2层→眩晕平A");
                        return true;
                    }

                    break;
            }

            return false;
        }

        private static int StackNeed(CharacterInstance self, int fallback)
        {
            if (self.Loadout == null)
            {
                return fallback;
            }

            AbilityDefinition trait = self.Loadout.GetDefinition(AbilitySlot.Trait);
            return trait != null && trait.MaxStacks > 0 ? trait.MaxStacks : fallback;
        }

        private static bool IsHittable(PerceptionSnapshot s, AbilitySlot slot)
        {
            Candidate c;
            return s.TryGetCandidate(slot, out c) && c.Ready && c.CanHit;
        }
    }
}
