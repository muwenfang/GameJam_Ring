using Ring.Characters;

namespace Ring.Flow
{
    /// <summary>
    /// 战斗手感调参总闸（12-03 手调，按当前试玩手感覆盖文档数值）。
    ///
    /// 以后想自己调，只改这个文件里的数字即可：
    ///   · 跑动速度  → <see cref="PlayerMoveSpeedMultiplier"/>（只作用于玩家，敌人不受影响）
    ///   · 闪避距离  → <see cref="DodgeDistanceCells"/>（格，只作用于玩家；时长仍 0.25s，翻滚动画 6 帧/24fps 自动对齐）
    ///
    /// 突进不在这个文件：它的数值在技能表资产
    /// Assets/Data/Abilities/AbilityTuning.asset 的「剑客 / 本我 / 突进斩」条目里，
    /// 直接改 DashCells（格）与 DashSpeedCellsPerSecond（格/秒）即可。
    /// 当前 3 格 / 8 格每秒 = 0.375s，正好等于剑士突刺分镜的总长（6 帧 / 16fps）。
    /// </summary>
    public static class CombatTuning
    {
        /// <summary>玩家跑动速度倍率（1 = 按角色资产原速；1.35 ≈ 快三成半）。</summary>
        public const float PlayerMoveSpeedMultiplier = 2.2f;

        /// <summary>玩家闪避位移距离（格）。原 1 格，手感太短，改为 2 格；敌人仍按 CombatBody 的 1 格。</summary>
        public const float DodgeDistanceCells = 2f;

        /// <summary>
        /// 默认形象跑动的额外节拍系数（&lt; 1 = 更慢），**只管动画、不管移速，且只作用于玩家**。
        ///
        /// 默认形象是玩家最常见的形象（五格未集齐同一人设时就用它）。它的跑动素材 9 帧、步幅大，
        /// 再乘上 <see cref="PlayerMoveSpeedMultiplier"/> 的 2.2 倍后节拍变成
        /// 12 × 2.2 = 26.4fps → 9 帧只有 0.34s/圈，视觉上「倒腿」。
        /// 乘 0.68 后 ≈ 18fps → 0.50s/圈，回到正常跑动节拍。
        /// 敌人本来就是 1 倍速（12fps → 0.75s/圈），不乘这个系数，否则会反过来变慢。
        ///
        /// 只想微调就改这一个数：0.85 → 0.40s/圈，0.68 → 0.50s/圈，0.55 → 0.62s/圈。
        /// 注意调得过慢会让脚相对地面「打滑」（移速没变），这是唯一的代价。
        /// </summary>
        public const float PlayerDefaultRunAnimationTrim = 0.68f;

        /// <summary>
        /// 跑动序列帧的播放倍率：玩家跑得更快时，脚步循环按同样倍率加快，避免「人走帧不跟」的滑步。
        /// 敌人维持 1，保持原有节奏。
        /// </summary>
        public static float RunAnimationScale(CharacterInstance owner)
        {
            return owner != null && owner.IsPlayer ? PlayerMoveSpeedMultiplier : 1f;
        }
    }
}
