using System.Collections.Generic;
using Ring.Abilities;
using Ring.Combat;
using UnityEngine;

namespace Ring.AI
{
    /// <summary>
    /// 只记录「看得见」的施法起手：谁、哪个槽、什么名字、从哪放、什么时候。
    /// 这是 S3 威胁表和 S2「已认出槽位」的唯一来源，AI 不读对手的冷却字典。
    /// </summary>
    public sealed class CastMemory
    {
        public struct Entry
        {
            public int CasterId;
            public AbilitySlot Slot;
            public string AbilityName;
            public Vec2 Origin;
            public float Time;
            public bool HasAim;
        }

        private const float KeepSeconds = 4f;
        private readonly List<Entry> entries = new List<Entry>(64);

        public IReadOnlyList<Entry> Entries
        {
            get { return entries; }
        }

        public void Record(SkillCastEvent evt, float now)
        {
            entries.Add(new Entry
            {
                CasterId = evt.CasterId,
                Slot = evt.Slot,
                AbilityName = evt.AbilityName,
                Origin = evt.AimPoint,
                Time = now,
                HasAim = evt.HasAim,
            });
        }

        public void Prune(float now)
        {
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (now - entries[i].Time > KeepSeconds)
                {
                    entries.RemoveAt(i);
                }
            }
        }

        public void Clear()
        {
            entries.Clear();
        }

        /// <summary>这个槽位最近有没有被看到过，用于 S2 的「已认出 / 未认出」。</summary>
        public bool WasSeen(int casterId, AbilitySlot slot, float now, float window)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                if (e.CasterId == casterId && e.Slot == slot && now - e.Time <= window)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>距离上次看到对方这个槽位的起手过去了多久；没有记录返回一个大数。</summary>
        public float SecondsSinceLastCast(int casterId, AbilitySlot slot, float now)
        {
            float best = float.MaxValue;
            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                if (e.CasterId != casterId || e.Slot != slot)
                {
                    continue;
                }

                float age = now - e.Time;
                if (age < best)
                {
                    best = age;
                }
            }

            return best;
        }

        /// <summary>距离上次看到对方起手过去了多久；没有记录返回一个大数。</summary>
        public float SecondsSinceLastCast(int casterId, float now)
        {
            float best = float.MaxValue;
            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                if (e.CasterId != casterId)
                {
                    continue;
                }

                float age = now - e.Time;
                if (age < best)
                {
                    best = age;
                }
            }

            return best;
        }
    }
}
