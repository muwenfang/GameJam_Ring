using System;
using System.Collections;
using System.Collections.Generic;
using Ring.Flow;
using UnityEngine;

namespace Ring.Characters
{
    /// <summary>
    /// 蒸汽机械师序列帧表现：Idle / Run / Attack（蒸汽铳）/ Id（高压喷射）/ Ego（紧急排气）
    /// / Superego（高性能模式）/ Jump / Dodge。
    ///
    /// 素材来自 Assets/Resources/SteamMechanic（由 .tools/steam_mech/build_frames.py 生成）：
    /// 原始图是 1032×1024 的「白底双人条」，脚本做了「挑出完整那一份 → 白底洪水填充转 alpha
    /// → 剔掉隔壁那份的浮空蒸汽 → 裁到单人 → 统一 460×512 画布、脚底 y=500、脚底中心 x=180」，
    /// PPU = 310，人物高度约 1.45 世界单位（剑士 1.43 / 斯巴达 1.33，同一量级）。
    ///
    /// 素材没有跑动帧，<see cref="SetMoving"/> 时用 Dodge 那 4 张踏步帧当步频（见 Docs/25）。
    /// 帧序与 Assets/Animations/SteamMechanic 下的 8 个 .anim 一一对应：
    /// Idle 4f@5 / Run 4f@10 / Attack 4f@10（开火帧 2 = 0.20s）
    /// / Id 4f@10（喷射帧 3 = 0.30s）/ Ego 4f@8 / Superego 4f@8 / Jump 4f@8 / Dodge 4f@16。
    ///
    /// 伤害与弹道由 AbilityCaster 在「开火帧」回调里结算；动作被打断时兜底补发一次，
    /// 保证连点平A 不会因为协程被 StopCoroutine 而凭空丢伤害。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/蒸汽机械师序列帧 SteamMechanicSpriteAnimation")]
    public sealed class SteamMechanicSpriteAnimation : MonoBehaviour
    {
        private const string ResourceFolder = "SteamMechanic";
        private const string Prefix = "SteamMechanic_";

        /// <summary>帧素材导入 PPU（见 .tools/steam_mech/gen_assets.py）。</summary>
        private const float PixelsPerUnit = 310f;

        private const int IdleCount = 4;
        private const int RunCount = 6;
        private const int AttackCount = 4;
        private const int IdCount = 4;
        private const int EgoCount = 4;
        private const int SuperegoCount = 4;
        private const int JumpCount = 4;
        private const int DodgeCount = 4;

        [Header("渲染目标")]
        [Tooltip("留空时自动取本物体（或子物体）上的 SpriteRenderer。")]
        [SerializeField] private SpriteRenderer targetRenderer;

        [Header("帧率（与 .anim 剪辑一致）")]
        [SerializeField, Min(1f)] private float idleFps = 5f;
        [Tooltip("跑动循环 6 帧 12fps = 0.5s，与默认形象 Run 同节奏。")]
        [SerializeField, Min(1f)] private float runFps = 12f;
        [Tooltip("蒸汽铳 4 帧 10fps = 0.4s；开火帧 2 = 0.20s，与技能表前摇一致。")]
        [SerializeField, Min(1f)] private float attackFps = 10f;
        [Tooltip("高压喷射 4 帧 10fps；喷射帧 3 = 0.30s，与技能表前摇一致。")]
        [SerializeField, Min(1f)] private float idFps = 10f;
        [SerializeField, Min(1f)] private float egoFps = 8f;
        [SerializeField, Min(1f)] private float superegoFps = 8f;
        [SerializeField, Min(1f)] private float jumpFps = 8f;
        [SerializeField, Min(1f)] private float dodgeFps = 16f;

        [Header("脚底对齐（像素）")]
        [Tooltip("全部帧共用 460×512 画布，脚底在 y=500，画布中心 y=256，故偏移恒为 244。")]
        [SerializeField] private float feetOffsetPixels = 244f;

        [Header("显示尺寸")]
        [Tooltip("整体缩放。由 CharacterVisualFit 按统一身高反算：蒸汽师待机 459px / PPU 310 → 0.9308。")]
        [SerializeField, Min(0.01f)] private float visualScale =
            CharacterVisualFit.ScaleFor(CharacterVisualFit.SteamStandPixels, PixelsPerUnit);

        [Tooltip("启用后在 Awake 重算 visualScale，保证与其他形象站姿同高。要手调缩放就关掉。")]
        [SerializeField] private bool autoFitHeight = true;

