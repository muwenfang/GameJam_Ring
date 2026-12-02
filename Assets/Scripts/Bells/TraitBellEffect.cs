using System.Collections.Generic;

namespace Ring.Bells
{
    /// <summary>
    /// B1 特质钟声：先把可分配的人两两分组，再在每对之间抽取要交换的特质，最后执行交换。
    /// 特质只在同一对内流动，不跨对重排；每对等量互换，持有量不变。
    /// B13：已集齐完整人设的角色豁免，既不被收走也不参与交换。
    /// </summary>
    public sealed class TraitBellEffect : BellEffectBase
    {
        public override BellKind Kind
        {
            get { return BellKind.Trait; }
        }

        public override bool CanExecute(BellContext context)
        {
            if (!base.CanExecute(context))
            {
                return false;
            }

            // 至少要有两个持牌者才能配对交换；只有 1 个可分配者时敲了也换不动。
            return CountTraitHolders(context.Registry.GetRedistributable()) >= 2;
        }

        public override BellResult Execute(BellContext context)
        {
            IReadOnlyList<IBellParticipant> targets = context.Registry.GetRedistributable();
            if (!CanExecute(context))
            {
                return BellResult.CreateNotExecuted(
                    context.Kind, context.Trigger, context.Phase, context.SequenceNumber,
                    "场上没有可交换的特质（可能都已集齐或都已收走）。");
            }

            var result = CreateResult(context);

            // 第一步：两两分组（奇数人数时留一个落单者，玩家不会被配对保护丢到落单位）。
            int leftoverId;
            IReadOnlyList<BellMatchPair> pairs = BellPairingUtility.PairParticipantsProtected(
                targets, context.Random, context.PlayerId, out leftoverId);

            var byId = new Dictionary<int, IBellParticipant>(targets.Count);
            for (int i = 0; i < targets.Count; i++)
            {
                byId[targets[i].Id] = targets[i];
            }

            // 第二步：每对各自抽一张特质；第三步：互换。只有双方都持卡时才交换。
            int exchanged = 0;
            for (int i = 0; i < pairs.Count; i++)
            {
                BellMatchPair pair = pairs[i];
                result.AddPair(pair.FirstId, pair.SecondId);
                IBellParticipant first = byId[pair.FirstId];
                IBellParticipant second = byId[pair.SecondId];

                if (first.Traits.Count == 0 || second.Traits.Count == 0)
                {
                    result.AddNote("配对 " + pair + " 有一方没有特质，这一对不交换。");
                    continue;
                }

                TraitCard firstCard = first.Traits[context.Random.NextInt(0, first.Traits.Count)];
                TraitCard secondCard = second.Traits[context.Random.NextInt(0, second.Traits.Count)];

                if (!first.RemoveTrait(firstCard) || !second.RemoveTrait(secondCard))
                {
                    continue;
                }

                // 两张卡人设必然不同（同一人设不能重复持有），这里不会失败。
                if (first.AddTrait(secondCard) && second.AddTrait(firstCard))
                {
                    exchanged++;
                    continue;
                }

                // 理论不可达；回滚，保证不丢牌。
                first.RemoveTrait(secondCard);
                second.RemoveTrait(firstCard);
                first.AddTrait(firstCard);
                second.AddTrait(secondCard);
                result.AddNote("配对 " + pair + " 交换失败，已回滚。");
            }

            RecordHoldings(result, targets);
            result.Summary = "两两分组 " + pairs.Count + " 组，按对互换 " + exchanged + " 组特质（每对等量互换，张数不变）。";
            if (leftoverId >= 0)
            {
                result.AddNote("本轮落单者 " + leftoverId + " 没有配对，不参与交换。");
            }

            if (!context.Rules.PreserveCardCounts)
            {
                result.AddNote("规则配置为「平均分配」，按对交换时改为保住各自的持有量。");
            }

            return result;
        }

        private static int CountTraitHolders(IReadOnlyList<IBellParticipant> targets)
        {
            int count = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i].Traits.Count > 0)
                {
                    count++;
                }
            }

            return count;
        }
    }
}
