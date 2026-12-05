using System;
using System.Collections.Generic;
using Ring.Abilities;
using UnityEngine;

namespace Ring.Flow
{
    /// <summary>奖励类别：击杀二选一（B6） / 淘汰取牌或回血（B11） / 击杀后替换或回满（修订规则）。</summary>
    public enum KillRewardKind
    {
        None = 0,

        /// <summary>B6：击杀后二选一——夺取对手 1 张特质/技能，或追踪对手。</summary>
        StealOrTrack = 1,

        /// <summary>B11：淘汰对手后二选一——从组件池取 1 张牌，或放弃并恢复 20% 生命。</summary>
        PoolOrHeal = 2,

        /// <summary>
        /// 修订规则：击败对手后展示他的五个能力槽，选一张替换自己的对应槽位；
        /// 不替换则恢复至满生命。面板打开期间时停。
        /// </summary>
        ReplaceOrHeal = 3
    }

    /// <summary>玩家在奖励面板上按下的那一项。</summary>
    public enum KillRewardChoice
    {
        None = 0,
        StealCard = 1,
        TrackTarget = 2,
        TakeFromPool = 3,
        HealInstead = 4,

        /// <summary>替换：把 <see cref="KillRewardOffer.SelectedCardIndex"/> 指向的那张牌换到自己身上。</summary>
        SwapCard = 5
    }

    /// <summary>奖励面板上的一行：被击败者的一个能力槽。</summary>
    public readonly struct KillRewardCard
    {
        public KillRewardCard(AbilitySlot slot, AbilityCard card, bool hasCard, bool locked = false)
        {
            Slot = slot;
            Card = card;
            HasCard = hasCard;
            Locked = locked;
        }

        public AbilitySlot Slot { get; }

        public AbilityCard Card { get; }

        /// <summary>该槽位在被击败者身上是否真的有牌。</summary>
        public bool HasCard { get; }

        /// <summary>12-03 修订：集齐人设后该人设的牌会被锁定，不能再被换走。</summary>
        public bool Locked { get; }

        /// <summary>
        /// 有牌就能选。锁定行（已有同人设特质 / 特质已满）选了也不会有变化，置灰。
        /// </summary>
        public bool Selectable
        {
            get { return HasCard && Card.IsValid && !Locked; }
        }

        /// <summary>行文案：人设 + 简单描述（技能名），如「剑客·本我 突进斩」。特质行带上捆绑的普攻。</summary>
        public string Describe()
        {
            if (!HasCard)
            {
                return Slot.ToDisplayName() + "：空";
            }

            AbilityDefinition definition = Card.Definition;
            if (definition != null)
            {
                string display = definition.ToDisplayName();
                if (!string.IsNullOrEmpty(display))
                {
                    string summary = definition.Description;
                    if (!string.IsNullOrEmpty(summary))
                    {
                        // 展示完整技能描述（不再截断成 20 字 + 省略号），换行由面板自动缩放处理。
                        summary = summary.Replace("\r", " ").Replace("\n", " ").Trim();
                        display += " — " + summary;
                    }

                    return display + BundleSuffix();
                }
            }

            return Slot.ToDisplayName() + "：" + Card.ToDisplayName() + BundleSuffix();
        }

        /// <summary>特质与普攻是一张牌：特质行额外标出会一起换过来的普攻。</summary>
        private string BundleSuffix()
        {
            if (Slot != AbilitySlot.Trait)
            {
                return string.Empty;
            }

            AbilityDefinition basic = AbilityCatalog.Get(Card.Persona, AbilitySlot.BasicAttack);
            string name = basic != null && !string.IsNullOrEmpty(basic.AbilityName)
                ? basic.AbilityName
                : "普攻";
            return "　＋普攻：" + name;
        }
    }

