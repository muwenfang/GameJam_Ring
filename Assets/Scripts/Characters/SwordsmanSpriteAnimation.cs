using System;
using System.Collections.Generic;
using Ring.Flow;
using UnityEngine;

namespace Ring.Characters
{
    /// <summary>
    /// 剑士序列帧表现：Idle（持刀站立）/ Run（跑步循环）/ Attack（挥剑单次）
    /// / Dash（突刺单次）/ Dodge（闪避翻滚单次）。
    ///
    /// 素材来自两个批次，**画布与 PPU 都不同**，这是本组件唯一需要分两套参数的原因：
    /// - 旧批（`Assets/Resources/Swordsman/*.png`）：画布 256×240 / 219×240 / 302×250，
    ///   PPU = 100，pivot 居中，脚底距画布底 20 / 66 / 17 px，靠 feetOffsetPixels 补偿；
    /// - 新批（`Assets/Resources/Swordsman/ImportedFrames/Dodge`）：画布 1536×1536，
    ///   PPU = 780，pivot = (0.5, 0.0625) **已落在脚底**，偏移为 0。
    ///
    /// 所有动作仍按「脚底锚定」摆放：Sprite 的脚底恒在 transform 原点，
    /// 切换动作时人物不会上下漂浮。
    ///
    /// 帧序与 Assets/Animations/Swordsman 下的 .anim 剪辑保持一致：
    /// Attack 在蓄力帧与刀光帧各多停留一帧（8 个采样），Run 为 7 帧循环，
    /// Dash 在刀光爆发帧多停留一帧（6 个采样），Dodge 为 6 帧 24fps = 0.25s
    /// （与 CombatBody 的 DodgeDurationSeconds 默认值同步）。
    ///
    /// 注意：突刺的位移由 AbilityCaster 一次性设置 transform.position 完成（瞬移式），
    /// 本组件只负责其后的姿态分镜，不驱动位移；突刺序列也刻意不做水平锚定，
    /// 以便保留素材自带的冲刺速度感。闪避的位移由 CombatBody 逐帧推进，
    /// 本组件只做姿态与朝向镜像。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/剑士序列帧 SwordsmanSpriteAnimation")]
    public sealed class SwordsmanSpriteAnimation : MonoBehaviour
    {
        private const string ResourceFolder = "Swordsman";
        private const string RunPrefix = "Run_";
        private const string AttackPrefix = "Attack_";
        private const string DashPrefix = "Dash_";

        /// <summary>闪避帧所在子目录（Resources 相对路径）。新版素材，与旧批分开加载。</summary>
        private const string DodgeFolder = "Swordsman/ImportedFrames/Dodge";
        private const string DodgePrefix = "Swordsman_Dodge_";

        /// <summary>素材导入时的 Pixels Per Unit（见各 png 的 .meta）。旧批为 100。</summary>
        private const float PixelsPerUnit = 100f;

        /// <summary>闪避帧的 PPU（1536² 画布 / pivot 0.0625 落在脚底）。</summary>
        private const float DodgePixelsPerUnit = 780f;

        [Header("渲染目标")]
        [Tooltip("留空时自动取本物体（或子物体）上的 SpriteRenderer。")]
        [SerializeField] private SpriteRenderer targetRenderer;

        [Header("帧率")]
        [SerializeField, Min(0.1f)] private float runFramesPerSecond = 12f;
        [SerializeField, Min(0.1f)] private float attackFramesPerSecond = 14f;
        [Tooltip("突刺帧率。略高于挥剑，强调突进的迅捷。")]
        [SerializeField, Min(0.1f)] private float dashFramesPerSecond = 16f;

        [Header("脚底对齐（像素；素材 PPU = 100）")]
        [Tooltip("挥剑序列：脚底到 Sprite 中心的像素距离（脚底在 y≈220，画布高 240）。")]
        [SerializeField] private float attackFeetOffsetPixels = 100f;
        [Tooltip("跑步序列：脚底到 Sprite 中心的像素距离（脚底在 y≈174，画布高 240）。")]
        [SerializeField] private float runFeetOffsetPixels = 54f;
        [Tooltip("突刺序列：脚底到 Sprite 中心的像素距离（脚底在 y≈232，画布高 250）。")]
        [SerializeField] private float dashFeetOffsetPixels = 107f;

