using Ring.Abilities;
using Ring.Characters;

namespace Ring.Audio
{
    /// <summary>
    /// 「技能 → 音效槽位」的映射表。
    ///
    /// 为什么按 (人设, 槽位) 而不是按技能名：
    /// - 技能名是文案，随时可能改；25 条技能的 (人设, 槽位) 是稳定骨架；
    /// - 拆卡混装时听感要跟着「这一招的出处」走，而不是跟着角色本体走 —— 这一点和
    ///   <c>AbilityDefinition.Persona</c> 驱动形象切换是同一口径。
    ///
    /// 没配到音的槽位返回 <see cref="SfxCue.None"/>（剑意、敛息、绝对防御、狂战、
    /// 自然恩赐、缚地荆棘、高性能模式）：这些是增益/防御/地形招式，配音反而分不清打人还是挨打。
    /// </summary>
    public static class AbilitySfxMap
    {
        /// <summary>平A 音效：按攻击卡所属人设取。</summary>
        public static SfxCue ForBasicAttack(PersonaId persona)
        {
            switch (persona)
            {
                case PersonaId.Swordsman:
                    return SfxCue.BasicSwordsman;
                case PersonaId.SteamMechanic:
                    return SfxCue.BasicSteam;
                case PersonaId.Spartan:
                    return SfxCue.BasicSpartan;
                case PersonaId.Ranger:
                    return SfxCue.BasicRanger;
                case PersonaId.Clockmaker:
                    return SfxCue.BasicClockmaker;
                default:
                    return SfxCue.BasicSwordsman;
            }
        }

        /// <summary>技能起手音效（按下瞬间，配合前摇一起响）。</summary>
        public static SfxCue ForSkill(PersonaId persona, AbilitySlot slot)
        {
            switch (persona)
            {
                case PersonaId.Swordsman:
                    // 突进斩用破风：位移类招式配挥砍声会让人以为是原地砍了一刀。
                    if (slot == AbilitySlot.Id) return SfxCue.Whoosh;
                    if (slot == AbilitySlot.Superego) return SfxCue.SkillSwordDomain;
                    return SfxCue.None;

                case PersonaId.SteamMechanic:
                    if (slot == AbilitySlot.Id) return SfxCue.SkillSteamSpray;
                    if (slot == AbilitySlot.Ego) return SfxCue.SkillSteamVent;
                    return SfxCue.None;

                case PersonaId.Spartan:
                    if (slot == AbilitySlot.Id) return SfxCue.SkillSpartanSweep;
                    return SfxCue.None;

                case PersonaId.Ranger:
                    if (slot == AbilitySlot.Id) return SfxCue.SkillRangerHeavy;
                    return SfxCue.None;

                case PersonaId.Clockmaker:
                    if (slot == AbilitySlot.Id) return SfxCue.SkillClockAgeThrow;
                    if (slot == AbilitySlot.Ego) return SfxCue.SkillClockRewind;
                    if (slot == AbilitySlot.Superego) return SfxCue.SkillClockPendulum;
                    return SfxCue.None;

                default:
                    return SfxCue.None;
            }
        }

        /// <summary>命中帧补音（前摇结束、伤害落地的瞬间）；只有「催龄」的第二段需要。</summary>
        public static SfxCue ForImpact(PersonaId persona, AbilitySlot slot)
        {
            if (persona == PersonaId.Clockmaker && slot == AbilitySlot.Id)
            {
                return SfxCue.SkillClockAgeSpin;
            }

            return SfxCue.None;
        }
    }
}
