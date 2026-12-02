namespace Ring.Characters
{
    /// <summary>
    /// 「现在挂在 Visual 上的是哪一套序列帧」。
    ///
    /// 与 <see cref="PersonaId"/> 分开的原因：未集齐完整人设时场上是**默认形象**
    /// （Assets/Resources/DefaultCharacter，只有待机/移动/跳跃/闪避），它不对应任何数值人设；
    /// 而钟表师至今没有美术，落到默认形象上占位。两者混用会让「形象 == 人设」的假设站不住。
    /// </summary>
    public enum VisualSkin
    {
        /// <summary>默认形象：未集齐完整人设时的本体（也用于没有美术的钟表师占位）。</summary>
        Default = 0,

        /// <summary>剑客：Assets/Resources/Swordsman。</summary>
        Swordsman = 1,

        /// <summary>蒸汽机械师：Assets/Resources/SteamMechanic。</summary>
        SteamMechanic = 2,

        /// <summary>斯巴达战士：Assets/Resources/Spartan/ImportedFrames。</summary>
        Spartan = 3,

        /// <summary>精灵游侠：Assets/Resources/ElfRanger。</summary>
        Ranger = 4,

        /// <summary>钟表师：Assets/Resources/Clockmaker。</summary>
        Clockmaker = 5,
    }

    /// <summary>人设 → 形象皮肤的映射，以及「这套形象能不能演出完整动作」的判定。</summary>
    public static class VisualSkins
    {
        /// <summary>人设对应的形象皮肤；没有美术的人设一律落回默认形象。</summary>
        public static VisualSkin Of(PersonaId persona)
        {
            switch (persona)
            {
                case PersonaId.Swordsman:
                    return VisualSkin.Swordsman;
                case PersonaId.SteamMechanic:
                    return VisualSkin.SteamMechanic;
                case PersonaId.Spartan:
                    return VisualSkin.Spartan;
                case PersonaId.Ranger:
                    return VisualSkin.Ranger;
                case PersonaId.Clockmaker:
                    return VisualSkin.Clockmaker;
                default:
                    return VisualSkin.Default;
            }
        }

        /// <summary>
        /// 这套形象是否有「攻击/技能」分镜。默认形象只有待机/移动/跳跃/闪避，
        /// 所以借别人设技能时仍要临时切形。
        /// </summary>
        public static bool HasActionArt(VisualSkin skin)
        {
            return skin != VisualSkin.Default;
        }


    }
}