        [Header("显示尺寸")]
        [Tooltip("整体缩放。由 CharacterVisualFit 按统一身高反算：剑客待机 147px / PPU 100 → 0.9375。")]
        [SerializeField, Min(0.01f)] private float visualScale =
            CharacterVisualFit.ScaleFor(CharacterVisualFit.SwordsmanStandPixels, PixelsPerUnit);

        [Tooltip("启用后在 Awake 重算 visualScale，保证与其他形象站姿同高。要手调缩放就关掉。")]
        [SerializeField] private bool autoFitHeight = true;

        [Header("挥剑补帧（与 Swordsman_Attack.anim 保持一致）")]
        [Tooltip("蓄力帧在 Attack 序列中的下标。")]
        [SerializeField] private int windUpFrameIndex = 1;
        [Tooltip("蓄力帧额外停留的采样数。")]
        [SerializeField, Range(0, 3)] private int windUpHoldFrames = 1;
        [Tooltip("刀光帧在 Attack 序列中的下标。")]
        [SerializeField] private int impactFrameIndex = 3;
        [Tooltip("刀光帧额外停留的采样数。")]
        [SerializeField, Range(0, 3)] private int impactHoldFrames = 1;

        [Header("突刺补帧（与 Swordsman_Dash.anim 保持一致）")]
        [Tooltip("刀光爆发帧在 Dash 序列中的下标。")]
        [SerializeField] private int dashImpactFrameIndex = 3;
        [Tooltip("刀光爆发帧额外停留的采样数。")]
        [SerializeField, Range(0, 3)] private int dashImpactHoldFrames = 1;

        [Header("闪避（ImportedFrames/Dodge，PPU 780）")]
        [Tooltip("闪避帧率。6 帧 / 24fps = 0.25s，正好等于 CombatBody 的闪避位移时长。")]
        [SerializeField, Min(0.1f)] private float dodgeFramesPerSecond = 24f;
        [Tooltip("闪避显示尺寸倍率（相对 visualScale）。新素材按站立帧换算约 1.45，"
                 + "可视人物偏大/偏小时微调。")]
        [SerializeField, Min(0.01f)] private float dodgeScaleMultiplier = 1.45f;
        [Tooltip("闪避帧脚底偏移。pivot 已在脚底，正常为 0；若换素材仍居中才需要填。")]
        [SerializeField] private float dodgeFeetOffsetPixels = 0f;
        [Tooltip("可选：把 Assets/Animations/Swordsman/Swordsman_Imported_Dodge.anim 拖进来做显式绑定。"
                 + "字段不参与运行时切帧，仅用于资产自查。")]
        [SerializeField] private AnimationClip dodgeClip;

        private Sprite[] idleFrames;
        private Sprite[] runFrames;
        private Sprite[] attackFrames;
        private Sprite[] dashFrames;
        private Sprite[] dodgeFrames;
        private int[] attackTimeline;
        private int[] dashTimeline;

        /// <summary>当前正在播放的单次动作（攻击 / 突刺 / 闪避）；null 表示由 Update 接管移动/待机。</summary>
        private Coroutine actionRoutine;

        /// <summary>actionRoutine 当前承载的是突刺而非挥剑。</summary>
        private bool dashing;

        /// <summary>actionRoutine 当前承载的是闪避。</summary>
        private bool dodging;

        /// <summary>
        /// 闪避序列的水平镜像符号（±1）。素材是「朝右的前滚」，闪避往左时需要镜像，
        /// 否则会出现「向左位移、却向右翻滚」。写在自己的 localScale.x 上，
        /// 不动 SpriteRenderer.flipX——那属于 CombatBody 的朝向口径，混用会互相覆盖。
        /// </summary>
        private float dodgeHorizontalSign = 1f;

