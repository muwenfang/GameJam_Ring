namespace Ring.Audio
{
    /// <summary>
    /// 动作音效槽位。一个槽位 = 一段可替换的音频 + 一套播放参数（音量 / 音高抖动 / 最小间隔）。
    ///
    /// 分工：
    /// - <c>Basic*</c>：五个人设的平A，按**技能卡所属人设**取（拆卡混装时听的是这一招的出处）；
    /// - <c>Skill*</c>：25 条技能里配了音的那些，同样按技能所属人设 + 槽位取，见 <see cref="AbilitySfxMap"/>；
    ///   没配的槽位（剑意、敛息、绝对防御、狂战、自然恩赐、缚地荆棘、高性能模式）保持安静；
    /// - <c>Whoosh / Bell / UiClick</c>：跳跃闪避冲刺、钟声、界面点击；
    /// - <c>Ambience*</c> / <c>Steam*</c> / <c>VineEntangle</c>：地图环境音，由 MapKit 机制脚本启停
    ///   （雨夜竹林雨声循环、蒸汽井盖预警与喷发、精灵森林藤蔓冒芽）。
    ///
    /// 新增槽位时必须同步三处：本枚举、<see cref="SfxCues.Count"/>、<see cref="SfxLibrary"/> 的默认参数表，
    /// 否则那条会静音。
    /// </summary>
    public enum SfxCue
    {
        None = 0,

        // ---- 平A（按技能所属人设）----
        BasicSwordsman = 1,
        BasicSteam = 2,
        BasicSpartan = 3,
        BasicRanger = 4,
        BasicClockmaker = 5,

        // ---- 技能（按技能所属人设 + 槽位）----
        SkillSwordDomain = 6,      // 剑客·超我「剑域」：完整连斩
        SkillSteamSpray = 7,       // 机械师·本我「高压喷射」
        SkillSteamVent = 8,        // 机械师·自我「紧急排气」
        SkillSpartanSweep = 9,     // 斯巴达·本我「战阵横扫」
        SkillRangerHeavy = 10,     // 游侠·本我「破甲重箭」
        SkillClockAgeThrow = 11,   // 钟表师·本我「催龄」起手：扔出怀表
        SkillClockAgeSpin = 12,    // 钟表师·本我「催龄」命中帧：时钟快速旋转
        SkillClockRewind = 13,     // 钟表师·自我「回溯」
        SkillClockPendulum = 14,   // 钟表师·超我「慢摆」
        SkillClockReverse = 15,    // 钟表师·特质「逆时」：致死一击被撤销时

        // ---- 通用动作 ----
        Whoosh = 16,               // 跳跃 / 闪避 / 突进斩
        Bell = 17,
        UiClick = 18,

        // ---- 环境（可循环）----
        AmbienceBambooRain = 19,   // Z1 雨夜竹林雨声
        SteamWarn = 20,            // Z2 井盖预警
        SteamVent = 21,            // Z2 井盖喷发
        VineEntangle = 22,         // Z4 藤蔓缠绕
    }

    /// <summary>槽位的数量、中文名与（编辑器自动绑定用的）文件名关键字。</summary>
    public static class SfxCues
    {
        /// <summary>槽位总数；<see cref="SfxLibrary"/> 的配置数组按它定长。</summary>
        public const int Count = 23;

        private static readonly string[] Names =
        {
            "无",
            "剑客·近战横斩",
            "机械师·蒸汽铳",
            "斯巴达·长矛突刺",
            "游侠·游侠短弓",
            "钟表师·时钟飞刃",
            "剑客·剑域",
            "机械师·高压喷射",
            "机械师·紧急排气",
            "斯巴达·战阵横扫",
            "游侠·破甲重箭",
            "钟表师·催龄（扔表）",
            "钟表师·催龄（命中旋转）",
            "钟表师·回溯",
            "钟表师·慢摆",
            "钟表师·逆时",
            "破风（跳跃/闪避/突进）",
            "钟声",
            "界面点击",
            "环境·雨夜竹林雨声",
            "环境·蒸汽预警",
            "环境·蒸汽喷发",
            "环境·藤蔓缠绕",
        };

        /// <summary>文件名关键字（「钟声/音效/从素材生成音效库」按它自动填空槽）。</summary>
        private static readonly string[] FileHints =
        {
            string.Empty,
            "sword-swing",
            "蒸汽铳",
            "长矛突刺",
            "游侠短弓",
            "时钟飞刃",
            "剑域_完整连斩",
            "高压喷射",
            "紧急排气",
            "战阵横扫",
            "破甲重箭",
            "扔出怀表",
            "快速旋转",
            "回溯",
            "慢摆",
            "逆时",
            "swoosh",
            "钟声",
            "点击",
            "雨夜竹林",
            "阶段1",
            "阶段2",
            "藤蔓缠绕",
        };

        /// <summary>显示用中文名。</summary>
        public static string ToDisplayName(this SfxCue cue)
        {
            int index = (int)cue;
            return index >= 0 && index < Names.Length ? Names[index] : cue.ToString();
        }

        /// <summary>建议的素材文件名关键字（编辑器一键绑定用）。</summary>
        public static string ToFileNameHint(this SfxCue cue)
        {
            int index = (int)cue;
            return index >= 0 && index < FileHints.Length ? FileHints[index] : string.Empty;
        }
    }
}
