using System;
using System.Collections;
using System.Collections.Generic;
using Ring.Flow;
using UnityEngine;

namespace Ring.Characters
{
    /// <summary>钟表师动作切帧与专属时钟特效。所有帧按资源名显式加载，避免误读其它角色素材。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/钟表师序列帧 ClockmakerSpriteAnimation")]
    public sealed class ClockmakerSpriteAnimation : MonoBehaviour
    {
        private const string FramesPath = "Clockmaker";
        private const string FxPath = "ClockmakerFX";
        private const float Ppu = 640f;
        private static readonly Dictionary<string, Sprite> FxSprites = new Dictionary<string, Sprite>();

        // 正在播放的特效根节点。协程被打断时（角色销毁）靠这里兜底回收。
        private readonly List<Transform> activeFx = new List<Transform>();

        [SerializeField] private SpriteRenderer targetRenderer;

        [Tooltip("整体缩放。由 CharacterVisualFit 按统一身高反算：钟表师待机 941px / PPU 640 → 0.9373。")]
        [SerializeField, Min(0.01f)] private float visualScale =
            CharacterVisualFit.ScaleFor(CharacterVisualFit.ClockmakerStandPixels, Ppu);

        [Tooltip("启用后在 Awake 重算 visualScale，保证与其他形象站姿同高。要手调缩放就关掉。")]
        [SerializeField] private bool autoFitHeight = true;

        [SerializeField] private float feetOffsetPixels = 512f;
        [SerializeField, Min(1f)] private float idleFps = 5f;
        [SerializeField, Min(1f)] private float runFps = 12f;
        [SerializeField, Min(1f)] private float attackFps = 10f;
        [SerializeField, Min(1f)] private float idFps = 20f;
        [SerializeField, Min(1f)] private float superegoFps = 17.5f;
        [SerializeField, Min(1f)] private float dodgeFps = 32f;

        private Sprite[][] idleFrames;
        private Sprite[][] runFrames;
        private Sprite[] attackFrames;
        private Sprite[] attack2Frames;
        private Sprite[] attack3Frames;
        private Sprite[] idFrames;
        private Sprite[] egoFrames;
        private Sprite[] superegoFrames;
        private Sprite[] jumpFrames;
        private Sprite[] dodgeFrames;
        private Coroutine actionRoutine;
        private Action pendingImpact;
        private bool impactFired;
        private bool moving;
        private int runIndex;
        private float runTimer;
        /// <summary>父级角色实例；玩家跑速带手感倍率时，跑动循环按同倍率加快，避免滑步。</summary>
        private CharacterInstance owner;
        private int attackCombo = -1;
        private string activeAction = string.Empty;

        public bool IsActing => actionRoutine != null;
        public bool IsJumping => activeAction == "jump";
        public bool IsDodging => activeAction == "dodge";

        private void Awake()
        {
            if (autoFitHeight)
            {
                visualScale = CharacterVisualFit.ScaleFor(
                    CharacterVisualFit.ClockmakerStandPixels, Ppu);
            }

            owner = GetComponentInParent<CharacterInstance>();
            if (targetRenderer == null) targetRenderer = GetComponent<SpriteRenderer>();
            if (targetRenderer == null) targetRenderer = GetComponentInChildren<SpriteRenderer>();
            idleFrames = new[] { Load("Idle", 8) };
            runFrames = new[] { Load("Run", 4) };
            attackFrames = Load("Attack", 8);
            attack2Frames = Load("Attack2", 6);
            attack3Frames = Load("Attack3", 8);
            idFrames = Load("Id", 8);
            // 回溯（自我）没有独立条带，沿用二段平A 的抬手动作 + 表盘特效。
            egoFrames = attack2Frames;
            superegoFrames = Load("Superego", 7);
            jumpFrames = Load("Jump", 10);
            dodgeFrames = Load("Dodge", 8);
            ApplyIdle();
        }

