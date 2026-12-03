namespace Ring.Characters
{
    /// <summary>
    /// 全角色序列帧的**统一身高口径**。
    ///
    /// 问题背景：六套素材来自六个批次，画布尺寸、PPU、人物在画布中的占位全都不同。
    /// 直接沿用各自「看起来差不多」的 visualScale，实测站姿世界高度从 1.10 到 1.48 不等
    /// （剑客最小、蒸汽师最大），跨度约 34%，站在一起一眼就能看出大小不一致。
    ///
    /// 做法：只认一个基准——**默认形象待机首帧**（441 px / PPU 320 = 1.3781 世界单位）。
    /// 其余形象按「自己的待机首帧像素高 ÷ 自己的 PPU」算出原生世界高，再反算缩放倍率。
    /// 这样换任何素材、改任何 PPU，只要更新下面对应的 StandPixels 常量，身高就自动对齐。
    ///
    /// 注意两点：
    /// 1) 基准取的是**待机首帧**，不是组内最高帧。挥剑、跳跃、收腿帧的高度不代表身高，
    ///    用它们会把缩放算偏（剑客 Attack 组最高 207 px 含刀光，实际站姿只有 147 px）。
    /// 2) 这里只统一**总高**。宽度不做拉伸——斯巴达带盾、精灵带弓，体量本就该不同。
    /// </summary>
    public static class CharacterVisualFit
    {
        /// <summary>基准形象待机首帧的像素高（Assets/Resources/DefaultCharacter/Idle/Default_Idle_00.png）。</summary>
        public const float ReferenceStandPixels = 441f;

        /// <summary>基准形象素材的 PPU（见该 png 的 .meta）。</summary>
        public const float ReferencePixelsPerUnit = 320f;

        /// <summary>统一后的站姿世界高度，约 1.3781 世界单位。</summary>
        public const float ReferenceWorldHeight = ReferenceStandPixels / ReferencePixelsPerUnit;

        /// <summary>默认形象待机首帧像素高（同 ReferenceStandPixels，语义别名）。</summary>
        public const float DefaultStandPixels = 441f;

        /// <summary>
        /// 剑客待机帧像素高。剑客没有独立待机素材，`SwordsmanSpriteAnimation` 取
        /// Attack_00 作为待机（见其 LoadFrames），故按该帧实测 147 px / PPU 100。
        /// </summary>
        public const float SwordsmanStandPixels = 147f;

        /// <summary>斯巴达待机帧像素高（Spartan_Idle_00，1536² 画布 / PPU 780）。</summary>
        public const float SpartanStandPixels = 1180f;

        /// <summary>精灵游侠待机帧像素高（ElfRanger_Idle_00，800² 画布 / PPU 292）。</summary>
        public const float RangerStandPixels = 580f;

        /// <summary>蒸汽机械师待机帧像素高（SteamMechanic_Idle_00，460×512 / PPU 310）。</summary>
        public const float SteamStandPixels = 459f;

        /// <summary>钟表师待机帧像素高（Clockmaker_Idle_00，640×1024 / PPU 640）。</summary>
        public const float ClockmakerStandPixels = 941f;

        /// <summary>
        /// 反算缩放：让「standPixels / pixelsPerUnit × 返回值」恰好等于 <see cref="ReferenceWorldHeight"/>。
        /// 参数非法时返回 1，避免除零把角色压成不可见。
        /// </summary>
        /// <param name="standPixels">该形象待机首帧的不透明像素高。</param>
        /// <param name="pixelsPerUnit">该素材的 PPU（与 png .meta 一致）。</param>
        public static float ScaleFor(float standPixels, float pixelsPerUnit)
        {
            if (standPixels <= 0f || pixelsPerUnit <= 0f)
            {
                return 1f;
            }

            float nativeWorldHeight = standPixels / pixelsPerUnit;
            return ReferenceWorldHeight / nativeWorldHeight;
        }
    }
}
