using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ring.Flow
{
    /// <summary>奖励类别：击杀二选一（B6） / 淘汰取牌或回血（B11）。</summary>
    public enum KillRewardKind
    {
        None = 0,

        /// <summary>B6：击杀后二选一——夺取对手 1 张特质/技能，或追踪对手。</summary>
        StealOrTrack = 1,

        /// <summary>B11：淘汰对手后二选一——从组件池取 1 张牌，或放弃并恢复 20% 生命。</summary>
        PoolOrHeal = 2
    }

    /// <summary>玩家在奖励面板上按下的那一项。</summary>
    public enum KillRewardChoice
    {
        None = 0,
        StealCard = 1,
        TrackTarget = 2,
        TakeFromPool = 3,
        HealInstead = 4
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

        /// <summary>不选时（超时 / AI 决策 / 无人操作）走哪一项。</summary>
        public KillRewardChoice DefaultChoice { get; set; }

        /// <summary>面板上的倒计时（秒），由 <see cref="KillRewardGate"/> 每帧刷新。</summary>
        public float RemainingSeconds { get; internal set; }

        /// <summary>该选项当前是否可选。</summary>
        public bool Allows(KillRewardChoice choice)
        {
            if (choice == KillRewardChoice.None)
            {
                return false;
            }

            return choice == ChoiceA || choice == ChoiceB;
        }

        /// <summary>实际生效的默认项：<see cref="DefaultChoice"/> 不可用时退到 A 再退到 B。</summary>
        public KillRewardChoice ResolveDefault()
        {
            if (Allows(DefaultChoice))
            {
                return DefaultChoice;
            }

            if (ChoiceA != KillRewardChoice.None)
            {
                return ChoiceA;
            }

            return ChoiceB;
        }

        /// <summary>把这次奖励写进 Console / 日志用的短句。</summary>
        public string Describe(KillRewardChoice choice)
        {
            return KillerName + "（" + KillerId + "）对 " + VictimName + "（" + VictimId + "）"
                + (Kind == KillRewardKind.StealOrTrack ? " 的击杀奖励" : " 的淘汰奖励")
                + "：" + DescribeChoice(choice);
        }

        public static string DescribeChoice(KillRewardChoice choice)
        {
            switch (choice)
            {
                case KillRewardChoice.StealCard:
                    return "夺取一张牌";
                case KillRewardChoice.TrackTarget:
                    return "追踪对手";
                case KillRewardChoice.TakeFromPool:
                    return "从组件池取牌";
                case KillRewardChoice.HealInstead:
                    return "放弃取牌并回血";
                default:
                    return "未选择";
            }
        }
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

            if (!forPlayer || !offerToPlayer || offer.ResolveDefault() == KillRewardChoice.None)
            {
                Resolve(offer, offer.ResolveDefault());
                return false;
            }

            pending.Enqueue(offer);
            if (current == null)
            {
                OpenNext();
            }

            return true;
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
