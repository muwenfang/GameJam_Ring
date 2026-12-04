using System;
using System.Collections;
using System.Collections.Generic;
using Ring.Flow;
using UnityEngine;

namespace Ring.Characters
{
    /// <summary>
    /// 默认形象（未集齐完整人设时的「本体」）序列帧：Idle / Run / Attack（匕首突刺）
    /// / Jump / Dodge。
    ///
    /// 常规表现只有待机/移动/跳跃/闪避；任何技能（含平A）都会由
    /// <see cref="Flow.CharacterInstance.BeginSkillVisual"/> 临时切到技能所属人设的形象，
    /// 所以 PlayAttack 只作为「没有专属分镜的人设（钟表师）的技能」的兜底表现。
    ///
    /// 素材来自 Assets/Resources/DefaultCharacter（Idle 1 帧 / Run 6 / Jump 7 / Dodge 7，
    /// 直通 alpha 的 512×512 画布，脚底 y=490，PPU = 320 → 人物高约 1.37 世界单位）。
    /// 原始素材**没有攻击帧**，<see cref="PlayAttack"/> 借用 Dodge 的突进分镜（见 Docs/25）。
    ///
    /// 帧序与 Assets/Animations/DefaultCharacter 下的 5 个 .anim 一一对应：
    /// Idle 1f 静止 / Run 6f@12 / Attack 7f@18（命中帧 3 = 0.167s）
    /// / Jump 7f@12 / Dodge 7f@18。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/默认形象序列帧 DefaultCharacterSpriteAnimation")]
    public sealed class DefaultCharacterSpriteAnimation : MonoBehaviour
    {
        private const string ResourceFolder = "DefaultCharacter";
        private const float PixelsPerUnit = 320f;

        /// <summary>
        /// 跑动帧数。12-04 换素材后为 9 帧（12fps → 0.75s 一圈），
        /// 必须与 DefaultCharacter_Run.anim 的 PPtr 曲线条数一致，否则 CheckClip 会报警。
        /// </summary>
        private const int RunFrameCount = 9;

        [Header("渲染目标")]
        [Tooltip("留空时自动取本物体（或子物体）上的 SpriteRenderer。")]
        [SerializeField] private SpriteRenderer targetRenderer;

        [Header("帧率（与 .anim 剪辑一致）")]
        [Tooltip("基础帧率，需与 DefaultCharacter_Run.anim 的 m_SampleRate 相同（12）。"
                 + "实际速度 = 本值 × CombatTuning.RunAnimationScale × 玩家专属 PlayerDefaultRunAnimationTrim，"
                 + "调快慢请改 CombatTuning 里的系数，别只改这里。")]
        [SerializeField, Min(1f)] private float runFps = 12f;
        [Tooltip("匕首突刺借 Dodge 分镜：7 帧 18fps = 0.389s；命中帧 3 = 0.167s。")]
        [SerializeField, Min(1f)] private float attackFps = 18f;
        [Tooltip("跳跃分镜的滞空时长，必须等于 CombatBody.jumpDurationSeconds（0.45s）。"
                 + "实际帧率按「帧数 / 滞空」换算：7 帧 / 0.45s ≈ 15.6fps。"
                 + "以前写死 12fps（0.583s）会比分身晚落地 0.13s，落地后还蹲着不收图。")]
        [SerializeField, Min(0.05f)] private float jumpAirtimeSeconds = 0.45f;
        [SerializeField, Min(1f)] private float dodgeFps = 18f;

        [Header("脚底对齐（像素）")]
        [Tooltip("全部帧共用 512×512 画布，脚底在 y=490，画布中心 y=256，故偏移恒为 234。")]
        [SerializeField] private float feetOffsetPixels = 234f;

        [Header("显示尺寸")]
        [Tooltip("整体缩放。默认形象是**身高基准**，待机 441px / PPU 320 → 1.0（1.3781 世界单位）。")]
        [SerializeField, Min(0.01f)] private float visualScale =
            CharacterVisualFit.ScaleFor(CharacterVisualFit.DefaultStandPixels, PixelsPerUnit);

        [Tooltip("启用后在 Awake 重算 visualScale。默认形象是基准，关掉等于改整个游戏的身高口径。")]
        [SerializeField] private bool autoFitHeight = true;

        [Header("命中帧（与 .anim 一致）")]
        [SerializeField, Min(0)] private int attackImpactFrameIndex = 3;

        [Header("AnimationClip 绑定（Inspector 拖入，仅校验）")]
        [SerializeField] private AnimationClip idleClip;
        [SerializeField] private AnimationClip runClip;
        [SerializeField] private AnimationClip attackClip;
        [SerializeField] private AnimationClip jumpClip;
        [SerializeField] private AnimationClip dodgeClip;

        private Sprite[] idle;
        private Sprite[] run;
        private Sprite[] jump;
        private Sprite[] dodge;

        private Coroutine actionRoutine;
        private Action pendingImpact;
        private bool impactFired;
        private bool moving;
        private bool ready;
        private float runTimer;
        /// <summary>父级角色实例；玩家跑速带手感倍率时，跑动循环按同倍率加快，避免滑步。</summary>
        private CharacterInstance owner;
        private int runIndex;
        private string activeAction = string.Empty;
        private CombatBody body;