        /// <summary>
        /// 本次单次动作到达「命中帧」时执行的一次性回调（由 AbilityCaster 传入伤害结算）。
        /// 用动画帧驱动判定，避免伤害在动作第 0 帧就结算、与挥剑/突刺的视觉脱节。
        /// 动作被打断或播完时都会兜底触发，保证不会出现「动画播了但伤害丢了」。
        /// </summary>
        private System.Action pendingImpact;
        private bool impactFired;

        private bool moving;
        private bool ready;
        private float runTimer;
        /// <summary>父级角色实例；玩家跑速带手感倍率时，跑动循环按同倍率加快，避免滑步。</summary>
        private CharacterInstance owner;
        private int runIndex;

        /// <summary>是否有单次动作（挥剑 / 突刺 / 闪避）正在播放，此时 Update 不接管帧。</summary>
        public bool IsActing
        {
            get { return actionRoutine != null; }
        }

        /// <summary>是否正在播放突刺。</summary>
        public bool IsDashing
        {
            get { return actionRoutine != null && dashing; }
        }

        /// <summary>是否正在播放闪避。</summary>
        public bool IsDodging
        {
            get { return actionRoutine != null && dodging; }
        }

        /// <summary>是否正在播放挥剑。</summary>
        public bool IsAttacking
        {
            get { return actionRoutine != null && !dashing && !dodging; }
        }

        /// <summary>是否处于移动状态（由 PlayerMotor 每帧驱动）。</summary>
        public bool IsMoving
        {
            get { return moving; }
        }

        /// <summary>已加载的闪避帧数量（运行期自查，0 表示素材没导入）。</summary>
        public int DodgeFrameCount
        {
            get { return dodgeFrames != null ? dodgeFrames.Length : 0; }
        }

        /// <summary>闪避剪辑是否已在 Inspector 绑定（仅状态查询，不参与运行时切帧）。</summary>
        public bool DodgeClipBound
        {
            get { return dodgeClip != null; }
        }

        /// <summary>当前实际渲染器，供外部取 flipX / sortingOrder。</summary>
        public SpriteRenderer Renderer
        {
            get { return targetRenderer; }
        }

        private void Awake()
        {
            if (autoFitHeight)
            {
                visualScale = CharacterVisualFit.ScaleFor(
                    CharacterVisualFit.SwordsmanStandPixels, PixelsPerUnit);
            }

            owner = GetComponentInParent<CharacterInstance>();
            SetUp();
        }

        private void Update()
        {
            if (!ready || targetRenderer == null || actionRoutine != null)
            {
                return;
            }

            if (!moving)
            {
                ApplyCurrentState();
                return;
            }

            if (runFrames == null || runFrames.Length == 0)
            {
                ApplyCurrentState();
                return;
            }

            runTimer += Time.deltaTime;
            float frameTime = 1f / Mathf.Max(0.1f, runFramesPerSecond * CombatTuning.RunAnimationScale(owner));
            while (runTimer >= frameTime)
            {
                runTimer -= frameTime;
                runIndex = (runIndex + 1) % runFrames.Length;
            }

            ApplyFrame(runFrames[runIndex], runFeetOffsetPixels);
        }

        /// <summary>
        /// 由 PlayerMotor 调用：true 播跑步循环，false 回到站立帧。
        /// 单次动作（挥剑/突刺）过程中只记录状态，等动作播完再接管。
        /// </summary>
        public void SetMoving(bool value)
        {
            if (moving == value)
            {
                return;
            }

            moving = value;
            runTimer = 0f;
            runIndex = 0;

            if (!moving && actionRoutine == null)
            {
                ApplyCurrentState();
            }
        }

