using System.Collections.Generic;
using Ring.Abilities;
using Ring.Characters;
using Ring.Combat;
using Ring.Flow;
using UnityEngine;

namespace Ring.AI
{
    /// <summary>
    /// 「公开技能表」的内存索引：30 条 AbilityDefinition 按人设/槽位/名字三种方式查。
    /// AI 只允许通过它了解对手，绝不碰对方的 AbilityRuntime。
    /// </summary>
    public static class PublicAbilityIndex
    {
        private const int PersonaCount = 6;

        private static readonly Dictionary<PersonaId, AbilityDefinition[]> byPersona =
            new Dictionary<PersonaId, AbilityDefinition[]>();

        private static readonly Dictionary<string, AbilityDefinition> byName =
            new Dictionary<string, AbilityDefinition>();

        private static readonly Dictionary<AbilitySlot, float> poolMean =
            new Dictionary<AbilitySlot, float>();

        private static readonly Dictionary<AbilityDefinition, float> scoreCache =
            new Dictionary<AbilityDefinition, float>();

        private static bool built;

        public static void EnsureBuilt()
        {
            if (built)
            {
                return;
            }

            built = true;
            byPersona.Clear();
            byName.Clear();
            poolMean.Clear();
            scoreCache.Clear();

            IReadOnlyList<AbilityDefinition> all = AbilityCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                AbilityDefinition def = all[i];
                if (def == null)
                {
                    continue;
                }

                AbilityDefinition[] slots;
                if (!byPersona.TryGetValue(def.Persona, out slots))
                {
                    slots = new AbilityDefinition[AbilitySlots.Count];
                    byPersona[def.Persona] = slots;
                }

                int index = (int)def.Slot;
                if (index >= 0 && index < slots.Length)
                {
                    slots[index] = def;
                }

                string display = def.ToDisplayName();
                if (!string.IsNullOrEmpty(display) && !byName.ContainsKey(display))
                {
                    byName[display] = def;
                }
            }

            // 每个槽位的「公开池均值」：认不出的槽位用它补齐，认不全时差距自然收缩。
            for (int slot = 0; slot < AbilitySlots.Count; slot++)
            {
                float sum = 0f;
                int count = 0;
                for (int p = 0; p < PersonaCount; p++)
                {
                    AbilityDefinition def = GetPersonaDef((PersonaId)p, (AbilitySlot)slot);
                    if (def != null)
                    {
                        sum += Score(def);
                        count++;
                    }
                }

                poolMean[(AbilitySlot)slot] = count > 0 ? sum / count : 0f;
            }
        }

        public static AbilityDefinition GetPersonaDef(PersonaId persona, AbilitySlot slot)
        {
            AbilityDefinition[] slots;
            if (!byPersona.TryGetValue(persona, out slots))
            {
                return null;
            }

            int index = (int)slot;
            return index >= 0 && index < slots.Length ? slots[index] : null;
        }

        public static AbilityDefinition FindByName(string displayName)
        {
            if (string.IsNullOrEmpty(displayName))
            {
                return null;
            }

            AbilityDefinition def;
            return byName.TryGetValue(displayName, out def) ? def : null;
        }

        public static float PoolMean(AbilitySlot slot)
        {
            float value;
            return poolMean.TryGetValue(slot, out value) ? value : 0f;
        }

        /// <summary>
        /// 单个技能的战力分。信息图给的权重：平A = DPS + 射程；本我 = 爆发 + 频率；
        /// 自我 = 回血 + 减伤 + 解控；超我 = 伤害 + 控制 + 增益；特质 = 伤害层/回血/防御/移速/保命/眩晕。
        /// 这里用一个统一公式近似，槽位权重在 Perception 里再乘。
        /// </summary>
        public static float Score(AbilityDefinition def)
        {
            if (def == null)
            {
                return 0f;
            }

            float cached;
            if (scoreCache.TryGetValue(def, out cached))
            {
                return cached;
            }

            float score = 0f;
            score += def.Damage * 0.9f;
            score += def.PelletDamage * Mathf.Max(1, def.PelletCount) * 0.55f;
            score += def.SecondaryDamage * 0.5f;
            score += def.HealAmount * 0.35f;
            score += def.HealPerSecond * 0.5f;
            score += def.ShieldAmount * 0.25f;
            score += def.RangeCells * 0.6f;
            score += Mathf.Sqrt(Mathf.Max(0f, def.AreaLengthCells * def.AreaWidthCells)) * 0.8f;
            score += def.RadiusCells * 0.5f;
            score += def.DashCells * 0.9f;
            score += def.StunSeconds * 3f;
            score += def.RootSeconds * 2f;
            score += def.SlowPercent * def.SlowSeconds * 0.6f;
            score += def.DamageReductionBonus * 12f;
            score += def.KnockbackCells * 0.4f;

            // 频率：冷却越短越值钱，但设上限，避免 0 冷却刷分。
            float cooldown = Mathf.Max(0.5f, def.CooldownSeconds);
            score += Mathf.Min(6f, 8f / cooldown);

            if (def.IsBasicAttack)
            {
                score *= 0.9f;
            }

            scoreCache[def] = score;
            return score;
        }

