using System;
using Ring.Characters;
using UnityEngine;

namespace Ring.Flow
{
    /// <summary>
    /// 「没有接入动画的增益技能」在角色脚下生成光圈时使用的颜色表。
    ///
    /// 颜色按「技能所属人设」查，不跟施法者形象走：游侠借到钟表回溯，光圈是白色；
    /// 钟表师借到剑士敛息，光圈是墨蓝色。
    /// 直接挂在 <see cref="MatchSpawner"/> 的公开字段上，Inspector 里改完立即生效。
    /// </summary>
    [Serializable]
    public sealed class SkillRingPalette
    {
        [Header("无动画增益技能 · 脚下光圈颜色")]
        [Tooltip("剑士技能：墨蓝色")]
        public Color swordsman = new Color(0.12f, 0.28f, 0.60f, 1f);

        [Tooltip("游侠精灵技能：深绿色")]
        public Color ranger = new Color(0.08f, 0.52f, 0.22f, 1f);

        [Tooltip("斯巴达战士技能：红色")]
        public Color spartan = new Color(0.88f, 0.10f, 0.12f, 1f);

        [Tooltip("蒸汽机械师技能：深黄色")]
        public Color steamMechanic = new Color(0.90f, 0.64f, 0.04f, 1f);

        [Tooltip("钟表师技能：白色")]
        public Color clockmaker = new Color(1f, 1f, 1f, 1f);

        /// <summary>按「技能所属人设」取光圈颜色；未知人设回退为白色，避免出现透明/黑色光圈。</summary>
        public Color Get(PersonaId persona)
        {
            switch (persona)
            {
                case PersonaId.Swordsman:
                    return swordsman;
                case PersonaId.Ranger:
                    return ranger;
                case PersonaId.Spartan:
                    return spartan;
                case PersonaId.SteamMechanic:
                    return steamMechanic;
                case PersonaId.Clockmaker:
                    return clockmaker;
                default:
                    return Color.white;
            }
        }
    }
}