        /// <summary>
        /// 打一次挥剑。onImpact 在刀光帧（impactFrameIndex）触发一次，用于结算伤害。
        /// 返回 false 表示动画没有真正播放（未就绪 / 帧缺失），调用方应立即自行结算。
        /// 重复调用会重新从头播放，并先补发上一次尚未结算的命中，避免打断导致丢伤害。
        /// </summary>
        public bool PlayAttack(System.Action onImpact = null)
        {
            if (!ready || targetRenderer == null)
            {
                return false;
            }

            if (attackFrames == null || attackFrames.Length == 0
                || attackTimeline == null || attackTimeline.Length == 0)
            {
                Debug.LogWarning("[剑士动画] 没有加载到挥剑帧，请确认 Assets/Resources/" + ResourceFolder
                                 + "/Attack_*.png 已导入为 Sprite。", this);
                return false;
            }

            if (actionRoutine != null)
            {
                // 上一次动作被这里打断：若它还没到命中帧，立即补结算，避免伤害凭空消失。
                FireImpact();
                StopCoroutine(actionRoutine);
            }

            pendingImpact = onImpact;
            impactFired = false;
            dashing = false;
            dodging = false;
            dodgeHorizontalSign = 1f;
            actionRoutine = StartCoroutine(AttackSequence());
            return true;
        }

        /// <summary>
        /// 播放突刺分镜；与挥剑共用动作锁，避免两段序列帧互相覆盖。
        /// onImpact 在刀光爆发帧（dashImpactFrameIndex）触发一次，语义同 <see cref="PlayAttack"/>。
        /// </summary>
        public bool PlayDash(System.Action onImpact = null)
        {
            if (!ready || targetRenderer == null)
            {
                return false;
            }

            if (dashFrames == null || dashFrames.Length == 0
                || dashTimeline == null || dashTimeline.Length == 0)
            {
                Debug.LogWarning("[剑士动画] 没有加载到突刺帧，请确认 Assets/Resources/" + ResourceFolder
                                 + "/Dash_*.png 已导入为 Sprite。", this);
                return false;
            }

            if (actionRoutine != null)
            {
                FireImpact();
                StopCoroutine(actionRoutine);
            }

            pendingImpact = onImpact;
            impactFired = false;
            dashing = true;
            dodging = false;
            dodgeHorizontalSign = 1f;
            actionRoutine = StartCoroutine(DashSequence());
            return true;
        }

        /// <summary>
        /// 播放闪避翻滚（6 帧 24fps = 0.25s，与 CombatBody 的闪避位移同步）。
        ///
        /// <paramref name="horizontalSign"/> 取闪避方向的水平符号：素材是「朝右的前滚」，
        /// 往左闪时传 -1 做镜像，避免「向左位移、向右翻滚」。传 0 或省略则保持素材原向。
        ///
        /// 与挥剑 / 突刺共用动作锁，且**不携带命中回调**——闪避不结算伤害。
        /// 若打断了尚未到命中帧的挥剑 / 突刺，这里按「主动取消」处理：**不补发**伤害，
        /// 与 <see cref="PlayAttack"/> 的「连点也补发」语义相反——玩家按闪避是想取消这一刀，
        /// 若补发就成了「按下攻击即命中」，命中帧设计会被绕过。
        /// </summary>
        public bool PlayDodge(float horizontalSign = 1f)
        {
            if (!ready || targetRenderer == null)
            {
                return false;
            }

            if (dodgeFrames == null || dodgeFrames.Length == 0)
            {
                Debug.LogWarning("[剑士动画] 没有加载到闪避帧，请确认 Assets/Resources/" + DodgeFolder
                                 + " 下的 " + DodgePrefix + "*.png 已导入为 Sprite。", this);
                return false;
            }

            if (actionRoutine != null)
            {
                // 主动取消：动作作废、伤害不落地（已到命中帧的已在当时结算过，这里不会再算）。
                StopCoroutine(actionRoutine);
            }

            pendingImpact = null;
            impactFired = true; // 闪避本身不结算伤害，也不替被取消的动作结算
            dashing = false;
            dodging = true;
            dodgeHorizontalSign = horizontalSign < 0f ? -1f : 1f;
            actionRoutine = StartCoroutine(DodgeSequence());
            return true;
        }

        /// <summary>
        /// 取消当前单次动作，且**不补发**未结算的命中回调。用于「施法被受击打断」：
        /// 动作作废、伤害不落地，与 <see cref="PlayAttack"/> 的「打断也补结算」语义相反。
        /// </summary>
        public void CancelAction()
        {
            if (actionRoutine == null)
            {
                return;
            }

            StopCoroutine(actionRoutine);
            actionRoutine = null;
            pendingImpact = null;
            impactFired = true;
            dashing = false;
            dodging = false;
            dodgeHorizontalSign = 1f;
            ResumeLocomotion();
        }

