using UnityEngine;

namespace Ring.AI
{
    /// <summary>
    /// AI 的「性格」与「手感」。同一套节点用不同参数即可得到新兵/老兵/大师，
    /// 不要靠复制一份决策代码来做难度。
    /// </summary>
    [CreateAssetMenu(fileName = "AIProfile", menuName = "钟声/AI/行为树配置", order = 60)]
    public sealed class AIProfile : ScriptableObject
    {
        [Header("节拍")]
        [Tooltip("决策间隔，秒。信息图规定 0.1 秒一次，不要随手改。")]
        public float TickSeconds = 0.1f;

        [Tooltip("额外反应延迟（拍数）。0 = 当拍就反应；1–2 会让 AI 显得像人。")]
        public int ReactionDelayTicks;

        [Header("感知误差（难度旋钮）")]
        [Tooltip("冷却估算误差，秒。信息图五档：1.20 / 0.80 / 0.50 / 0.25 / 0.12。")]
        public float CooldownErrorSeconds = 0.50f;

        [Tooltip("意图预判噪声。信息图五档：0.80 / 0.60 / 0.35 / 0.20 / 0.10。")]
        public float IntentNoise = 0.35f;

        [Tooltip("信息利用率，乘进置信度。越低越容易「低估对手」。")]
        [Range(0f, 1f)]
        public float InfoUtilization = 0.7f;

        [Header("战斗倾向")]
        [Tooltip("没威胁时抑制闪避的程度。1 = 严格（有起手才闪），0 = 随手闪。")]
        [Range(0f, 1f)]
        public float DodgeDiscipline = 0.75f;

        [Tooltip("激进程度：高 = 舍得用 forward 闪避贴脸；低 = 留着躲。")]
        [Range(0f, 1f)]
        public float Aggressiveness = 0.5f;

        [Tooltip("前摇期间可承受的伤害（占最大生命比例）。低于此值才允许出手。")]
        [Range(0f, 1f)]
        public float CommitDamageRatio = 0.08f;

        [Tooltip("自我技能的血量缺口门槛（占治疗量的比例）。")]
        [Range(0f, 1f)]
        public float HealGapRatio = 0.6f;

        [Tooltip("「差一点够到」的容差（格），S5 用来决定要不要 forward 闪避拉近。")]
        public float RangeTolerance = 1.5f;

        [Tooltip("耐心：超我是否愿意等后摇。0 = 能放就放。")]
        [Range(0f, 1f)]
        public float Patience = 0.5f;

        [Header("调试")]
        [Tooltip("在屏幕上画当前决策链状态。")]
        public bool DrawOverlay = true;

        [Tooltip("把每次施法/闪避写进 Console。")]
        public bool LogActions;

        public static AIProfile CreateDefault()
        {
            AIProfile profile = CreateInstance<AIProfile>();
            profile.name = "AIProfile(Default)";
            return profile;
        }

        public static AIProfile CreateRookie()
        {
            AIProfile profile = CreateDefault();
            profile.name = "AIProfile(Rookie)";
            profile.CooldownErrorSeconds = 1.20f;
            profile.IntentNoise = 0.80f;
            profile.InfoUtilization = 0.35f;
            profile.DodgeDiscipline = 0.30f;
            profile.Aggressiveness = 0.35f;
            profile.Patience = 0.2f;
            return profile;
        }

        public static AIProfile CreateMaster()
        {
            AIProfile profile = CreateDefault();
            profile.name = "AIProfile(Master)";
            profile.CooldownErrorSeconds = 0.12f;
            profile.IntentNoise = 0.10f;
            profile.InfoUtilization = 0.95f;
            profile.DodgeDiscipline = 0.95f;
            profile.Aggressiveness = 0.65f;
            profile.CommitDamageRatio = 0.05f;
            return profile;
        }
    }
}