        private void Update()
        {
            if (targetRenderer == null || actionRoutine != null) return;
            Sprite[] frames = moving ? runFrames[0] : idleFrames[0];
            if (frames == null || frames.Length == 0) return;
            if (moving)
            {
                runTimer += Time.deltaTime;
                float frameTime = 1f / Mathf.Max(1f, runFps * CombatTuning.RunAnimationScale(owner));
                while (runTimer >= frameTime) { runTimer -= frameTime; runIndex = (runIndex + 1) % frames.Length; }
            }
            else runIndex = 0;
            ApplyFrame(frames[runIndex]);
        }

        public void SetMoving(bool value)
        {
            moving = value;
            runIndex = 0;
            runTimer = 0f;
            if (actionRoutine == null) ApplyIdle();
        }

        /// <summary>
        /// 三段平A依次播放：一段 8 帧、二段 6 帧、三段 8 帧，命中帧都落在 0.2s（技能表前摇）。
        /// 帧数组在 Awake 预加载，不从每次攻击里重新 Resources.Load。
        /// </summary>
        public bool PlayAttack(Action impact)
        {
            attackCombo = (attackCombo + 1) % 3;
            Sprite[] frames = attackCombo == 2 ? attack3Frames : attackCombo == 1 ? attack2Frames : attackFrames;
            return Play(frames, 2, attackFps, "attack", impact);
        }

        public bool PlayId(Action impact) => Play(idFrames, 8, idFps, "id", impact);

        public bool PlayEgo()
        {
            ShowEgoClock(1.15f);
            return Play(egoFrames, 0, 12f, "ego", null);
        }

        /// <summary>「逆时」抵消致死一击时复用回溯表盘特效。</summary>
        public void PlayLethalRewindFx() => ShowEgoClock(0.85f);

        /// <summary>
        /// 本我「催龄」的区域特效：在角色前方的矩形判定区上铺一层「加速流失」的钟面。
        ///
        /// 之前这个技能只有角色播一遍 Id 序列帧（8 帧 @20fps），画面上完全看不出
        /// 「前方 2×4 格被人加速老化」—— 既不是 Self 也不是弹道，走不到任何光圈分支。
        /// 现在用现有的 <c>Field_L*</c> 素材拼一块横向矩形领域：边缘断续、刻度环外扩、
        /// 秒跳闪两次，颜色偏向「岁月侵蚀」的暗金。
        ///
        /// 特效根物体挂在角色根节点下（与慢摆领域同一约定），随角色销毁一起消失，
        /// 不会变成跨局孤儿。
        /// </summary>
        /// <param name="offsetX">矩形中心相对角色脚底的横向偏移（世界单位，已含朝向符号）。</param>
        /// <param name="centerY">矩形中心的离地高度（世界单位）。</param>
        /// <param name="lengthWorld">沿朝向的长度（世界单位）。</param>
        /// <param name="widthWorld">垂直朝向的宽度（世界单位）。</param>
        /// <param name="duration">特效持续时间（秒）。</param>
        public void PlayAgingField(float offsetX, float centerY, float lengthWorld, float widthWorld,
            float duration)
        {
            StartCoroutine(AgingFieldRoutine(offsetX, centerY, lengthWorld, widthWorld,
                Mathf.Max(0.3f, duration)));
        }

