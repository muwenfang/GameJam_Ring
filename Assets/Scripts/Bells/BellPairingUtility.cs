using System;
using System.Collections.Generic;

namespace Ring.Bells
{
    /// <summary>一组 1v1 配对。</summary>
    public sealed class BellMatchPair
    {
        public BellMatchPair(int firstId, int secondId)
        {
            FirstId = firstId;
            SecondId = secondId;
        }

        public int FirstId { get; }

        public int SecondId { get; }

        public override string ToString()
        {
            return FirstId + " vs " + SecondId;
        }
    }

    /// <summary>
    /// 配对工具。B8「仍 3 场 1v1」与 B12「落单者与复制体对决」都建立在这上面。
    /// 只做纯计算，不涉及位置/场景。
    /// </summary>
    public static class BellPairingUtility
    {
        /// <summary>按给定顺序两两配对：0-1、2-3、……（不改变输入）。</summary>
        public static IReadOnlyList<BellMatchPair> PairInOrder(IReadOnlyList<int> ids)
        {
            var pairs = new List<BellMatchPair>(ids == null ? 0 : ids.Count / 2);
            if (ids == null)
            {
                return pairs;
            }

            for (int i = 0; i + 1 < ids.Count; i += 2)
            {
                pairs.Add(new BellMatchPair(ids[i], ids[i + 1]));
            }

            return pairs;
        }

        /// <summary>打乱后再两两配对（位置钟声用它重新匹配对手）。</summary>
        public static IReadOnlyList<BellMatchPair> PairShuffled(IReadOnlyList<int> ids, IBellRandom random)
        {
            var copy = new List<int>(ids == null ? 0 : ids.Count);
            if (ids != null)
            {
                copy.AddRange(ids);
            }

            if (random != null)
            {
                random.Shuffle(copy);
            }

            return PairInOrder(copy);
        }

        /// <summary>按参与者注册顺序取 ID 再打乱配对。</summary>
        public static IReadOnlyList<BellMatchPair> PairShuffled(IReadOnlyList<IBellParticipant> participants, IBellRandom random)
        {
            var ids = new List<int>(participants == null ? 0 : participants.Count);
            if (participants != null)
            {
                for (int i = 0; i < participants.Count; i++)
                {
                    ids.Add(participants[i].Id);
                }
            }

            return PairShuffled(ids, random);
        }

        /// <summary>
        /// 打乱后两两配对，并保证「受保护角色」不会落在轮空位（人数为奇数时的最后一人）。
        /// 若受保护者被洗到末位，则与倒数第二位对调：受保护者进入最后一对，被换下者成为轮空。
        /// 钟声的交换都以这里抽出的配对为单位，不跨对重排。
        /// </summary>
        public static IReadOnlyList<BellMatchPair> PairShuffledProtected(
            IReadOnlyList<int> ids,
            IBellRandom random,
            int protectedId,
            out int leftoverId)
        {
            var copy = new List<int>(ids == null ? 0 : ids.Count);
            if (ids != null)
            {
                copy.AddRange(ids);
            }

            if (random != null)
            {
                random.Shuffle(copy);
            }

            leftoverId = FindLeftoverId(copy);
            if (copy.Count >= 3 && (copy.Count % 2) == 1 && protectedId >= 0
                && copy[copy.Count - 1] == protectedId)
            {
                int last = copy.Count - 1;
                int moved = copy[last - 1];
                copy[last - 1] = copy[last];
                copy[last] = moved;
                leftoverId = moved;
            }

            return PairInOrder(copy);
        }

        /// <summary>按参与者列表取 ID，交给 <see cref="PairShuffledProtected"/>。</summary>
        public static IReadOnlyList<BellMatchPair> PairParticipantsProtected(
            IReadOnlyList<IBellParticipant> participants,
            IBellRandom random,
            int protectedId,
            out int leftoverId)
        {
            var ids = new List<int>(participants == null ? 0 : participants.Count);
            if (participants != null)
            {
                for (int i = 0; i < participants.Count; i++)
                {
                    ids.Add(participants[i].Id);
                }
            }

            return PairShuffledProtected(ids, random, protectedId, out leftoverId);
        }

