using System.Collections;
using UnityEngine;

namespace Ring.Stage
{
    /// <summary>
    /// CharacterStage 背景演示导演。
    /// - 场上固定两个角色，左右槽位对峙，无 HP / 伤害 / 胜负。
    /// - 每 15 秒从三个角色里随机抽两个换上场（强制至少换掉一个）。
    /// - 新角色继承被换下角色的槽位（位置信息），朝向对方。
    /// - 换人走 0.3s 淡出 + 0.3s 淡入。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StageBattleDirector : MonoBehaviour
    {
        [Header("槽位：左朝右、右朝左")]
        public Vector3 leftSlot = new Vector3(-1.85f, -1.55f, 0f);
        public Vector3 rightSlot = new Vector3(1.85f, -1.55f, 0f);

        [Header("换人继承位置的横向边界")]
        public float arenaLimit = 3.3f;

        [Header("候选角色（场景里常驻的三个）")]
        public StageBehaviorTree[] roster;

        public StageAttackProjectiles projectiles;

        [Header("节奏")]
        [Tooltip("整条时间轴的整体缩放，与 StageBehaviorTree 保持一致。3=三倍速：换人间隔与淡入淡出都 ÷3。")]
        public float tempoScale = 3f;
        public float swapInterval = 15f;
        public float fadeDuration = 0.3f;

        private float Tempo => Mathf.Max(0.05f, tempoScale);
        private float T(float seconds) => seconds / Tempo;

        public bool IsSwapping { get; private set; }

        // 当前在场：[0]=左槽, [1]=右槽
        private readonly StageBehaviorTree[] active = new StageBehaviorTree[2];
        private float swapTimer;

        private static readonly string[] Names =
        {
            "ElfRanger", "SteamMechanic", "Clockmaker"
        };

        private void Awake()
        {
            if (roster == null || roster.Length != 3)
            {
                Debug.LogError("[StageBattleDirector] roster 必须恰好配置 3 个角色：ElfRanger / SteamMechanic / Clockmaker。");
                enabled = false;
                return;
            }
            foreach (var bt in roster)
            {
                if (bt != null) bt.Setup(this, projectiles);
            }
            swapTimer = T(swapInterval);
        }

        private void Start()
        {
            // 初始：游侠在左、机械师在右（钟表师先不在场）
            PlaceInitial("ElfRanger", "SteamMechanic");
        }

        private void Update()
        {
            if (IsSwapping) return;
            EnforceRoster();
            swapTimer -= Time.deltaTime;
            if (swapTimer <= 0f)
            {
                swapTimer = T(swapInterval);
                StartCoroutine(SwapRoutine());
            }
        }

        /// <summary>
        /// 护栏：roster 里凡是不在当前两个槽位上的角色，一律清透明度并禁用。
        /// 杜绝任何“第三个角色”残留可见。
        /// </summary>
        private void EnforceRoster()
        {
            if (roster == null) return;
            foreach (var bt in roster)
            {
                if (bt == null) continue;
                bool onStage = bt == active[0] || bt == active[1];
                if (onStage) continue;
                if (bt.gameObject.activeSelf)
                {
                    bt.SetAlpha(0f);
                    bt.gameObject.SetActive(false);
                }
            }
        }

        private void PlaceInitial(string leftName, string rightName)
        {
            var left = FindRoster(leftName);
            var right = FindRoster(rightName);
            SetSlot(0, left);
            SetSlot(1, right);
            // 其余角色下场（初始只留两个对峙）
            foreach (var bt in roster)
            {
                if (bt == null || bt == left || bt == right) continue;
                bt.gameObject.SetActive(false);
            }
        }

        private StageBehaviorTree FindRoster(string name)
        {
            if (roster == null) return null;
            foreach (var bt in roster)
            {
                if (bt != null && bt.charType == name) return bt;
            }
            return null;
        }

        /// <summary>把某个角色放到槽位（0=左,1=右），朝向对方并重置行为树。</summary>
        private void SetSlot(int slot, StageBehaviorTree bt)
        {
            if (bt == null) return;
            active[slot] = bt;
            bt.gameObject.SetActive(true);
            bt.transform.position = slot == 0 ? leftSlot : rightSlot;
            bt.facing = slot == 0 ? 1 : -1;
            bt.ResetState();
            bt.SetAlpha(1f);
        }

        private IEnumerator SwapRoutine()
        {
            IsSwapping = true;

            string oldLeft = active[0] != null ? active[0].charType : Names[0];
            string oldRight = active[1] != null ? active[1].charType : Names[1];
            string[] picked = PickTwo(oldLeft, oldRight);

            // 留在场上的那个必须待在原来那一侧：否则换人时它会被“传送”到对面槽位，
            // 和正在淡出的角色叠在同一个坐标上（探针实测中心距 0.000 持续十几帧）。
            if (picked[1] == oldLeft && picked[0] != oldRight)
            {
                string tmp = picked[0]; picked[0] = picked[1]; picked[1] = tmp;
            }
            else if (picked[0] == oldRight && picked[1] != oldLeft)
            {
                string tmp = picked[0]; picked[0] = picked[1]; picked[1] = tmp;
            }

            var oldA = active[0];
            var oldB = active[1];
            var newLeft = FindRoster(picked[0]);
            var newRight = FindRoster(picked[1]);

            // 1) 先把确定不在场的角色彻底隐藏，避免任何残留
            foreach (var bt in roster)
            {
                if (bt == null || bt == oldA || bt == oldB) continue;
                if (bt != newLeft && bt != newRight) { bt.SetAlpha(0f); bt.gameObject.SetActive(false); }
            }

            // 2) 新角色在 alpha=0 状态下就位（此时旧角色仍完整可见 → 不会出现空窗）
            //    位置继承被换下角色的“实时位置”，不是固定槽位
            Vector3 leftAnchor = oldA != null ? oldA.transform.position : leftSlot;
            Vector3 rightAnchor = oldB != null ? oldB.transform.position : rightSlot;
            leftAnchor.z = 0f; rightAnchor.z = 0f;
            leftAnchor.y = leftSlot.y; rightAnchor.y = rightSlot.y;
            leftAnchor.x = Mathf.Clamp(leftAnchor.x, -arenaLimit, arenaLimit);
            rightAnchor.x = Mathf.Clamp(rightAnchor.x, -arenaLimit, arenaLimit);
            // 保险：两个锚点必须真的分居左右，且至少留出一个身位。
            // 旧写法在两人贴近时（被逼到墙角是常态）直接退回固定槽位，
            // 等于把留在场上的角色整屏传送——探针实测 dx=4.24。
            // 现在改成以中点向两侧展开，谁都不用瞬移。
            const float minGap = 0.55f;
            if (leftAnchor.x > rightAnchor.x - minGap)
            {
                float mid = (leftAnchor.x + rightAnchor.x) * 0.5f;
                leftAnchor.x = Mathf.Clamp(mid - minGap * 0.5f, -arenaLimit, arenaLimit);
                rightAnchor.x = Mathf.Clamp(mid + minGap * 0.5f, -arenaLimit, arenaLimit);
            }

            SetSlotIncoming(0, newLeft, leftAnchor, oldA, oldB);
            SetSlotIncoming(1, newRight, rightAnchor, oldA, oldB);
            if (projectiles != null) projectiles.ClearShots();

            // 3) 交叉淡入淡出：旧的 1→0，新的 0→1，保留在原位的保持 1
            float fade = T(fadeDuration);
            float t = 0f;
            while (t < fade)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / fade);
                FadePair(oldA, oldB, newLeft, newRight, k);
                yield return null;
            }
            FadePair(oldA, oldB, newLeft, newRight, 1f);