        /// <summary>
        /// 换形前补发尚未结算的命中，避免切换形象时丢掉这次伤害。
        /// 没有待结算命中（闪避、取消后的动作）时什么也不做。
        /// </summary>
        public void FlushPendingImpact()
        {
            FireImpact();
        }

        /// <summary>
        /// 外部重建 Visual 之后调用（例如角色被提升为玩家时重建外观），
        /// 重新套用当前状态帧、缩放与脚底对齐。
        /// </summary>
        public void RefreshVisual()
        {
            if (targetRenderer == null)
            {
                targetRenderer = GetComponent<SpriteRenderer>();
                if (targetRenderer == null)
                {
                    targetRenderer = GetComponentInChildren<SpriteRenderer>();
                }
            }

            if (!ready)
            {
                SetUp();
                return;
            }

            if (actionRoutine == null)
            {
                ApplyCurrentState();
            }
        }

        private void SetUp()
        {
            if (targetRenderer == null)
            {
                targetRenderer = GetComponent<SpriteRenderer>();
            }

            if (targetRenderer == null)
            {
                targetRenderer = GetComponentInChildren<SpriteRenderer>();
            }

            LoadFrames();
            BuildAttackTimeline();
            BuildDashTimeline();
            ready = true;

            if (targetRenderer == null)
            {
                Debug.LogWarning("[剑士动画] 没有找到 SpriteRenderer，序列帧无处渲染。", this);
                return;
            }

            ApplyCurrentState();
        }

        private void ApplyCurrentState()
        {
            // 静止时用挥剑序列的起手帧（持刀站立），比跑步第一帧更适合当待机。
            if (idleFrames != null && idleFrames.Length > 0)
            {
                ApplyFrame(idleFrames[0], attackFeetOffsetPixels);
                return;
            }

            if (runFrames != null && runFrames.Length > 0)
            {
                ApplyFrame(runFrames[0], runFeetOffsetPixels);
            }
        }

        private void ApplyFrame(Sprite sprite, float feetOffsetPixels)
        {
            ApplyFrame(sprite, feetOffsetPixels, PixelsPerUnit, 1f, 1f);
        }

        /// <summary>
        /// 套用一帧：切 Sprite、按该批素材自己的 PPU 换算脚底偏移、设置缩放与水平镜像。
        ///
        /// <paramref name="pixelsPerUnit"/> 必须与素材导入设置一致，否则 feetOffset 换算会错；
        /// 旧批（100）与新闪避批（780）靠这个参数区分。
        /// <paramref name="horizontalSign"/> 只做视觉镜像（-1 时为左右翻转），
        /// 不影响 CombatBody 的 facing / flipX 口径。
        /// </summary>
        private void ApplyFrame(Sprite sprite, float feetOffsetPixels, float pixelsPerUnit,
                                float scaleMultiplier, float horizontalSign)
        {
            if (targetRenderer == null || sprite == null)
            {
                return;
            }

            if (targetRenderer.sprite != sprite)
            {
                targetRenderer.sprite = sprite;
            }

            float scale = Mathf.Max(0.01f, visualScale * Mathf.Max(0.01f, scaleMultiplier));
            float ppu = pixelsPerUnit > 1f ? pixelsPerUnit : PixelsPerUnit;
            float feetWorld = feetOffsetPixels / ppu * scale;
            float sign = horizontalSign < 0f ? -1f : 1f;

            // 脚底锚定：Sprite 中心上移「脚底到中心的距离」，脚底即落在 transform 原点。
            transform.localScale = new Vector3(scale * sign, scale, 1f);
            transform.localPosition = new Vector3(0f, feetWorld, 0f);
        }