    /// <summary>追踪页面的一个候选目标：对方当前持有的特质与技能。</summary>
    public readonly struct KillRewardTrackTarget
    {
        public KillRewardTrackTarget(int id, string name, IReadOnlyList<AbilityCard> cards)
        {
            Id = id;
            Name = name;
            Cards = cards ?? System.Array.Empty<AbilityCard>();
        }

        public int Id { get; }

        public string Name { get; }

        public IReadOnlyList<AbilityCard> Cards { get; }

        public bool IsValid
        {
            get { return Id >= 0 && !string.IsNullOrEmpty(Name); }
        }
    }

    /// <summary>
    /// 一次「奖励二选一」的完整描述。UI 只读它，不改规则：
    /// <see cref="LabelA"/> / <see cref="LabelB"/> 直接贴到两个按钮上，
    /// <see cref="Title"/> / <see cref="Description"/> 贴到标题与说明上。
    ///
    /// 任何一侧选项都可能是 <see cref="KillRewardChoice.None"/>（例如对手身上已经没有牌可夺），
    /// 此时该按钮应置灰，<see cref="DefaultChoice"/> 会自动落到另一侧。
    /// </summary>
    public sealed class KillRewardOffer
    {
        public KillRewardOffer(KillRewardKind kind, int killerId, string killerName, int victimId, string victimName)
        {
            Kind = kind;
            KillerId = killerId;
            KillerName = killerName;
            VictimId = victimId;
            VictimName = victimName;
            Title = "击杀奖励";
            Description = string.Empty;
            ChoiceA = KillRewardChoice.None;
            ChoiceB = KillRewardChoice.None;
            LabelA = string.Empty;
            LabelB = string.Empty;
        }

        public KillRewardKind Kind { get; }

        public int KillerId { get; }

        public string KillerName { get; }

        public int VictimId { get; }

        public string VictimName { get; }

        /// <summary>面板标题，例如「击败 剑客 · 二选一」。</summary>
        public string Title { get; set; }

        /// <summary>补一句规则说明，例如「夺取后对方少一张牌」。</summary>
        public string Description { get; set; }

        public KillRewardChoice ChoiceA { get; set; }

        public KillRewardChoice ChoiceB { get; set; }

        public string LabelA { get; set; }

        public string LabelB { get; set; }

        /// <summary>回血按钮文案。收集阶段玩家回满、淘汰赛回 20%，由 GameFlow 按阶段设置。</summary>
        public string HealLabel { get; set; }

        /// <summary>回血说明，随阶段变化（满生命 / 20%）。</summary>
        public string HealHint { get; set; }

        /// <summary>不选时（超时 / AI 决策 / 无人操作）走哪一项。</summary>
        public KillRewardChoice DefaultChoice { get; set; }

        /// <summary>面板上的倒计时（秒），由 <see cref="KillRewardGate"/> 每帧刷新。</summary>
        public float RemainingSeconds { get; internal set; }

        /// <summary>替换流程展示的五个槽位（<see cref="KillRewardKind.ReplaceOrHeal"/> 专用）。</summary>
        public IReadOnlyList<KillRewardCard> Cards
        {
            get { return cards; }
        }

        /// <summary>玩家点选的行；-1 表示还没选。</summary>
        public int SelectedCardIndex { get; internal set; } = -1;

        /// <summary>是否提供“放弃替换，恢复至满生命”这个兜底选项。</summary>
        public bool AllowsHeal
        {
            get { return Kind == KillRewardKind.ReplaceOrHeal; }
        }