        /// <summary>跳跃分镜的实际帧率：按「帧数 / 滞空」换算，改帧数或滞空时长都不必手调。</summary>
        private float JumpFps
        {
            get
            {
                int count = jump != null ? jump.Length : 0;
                return count > 0 ? count / Mathf.Max(0.05f, jumpAirtimeSeconds) : 12f;
            }
        }

        /// <summary>当前实际渲染器，供外部取 flipX / sortingOrder。</summary>
        public SpriteRenderer Renderer => targetRenderer;

        public bool IsActing => actionRoutine != null;
        public string ActiveAction => activeAction;
        public bool IsMoving => moving;
        public bool IsJumping => actionRoutine != null && activeAction == "jump";
        public bool IsDodging => actionRoutine != null && activeAction == "dodge";

        public bool ClipsBound => idleClip != null && runClip != null && attackClip != null
                                  && jumpClip != null && dodgeClip != null;

        public string DescribeClipBindings()
        {
            return "Idle=" + ClipName(idleClip) + " / Run=" + ClipName(runClip)
                   + " / Attack=" + ClipName(attackClip) + " / Jump=" + ClipName(jumpClip)
                   + " / Dodge=" + ClipName(dodgeClip);
        }

        [ContextMenu("校验 AnimationClip 绑定")]
        private void LogClipBindings()
        {
            Debug.Log("[默认形象] " + DescribeClipBindings(), this);
            ValidateClipBindings(true);
        }

        private static string ClipName(AnimationClip clip) => clip != null ? clip.name : "未绑定";

        private void Awake()
        {
            if (autoFitHeight)
            {
                visualScale = CharacterVisualFit.ScaleFor(
                    CharacterVisualFit.DefaultStandPixels, PixelsPerUnit);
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

            if (!moving || run == null || run.Length == 0)
            {
                ApplyIdle();
                return;
            }

            runTimer += Time.deltaTime;
            // 玩家跑得更快时，脚步循环跟着加快（CombatTuning.RunAnimationScale），
            // 但 9 帧素材步幅大，2.2 倍速下会过密，故玩家再乘一次本形象专属的节拍系数。
            float animationScale = CombatTuning.RunAnimationScale(owner);
            if (owner != null && owner.IsPlayer)
            {
                animationScale *= CombatTuning.PlayerDefaultRunAnimationTrim;
            }

            float frameTime = 1f / Mathf.Max(1f, runFps * animationScale);
            while (runTimer >= frameTime)
            {
                runTimer -= frameTime;
                runIndex = (runIndex + 1) % run.Length;
            }

            ApplyFrame(run[runIndex]);
        }

        /// <summary>由 PlayerMotor 调用：true 在移动（跑动循环），false 回到待机。</summary>
        public void SetMoving(bool value)
        {
            if (moving == value)
            {
                return;
            }

            moving = value;
            runTimer = 0f;
            runIndex = 0;

            if (actionRoutine == null)
            {
                ResumeLocomotion();
            }
        }

        /// <summary>兜底攻击：匕首突刺（借 Dodge 分镜）。impact 在命中帧（第 3 帧 = 0.167s）触发一次。</summary>
        public bool PlayAttack(Action impact)
        {
            int impactFrame = dodge != null && dodge.Length > 0
                ? Mathf.Min(attackImpactFrameIndex, dodge.Length - 1)
                : 0;
            return Play(dodge, impact, impactFrame, attackFps, "attack");
        }

        /// <summary>空格起跳：按滞空时长铺满 7 帧（0.45s ≈ 15.6fps），落地时立刻收图。</summary>
        public bool PlayJump()
        {
            if (actionRoutine != null && activeAction == "jump")
            {
                return true;
            }

            return Play(jump, null, int.MaxValue, JumpFps, "jump");
        }

        /// <summary>闪避：7 帧 18fps ≈ 0.389s。</summary>
        public bool PlayDodge()
        {
            return Play(dodge, null, int.MaxValue, dodgeFps, "dodge");
        }

        /// <summary>取消当前单次动作，且不补发未结算的命中回调。</summary>
        public void CancelAction()
        {
            if (actionRoutine == null)
            {
                return;
            }

            StopCoroutine(actionRoutine);
            actionRoutine = null;
            activeAction = string.Empty;
            pendingImpact = null;
            impactFired = true;
            ResumeLocomotion();
        }

        /// <summary>换形前补发尚未结算的命中，避免切换形象时丢掉这次伤害。</summary>
        public void FlushPendingImpact()
        {
            FireImpact();
        }

        /// <summary>外部重建 Visual 后重新绑定渲染器并套用当前状态帧。</summary>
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

            if (actionRoutine == null)
            {
                ResumeLocomotion();
            }
        }

        private bool Play(Sprite[] frames, Action impact, int impactFrame, float fps, string kind)
        {
            if (!ready || targetRenderer == null || frames == null || frames.Length == 0)
            {
                return false;
            }

            Interrupt();

            pendingImpact = impact;
            impactFired = false;
            activeAction = kind;
            actionRoutine = StartCoroutine(Sequence(frames, impactFrame, fps, kind));
            return true;
        }