        private IEnumerator AgingFieldRoutine(float offsetX, float centerY, float lengthWorld,
            float widthWorld, float duration)
        {
            GameObject field = new GameObject("钟表师_催龄");
            Transform owner = transform.parent != null ? transform.parent : transform;
            field.transform.SetParent(owner, false);
            field.transform.localPosition = new Vector3(offsetX, centerY, 0f);
            field.transform.localRotation = Quaternion.identity;
            activeFx.Add(field.transform);

            // 只取「边缘 / 刻度 / 闪」这几层：它们是环形线稿，压扁后正好贴矩形轮廓；
            // 底_漫过 与 尘_悬停 是圆形色块，压扁成条会露出明显的椭圆边，不用。
            string[] names = { "Field_L4_边_断续", "Field_L1_环_刻度", "Field_L2c_余波弧", "Field_L5_闪_展开环" };
            // 岁月侵蚀：偏暗金 / 铜锈色，和慢摆领域的冷白区分开。
            Color tint = new Color(1f, 0.86f, 0.52f, 1f);

            var renderers = new List<SpriteRenderer>(names.Length);
            var baseScale = new List<Vector3>(names.Length);
            float xScale = Mathf.Max(0.05f, lengthWorld);
            float yScale = Mathf.Max(0.05f, widthWorld);

            for (int i = 0; i < names.Length; i++)
            {
                Sprite sprite = LoadFx(names[i]);
                if (sprite == null) continue;
                var child = new GameObject(names[i]);
                child.transform.SetParent(field.transform, false);
                // 环形素材按「直径 = 1」绘制，横纵分别缩放即得到目标矩形的长与宽。
                float native = Mathf.Max(0.01f, sprite.bounds.size.x);
                Vector3 s = new Vector3(xScale / native, yScale / native, 1f);
                child.transform.localScale = s;
                var sr = child.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                // 地面层特效：压在角色（玩家 10 / AI 5）之下，同时盖住地面贴图。
                sr.sortingOrder = 2 + i;
                Color c = tint;
                c.a = 0f;
                sr.color = c;
                renderers.Add(sr);
                baseScale.Add(s);
            }

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = elapsed / duration;

                // 0.00–0.10 淡入，0.75 之后淡出，最后 0.25 秒收到零。
                float alpha = elapsed < 0.10f ? elapsed / 0.10f
                    : t > 0.75f ? Mathf.Clamp01((1f - t) / 0.25f) : 1f;

                for (int i = 0; i < renderers.Count; i++)
                {
                    SpriteRenderer sr = renderers[i];
                    if (sr == null) continue;

                    float layerAlpha = alpha;
                    Vector3 s = baseScale[i];

                    // 展开环（最后一层）：开场 0.45s 由内向外推一次并淡出，之后不再出现。
                    if (i == renderers.Count - 1)
                    {
                        float k = Mathf.Clamp01(elapsed / 0.45f);
                        layerAlpha = alpha * (1f - k) * 0.9f;
                        float grow = Mathf.Lerp(0.6f, 1.12f, k);
                        sr.transform.localScale = new Vector3(s.x * grow, s.y * grow, 1f);
                    }
                    else if (i == 1)
                    {
                        // 刻度环缓慢自转，暗示「时间在走」。
                        sr.transform.Rotate(0f, 0f, -26f * Time.deltaTime);
                    }

                    Color c = tint;
                    c.a = layerAlpha * (i == 0 ? 0.85f : 0.7f);
                    sr.color = c;
                }

                yield return null;
            }

            activeFx.Remove(field.transform);
            Destroy(field);
        }

        /// <summary>超我「慢摆」：7 帧 @17.5fps ≈ 0.4s，与技能表前摇一致，结算落在播完时。</summary>
        public bool PlaySuperego(Action impact)
        {
            return Play(superegoFrames, superegoFrames != null ? superegoFrames.Length : 0,
                superegoFps, "superego", impact);
        }

        public bool PlayJump() => Play(jumpFrames, int.MaxValue, 20f, "jump", null);
        public bool PlayDodge() => Play(dodgeFrames, int.MaxValue, dodgeFps, "dodge", null);

        /// <summary>
        /// 慢摆领域。特效根物体**挂在角色根节点下**，靠它自身的寿命淡出收尾；
        /// 角色被销毁（重开局 / 退场）时特效随父节点一起消失，不会变成孤儿留到下一局。
        /// </summary>
        public void PlayTimeField(float radiusWorldUnits, float duration)
        {
            StartCoroutine(TimeFieldRoutine(radiusWorldUnits, duration));
        }

        private void OnDestroy()
        {
            // 协程会随组件销毁而中断，协程末尾的 Destroy 不会执行；这里兜底清掉仍在场的特效。
            StopAllCoroutines();
            for (int i = 0; i < activeFx.Count; i++)
            {
                if (activeFx[i] != null) Destroy(activeFx[i].gameObject);
            }
            activeFx.Clear();
        }