        public bool HasSelectableCard
        {
            get
            {
                for (int i = 0; i < cards.Count; i++)
                {
                    if (cards[i].Selectable)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>追踪页面的候选目标（除去击杀者本人，且遵循 B7 的追踪双方排除）。</summary>
        public IReadOnlyList<KillRewardTrackTarget> TrackTargets
        {
            get { return trackTargets; }
        }

        public bool HasTrackTarget
        {
            get { return trackTargets.Count > 0; }
        }

        /// <summary>玩家在追踪页面选中的目标；-1 表示未选。</summary>
        public int TrackTargetId { get; internal set; } = -1;

        public void AddTrackTarget(KillRewardTrackTarget target)
        {
            if (target.IsValid)
            {
                trackTargets.Add(target);
            }
        }

        public void AddCard(KillRewardCard card)
        {
            cards.Add(card);
        }

        /// <summary>选中第 index 行；该行不可替换时返回 false。</summary>
        public bool SelectCard(int index)
        {
            if (index < 0 || index >= cards.Count || !cards[index].Selectable)
            {
                return false;
            }

            SelectedCardIndex = index;
            return true;
        }

        /// <summary>AI / 无人操作时随机挑一张可替换的牌。</summary>
        public bool SelectRandomCard()
        {
            int count = 0;
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i].Selectable)
                {
                    count++;
                }
            }

            if (count == 0)
            {
                return false;
            }

            int pick = UnityEngine.Random.Range(0, count);
            for (int i = 0; i < cards.Count; i++)
            {
                if (!cards[i].Selectable)
                {
                    continue;
                }

                if (pick == 0)
                {
                    SelectedCardIndex = i;
                    return true;
                }

                pick--;
            }

            return false;
        }

        /// <summary>该选项当前是否可选。</summary>
        public bool Allows(KillRewardChoice choice)
        {
            if (choice == KillRewardChoice.None)
            {
                return false;
            }

            if (choice == KillRewardChoice.SwapCard)
            {
                return HasSelectableCard;
            }

            if (choice == KillRewardChoice.HealInstead)
            {
                return AllowsHeal || ChoiceB == KillRewardChoice.HealInstead;
            }

            return choice == ChoiceA || choice == ChoiceB;
        }

        /// <summary>
        /// 人机 / 自动流程的选择：替换流程随机挑一张，其余沿用 <see cref="ResolveDefault"/>。
        /// 玩家面板不会走这里，避免提前消耗掉玩家的选择。
        /// </summary>
        public KillRewardChoice PickAutomaticChoice()
        {
            if (Kind == KillRewardKind.ReplaceOrHeal && SelectRandomCard())
            {
                return KillRewardChoice.SwapCard;
            }

            return ResolveDefault();
        }

        /// <summary>实际生效的默认项：<see cref="DefaultChoice"/> 不可用时退到 A 再退到 B。</summary>
        public KillRewardChoice ResolveDefault()
        {
            if (Allows(DefaultChoice))
            {
                return DefaultChoice;
            }

            if (ChoiceA != KillRewardChoice.None && Allows(ChoiceA))
            {
                return ChoiceA;
            }

            return ChoiceB;
        }

        /// <summary>把这次奖励写进 Console / 日志用的短句。</summary>
        public string Describe(KillRewardChoice choice)
        {
            string kindText;
            switch (Kind)
            {
                case KillRewardKind.StealOrTrack:
                    kindText = " 的击杀奖励";
                    break;
                case KillRewardKind.PoolOrHeal:
                    kindText = " 的淘汰奖励";
                    break;
                default:
                    kindText = " 的击杀替换";
                    break;
            }

            return KillerName + "（" + KillerId + "）对 " + VictimName + "（" + VictimId + "）"
                + kindText + "：" + DescribeChoice(choice);
        }

        public string DescribeChoice(KillRewardChoice choice)
        {
            switch (choice)
            {
                case KillRewardChoice.StealCard:
                    return "夺取一张牌";
                case KillRewardChoice.TrackTarget:
                    return "追踪对手";
                case KillRewardChoice.TakeFromPool:
                    return "从组件池取牌";
                case KillRewardChoice.SwapCard:
                    return "替换一张牌";
                case KillRewardChoice.HealInstead:
                    return AllowsHeal ? "放弃替换，恢复至满生命" : "放弃取牌并回血";
                default:
                    return "未选择";
            }
        }