        private void Interrupt()
        {
            if (actionRoutine == null)
            {
                return;
            }

            FireImpact();
            StopCoroutine(actionRoutine);
            actionRoutine = null;
            activeAction = string.Empty;
        }

        private IEnumerator Sequence(Sprite[] frames, int impactFrame, float fps, string kind)
        {
            float frameTime = 1f / Mathf.Max(1f, fps);

            for (int i = 0; i < frames.Length; i++)
            {
                ApplyFrame(frames[i]);
                if (i >= impactFrame)
                {
                    FireImpact();
                }

                yield return new WaitForSeconds(frameTime);

                // 跳跃分镜以「真正落地」为准收图：动作加速（ActionSpeed）会压短滞空，
                // 只按帧数播会拖到落地之后，表现为落地还在蹲、跑动晚一拍才接上。
                if (kind == "jump" && i > 0 && BodyLanded())
                {
                    break;
                }
            }

            FireImpact();
            actionRoutine = null;
            activeAction = string.Empty;
            ResumeLocomotion();
        }

        /// <summary>脚底是否已回到地面（跳跃分镜的收图条件）。</summary>
        private bool BodyLanded()
        {
            if (body == null)
            {
                body = GetComponentInParent<CombatBody>();
            }

            return body != null && !body.IsAirborne;
        }

        private void FireImpact()
        {
            if (impactFired)
            {
                return;
            }

            impactFired = true;
            Action callback = pendingImpact;
            pendingImpact = null;
            callback?.Invoke();
        }

        private void ResumeLocomotion()
        {
            runTimer = 0f;
            runIndex = 0;

            if (moving && run != null && run.Length > 0)
            {
                ApplyFrame(run[0]);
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
                ApplyFrame(idle[0]);
            }
        }

        private void ApplyFrame(Sprite sprite)
        {
            if (targetRenderer == null || sprite == null)
            {
                return;
            }

            if (targetRenderer.sprite != sprite)
            {
                targetRenderer.sprite = sprite;
            }

            float scale = Mathf.Max(0.01f, visualScale);
            float feetWorld = feetOffsetPixels / PixelsPerUnit * scale;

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
                Debug.LogWarning("[默认形象] 没有找到 SpriteRenderer，序列帧无处渲染。", this);
                return;
            }

            ApplyIdle();
            ValidateClipBindings(false);
        }

        private void ValidateClipBindings(bool verbose)
        {
            CheckClip("Idle", idleClip, idle, verbose, 1f);
            CheckClip("Run", runClip, run, verbose, runFps);
            CheckClip("Attack(Dodge)", attackClip, dodge, verbose, attackFps);
            CheckClip("Jump", jumpClip, jump, verbose, JumpFps);
            CheckClip("Dodge", dodgeClip, dodge, verbose, dodgeFps);

            if (verbose && !ClipsBound)
            {
                Debug.LogWarning("[默认形象] 5 个 AnimationClip 尚未全部绑定：" + DescribeClipBindings()
                                 + "。请在 Inspector 把 Assets/Animations/DefaultCharacter/*.anim 拖入对应字段。", this);
            }
        }

        private void CheckClip(string label, AnimationClip clip, Sprite[] frames, bool verbose, float fps)
        {
            if (clip == null)
            {
                return;
            }

            int expected = frames != null ? frames.Length : 0;
            int actual = Mathf.Max(1, Mathf.RoundToInt(clip.length * Mathf.Max(1f, clip.frameRate)));
            if (expected > 0 && actual != expected)
            {
                Debug.LogWarning("[默认形象] " + label + " 剪辑帧数 " + actual
                                 + " 与 Resources 帧数 " + expected + " 不一致。", this);
            }
            else if (verbose)
            {
                Debug.Log("[默认形象] " + label + " 剪辑 " + actual + " 帧 @ "
                          + Mathf.Max(1f, clip.frameRate) + "fps；运行时节拍 " + fps + "fps。", this);
            }
        }

        private void LoadFrames()
        {
            idle = Load("Idle", 1);
            run = Load("Run", RunFrameCount);
            jump = Load("Jump", 7);
            dodge = Load("Dodge", 7);

            if (idle.Length == 0)
            {
                Debug.LogWarning("[默认形象] 没有找到 Idle/Default_Idle_00，角色将保持不可见。", this);
            }
        }

        /// <summary>素材按动作分文件夹存放，这里按显式路径加载（不依赖 LoadAll 的递归顺序）。</summary>
        private static Sprite[] Load(string group, int count)
        {
            var list = new List<Sprite>(count);
            for (int i = 0; i < count; i++)
            {
                string path = ResourceFolder + "/" + group + "/Default_" + group + "_" + i.ToString("00");
                Sprite sprite = Resources.Load<Sprite>(path);
                if (sprite == null)
                {
                    Debug.LogWarning("[默认形象] 缺少帧素材：" + path);
                    continue;
                }

                list.Add(sprite);
            }

            return list.ToArray();
        }
    }
}
