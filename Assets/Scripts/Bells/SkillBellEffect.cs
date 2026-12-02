using System.Collections.Generic;

namespace Ring.Bells
{
    /// <summary>
    /// B1 技能钟声：先把可分配的人两两分组，再在每对之间抽一个「双方都持有的等级」，
    /// 各抽一张互换。每个等级都是一张换一张，「每档各一个」不会被破坏，技能只在同一对内流动。
    /// B13 豁免者不参与。
    /// </summary>
    public sealed class SkillBellEffect : BellEffectBase
    {
        public override BellKind Kind
        {
            get { return BellKind.Skill; }
        }

        public override bool CanExecute(BellContext context)
        {
            if (!base.CanExecute(context))
            {
                return false;
            }

            // 至少要有两个持牌者才能配对交换；只有 1 个可分配者时敲了也换不动。
            return CountSkillHolders(context.Registry.GetRedistributable()) >= 2;
        }

        public override BellResult Execute(BellContext context)
        {
            IReadOnlyList<IBellParticipant> targets = context.Registry.GetRedistributable();
            if (!CanExecute(context))
            {
                return BellResult.CreateNotExecuted(
                    context.Kind, context.Trigger, context.Phase, context.SequenceNumber,
                    "场上没有可交换的技能。");
            }

            var result = CreateResult(context);

            // 第一步：两两分组。
            int leftoverId;
            IReadOnlyList<BellMatchPair> pairs = BellPairingUtility.PairParticipantsProtected(
                targets, context.Random, context.PlayerId, out leftoverId);

            var byId = new Dictionary<int, IBellParticipant>(targets.Count);
            for (int i = 0; i < targets.Count; i++)
            {
                byId[targets[i].Id] = targets[i];
            }

            var sharedTiers = new List<SkillTier>(BellCards.Tiers.Length);
            int exchanged = 0;
            for (int i = 0; i < pairs.Count; i++)
            {
                BellMatchPair pair = pairs[i];
                result.AddPair(pair.FirstId, pair.SecondId);
                IBellParticipant first = byId[pair.FirstId];
                IBellParticipant second = byId[pair.SecondId];

                // 第二步：抽「换哪一档」——只在双方都持有的等级里抽。
                sharedTiers.Clear();
                for (int t = 0; t < BellCards.Tiers.Length; t++)
                {
                    SkillTier tier = BellCards.Tiers[t];
                    if (TryFindSkillOfTier(first, tier, out _) && TryFindSkillOfTier(second, tier, out _))
                    {
                        sharedTiers.Add(tier);
                    }
                }

                if (sharedTiers.Count == 0)
                {
                    result.AddNote("配对 " + pair + " 没有共同持有的技能等级，这一对不交换。");
                    continue;
                }

                SkillTier picked = sharedTiers[context.Random.NextInt(0, sharedTiers.Count)];
                if (!TryFindSkillOfTier(first, picked, out SkillCard firstCard)
                    || !TryFindSkillOfTier(second, picked, out SkillCard secondCard))
                {
                    continue;
                }

                // 第三步：把抽中的两张同档技能互换。
                if (!first.RemoveSkill(firstCard) || !second.RemoveSkill(secondCard))
                {
                    continue;
                }

                if (first.AddSkill(secondCard) && second.AddSkill(firstCard))
                {
                    exchanged++;
                    continue;
                }

                // 理论不可达；回滚，保证不丢牌。
                first.RemoveSkill(secondCard);
                second.RemoveSkill(firstCard);
                first.AddSkill(firstCard);
                second.AddSkill(secondCard);
                result.AddNote("配对 " + pair + " 交换失败，已回滚。");
            }

            RecordHoldings(result, targets);
            result.Summary = "两两分组 " + pairs.Count + " 组，按对互换 " + exchanged + " 组技能卡（同等级互换）。";
            if (leftoverId >= 0)
            {
                result.AddNote("本轮落单者 " + leftoverId + " 没有配对，不参与交换。");
            }

            return result;
        }

        private static bool TryFindSkillOfTier(IBellParticipant participant, SkillTier tier, out SkillCard card)
        {
            IReadOnlyList<SkillCard> skills = participant.Skills;
            for (int i = 0; i < skills.Count; i++)
            {
                if (skills[i].Tier == tier)
                {
                    card = skills[i];
                    return true;
                }
            }

            card = default;
            return false;
        }

        private static int CountSkillHolders(IReadOnlyList<IBellParticipant> targets)
        {
            int count = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i].Skills.Count > 0)
                {
                    count++;
                }
            }

            return count;
        }
    }
}