        public void CancelAction()
        {
            if (actionRoutine == null) return;
            StopCoroutine(actionRoutine);
            actionRoutine = null;
            pendingImpact = null;
            impactFired = true;
            activeAction = string.Empty;
            ApplyIdle();
        }

        public void FlushPendingImpact() => FireImpact();

        public void RefreshVisual()
        {
            if (targetRenderer == null) targetRenderer = GetComponentInChildren<SpriteRenderer>();
            if (actionRoutine == null) ApplyIdle();
        }

        private bool Play(Sprite[] frames, int impactFrame, float fps, string action, Action impact)
        {
            if (targetRenderer == null || frames == null || frames.Length == 0) return false;
            CancelAction();
            pendingImpact = impact;
            impactFired = false;
            activeAction = action;
            actionRoutine = StartCoroutine(PlayRoutine(frames, impactFrame, fps));
            return true;
        }

        private IEnumerator PlayRoutine(Sprite[] frames, int impactFrame, float fps)
        {
            float step = 1f / Mathf.Max(1f, fps);
            for (int i = 0; i < frames.Length; i++)
            {
                ApplyFrame(frames[i]);
                if (i >= impactFrame) FireImpact();
                yield return new WaitForSeconds(step);
            }
            FireImpact();
            actionRoutine = null;
            activeAction = string.Empty;
            ApplyIdle();
        }

        private IEnumerator TimeFieldRoutine(float radius, float duration)
        {
            GameObject field = new GameObject("钟表师_慢摆领域");
            // 挂到角色根节点下：位置以角色脚底为原点，且角色被销毁时领域随之销毁。
            // （父节点位移不会影响子节点的世界朝向，横版 2D 下无副作用。）
            Transform owner = transform.parent != null ? transform.parent : transform;
            field.transform.SetParent(owner, false);
            field.transform.localPosition = Vector3.zero;
            field.transform.localRotation = Quaternion.identity;
            activeFx.Add(field.transform);
            string[] names =
            {
                "Field_L0_底_漫过", "Field_L1_环_刻度", "Field_L2_扫_彗尾", "Field_L2b_秒跳",
                "Field_L2c_余波弧", "Field_L3_尘_悬停", "Field_L4_边_断续", "Field_L5_闪_展开环",
            };
            const int expandIndex = 7;
            var renderers = new List<SpriteRenderer>(names.Length);
            var baseScale = new List<float>(names.Length);
            float diameter = Mathf.Max(0.1f, radius * 2f);
            for (int i = 0; i < names.Length; i++)
            {
                Sprite sprite = LoadFx(names[i]);
                if (sprite == null) continue;
                var child = new GameObject(names[i]);
                child.transform.SetParent(field.transform, false);
                float s = diameter / Mathf.Max(0.01f, sprite.bounds.size.x);
                child.transform.localScale = Vector3.one * s;
                var sr = child.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                // 玩家 10 / AI 5，领域属于地面特效：压到 1..4，任何角色都不会被它盖住。
                sr.sortingOrder = 1 + i / 2;
                sr.color = new Color(1f, 1f, 1f, 0f);
                renderers.Add(sr);
                baseScale.Add(s);
            }

            float elapsed = 0f;
            while (elapsed < duration + 0.4f)
            {
                elapsed += Time.deltaTime;
                float alpha = elapsed < 0.14f ? elapsed / 0.14f
                    : elapsed > duration ? Mathf.Clamp01((duration + 0.4f - elapsed) / 0.4f) : 1f;
                for (int i = 0; i < renderers.Count; i++)
                {
                    var sr = renderers[i];
                    if (sr == null) continue;
                    float layerAlpha = alpha * (i == 0 ? 0.42f : 0.78f);
                    // 展开环：开场 0.5s 由内向外推一次并淡出，之后不再出现。
                    if (i == expandIndex)
                    {
                        float t = Mathf.Clamp01(elapsed / 0.5f);
                        layerAlpha = (1f - t) * 0.85f;
                        float grow = Mathf.Lerp(0.55f, 1.18f, t);
                        float s = baseScale[i];
                        sr.transform.localScale = new Vector3(s * grow, s * grow, 1f);
                    }
                    Color color = sr.color;
                    color.a = layerAlpha;
                    sr.color = color;
                    if (i == 2 || i == 5) sr.transform.Rotate(0f, 0f, (i == 2 ? -90f : 8f) * Time.deltaTime);
                }
                yield return null;
            }
            activeFx.Remove(field.transform);
            Destroy(field);
        }