        private readonly List<KillRewardCard> cards = new List<KillRewardCard>(AbilitySlots.Count);
        private readonly List<KillRewardTrackTarget> trackTargets = new List<KillRewardTrackTarget>(4);
    }

    /// <summary>
    /// B6 / B11 的「二选一」决策点。
    ///
    /// 职责边界：
    /// - 本类只管「把选项摆出来、收一个选择、超时兜底」，**不结算任何效果**；
    /// - 效果由 <see cref="GameFlow"/> 订阅 <see cref="Resolved"/> 后统一调用
    ///   BellSystem.TryStealOneCard / NotifyTracking / TryTakeCardFromPool / Heal；
    /// - 玩家击杀 → 面板（UI 由手工搭建，按钮直接绑 ChooseA / ChooseB）；
    ///   人机击杀或被击杀方是玩家自己 → 立刻按 <see cref="KillRewardOffer.DefaultChoice"/> 结算，不弹面板。
    ///
    /// 面板没有搭、或玩家一直不点，会在 <see cref="autoResolveSeconds"/> 秒后按默认项结算，
    /// 保证玩法闭环不会卡在「等一个不存在的按钮」上。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/击杀奖励 KillRewardGate")]
    public sealed class KillRewardGate : MonoBehaviour
    {
        private static KillRewardGate instance;

        [SerializeField]
        [Tooltip("玩家击杀时是否弹面板让人选。关掉则一律按默认项自动结算（纯自动流程）。")]
        private bool offerToPlayer = true;

        [SerializeField]
        [Tooltip("玩家不操作时，多少秒后按默认项自动结算；0 表示一直等（不推荐）。")]
        private float autoResolveSeconds = 6f;

        [SerializeField]
        [Tooltip("是否把每一次奖励结算打到 Console。")]
        private bool logRewards = true;

        private readonly Queue<KillRewardOffer> pending = new Queue<KillRewardOffer>(4);
        private KillRewardOffer current;

        /// <summary>场景里的决策点；没有则返回 null。</summary>
        public static KillRewardGate Instance
        {
            get { return instance; }
        }

        /// <summary>当前是否有一个等玩家选择的奖励。</summary>
        public bool HasOffer
        {
            get { return current != null; }
        }

        /// <summary>当前等选择的奖励（没有则为 null）。</summary>
        public KillRewardOffer Current
        {
            get { return current; }
        }

        /// <summary>还在排队、尚未展示的奖励数量。</summary>
        public int PendingCount
        {
            get { return pending.Count; }
        }

        /// <summary>面板该打开了：订阅它刷新标题 / 两个按钮 / 倒计时。</summary>
        public event Action<KillRewardOffer> OfferOpened;

        /// <summary>面板该关闭了（选完 / 超时 / 被取消），参数为刚结束的那一项。</summary>
        public event Action<KillRewardOffer> OfferClosed;

        /// <summary>一次奖励真正结算：订阅方在这里施加效果。</summary>
        public event Action<KillRewardOffer, KillRewardChoice> Resolved;

        private void Awake()
        {
            instance = this;
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }

        private void Update()
        {
            if (current == null)
            {
                return;
            }

            if (autoResolveSeconds <= 0f)
            {
                return;
            }

            current.RemainingSeconds -= Time.deltaTime;
            if (current.RemainingSeconds <= 0f)
            {
                Resolve(current, current.ResolveDefault());
            }
        }

        /// <summary>
        /// 提交一次奖励。
        /// </summary>
        /// <param name="offer">奖励内容（标题与两个选项都要先填好）。</param>
        /// <param name="forPlayer">是不是给玩家选的；false 时立刻按默认项结算。</param>
        /// <returns>是否打开了面板（true 表示等玩家点按钮）。</returns>
        public bool TryOffer(KillRewardOffer offer, bool forPlayer)
        {
            if (offer == null)
            {
                return false;
            }

            // 玩家可选、且确实有可选项 → 排队开面板；其余情况立刻按自动策略结算。
            if (forPlayer && offerToPlayer && offer.ResolveDefault() != KillRewardChoice.None)
            {
                pending.Enqueue(offer);
                if (current == null)
                {
                    OpenNext();
                }

                return true;
            }

            Resolve(offer, offer.PickAutomaticChoice());
            return false;
        }