        /// <summary>
        /// 打乱后两两配对，同时把「强制同场」的两人（追踪者与被追踪者）先配成一对。
        /// 其余人照常洗牌配对；人数为奇数时落单者从剩下的人里产生，
        /// 受保护角色（玩家）仍不会被留在轮空位，强制对也不会被拆开。
        /// </summary>
        public static IReadOnlyList<BellMatchPair> PairParticipantsProtectedWithTracking(
            IReadOnlyList<IBellParticipant> participants,
            IBellRandom random,
            int protectedId,
            IReadOnlyList<BellMatchPair> forcedPairs,
            out int leftoverId)
        {
            var ids = new List<int>(participants == null ? 0 : participants.Count);
            if (participants != null)
            {
                for (int i = 0; i < participants.Count; i++)
                {
                    ids.Add(participants[i].Id);
                }
            }

            return PairIdsProtectedWithTracking(ids, random, protectedId, forcedPairs, out leftoverId);
        }

        /// <summary>同上，直接接受 ID 列表（离线测试与其它纯逻辑调用用）。</summary>
        public static IReadOnlyList<BellMatchPair> PairIdsProtectedWithTracking(
            IReadOnlyList<int> ids,
            IBellRandom random,
            int protectedId,
            IReadOnlyList<BellMatchPair> forcedPairs,
            out int leftoverId)
        {
            var remaining = new List<int>(ids == null ? 0 : ids.Count);
            if (ids != null)
            {
                remaining.AddRange(ids);
            }

            var pairs = new List<BellMatchPair>(remaining.Count / 2 + 1);
            TakeForcedPairs(remaining, forcedPairs, pairs);

            if (random != null)
            {
                random.Shuffle(remaining);
            }

            leftoverId = FindLeftoverId(remaining);

            // 与 PairShuffledProtected 相同的轮空保护：玩家若被洗到末位，
            // 与倒数第二位对调，把轮空名额让给别人。
            if (remaining.Count >= 3 && (remaining.Count % 2) == 1 && protectedId >= 0
                && remaining[remaining.Count - 1] == protectedId)
            {
                int last = remaining.Count - 1;
                int moved = remaining[last - 1];
                remaining[last - 1] = remaining[last];
                remaining[last] = moved;
                leftoverId = moved;
            }

            pairs.AddRange(PairInOrder(remaining));
            return pairs;
        }

        /// <summary>
        /// 把强制对从候选名单里取走并形成配对。已在别的强制对里出现过的人会被跳过，
        /// 避免「A 追 B、B 追 C」时把 B 塞进两组。
        /// </summary>
        private static void TakeForcedPairs(
            List<int> remaining,
            IReadOnlyList<BellMatchPair> forcedPairs,
            List<BellMatchPair> pairs)
        {
            if (forcedPairs == null)
            {
                return;
            }

            for (int i = 0; i < forcedPairs.Count; i++)
            {
                BellMatchPair forced = forcedPairs[i];
                if (forced == null || forced.FirstId == forced.SecondId)
                {
                    continue;
                }

                int firstIndex = remaining.IndexOf(forced.FirstId);
                int secondIndex = remaining.IndexOf(forced.SecondId);
                if (firstIndex < 0 || secondIndex < 0 || firstIndex == secondIndex)
                {
                    continue;
                }

                // 先删较大的下标，才不会被前一次 RemoveAt 挤位。
                int high = Math.Max(firstIndex, secondIndex);
                int low = Math.Min(firstIndex, secondIndex);
                remaining.RemoveAt(high);
                remaining.RemoveAt(low);
                pairs.Add(new BellMatchPair(forced.FirstId, forced.SecondId));
            }
        }

        /// <summary>落单的人（人数为奇数时的最后一个）；偶数时为 -1。</summary>
        public static int FindLeftoverId(IReadOnlyList<int> ids)
        {
            if (ids == null || ids.Count == 0 || (ids.Count % 2) == 0)
            {
                return -1;
            }

            return ids[ids.Count - 1];
        }

        public static bool HasLeftover(int participantCount)
        {
            return participantCount > 0 && (participantCount % 2) == 1;
        }
    }
}
