using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace Ring.Characters
{
    /// <summary>
    /// 斯巴达战士序列帧表现：Idle / Thrust（长矛突刺）/ Sweep（战阵横扫）
    /// / Shield（绝对防御：抬盾 → 保持 → 收盾）/ Jump（跳跃）/ Dodge（闪避）。
    ///
    /// 素材来自 <c>Assets/Resources/Spartan/ImportedFrames</c>（**彩色新版**，
    /// 2026-11-30 起不再使用根目录下那套黑白灰阶帧）：
    /// 统一画布 1536×1536、PPU 780、pivot (0.5, 0.0625)。pivot 已落在脚底，
    /// 因此脚底偏移恒为 0；角色世界高度 1180/780 ≈ 1.51，乘 0.78 与其他人设同量级。
    ///
    /// 帧数与节奏（统一 12fps，跳跃 15fps）：
    /// Idle 1 帧 / Thrust 4 帧（命中帧 2 = 0.167s）/ Sweep 6 帧（命中帧 3 = 0.25s）
    /// / Shield 3 帧（抬盾 0.25s，收盾倒序）/ JumpSheet 7 帧（0.467s，对齐跳跃时长 0.45s）
    /// / Fall 3 帧（0.25s，闪避位移时长）。
    ///
    /// 素材没有 Run / 专用闪避帧，因此：
    /// - 移动时保持 Idle 站姿（不虚构跑步摆腿）；
    /// - 闪避用 Fall 的腾空收腿姿态顶替（正好 0.25s）；
    /// - 若日后补进 Run_*.png / Dodge_*.png，本组件按前缀自动识别。
    ///
    /// 伤害判定由 AbilityCaster 以回调传入，在命中帧触发；动作被打断或播完时兜底补发，
    /// 保证「连点攻击」不会因协程被 StopCoroutine 而凭空丢伤害。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/斯巴达序列帧 SpartanSpriteAnimation")]
    public sealed class SpartanSpriteAnimation : MonoBehaviour
    {
        private const string ResourceFolder = "Spartan/ImportedFrames";
        private const float PixelsPerUnit = 780f;
        private const string IdlePrefix = "Spartan_Idle_";
        private const string ThrustPrefix = "Spartan_Thrust_";
        private const string SweepPrefix = "Spartan_Sweep_";
        private const string ShieldPrefix = "Spartan_Shield_";
        private const string RunPrefix = "Spartan_Run_";
        private const string JumpPrefix = "Spartan_Jump_";
        private const string JumpSheetPrefix = "Spartan_JumpSheet_";
        private const string FallPrefix = "Spartan_Fall_";
        private const string DodgePrefix = "Spartan_Dodge_";


        [Header("渲染目标")]
        [Tooltip("留空时自动取本物体（或子物体）上的 SpriteRenderer。")]
        [SerializeField] private SpriteRenderer targetRenderer;

        [Header("帧率（与 .anim 剪辑一致）")]
        [Tooltip("突刺 4 帧 12fps = 0.333s；命中帧 2 = 0.167s，接进规格前摇 0.2s。")]
        [SerializeField, Min(1f)] private float thrustFps = 12f;
        [Tooltip("横扫 6 帧 12fps = 0.5s；命中帧 3 = 0.25s，对应弧光帧。")]
        [SerializeField, Min(1f)] private float sweepFps = 12f;
        [Tooltip("举盾 3 帧 12fps = 0.25s 抬满；收盾按同一帧率倒序播回。")]
        [SerializeField, Min(1f)] private float shieldFps = 12f;
        [Tooltip("跳跃 7 帧 15fps = 0.467s，对齐 CombatBody 的 0.45s 滞空。")]
        [SerializeField, Min(1f)] private float jumpFps = 15f;
        [Tooltip("闪避 3 帧 12fps = 0.25s，对齐闪避位移时长。")]
        [SerializeField, Min(1f)] private float dodgeFps = 12f;
        [Tooltip("仅在存在 Spartan_Run_*.png 时生效。")]
        [SerializeField, Min(1f)] private float runFps = 10f;

        [Header("脚底对齐（像素；PPU = 780，pivot 已在脚底）")]
        [Tooltip("新版素材 pivot = (0.5, 0.0625)，alpha 实测脚底正好落在 pivot 上，默认全 0。")]
        [SerializeField] private float idleFeetOffsetPixels;
        [SerializeField] private float thrustFeetOffsetPixels;
        [SerializeField] private float sweepFeetOffsetPixels;
        [SerializeField] private float shieldFeetOffsetPixels;
        [SerializeField] private float runFeetOffsetPixels;
        [SerializeField] private float jumpFeetOffsetPixels;
        [SerializeField] private float dodgeFeetOffsetPixels;

        [Header("显示尺寸")]
        [Tooltip("整体缩放。由 CharacterVisualFit 按统一身高反算：斯巴达待机 1180px / PPU 780 → 0.911。")]
        [SerializeField, Min(0.01f)] private float visualScale =
            CharacterVisualFit.ScaleFor(CharacterVisualFit.SpartanStandPixels, PixelsPerUnit);

        [Tooltip("启用后在 Awake 重算 visualScale，保证与其他形象站姿同高。要手调缩放就关掉。")]
        [SerializeField] private bool autoFitHeight = true;

        [Tooltip("逐套微调倍率，默认全 1 保持统一缩放。")]
        [SerializeField, Min(0.01f)] private float thrustScaleMultiplier = 1f;
        [SerializeField, Min(0.01f)] private float sweepScaleMultiplier = 1f;
        [SerializeField, Min(0.01f)] private float shieldScaleMultiplier = 1f;
        [SerializeField, Min(0.01f)] private float jumpScaleMultiplier = 1f;

        [Header("命中帧（与 .anim 一致）")]
        [Tooltip("突刺结算伤害的帧下标；2 / 12fps = 0.167s，长矛刺到最前那一帧。")]
        [SerializeField, Min(0)] private int thrustImpactFrameIndex = 2;
        [Tooltip("横扫结算伤害的帧下标；3 / 12fps = 0.25s，矛平扫 + 速度线的弧光帧。")]
        [SerializeField, Min(0)] private int sweepImpactFrameIndex = 3;

        [Header("AnimationClip 绑定（Inspector 拖入）")]
        [Tooltip("把 Assets/Animations/Spartan/Imported/ 下的 .anim 拖到这里，即完成资产的显式绑定与一致性校验。运行时切帧仍读 Resources/Spartan/ImportedFrames，字段不参与播放；若要改用 Animator，见 Docs/17 第七节。")]
        [SerializeField] private AnimationClip idleClip;
        [SerializeField] private AnimationClip thrustClip;
        [SerializeField] private AnimationClip sweepClip;
        [SerializeField] private AnimationClip shieldClip;
        [SerializeField] private AnimationClip shieldHoldClip;
        [SerializeField] private AnimationClip jumpClip;
        [SerializeField] private AnimationClip dodgeClip;

        private Sprite[] thrust, sweep, shield, idle, run, jumpSheet, jumpFallback, dodge;
        private Coroutine action;
        private Action pendingImpact;
        private bool impactFired;
        private bool moving;
        private bool ready;
        private float runTimer;
        private int runIndex;

        // 举盾状态：抬盾阶段 → 保持阶段（可被 EndShield 打断）→ 收盾阶段。
        private bool shieldCancelRequested;
        private float shieldHoldSeconds;

        // 当前单次动作使用的锚定参数；协程按帧读取。
        private float activeFeetOffset;
        private float activeScaleMultiplier;
        private string activeAction = string.Empty;

        /// <summary>当前实际渲染器，供外部取 flipX / sortingOrder。</summary>
        public SpriteRenderer Renderer => targetRenderer;

        /// <summary>是否有单次动作（突刺 / 横扫 / 举盾 / 跳跃 / 闪避）正在播放。</summary>
        public bool IsActing => action != null;
        public bool IsThrusting => action != null && activeAction == "thrust";
        public bool IsSweeping => action != null && activeAction == "sweep";
        public bool IsShielding => action != null && activeAction == "shield";
        public bool IsJumping => action != null && activeAction == "jump";
        public bool IsDodging => action != null && activeAction == "dodge";
        public bool IsMoving => moving;

        /// <summary>是否已经抬满盾（等价于「绝对防御」正在生效的表现）。</summary>
        public bool IsShieldRaised { get; private set; }

        /// <summary>七个 AnimationClip 是否都已在 Inspector 绑定（仅状态查询，不影响运行时切帧）。</summary>
        public bool ClipsBound => idleClip != null && thrustClip != null && sweepClip != null
                                  && shieldClip != null && shieldHoldClip != null
                                  && jumpClip != null && dodgeClip != null;

        /// <summary>列出剪辑的绑定状态，便于核对「斯巴达动画是否已绑定」。</summary>
        public string DescribeClipBindings()
        {
            return "Idle=" + ClipName(idleClip) + " / Thrust=" + ClipName(thrustClip)
                 + " / Sweep=" + ClipName(sweepClip) + " / Shield=" + ClipName(shieldClip)
                 + " / ShieldHold=" + ClipName(shieldHoldClip) + " / Jump=" + ClipName(jumpClip)
                 + " / Dodge=" + ClipName(dodgeClip);
        }

        [ContextMenu("校验 AnimationClip 绑定")]
        private void LogClipBindings()
        {
            Debug.Log("[斯巴达动画] " + DescribeClipBindings(), this);
            ValidateClipBindings(true);
        }

        private static string ClipName(AnimationClip clip) => clip != null ? clip.name : "未绑定";

        private void Awake()
        {
            if (autoFitHeight)
            {
                visualScale = CharacterVisualFit.ScaleFor(
                    CharacterVisualFit.SpartanStandPixels, PixelsPerUnit);
            }

            SetUp();
        }

        private void Update()
        {
            if (!ready || targetRenderer == null)
            {
                return;
            }

            if (action != null)
            {
                return;
            }

            if (!moving || run == null || run.Length == 0)
            {
                ApplyIdle();
                return;
            }

            runTimer += Time.deltaTime;
            float frameTime = 1f / Mathf.Max(1f, runFps);
            while (runTimer >= frameTime)
            {
                runTimer -= frameTime;
                runIndex = (runIndex + 1) % run.Length;
            }

            ApplyFrame(run[runIndex], runFeetOffsetPixels, 1f);
        }

        /// <summary>
        /// 由 PlayerMotor 调用：true 表示在移动，false 回到 Idle 站姿。
        /// 新版素材没有跑步循环，移动时保持站姿；日后补 Spartan_Run_*.png 会自动切换。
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

            if (action == null)
            {
                if (moving && run != null && run.Length > 0)
                {
                    ApplyFrame(run[0], runFeetOffsetPixels, 1f);
                }
                else
                {
                    ApplyIdle();
                }
            }
        }

        /// <summary>
        /// 打一次长矛突刺（普攻 / 投矛）。impact 在命中帧（默认第 3 帧 = 0.200s）触发一次。
        /// 返回 false 表示帧缺失 / 未就绪，调用方应立即自行结算。
        /// </summary>
        public bool PlayThrust(Action impact)
        {
            int frames = thrust != null ? thrust.Length : 0;
            int impactFrame = frames > 0 ? Mathf.Min(thrustImpactFrameIndex, frames - 1) : 0;
            return Play(thrust, impact, impactFrame, thrustFeetOffsetPixels,
                        thrustScaleMultiplier, thrustFps, "thrust");
        }

        /// <summary>
        /// 打一次战阵横扫（本我）。impact 在弧光帧（默认第 3 帧 = 0.250s）触发一次。
        /// </summary>
        public bool PlaySweep(Action impact)
        {
            int frames = sweep != null ? sweep.Length : 0;
            int impactFrame = frames > 0 ? Mathf.Min(sweepImpactFrameIndex, frames - 1) : 0;
            return Play(sweep, impact, impactFrame, sweepFeetOffsetPixels,
                        sweepScaleMultiplier, sweepFps, "sweep");
        }

        /// <summary>
        /// 跳跃：优先用 7 帧的 JumpSheet（下蹲 → 起跳 → 腾空 → 落地），
        /// 缺失时退回 2 帧的 Jump。15fps 播完约 0.467s，对齐 CombatBody 的 0.45s 滞空。
        /// 幂等：连按跳跃不会把分镜重置回第一帧。
        /// </summary>
        public bool PlayJump()
        {
            if (action != null && activeAction == "jump")
            {
                return true;
            }

            Sprite[] frames = jumpSheet != null && jumpSheet.Length > 0 ? jumpSheet : jumpFallback;
            return Play(frames, null, int.MaxValue, jumpFeetOffsetPixels,
                        jumpScaleMultiplier, jumpFps, "jump");
        }

        /// <summary>
        /// 闪避：新版素材没有专用闪避帧，用 Fall 的腾空收腿姿态顶替，
        /// 3 帧 12fps = 0.25s，与闪避位移时长一致。前后闪共用同一套帧（靠 flipX 区分）。
        /// </summary>
        public bool PlayDodge()
        {
            return Play(dodge, null, int.MaxValue, dodgeFeetOffsetPixels, 1f, dodgeFps, "dodge");
        }

        /// <summary>
        /// 「绝对防御」：抬盾（3 帧 12fps = 0.25s）→ 保持 <paramref name="holdSeconds"/> 秒（可被
        /// <see cref="EndShield"/> 提前打断）→ 倒序收盾。onRaised 在完全举盾瞬间回调一次。
        /// 幂等：已在举盾时重复调用直接返回 true，避免姿态被重置。
        /// </summary>
        public bool BeginShield(float holdSeconds, Action onRaised = null)
        {
            if (action != null && activeAction == "shield")
            {
                return true;
            }

            if (!ready || targetRenderer == null || shield == null || shield.Length == 0)
            {
                return false;
            }

            Interrupt();
            pendingImpact = null;
            impactFired = true;

            // holdSeconds 是「姿态总时长」，抬盾本身要占 shield.Length / shieldFps 秒，
            // 保持段要扣掉这一段，否则盾会比防护效果多举 0.5s。
            float raiseSeconds = shield.Length / Mathf.Max(1f, shieldFps);
            shieldHoldSeconds = Mathf.Max(0f, holdSeconds - raiseSeconds);
            shieldCancelRequested = false;
            IsShieldRaised = false;
            activeFeetOffset = shieldFeetOffsetPixels;
            activeScaleMultiplier = shieldScaleMultiplier;
            activeAction = "shield";
            action = StartCoroutine(ShieldSequence(onRaised));
            return true;
        }

        /// <summary>提前收盾（自我技能再次点击 / 姿态被取消 / 角色死亡）。</summary>
        public void EndShield()
        {
            if (action != null && activeAction == "shield")
            {
                shieldCancelRequested = true;
            }
        }

        /// <summary>
        /// 取消当前单次动作（含举盾），且**不补发**未结算的命中回调。用于「施法被受击打断」：
        /// 动作作废、伤害不落地，与 <see cref="Interrupt"/> 的「打断也补结算」语义相反。
        /// </summary>
        public void CancelAction()
        {
            if (action == null)
            {
                return;
            }

            StopCoroutine(action);
            action = null;
            activeAction = string.Empty;
            pendingImpact = null;
            impactFired = true;
            IsShieldRaised = false;
            shieldCancelRequested = false;
            ResumeLocomotion();
        }

        /// <summary>
        /// 换形前补发尚未结算的命中，避免切换形象时丢掉这次伤害。
        /// 没有待结算命中（取消后的动作）时什么也不做。
        /// </summary>
        public void FlushPendingImpact()
        {
            FireImpact();
        }

        /// <summary>
        /// 外部重建 Visual 之后调用（例如角色被提升为玩家时重建外观），
        /// 重新绑定渲染器并套用当前状态帧、缩放与脚底对齐。
        /// </summary>
        public void RefreshVisual()
        {
            if (targetRenderer == null)
            {
                targetRenderer = GetComponent<SpriteRenderer>();
            }

            if (targetRenderer == null)
            {
                targetRenderer = GetComponentInChildren<SpriteRenderer>();
            }

            if (!ready)
            {
                SetUp();
                return;
            }

            if (action == null)
            {
                ApplyIdle();
            }
        }

        private bool Play(Sprite[] frames, Action impact, int impactFrame,
                          float feetOffset, float scaleMultiplier, float fps, string kind)
        {
            if (!ready || targetRenderer == null || frames == null || frames.Length == 0)
            {
                return false;
            }

            Interrupt();

            pendingImpact = impact;
            impactFired = false;
            activeFeetOffset = feetOffset;
            activeScaleMultiplier = scaleMultiplier;
            activeAction = kind;
            action = StartCoroutine(Sequence(frames, impactFrame, fps));
            return true;
        }

        /// <summary>打断当前单次动作：先补发未结算的命中回调，再停协程。</summary>
        private void Interrupt()
        {
            if (action == null)
            {
                return;
            }

            FireImpact();
            StopCoroutine(action);
            action = null;
            activeAction = string.Empty;
            IsShieldRaised = false;
            shieldCancelRequested = false;
        }

        private IEnumerator Sequence(Sprite[] frames, int impactFrame, float fps)
        {
            float frameTime = 1f / Mathf.Max(1f, fps);

            for (int i = 0; i < frames.Length; i++)
            {
                ApplyFrame(frames[i], activeFeetOffset, activeScaleMultiplier);
                if (i >= impactFrame)
                {
                    FireImpact();
                }

                yield return new WaitForSeconds(frameTime);
            }

            // 兜底：时间轴里若没有命中帧（参数被改坏），也要保证结算不被吞掉。
            FireImpact();
            action = null;
            activeAction = string.Empty;
            ResumeLocomotion();
        }

        private IEnumerator ShieldSequence(Action onRaised)
        {
            float frameTime = 1f / Mathf.Max(1f, shieldFps);

            // 抬盾：正向播完全部帧，末帧即「完全举盾」。
            for (int i = 0; i < shield.Length; i++)
            {
                ApplyFrame(shield[i], activeFeetOffset, activeScaleMultiplier);
                yield return new WaitForSeconds(frameTime);
            }

            IsShieldRaised = true;
            onRaised?.Invoke();

            // 保持：逐帧轮询，便于 EndShield 立即收盾，同时尊重 Time.timeScale。
            Sprite held = shield[shield.Length - 1];
            float elapsed = 0f;
            while (!shieldCancelRequested && elapsed < shieldHoldSeconds)
            {
                ApplyFrame(held, activeFeetOffset, activeScaleMultiplier);
                elapsed += Time.deltaTime;
                yield return null;
            }

            IsShieldRaised = false;

            // 收盾：倒序播回（Shield_05 → Shield_00），避免需要额外的收盾素材。
            for (int i = shield.Length - 1; i >= 0; i--)
            {
                ApplyFrame(shield[i], activeFeetOffset, activeScaleMultiplier);
                yield return new WaitForSeconds(frameTime);
            }

            action = null;
            activeAction = string.Empty;
            shieldCancelRequested = false;
            ResumeLocomotion();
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
            Action callback = pendingImpact;
            pendingImpact = null;
            if (callback != null)
            {
                callback();
            }
        }

        /// <summary>单次动作结束后接回当前待机 / 移动状态，避免 Update 接手前闪一帧。</summary>
        private void ResumeLocomotion()
        {
            runTimer = 0f;
            runIndex = 0;

            if (moving && run != null && run.Length > 0)
            {
                ApplyFrame(run[0], runFeetOffsetPixels, 1f);
            }
            else
            {
                ApplyIdle();
            }
        }

        private void ApplyIdle()
        {
            if (idle != null && idle.Length > 0)
            {
                ApplyFrame(idle[0], idleFeetOffsetPixels, 1f);
            }
        }

        private void ApplyFrame(Sprite sprite, float feetOffsetPixels, float scaleMultiplier)
        {
            if (targetRenderer == null || sprite == null)
            {
                return;
            }

            if (targetRenderer.sprite != sprite)
            {
                targetRenderer.sprite = sprite;
            }

            float scale = Mathf.Max(0.01f, visualScale) * Mathf.Max(0.01f, scaleMultiplier);
            float feetWorld = feetOffsetPixels / PixelsPerUnit * scale;

            // 脚底锚定：Sprite 中心上移「脚底到中心的距离」，脚底即落在 transform 原点。
            transform.localScale = new Vector3(scale, scale, 1f);
            transform.localPosition = new Vector3(0f, feetWorld, 0f);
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
            ready = true;

            if (targetRenderer == null)
            {
                Debug.LogWarning("[斯巴达动画] 没有找到 SpriteRenderer，序列帧无处渲染。", this);
                return;
            }

            ApplyIdle();
            ValidateClipBindings(false);
        }

        /// <summary>
        /// 校验 Inspector 绑定的 .anim 与 Resources 切帧数据是否一致。
        /// 默认静默（运行时 AddComponent 时字段必为空，不应每局刷日志）；verbose 供 ContextMenu 手动核对。
        /// </summary>
        private void ValidateClipBindings(bool verbose)
        {
            CheckClip("Idle", idleClip, 1, verbose);
            CheckClip("Thrust", thrustClip, thrust, verbose);
            CheckClip("Sweep", sweepClip, sweep, verbose);
            CheckClip("Shield", shieldClip, shield, verbose);
            CheckClip("ShieldHold", shieldHoldClip, 1, verbose);
            CheckClip("Jump", jumpClip, jumpSheet, verbose);
            CheckClip("Dodge", dodgeClip, dodge, verbose);

            if (verbose && !ClipsBound)
            {
                Debug.LogWarning("[斯巴达动画] AnimationClip 尚未全部绑定：" + DescribeClipBindings()
                                 + "。请在 Inspector 把 Assets/Animations/Spartan/Imported/*.anim 拖入对应字段。", this);
            }
        }

        private void CheckClip(string label, AnimationClip clip, int expectedFrames, bool verbose)
        {
            if (clip == null || expectedFrames <= 0)
            {
                return;
            }

            float fps = Mathf.Max(1f, clip.frameRate);
            int frames = Mathf.Max(1, Mathf.RoundToInt(clip.length * fps));
            if (frames != expectedFrames)
            {
                Debug.LogWarning("[斯巴达动画] " + label + " 剪辑帧数 " + frames
                                 + " 与 Resources 帧数 " + expectedFrames + " 不一致。", this);
            }
            else if (verbose)
            {
                Debug.Log("[斯巴达动画] " + label + " 剪辑 " + frames + " 帧 @ " + fps + "fps，与运行时一致。", this);
            }
        }

        private void CheckClip(string label, AnimationClip clip, Sprite[] frames, bool verbose)
        {
            CheckClip(label, clip, frames != null ? frames.Length : 0, verbose);
        }

        private void LoadFrames()
        {
            Sprite[] all = Resources.LoadAll<Sprite>(ResourceFolder);
            if (all == null || all.Length == 0)
            {
                Debug.LogWarning("[斯巴达动画] Assets/Resources/" + ResourceFolder
                                 + " 下没有找到任何 Sprite，角色将保持不可见。", this);
                thrust = Array.Empty<Sprite>();
                sweep = Array.Empty<Sprite>();
                shield = Array.Empty<Sprite>();
                idle = Array.Empty<Sprite>();
                run = Array.Empty<Sprite>();
                jumpSheet = Array.Empty<Sprite>();
                jumpFallback = Array.Empty<Sprite>();
                dodge = Array.Empty<Sprite>();
                return;
            }

            thrust = Filter(all, ThrustPrefix);
            sweep = Filter(all, SweepPrefix);
            shield = Filter(all, ShieldPrefix);
            run = Filter(all, RunPrefix);
            jumpSheet = Filter(all, JumpSheetPrefix);
            jumpFallback = Filter(all, JumpPrefix);

            // 闪避优先用专用帧（Spartan_Dodge_*）；当前素材没有，退回 Fall 的腾空收腿姿态。
            dodge = Filter(all, DodgePrefix);
            if (dodge.Length == 0)
            {
                dodge = Filter(all, FallPrefix);
            }

            // 新版有专用 Idle 站姿；缺失时退回举盾首帧，至少不会变成空白。
            Sprite[] idleFrames = Filter(all, IdlePrefix);
            idle = idleFrames.Length > 0
                ? idleFrames
                : (shield.Length > 0 ? new[] { shield[0] } : Array.Empty<Sprite>());

            if (thrust.Length == 0) Debug.LogWarning("[斯巴达动画] 没有找到 " + ThrustPrefix + "* 帧。", this);
            if (sweep.Length == 0) Debug.LogWarning("[斯巴达动画] 没有找到 " + SweepPrefix + "* 帧。", this);
            if (shield.Length == 0) Debug.LogWarning("[斯巴达动画] 没有找到 " + ShieldPrefix + "* 帧。", this);
            if (jumpSheet.Length == 0 && jumpFallback.Length == 0)
            {
                Debug.LogWarning("[斯巴达动画] 没有找到跳跃帧（" + JumpSheetPrefix + "* / " + JumpPrefix + "*）。", this);
            }

            if (dodge.Length == 0)
            {
                Debug.LogWarning("[斯巴达动画] 没有找到 " + FallPrefix + "* 帧，闪避将保持当前帧。", this);
            }
        }

        private static Sprite[] Filter(Sprite[] all, string prefix)
        {
            return all
                .Where(s => s != null && s.name.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(s => s.name, StringComparer.Ordinal)
                .ToArray();
        }
    }
}
