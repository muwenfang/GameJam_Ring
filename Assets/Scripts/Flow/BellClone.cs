using UnityEngine;

namespace Ring.Flow
{
    /// <summary>
    /// B12「复制体」的 id 与数值口径。
    ///
    /// 复制体刻意**不注册**进 <see cref="Ring.Bells.BellParticipantRegistry"/>：
    /// 它不是一个参与者，不参与淘汰计数、不参与配对、身上也不该被收牌。
    /// 但它必须是一个带 id 的 <see cref="CharacterInstance"/>，否则
    /// <see cref="ArenaPlan.OpponentOf"/> 找不到对手，AI 与平A 都会退化成「无对手」。
    ///
    /// 因此约定：复制体 id = <see cref="IdBase"/> + 本体 id，落在正 id 区之外，
    /// 任何需要「这是不是真人」的地方都先问 <see cref="IsCloneId"/>。
    /// </summary>
    public static class BellClone
    {
        /// <summary>复制体 id 起点；五个真人 id 是 0..4，不会撞号。</summary>
        public const int IdBase = 1000;

        /// <summary>B12：复制体生命低 20%。</summary>
        public const float DefaultHealthMultiplier = 0.8f;

        /// <summary>B12：复制体防御低 20%。</summary>
        public const float DefaultDefenseMultiplier = 0.8f;

        public const string DisplayPrefix = "复制体·";

        /// <summary>本体 id → 复制体 id。</summary>
        public static int IdOf(int sourceId)
        {
            return IdBase + Mathf.Max(0, sourceId);
        }

        /// <summary>该 id 是否属于复制体。</summary>
        public static bool IsCloneId(int id)
        {
            return id >= IdBase;
        }

        /// <summary>复制体 id → 本体 id；传入非复制体 id 时原样返回。</summary>
        public static int SourceOf(int cloneId)
        {
            return IsCloneId(cloneId) ? cloneId - IdBase : cloneId;
        }

        /// <summary>复制体显示名，例如「复制体·剑客」。</summary>
        public static string DisplayNameOf(string sourceName)
        {
            return DisplayPrefix + (string.IsNullOrEmpty(sourceName) ? "本体" : sourceName);
        }
    }
}