        [Header("命中帧（与 .anim 一致）")]
        [Tooltip("蒸汽铳开火帧；2 / 10fps = 0.20s。")]
        [SerializeField, Min(0)] private int attackImpactFrameIndex = 2;
        [Tooltip("高压喷射帧；3 / 10fps = 0.30s。")]
        [SerializeField, Min(0)] private int idImpactFrameIndex = 3;
        [Tooltip("紧急排气帧；1 / 8fps = 0.125s。")]
        [SerializeField, Min(0)] private int egoImpactFrameIndex = 1;
        [Tooltip("高性能模式帧；1 / 8fps = 0.125s。")]
        [SerializeField, Min(0)] private int superegoImpactFrameIndex = 1;

        [Header("AnimationClip 绑定（Inspector 拖入，仅校验）")]
        [SerializeField] private AnimationClip idleClip;
        [SerializeField] private AnimationClip runClip;
        [SerializeField] private AnimationClip attackClip;
        [SerializeField] private AnimationClip idClip;
        [SerializeField] private AnimationClip egoClip;
        [SerializeField] private AnimationClip superegoClip;
        [SerializeField] private AnimationClip jumpClip;
        [SerializeField] private AnimationClip dodgeClip;

        private Sprite[] idle;
        private Sprite[] run;
        private Sprite[] attack;
        private Sprite[] idSkill;
        private Sprite[] ego;
        private Sprite[] superego;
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

        /// <summary>当前实际渲染器，供外部取 flipX / sortingOrder。</summary>
        public SpriteRenderer Renderer => targetRenderer;

        public bool IsActing => actionRoutine != null;
        public string ActiveAction => activeAction;
        public bool IsMoving => moving;
        public bool IsJumping => actionRoutine != null && activeAction == "jump";
        public bool IsDodging => actionRoutine != null && activeAction == "dodge";

        /// <summary>8 个 AnimationClip 是否都已在 Inspector 绑定（仅状态查询，不影响运行时切帧）。</summary>
        public bool ClipsBound => idleClip != null && runClip != null && attackClip != null
                                  && idClip != null && egoClip != null && superegoClip != null
                                  && jumpClip != null && dodgeClip != null;

        public string DescribeClipBindings()
        {
            return "Idle=" + ClipName(idleClip) + " / Run=" + ClipName(runClip)
                   + " / Attack=" + ClipName(attackClip) + " / Id=" + ClipName(idClip)
                   + " / Ego=" + ClipName(egoClip) + " / Superego=" + ClipName(superegoClip)
                   + " / Jump=" + ClipName(jumpClip) + " / Dodge=" + ClipName(dodgeClip);
        }

        [ContextMenu("校验 AnimationClip 绑定")]
        private void LogClipBindings()
        {
            Debug.Log("[蒸汽师动画] " + DescribeClipBindings(), this);
            ValidateClipBindings(true);
        }

        private static string ClipName(AnimationClip clip) => clip != null ? clip.name : "未绑定";

        private void Awake()
        {
            if (autoFitHeight)
            {
                visualScale = CharacterVisualFit.ScaleFor(
                    CharacterVisualFit.SteamStandPixels, PixelsPerUnit);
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
            float frameTime = 1f / Mathf.Max(1f, runFps * CombatTuning.RunAnimationScale(owner));
            while (runTimer >= frameTime)
            {
                runTimer -= frameTime;
                runIndex = (runIndex + 1) % run.Length;
            }

            ApplyFrame(run[runIndex]);
        }

        /// <summary>由 PlayerMotor 调用：true 在移动（踏步循环），false 回到待机。</summary>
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

        /// <summary>普攻：蒸汽铳。impact 在开火帧（第 2 帧 = 0.20s）触发一次。</summary>
        public bool PlayAttack(Action impact)
        {
            return Play(attack, impact, ClampImpact(attack, attackImpactFrameIndex), attackFps, "attack");
        }

        /// <summary>本我：高压喷射。impact 在喷射帧（第 3 帧 = 0.30s）触发一次。</summary>
        public bool PlayId(Action impact)
        {
            return Play(idSkill, impact, ClampImpact(idSkill, idImpactFrameIndex), idFps, "id");
        }

        /// <summary>自我：紧急排气。回血/减伤由 AbilityRuntime 结算，这里只做动作表现。</summary>
        public bool PlayEgo(Action impact = null)
        {
            return Play(ego, impact, ClampImpact(ego, egoImpactFrameIndex), egoFps, "ego");
        }

        /// <summary>超我：高性能模式。增伤/提速由规则层结算，这里只做动作表现。</summary>
        public bool PlaySuperego(Action impact = null)
        {
            return Play(superego, impact, ClampImpact(superego, superegoImpactFrameIndex),
                superegoFps, "superego");
        }

        /// <summary>空格起跳：4 帧 8fps = 0.5s。</summary>
        public bool PlayJump()
        {
            if (actionRoutine != null && activeAction == "jump")
            {
                // 幂等：显式绑定与兜底轮询可能同时调用，重复播放会让分镜卡在第一帧。
                return true;
            }

            return Play(jump, null, int.MaxValue, jumpFps, "jump");
        }

        /// <summary>闪避：4 帧 16fps = 0.25s，与 CombatBody 的闪避时长对齐。</summary>
        public bool PlayDodge()
        {
            return Play(dodge, null, int.MaxValue, dodgeFps, "dodge");
        }

        /// <summary>
        /// 取消当前单次动作，且**不补发**未结算的命中回调。用于「施法被受击打断」。
        /// </summary>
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

        private static int ClampImpact(Sprite[] frames, int index)
        {
            int count = frames != null ? frames.Length : 0;
            return count > 0 ? Mathf.Min(index, count - 1) : 0;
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
            actionRoutine = StartCoroutine(Sequence(frames, impactFrame, fps));
            return true;
        }

        /// <summary>打断当前单次动作：先补发未触发的回调，再停协程。</summary>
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

        private IEnumerator Sequence(Sprite[] frames, int impactFrame, float fps)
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
            }