        private System.Collections.IEnumerator AttackSequence()
        {
            float frameTime = 1f / Mathf.Max(0.1f, attackFramesPerSecond);

            try
            {
                for (int i = 0; i < attackTimeline.Length; i++)
                {
                    ApplyFrame(attackFrames[attackTimeline[i]], attackFeetOffsetPixels);
                    if (attackTimeline[i] == impactFrameIndex)
                    {
                        FireImpact();
                    }

                    yield return new WaitForSeconds(frameTime);
                }
            }
            finally
            {
                // 兜底：命中回调里若抛异常，原实现会在 actionRoutine = null 之前死掉，
                // IsActing 就永久为 true —— 施法移动锁再也放不掉，玩家卡死。
                FinishActionRoutine();
                dashing = false;
                ResumeLocomotion();
            }
        }

        private System.Collections.IEnumerator DashSequence()
        {
            float frameTime = 1f / Mathf.Max(0.1f, dashFramesPerSecond);

            try
            {
                for (int i = 0; i < dashTimeline.Length; i++)
                {
                    ApplyFrame(dashFrames[dashTimeline[i]], dashFeetOffsetPixels);
                    if (dashTimeline[i] == dashImpactFrameIndex)
                    {
                        FireImpact();
                    }

                    yield return new WaitForSeconds(frameTime);
                }
            }
            finally
            {
                FinishActionRoutine();
                dashing = false;
                dodging = false;
                ResumeLocomotion();
            }
        }

        /// <summary>动作收尾：补发未结算的命中并把 actionRoutine 清空，异常也不能跳过这一步。</summary>
        private void FinishActionRoutine()
        {
            try
            {
                FireImpact();
            }
            catch (System.Exception exception)
            {
                Debug.LogException(exception, this);
            }

            actionRoutine = null;
        }

        /// <summary>
        /// 闪避分镜：按真实时间累加推进，总长 = 帧数 / 帧率 = 0.25s，
        /// 掉帧时也不会像 WaitForSeconds 那样被拉长（短动作尤其敏感）。
        /// 闪避不结算伤害，因此全程不碰 pendingImpact。
        /// </summary>
        private System.Collections.IEnumerator DodgeSequence()
        {
            float frameTime = 1f / Mathf.Max(0.1f, dodgeFramesPerSecond);
            float duration = frameTime * dodgeFrames.Length;
            float elapsed = 0f;
            int shown = -1;

            while (elapsed < duration)
            {
                int index = Mathf.Min(dodgeFrames.Length - 1, Mathf.FloorToInt(elapsed / frameTime));
                if (index != shown)
                {
                    shown = index;
                    ApplyDodgeFrame(index);
                }

                elapsed += Time.deltaTime;
                yield return null;
            }

            actionRoutine = null;
            dodging = false;
            dodgeHorizontalSign = 1f;
            ResumeLocomotion();
        }

        private void ApplyDodgeFrame(int index)
        {
            if (dodgeFrames == null || index < 0 || index >= dodgeFrames.Length)
            {
                return;
            }

            ApplyFrame(dodgeFrames[index], dodgeFeetOffsetPixels, DodgePixelsPerUnit,
                       dodgeScaleMultiplier, dodgeHorizontalSign);
        }

        /// <summary>
        /// 触发本次动作的命中结算，只触发一次。
        /// 命中帧、动作播完、动作被打断三处都会走到这里，确保伤害既不提前也不丢失。
        /// </summary>
        private void FireImpact()
        {
            if (impactFired)
            {
                return;
            }

            impactFired = true;
            System.Action callback = pendingImpact;
            pendingImpact = null;
            if (callback != null)
            {
                callback();
            }
        }

        /// <summary>单次动作结束后接回当前移动/待机状态，避免 Update 接手前闪一帧。</summary>
        private void ResumeLocomotion()
        {
            if (moving && runFrames != null && runFrames.Length > 0)
            {
                runTimer = 0f;
                runIndex = 0;
                ApplyFrame(runFrames[0], runFeetOffsetPixels);
                return;
            }

            ApplyCurrentState();
        }