        /// <summary>槽位权重：超我最贵，自我是功能性开销。</summary>
        public static float SlotWeight(AbilitySlot slot)
        {
            switch (slot)
            {
                case AbilitySlot.Trait:
                    return 0.9f;
                case AbilitySlot.BasicAttack:
                    return 1.0f;
                case AbilitySlot.Id:
                    return 1.15f;
                case AbilitySlot.Ego:
                    return 0.75f;
                case AbilitySlot.Superego:
                    return 1.25f;
                default:
                    return 1f;
            }
        }
    }

    /// <summary>
    /// S2 的实现：只采集看得见的东西，拼出「感知快照」。
    /// 关键约束：不读对方冷却、不读对方 pending 意图、不读对方技能组对象。
    /// </summary>
    public static class Perception
    {
        /// <summary>「来得及反应」的窗口：0.1 秒 tick + 一点余量。</summary>
        public const float ReactionHorizon = 0.35f;

        public static PerceptionSnapshot Build(
            CharacterInstance self,
            CharacterInstance enemy,
            AbilityCaster caster,
            AIProfile profile,
            CastMemory memory,
            float now)
        {
            PublicAbilityIndex.EnsureBuilt();

            PerceptionSnapshot s = new PerceptionSnapshot();
            if (self == null)
            {
                return s;
            }

            float unitsPerCell = self.Body != null ? Mathf.Max(0.01f, self.Body.UnitsPerCell) : 1f;
            s.SelfPosition = ToVec2(self.transform.position);
            s.SelfHealthRatio = self.HealthRatio;

            if (enemy == null)
            {
                s.Strength = Strength.Even;
                return s;
            }

            s.EnemyPosition = ToVec2(enemy.transform.position);
            s.EnemyHealthRatio = enemy.HealthRatio;
            s.DistanceCells = Vec2.Distance(s.SelfPosition, s.EnemyPosition) / unitsPerCell;
            s.HeightDeltaCells = (s.EnemyPosition.Y - s.SelfPosition.Y) / unitsPerCell;
            s.FacingSign = self.Body != null ? self.Body.FacingSign : 1;
            s.ToEnemySign = s.EnemyPosition.X >= s.SelfPosition.X ? 1 : -1;
            s.EnemyAirborne = enemy.Body != null && enemy.Body.IsAirborne;
            s.EnemyFacingMe = enemy.Body != null && enemy.Body.FacingSign == -s.ToEnemySign;

            // ① 只有「平A起手」能反推角色；特质被动看不到，所以先不认。
            s.EnemyPersonaKnown = memory != null &&
                                  memory.WasSeen(enemy.Id, AbilitySlot.BasicAttack, now, 8f);
            s.EnemyPersonaId = enemy.Persona;
            s.EnemyPersona = (float)(int)enemy.Persona;

            // ②–④ 已认出的槽位拼画像，未认出的按公开池均值补齐。
            int known = 0;
            if (s.EnemyPersonaKnown)
            {
                known += 2; // 特质 + 平A 跟角色绑定
            }

            if (memory != null)
            {
                if (memory.WasSeen(enemy.Id, AbilitySlot.Id, now, 8f))
                {
                    known++;
                }

                if (memory.WasSeen(enemy.Id, AbilitySlot.Ego, now, 8f))
                {
                    known++;
                }

                if (memory.WasSeen(enemy.Id, AbilitySlot.Superego, now, 8f))
                {
                    known++;
                }
            }

            s.KnownSlots = Mathf.Clamp(known, 0, AbilitySlots.Count);
            float infoUtilization = profile != null ? profile.InfoUtilization : 0.7f;
            s.Confidence = Mathf.Clamp01(s.KnownSlots / (float)AbilitySlots.Count * infoUtilization);

            // ⑤–⑥ 双方战力分。我方按就绪度打折；敌方已认出的槽位精确算，认不出的用池均值。
            float myScore = 0f;
            float enemyScore = 0f;
            int myReady = 0;
            for (int i = 0; i < AbilitySlots.Count; i++)
            {
                AbilitySlot slot = (AbilitySlot)i;
                float weight = PublicAbilityIndex.SlotWeight(slot);

                AbilityDefinition mine = self.Loadout != null ? self.Loadout.GetDefinition(slot) : null;

                float myReadiness = ReadinessOf(self, slot);
                if (myReadiness >= 0.99f && (slot == AbilitySlot.BasicAttack || slot.IsSkill()))
                {
                    myReady++;
                }

                myScore += PublicAbilityIndex.Score(mine) * weight * (0.55f + 0.45f * myReadiness);

                float enemySlotScore;
                float enemyReadiness;
                ResolveEnemySlot(enemy, s, memory, now, slot, out enemySlotScore, out enemyReadiness);
                enemyScore += enemySlotScore * weight * (0.55f + 0.45f * enemyReadiness);
            }

            s.MyScore = myScore;
            s.EnemyScore = enemyScore;
            s.SkillGap = (myScore - enemyScore) * s.Confidence;

            // ⑦⑧ 冷却/意图只能估，不能读。误差是难度旋钮。
            s.MyReadyAttacks = myReady;
            s.EnemyReadyAttacks = EstimateEnemyReadyAttacks(enemy, s, memory, now);
            s.IntentGuess = EstimateIntent(s, profile, memory, enemy, now);

            // ⑨ 强弱 = 血量差 + 我方就绪度 + 技能组差距 × 置信度。
            float edge = (s.SelfHealthRatio - s.EnemyHealthRatio) * 6f
                         + (myReady - s.EnemyReadyAttacks) * 1.2f
                         + s.SkillGap * 0.5f;
            s.Strength = edge > 2.5f ? Strength.Strong : (edge < -2.5f ? Strength.Weak : Strength.Even);

            BuildThreats(s, enemy, memory, profile, now, unitsPerCell);
            s.SortThreats();

            BuildCandidates(self, caster, s);

            s.EnemyInMyRange = s.AnyCandidateCanHit();
            return s;
        }

        private static void ResolveEnemySlot(
            CharacterInstance enemy,
            PerceptionSnapshot s,
            CastMemory memory,
            float now,
            AbilitySlot slot,
            out float score,
            out float readiness)
        {
            score = PublicAbilityIndex.PoolMean(slot);
            readiness = 0.7f;

            AbilityDefinition observed = FindObserved(memory, enemy.Id, slot, now, 10f);
            if (observed != null)
            {
                score = PublicAbilityIndex.Score(observed);
                readiness = CooldownReadiness(observed, memory, enemy.Id, slot, now);
                return;
            }

            if (s.EnemyPersonaKnown)
            {
                // 反推出角色后，特质/平A 两个槽位是确定的。
                if (slot == AbilitySlot.Trait || slot == AbilitySlot.BasicAttack)
                {
                    AbilityDefinition known = PublicAbilityIndex.GetPersonaDef(s.EnemyPersonaId, slot);
                    if (known != null)
                    {
                        score = PublicAbilityIndex.Score(known);
                        readiness = CooldownReadiness(known, memory, enemy.Id, slot, now);
                    }
                }
            }
        }

        private static AbilityDefinition FindObserved(
            CastMemory memory,
            int casterId,
            AbilitySlot slot,
            float now,
            float window)
        {
            if (memory == null)
            {
                return null;
            }

            IReadOnlyList<CastMemory.Entry> entries = memory.Entries;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                CastMemory.Entry e = entries[i];
                if (e.CasterId == casterId && e.Slot == slot && now - e.Time <= window)
                {
                    return PublicAbilityIndex.FindByName(e.AbilityName);
                }
            }

            return null;
        }

        private static float ReadinessOf(CharacterInstance who, AbilitySlot slot)
        {
            if (who == null || who.Abilities == null || who.Combat == null)
            {
                return 1f;
            }

            if (slot == AbilitySlot.BasicAttack)
            {
                return who.Combat.CanBasicAttack ? 1f : 0f;
            }

            if (!who.Combat.CanCastSkill(slot))
            {
                return 0f;
            }

            if (who.Abilities.IsReady(slot))
            {
                return 1f;
            }

            float total = Mathf.Max(0.01f, who.Abilities.GetCooldownSeconds(slot));
            float left = who.Abilities.GetCooldownRemaining(slot);
            return Mathf.Clamp01(1f - left / total);
        }

        private static float CooldownReadiness(
            AbilityDefinition def,
            CastMemory memory,
            int casterId,
            AbilitySlot slot,
            float now)
        {
            if (def == null || memory == null)
            {
                return 0.7f;
            }

            float age = memory.SecondsSinceLastCast(casterId, slot, now);
            if (age >= float.MaxValue * 0.5f)
            {
                return 0.9f;
            }

            float cd = Mathf.Max(0.5f, def.CooldownSeconds);
            float left = Mathf.Max(0f, cd - age);
            return Mathf.Clamp01(1f - left / cd);
        }

        private static int EstimateEnemyReadyAttacks(
            CharacterInstance enemy,
            PerceptionSnapshot s,
            CastMemory memory,
            float now)
        {
            int count = 0;
            count += EstimateReady(enemy, s, memory, now, AbilitySlot.BasicAttack) ? 1 : 0;
            count += EstimateReady(enemy, s, memory, now, AbilitySlot.Id) ? 1 : 0;
            count += EstimateReady(enemy, s, memory, now, AbilitySlot.Superego) ? 1 : 0;
            return count;
        }

        private static bool EstimateReady(
            CharacterInstance enemy,
            PerceptionSnapshot s,
            CastMemory memory,
            float now,
            AbilitySlot slot)
        {
            AbilityDefinition def = FindObserved(memory, enemy.Id, slot, now, 10f);
            if (def == null && s.EnemyPersonaKnown)
            {
                def = PublicAbilityIndex.GetPersonaDef(s.EnemyPersonaId, slot);
            }

            if (def == null)
            {
                return true; // 未知就假设能放，逼玩家不敢站桩
            }

            if (def.CooldownSeconds <= 0f)
            {
                return true;
            }

            float age = memory != null ? memory.SecondsSinceLastCast(enemy.Id, slot, now) : float.MaxValue;
            if (age >= float.MaxValue * 0.5f)
            {
                return true;
            }

            return age >= def.CooldownSeconds;
        }

        private static float EstimateIntent(
            PerceptionSnapshot s,
            AIProfile profile,
            CastMemory memory,
            CharacterInstance enemy,
            float now)
        {
            float intent = 0f;
            if (s.DistanceCells <= 6f)
            {
                intent += 0.35f;
            }

            if (s.EnemyFacingMe)
            {
                intent += 0.25f;
            }

            if (s.EnemyReadyAttacks > 0)
            {
                intent += 0.2f;
            }

            if (memory != null && memory.SecondsSinceLastCast(enemy.Id, now) < 0.8f)
            {
                intent -= 0.3f;
            }

            float noise = Random.Range(-1f, 1f) * (profile != null ? profile.IntentNoise : 0.35f) * 0.25f;
            return Mathf.Clamp01(intent + noise);
        }

        private static void BuildThreats(
            PerceptionSnapshot s,
            CharacterInstance enemy,
            CastMemory memory,
            AIProfile profile,
            float now,
            float unitsPerCell)
        {
            if (memory == null)
            {
                return;
            }

            IReadOnlyList<CastMemory.Entry> entries = memory.Entries;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                CastMemory.Entry e = entries[i];
                if (e.CasterId != enemy.Id)
                {
                    continue;
                }

                float age = now - e.Time;
                AbilityDefinition def = PublicAbilityIndex.FindByName(e.AbilityName);
                if (def == null)
                {
                    continue;
                }

                if (def.Damage <= 0f && def.PelletDamage <= 0f && def.StunSeconds <= 0f && def.RootSeconds <= 0f)
                {
                    continue; // 纯增益/回血不构成威胁
                }

                float windup = Mathf.Max(0.02f, def.WindupSeconds);
                float tth = windup - age;
                if (tth < -0.15f)
                {
                    // 已经落地：这一招的判定过去了，再躲只是白扣闪避。
                    continue;
                }

                float reach = Mathf.Max(def.RangeCells, Mathf.Max(def.RadiusCells, def.AreaLengthCells));
                if (reach > 0f && s.DistanceCells > reach + 2f)
                {
                    continue;
                }

                float damage = def.Damage + def.PelletDamage * Mathf.Max(1, def.PelletCount) * 0.5f;
                s.Threats.Add(new Threat(
                    ToThreatKind(def),
                    Mathf.Max(0.02f, tth),
                    damage,
                    ToVec2(enemy.transform.position),
                    Mathf.Max(def.RangeCells, def.RadiusCells) * unitsPerCell,
                    enemy.Id,
                    def.ToDisplayName()));
            }

            // 预判：猜到他下一步要出手、而且现在没有在途威胁时，提前挂一条。
            // 必须是「偶发猜测」而不是恒真事实——否则只要对手面朝我，每 tick 都挂一条，
            // AI 会一直闪避、永远走不到 S5/S7。所以要求贴脸 + 概率触发。
            bool canPredict = s.EnemyReadyAttacks > 0
                              && s.IntentGuess >= 0.75f
                              && s.DistanceCells <= 3f
                              && !HasThreat(s, 0.8f)
                              && Random.value < 0.2f;
            if (canPredict)
            {
                AbilityDefinition guess = PublicAbilityIndex.GetPersonaDef(s.EnemyPersonaId, AbilitySlot.BasicAttack);
                ThreatKind kind = guess != null ? ToThreatKind(guess) : ThreatKind.Line;
                s.Threats.Add(new Threat(
                    kind,
                    (profile != null ? profile.TickSeconds : 0.1f) + 0.15f,
                    1f,
                    ToVec2(enemy.transform.position),
                    4f * unitsPerCell,
                    enemy.Id,
                    "预判"));
            }
        }

        private static bool HasThreat(PerceptionSnapshot s, float horizon)
        {
            for (int i = 0; i < s.Threats.Count; i++)
            {
                if (s.Threats[i].TimeToHit <= horizon)
                {
                    return true;
                }
            }

            return false;
        }

        private static ThreatKind ToThreatKind(AbilityDefinition def)
        {
            if (def.DashCells > 0f)
            {
                return ThreatKind.Dash;
            }

            switch (def.Shape)
            {
                case AbilityShape.Rect:
                    return ThreatKind.MeleeRect;
                case AbilityShape.Line:
                    return ThreatKind.Line;
                case AbilityShape.Fan:
                    return ThreatKind.Spread;
                case AbilityShape.Circle:
                    return ThreatKind.Zone;
                case AbilityShape.Ground:
                    return def.DurationSeconds > 1f ? ThreatKind.Zone : ThreatKind.DelayedLock;
                default:
                    return ThreatKind.MeleeRect;
            }
        }

        private static void BuildCandidates(CharacterInstance self, AbilityCaster caster, PerceptionSnapshot s)
        {
            if (self.Loadout == null)
            {
                return;
            }

            EvaluateCandidate(self, caster, s, AbilitySlot.BasicAttack);
            EvaluateCandidate(self, caster, s, AbilitySlot.Id);
            EvaluateCandidate(self, caster, s, AbilitySlot.Superego);
        }

        private static void EvaluateCandidate(
            CharacterInstance self,
            AbilityCaster caster,
            PerceptionSnapshot s,
            AbilitySlot slot)
        {
            AbilityDefinition def = self.Loadout.GetDefinition(slot);
            if (def == null)
            {
                return;
            }

            bool ready = slot == AbilitySlot.BasicAttack
                ? self.Combat != null && self.Combat.CanBasicAttack
                : self.Abilities != null && self.Abilities.IsReady(slot) && self.Combat != null && self.Combat.CanCastSkill(slot);

            string note = string.Empty;
            bool canHit = false;
            if (ready)
            {
                canHit = HitRules.CanHit(def, s, caster, out note);
            }
            if (string.IsNullOrEmpty(note))
            {
                note = ready ? string.Empty : "冷却/姿态";
            }

            s.Candidates.Add(new Candidate(slot, def, ready, canHit, note));
        }

        private static Vec2 ToVec2(Vector3 position)
        {
            return new Vec2(position.x, position.y);
        }
    }
}