            FireImpact();
            actionRoutine = null;
            activeAction = string.Empty;
            ResumeLocomotion();
        }

        /// <summary>触发本次动作的结算，只触发一次（命中帧 / 播完 / 被打断三处兜底）。</summary>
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

            // 脚底锚定：Sprite 中心上移「脚底到中心」的距离，脚底恒在 transform 原点。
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
                Debug.LogWarning("[蒸汽师动画] 没有找到 SpriteRenderer，序列帧无处渲染。", this);
                return;
            }

            ApplyIdle();
            ValidateClipBindings(false);
        }

        private void ValidateClipBindings(bool verbose)
        {
            CheckClip("Idle", idleClip, idle, verbose, idleFps);
            CheckClip("Run", runClip, run, verbose, runFps);
            CheckClip("Attack", attackClip, attack, verbose, attackFps);
            CheckClip("Id", idClip, idSkill, verbose, idFps);
            CheckClip("Ego", egoClip, ego, verbose, egoFps);
            CheckClip("Superego", superegoClip, superego, verbose, superegoFps);
            CheckClip("Jump", jumpClip, jump, verbose, jumpFps);
            CheckClip("Dodge", dodgeClip, dodge, verbose, dodgeFps);

            if (verbose && !ClipsBound)
            {
                Debug.LogWarning("[蒸汽师动画] 8 个 AnimationClip 尚未全部绑定：" + DescribeClipBindings()
                                 + "。请在 Inspector 把 Assets/Animations/SteamMechanic/*.anim 拖入对应字段。", this);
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
                Debug.LogWarning("[蒸汽师动画] " + label + " 剪辑帧数 " + actual
                                 + " 与 Resources 帧数 " + expected + " 不一致。", this);
            }
            else if (verbose)
            {
                Debug.Log("[蒸汽师动画] " + label + " 剪辑 " + actual + " 帧 @ "
                          + Mathf.Max(1f, clip.frameRate) + "fps；运行时节拍 " + fps + "fps。", this);
            }
        }

        private void LoadFrames()
        {
            idle = Load("Idle", IdleCount);
            // 12-03 起使用真正的跑动帧（原 Run 素材 PPU 100 / 画布 512² 未对齐，一直借 Dodge 踏步顶替）。
            run = Load("Run", RunCount);
            attack = Load("Attack", AttackCount);
            idSkill = Load("Id", IdCount);
            ego = Load("Ego", EgoCount);
            superego = Load("Superego", SuperegoCount);
            jump = Load("Jump", JumpCount);
            dodge = Load("Dodge", DodgeCount);

            if (idle.Length == 0)
            {
                Debug.LogWarning("[蒸汽师动画] 没有找到 " + Prefix + "Idle_* 帧，角色将保持不可见。", this);
            }
        }

        /// <summary>
        /// 按显式路径加载：Resources/SteamMechanic 下还有 Id/、Superego/ 两批同名前缀的旧图，
        /// 用 LoadAll 会把它们混进来（帧数翻倍），所以这里一张一张按名字取。
        /// </summary>
        private static Sprite[] Load(string group, int count)
        {
            var list = new List<Sprite>(count);
            for (int i = 0; i < count; i++)
            {
                string path = ResourceFolder + "/" + Prefix + group + "_" + i.ToString("00");
                Sprite sprite = Resources.Load<Sprite>(path);
                if (sprite == null)
                {
                    Debug.LogWarning("[蒸汽师动画] 缺少帧素材：" + path);
                    continue;
                }

                list.Add(sprite);
            }

            return list.ToArray();
        }
    }
}