        private void LoadFrames()
        {
            // Resources.LoadAll 只接受「文件夹」路径，不做前缀匹配，
            // 因此这里一次性取整包，再按名字前缀分组（原实现传 "Swordsman/Run_" 会拿到空数组）。
            Sprite[] all = Resources.LoadAll<Sprite>(ResourceFolder);
            if (all == null || all.Length == 0)
            {
                Debug.LogWarning("[剑士动画] Assets/Resources/" + ResourceFolder
                                 + " 下没有找到任何 Sprite，角色将保持不可见。", this);
                runFrames = new Sprite[0];
                attackFrames = new Sprite[0];
                dashFrames = new Sprite[0];
                dodgeFrames = new Sprite[0];
                idleFrames = new Sprite[0];
                return;
            }

            runFrames = FilterAndSort(all, RunPrefix);
            attackFrames = FilterAndSort(all, AttackPrefix);
            dashFrames = FilterAndSort(all, DashPrefix);

            // 闪避是新批素材，单独放在 ImportedFrames/Dodge 子目录（PPU 780、1536² 画布）。
            // 显式按子目录加载，不依赖 Resources.LoadAll 是否递归；万一目录还没导入，
            // 再从整包结果里按前缀兜一次。
            Sprite[] dodgeSprites = Resources.LoadAll<Sprite>(DodgeFolder);
            dodgeFrames = FilterAndSort(dodgeSprites, DodgePrefix);
            if (dodgeFrames.Length == 0)
            {
                dodgeFrames = FilterAndSort(all, DodgePrefix);
            }

            if (attackFrames.Length > 0)
            {
                idleFrames = new[] { attackFrames[0] };
            }
            else if (runFrames.Length > 0)
            {
                idleFrames = new[] { runFrames[0] };
            }
            else
            {
                idleFrames = new Sprite[0];
            }

            if (runFrames.Length == 0)
            {
                Debug.LogWarning("[剑士动画] 没有找到 " + RunPrefix + "* 帧，跑步动作将不会播放。", this);
            }

            if (attackFrames.Length == 0)
            {
                Debug.LogWarning("[剑士动画] 没有找到 " + AttackPrefix + "* 帧，挥剑动作将不会播放。", this);
            }

            if (dashFrames.Length == 0)
            {
                Debug.LogWarning("[剑士动画] 没有找到 " + DashPrefix + "* 帧，突刺动作将不会播放。", this);
            }

            if (dodgeFrames.Length == 0)
            {
                Debug.LogWarning("[剑士动画] 没有找到 " + DodgePrefix + "* 帧（" + DodgeFolder
                                 + "），闪避动作将不会播放。", this);
            }
        }

        private static Sprite[] FilterAndSort(Sprite[] all, string prefix)
        {
            var list = new List<Sprite>();
            for (int i = 0; i < all.Length; i++)
            {
                Sprite sprite = all[i];
                if (sprite != null && sprite.name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    list.Add(sprite);
                }
            }

            // 文件名都是两位数补零（Attack_00…、Run_00…），Ordinal 排序即帧序。
            list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return list.ToArray();
        }

        private void BuildAttackTimeline()
        {
            if (attackFrames == null || attackFrames.Length == 0)
            {
                attackTimeline = new int[0];
                return;
            }

            var timeline = new List<int>(attackFrames.Length + 2);
            for (int i = 0; i < attackFrames.Length; i++)
            {
                timeline.Add(i);

                int extra = 0;
                if (i == windUpFrameIndex)
                {
                    extra += windUpHoldFrames;
                }

                if (i == impactFrameIndex)
                {
                    extra += impactHoldFrames;
                }

                for (int repeat = 0; repeat < extra; repeat++)
                {
                    timeline.Add(i);
                }
            }

            attackTimeline = timeline.ToArray();
        }

        private void BuildDashTimeline()
        {
            if (dashFrames == null || dashFrames.Length == 0)
            {
                dashTimeline = new int[0];
                return;
            }

            var timeline = new List<int>(dashFrames.Length + Mathf.Max(0, dashImpactHoldFrames));
            for (int i = 0; i < dashFrames.Length; i++)
            {
                timeline.Add(i);

                if (i == dashImpactFrameIndex)
                {
                    for (int repeat = 0; repeat < dashImpactHoldFrames; repeat++)
                    {
                        timeline.Add(i);
                    }
                }
            }

            dashTimeline = timeline.ToArray();
        }
    }
}