        private void ShowEgoClock(float duration)
        {
            StartCoroutine(EgoClockRoutine(duration));
        }

        private IEnumerator EgoClockRoutine(float duration)
        {
            GameObject clock = new GameObject("钟表师_回溯表盘");
            // 同领域：挂到角色根节点下，位置以脚底为基准（原实现 +0.65 是相对脚底的抬升）。
            Transform owner = transform.parent != null ? transform.parent : transform;
            clock.transform.SetParent(owner, false);
            clock.transform.localPosition = new Vector3(0f, 0.65f, 0f);
            clock.transform.localRotation = Quaternion.identity;
            activeFx.Add(clock.transform);
            string[] names = { "Ego_表盘", "Ego_时针", "Ego_分针", "Ego_秒针", "Ego_转轴" };
            var hands = new List<Transform>();
            for (int i = 0; i < names.Length; i++)
            {
                Sprite sprite = LoadFx(names[i]);
                if (sprite == null) continue;
                var child = new GameObject(names[i]);
                child.transform.SetParent(clock.transform, false);
                child.transform.localScale = Vector3.one * (1.35f / Mathf.Max(0.01f, sprite.bounds.size.x));
                var sr = child.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.sortingOrder = 30 + i;
                sr.color = new Color(1f, 1f, 1f, 0.9f);
                if (i > 0 && i < 4) hands.Add(child.transform);
            }
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                for (int i = 0; i < hands.Count; i++) hands[i].Rotate(0f, 0f, (i == 2 ? 720f : -90f) * Time.deltaTime);
                yield return null;
            }
            activeFx.Remove(clock.transform);
            Destroy(clock);
        }

        private void FireImpact()
        {
            if (impactFired) return;
            impactFired = true;
            Action callback = pendingImpact;
            pendingImpact = null;
            callback?.Invoke();
        }

        private void ApplyIdle()
        {
            if (targetRenderer == null) return;
            Sprite[] frames = moving && runFrames != null ? runFrames[0] : idleFrames != null ? idleFrames[0] : null;
            if (frames != null && frames.Length > 0) ApplyFrame(frames[0]);
        }

        private void ApplyFrame(Sprite frame)
        {
            if (targetRenderer == null || frame == null) return;
            targetRenderer.sprite = frame;
            float scale = Mathf.Max(0.01f, visualScale);
            transform.localScale = new Vector3(scale, scale, 1f);
            transform.localPosition = new Vector3(0f, feetOffsetPixels / Ppu * scale, 0f);
        }

        private static Sprite[] Load(string group, int count)
        {
            var result = new List<Sprite>(count);
            for (int i = 0; i < count; i++)
            {
                string path = FramesPath + "/Clockmaker_" + group + "_" + i.ToString("00");
                Sprite sprite = Resources.Load<Sprite>(path);
                if (sprite != null) result.Add(sprite);
                else Debug.LogWarning("[钟表师动画] 缺少帧 " + path);
            }
            return result.ToArray();
        }

        private static Sprite LoadFx(string name)
        {
            // 只缓存成功结果：加载失败时留空，下次再试，避免一次瞬时失败把特效永久判死。
            if (FxSprites.TryGetValue(name, out Sprite sprite) && sprite != null)
            {
                return sprite;
            }

            sprite = Resources.Load<Sprite>(FxPath + "/" + name);
            if (sprite != null)
            {
                FxSprites[name] = sprite;
            }
            else
            {
                Debug.LogWarning("[钟表师特效] 缺少 " + FxPath + "/" + name + "（需导入为 Sprite）。");
            }
            return sprite;
        }
    }
}