            // 4) 被换下的禁用（保留在原位的继续留在场上）
            if (oldA != null && oldA != newLeft && oldA != newRight) { oldA.SetAlpha(0f); oldA.gameObject.SetActive(false); }
            if (oldB != null && oldB != newLeft && oldB != newRight) { oldB.SetAlpha(0f); oldB.gameObject.SetActive(false); }
            if (newLeft != null) newLeft.SetAlpha(1f);
            if (newRight != null) newRight.SetAlpha(1f);

            active[0] = newLeft;
            active[1] = newRight;

            IsSwapping = false;
        }

        /// <summary>新角色就位到指定锚点（继承上一任的实时位置）。</summary>
        private void SetSlotIncoming(int slot, StageBehaviorTree bt, Vector3 anchor, StageBehaviorTree oldA, StageBehaviorTree oldB)
        {
            if (bt == null) return;
            bool wasOnStage = bt == oldA || bt == oldB;
            bt.gameObject.SetActive(true);
            bt.transform.position = anchor;
            bt.facing = slot == 0 ? 1 : -1;
            bt.ResetState();
            bt.SetAlpha(wasOnStage ? 1f : 0f);
        }

        /// <summary>交叉渐变：k=0 旧全显新全隐，k=1 反之；被保留在场的角色恒定 1。</summary>
        private void FadePair(StageBehaviorTree oldA, StageBehaviorTree oldB, StageBehaviorTree newLeft, StageBehaviorTree newRight, float k)
        {
            if (oldA != null && oldA != newLeft && oldA != newRight) oldA.SetAlpha(1f - k);
            if (oldB != null && oldB != oldA && oldB != newLeft && oldB != newRight) oldB.SetAlpha(1f - k);
            if (newLeft != null) newLeft.SetAlpha(newLeft == oldA || newLeft == oldB ? 1f : k);
            if (newRight != null && newRight != newLeft) newRight.SetAlpha(newRight == oldA || newRight == oldB ? 1f : k);
        }

        private string[] PickTwo(string oldLeft, string oldRight)
        {
            // 全组合三种：游侠+机械师 / 游侠+钟表师 / 机械师+钟表师
            int pick = Random.Range(0, 3);
            string a, b;
            if (pick == 0) { a = Names[0]; b = Names[1]; }
            else if (pick == 1) { a = Names[0]; b = Names[2]; }
            else { a = Names[1]; b = Names[2]; }

            // 强制至少换掉一个：如果和当前完全一样，改用另一个组合
            if ((a == oldLeft && b == oldRight) || (a == oldRight && b == oldLeft))
            {
                // 必然存在一个不包含当前两人的组合
                string outName = oldLeft == Names[0] && oldRight == Names[1] ? Names[2]
                               : oldLeft == Names[0] && oldRight == Names[2] ? Names[1]
                               : Names[0];
                // 保留当前其中一人 + 换进来一个
                a = oldLeft;
                b = outName;
            }

            // 左右顺序随机，让位置不完全固定
            if (Random.value < 0.5f)
            {
                string tmp = a; a = b; b = tmp;
            }
            return new[] { a, b };
        }

        private IEnumerator FadeActive(float from, float to, float duration)
        {
            if (duration <= 0f)
            {
                foreach (var bt in active) if (bt != null) bt.SetAlpha(to);
                yield break;
            }

            float t = 0f;
            while (t < duration)
            {
                t += Time.deltaTime;
                float a = Mathf.Lerp(from, to, Mathf.Clamp01(t / duration));
                foreach (var bt in active) if (bt != null) bt.SetAlpha(a);
                yield return null;
            }
            foreach (var bt in active) if (bt != null) bt.SetAlpha(to);
        }

        /// <summary>某个角色出招起手：把威胁转发给它的对手。</summary>
        public void NotifyAttack(StageBehaviorTree attacker)
        {
            if (attacker == null || IsSwapping) return;
            foreach (var bt in active)
            {
                if (bt != null && bt != attacker && bt.gameObject.activeInHierarchy)
                    bt.NotifyThreat();
            }
        }

        /// <summary>供弹道脚本查询：当前在场角色的朝向（按 charType）。</summary>
        public int GetFacing(string charType)
        {
            foreach (var bt in active)
            {
                if (bt != null && bt.gameObject.activeInHierarchy && bt.charType == charType)
                    return bt.facing;
            }
            return 1;
        }

        /// <summary>供弹道脚本查询：某个在场角色是否是钟表师（用于接针回调）。</summary>
        public StageBehaviorTree GetActive(string charType)
        {
            foreach (var bt in active)
            {
                if (bt != null && bt.gameObject.activeInHierarchy && bt.charType == charType)
                    return bt;
            }
            return null;
        }

        /// <summary>供走位逻辑查询：当前在场的另一个角色（对手）。</summary>
        public StageBehaviorTree GetOpponent(StageBehaviorTree self)
        {
            foreach (var bt in active)
            {
                if (bt != null && bt != self && bt.gameObject.activeInHierarchy)
                    return bt;
            }
            return null;
        }
    }
}