        /// <summary>按钮 A（夺取 / 取牌）。</summary>
        public void ChooseA()
        {
            Choose(current != null ? current.ChoiceA : KillRewardChoice.None);
        }

        /// <summary>按钮 B（追踪 / 回血）。</summary>
        public void ChooseB()
        {
            Choose(current != null ? current.ChoiceB : KillRewardChoice.None);
        }

        /// <summary>替换面板：选中第 index 行后确认。</summary>
        public void ChooseCard(int index)
        {
            if (current == null || !current.SelectCard(index))
            {
                return;
            }

            Resolve(current, KillRewardChoice.SwapCard);
        }

        /// <summary>替换面板：放弃替换，恢复至满生命。</summary>
        public void ChooseHeal()
        {
            Choose(KillRewardChoice.HealInstead);
        }

        /// <summary>追踪页面：追踪选中的那个人；目标必须在候选列表里。</summary>
        public void ChooseTrack(int targetId)
        {
            KillRewardOffer current = Current;
            if (current == null)
            {
                return;
            }

            for (int i = 0; i < current.TrackTargets.Count; i++)
            {
                if (current.TrackTargets[i].Id != targetId)
                {
                    continue;
                }

                current.TrackTargetId = targetId;
                Resolve(current, KillRewardChoice.TrackTarget);
                return;
            }

            Debug.LogWarning("[奖励] 追踪目标不在候选列表里：" + targetId, this);
        }

        /// <summary>按默认项直接结算（做「确定 / 跳过」按钮用）。</summary>
        public void ChooseDefault()
        {
            if (current != null)
            {
                Resolve(current, current.ResolveDefault());
            }
        }

        public void Choose(KillRewardChoice choice)
        {
            if (current == null || !current.Allows(choice))
            {
                return;
            }

            Resolve(current, choice);
        }

        /// <summary>清场：丢弃所有未结算的奖励，不触发效果（重开一局时调用）。</summary>
        public void CancelAll()
        {
            pending.Clear();
            KillRewardOffer dropped = current;
            current = null;
            if (dropped != null && OfferClosed != null)
            {
                OfferClosed(dropped);
            }
        }

        private void OpenNext()
        {
            if (pending.Count == 0)
            {
                return;
            }

            current = pending.Dequeue();
            current.RemainingSeconds = Mathf.Max(0f, autoResolveSeconds);
            if (logRewards)
            {
                Debug.Log("[奖励] 等待选择：" + current.Title + " —— " + current.LabelA + " / " + current.LabelB, this);
            }

            if (OfferOpened != null)
            {
                OfferOpened(current);
            }
        }

        private void Resolve(KillRewardOffer offer, KillRewardChoice choice)
        {
            if (offer == null)
            {
                return;
            }

            // 只有真正摆上过面板的那一项才通知「面板关闭」；人机即时结算的 offer 从未展示。
            bool wasVisible = current == offer;
            if (wasVisible)
            {
                current = null;
            }

            if (logRewards)
            {
                Debug.Log("[奖励] " + offer.Describe(choice), this);
            }

            if (wasVisible && OfferClosed != null)
            {
                OfferClosed(offer);
            }

            if (Resolved != null)
            {
                Resolved(offer, choice);
            }

            // 结算过程可能又触发下一次奖励（例如追踪强制钟声后又有人阵亡），递归深度由队列兜住。
            if (current == null && pending.Count > 0)
            {
                OpenNext();
            }
        }
    }
}
