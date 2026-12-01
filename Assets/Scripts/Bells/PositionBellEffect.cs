using System.Collections.Generic;

namespace Ring.Bells
{
    /// <summary>
    /// B1 位置钟声：先把在场的人两两分组，配对本身就是本次要交换的「位置」，
    /// 分组完成后再执行交换（= 重新匹配对手、换区域）。
    /// B8：普通阶段重新匹配后仍是 3 场 1v1。
    /// B12：淘汰制下若剩余人数为奇数，落单者与自己的复制体对决
    ///      （复制体生命与防御比本体低 20%，由上层按 BellCloneRequest 生成）。
    /// B13 只豁免特质与技能，所以集齐者仍参与位置互换。
    /// </summary>
    public sealed class PositionBellEffect : BellEffectBase
    {
        public override BellKind Kind
        {
            get { return BellKind.Position; }
        }

        public override BellResult Execute(BellContext context)
        {
            IReadOnlyList<IBellParticipant> inPlay = context.Registry.GetInPlay();
            var targets = new List<IBellParticipant>(inPlay.Count);
            var excluded = new List<int>();
            for (int i = 0; i < inPlay.Count; i++)
            {
                IBellParticipant p = inPlay[i];
                if (IsExcludedFromPositionSwap(context, p.Id))
                {
                    excluded.Add(p.Id);
                    continue;
                }

                targets.Add(p);
            }

            if (targets.Count < 2)
            {
                return BellResult.CreateNotExecuted(
                    context.Kind, context.Trigger, context.Phase, context.SequenceNumber,
                    "在场人数不足 2 人，位置钟声不执行。");
            }

            var result = CreateResult(context);

            // 第一步：两两分组。玩家不会被配对保护丢到轮空位，被换下的人才是轮空。
            int leftoverId;
            IReadOnlyList<BellMatchPair> pairs = BellPairingUtility.PairParticipantsProtected(
                targets, context.Random, context.PlayerId, out leftoverId);
            for (int i = 0; i < pairs.Count; i++)
            {
                result.AddPair(pairs[i].FirstId, pairs[i].SecondId);
                result.Swaps.Add(new BellPositionSwap(pairs[i].FirstId, pairs[i].SecondId));
            }

            // 第二步：落单者按阶段处理（淘汰制生成复制体，普通阶段轮空）。
            if (leftoverId >= 0)
            {
                if (context.Phase == BellPhase.Elimination)
                {
                    // B12：与自己的复制体对决。
                    result.Clone = new BellCloneRequest(
                        leftoverId,
                        context.Rules.CloneHealthMultiplier,
                        context.Rules.CloneDefenseMultiplier);
                    result.AddNote("淘汰制人数为奇数：落单者 " + leftoverId + " 生成复制体对决（B12）。");
                }
                else
                {
                    result.AddNote("普通阶段人数为奇数：落单者 " + leftoverId + " 本轮轮空（B8 期望 5 人 = 2 场 1v1 + 1 人轮空）。");
                }
            }

            if (excluded.Count > 0)
            {
                result.AddNote("B7 限制：追踪双方不参与本次位置互换 → " + string.Join(", ", excluded));
            }

            if (context.Phase == BellPhase.Normal && targets.Count != context.Rules.MatchCount * 2)
            {
                result.AddNote("当前在场 " + targets.Count + " 人，而普通阶段期望 "
                    + (context.Rules.MatchCount * 2) + " 人（3 场 1v1）。");
            }

            RecordHoldings(result, targets);
            result.Summary = "两两分组并互换位置：共 " + pairs.Count + " 组。";
            return result;
        }
    }
}
