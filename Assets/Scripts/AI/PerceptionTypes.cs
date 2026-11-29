using System.Collections.Generic;
using Ring.Abilities;
using Ring.Characters;
using Ring.Combat;
using UnityEngine;

namespace Ring.AI
{
    public enum ThreatKind
    {
        MeleeRect,
        Dash,
        Line,
        Spread,
        DelayedLock,
        Zone,
    }

    public enum EvasionAnswer
    {
        None,
        DodgeBack,
        Jump,
        DodgeSide,
        WalkOut,
    }

    /// <summary>一条在途威胁。TimeToHit 是「还有多久打到我」，单位秒。</summary>
    public readonly struct Threat
    {
        public readonly ThreatKind Kind;
        public readonly float TimeToHit;
        public readonly float Damage;
        public readonly Vec2 Origin;
        public readonly float Radius;
        public readonly int SourceId;
        public readonly string Name;

        public Threat(ThreatKind kind, float timeToHit, float damage, Vec2 origin, float radius, int sourceId, string name)
        {
            Kind = kind;
            TimeToHit = timeToHit;
            Damage = damage;
            Origin = origin;
            Radius = radius;
            SourceId = sourceId;
            Name = name;
        }

        public override string ToString()
        {
            return Name + " " + Kind + " +" + TimeToHit.ToString("0.00") + "s";
        }
    }

    /// <summary>我方一个攻击技能在当前帧的可用性与命中判定结果。</summary>
    public readonly struct Candidate
    {
        public readonly AbilitySlot Slot;
        public readonly AbilityDefinition Definition;
        public readonly bool Ready;
        public readonly bool CanHit;
        public readonly string Note;

        public Candidate(AbilitySlot slot, AbilityDefinition definition, bool ready, bool canHit, string note)
        {
            Slot = slot;
            Definition = definition;
            Ready = ready;
            CanHit = canHit;
            Note = note;
        }
    }

    public enum Strength
    {
        Weak,
        Even,
        Strong,
    }

    /// <summary>
    /// S2 算出来的感知快照。它是「可见信息 + 公开表」的结论，不含任何对方内部状态。
    /// S3/S4/S5/S6/S7 只读这一份数据。
    /// </summary>
    public sealed class PerceptionSnapshot
    {
        public Vec2 SelfPosition;
        public Vec2 EnemyPosition;

        /// <summary>水平距离（格）。</summary>
        public float DistanceCells;

        /// <summary>高度差（格）。</summary>
        public float HeightDeltaCells;

        /// <summary>我当前朝向的正负。</summary>
        public int FacingSign = 1;

        /// <summary>「我 → 对手」的正负。</summary>
        public int ToEnemySign = 1;

        public float SelfHealthRatio = 1f;
        public float EnemyHealthRatio = 1f;

        /// <summary>已认出的对方槽位数（0–5）。</summary>
        public int KnownSlots;

        /// <summary>置信度 = 已认出槽位 / 5 × 信息利用率。</summary>
        public float Confidence;

        public float MyScore;
        public float EnemyScore;

        /// <summary>技能组差距，已乘置信度；正数表示我占优。</summary>
        public float SkillGap;

        /// <summary>对方下一步要进攻的可能性（0–1）。</summary>
        public float IntentGuess;

        public Strength Strength = Strength.Even;

        public bool EnemyAirborne;

        /// <summary>对手当前是否面朝我（S5 判断「他是不是冲我来的」）。</summary>
        public bool EnemyFacingMe;

        /// <summary>对手估算还有几个攻击技能是好的（0–3）。</summary>
        public int EnemyReadyAttacks;

        /// <summary>我自己还有几个攻击技能是好的（0–3）。</summary>
        public int MyReadyAttacks;

        /// <summary>对手是否已进入我最长攻击射程（S5 用）。</summary>
        public bool EnemyInMyRange;

        public float EnemyPersona;

        /// <summary>是否已通过「平A起手」反推出对方角色（反推出后特质也可知）。</summary>
        public bool EnemyPersonaKnown;

        /// <summary>对方人设；EnemyPersonaKnown 为 false 时无意义。</summary>
        public PersonaId EnemyPersonaId;

        public readonly List<Threat> Threats = new List<Threat>(8);
        public readonly List<Candidate> Candidates = new List<Candidate>(3);

        public bool HasThreatWithin(float seconds)
        {
            for (int i = 0; i < Threats.Count; i++)
            {
                if (Threats[i].TimeToHit <= seconds)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>取时间上最紧迫的一条威胁；没有则返回 false。</summary>
        public bool TryGetUrgentThreat(float horizon, out Threat threat)
        {
            threat = default(Threat);
            bool found = false;
            float best = float.MaxValue;
            for (int i = 0; i < Threats.Count; i++)
            {
                Threat t = Threats[i];
                if (t.TimeToHit > horizon)
                {
                    continue;
                }

                if (t.TimeToHit < best)
                {
                    best = t.TimeToHit;
                    threat = t;
                    found = true;
                }
            }

            return found;
        }

        public bool AnyCandidateCanHit()
        {
            for (int i = 0; i < Candidates.Count; i++)
            {
                if (Candidates[i].CanHit && Candidates[i].Ready)
                {
                    return true;
                }
            }

            return false;
        }

        public bool TryGetCandidate(AbilitySlot slot, out Candidate candidate)
        {
            for (int i = 0; i < Candidates.Count; i++)
            {
                if (Candidates[i].Slot == slot)
                {
                    candidate = Candidates[i];
                    return true;
                }
            }

            candidate = default(Candidate);
            return false;
        }

        /// <summary>把 S3 的威胁表按「到达时间」排好序，S7 的 commit check 直接用。</summary>
        public void SortThreats()
        {
            Threats.Sort(CompareThreat);
        }

        private static int CompareThreat(Threat a, Threat b)
        {
            return a.TimeToHit.CompareTo(b.TimeToHit);
        }
    }
}
