using System;
using System.Collections;
using System.Collections.Generic;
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

        [SerializeField] private SpriteRenderer targetRenderer;
        [SerializeField, Min(0.01f)] private float visualScale = 1f;
        [SerializeField] private float feetOffsetPixels = 512f;
        [SerializeField, Min(1f)] private float idleFps = 5f;
        [SerializeField, Min(1f)] private float runFps = 12f;
        [SerializeField, Min(1f)] private float attackFps = 10f;
        [SerializeField, Min(1f)] private float idFps = 20f;
        [SerializeField, Min(1f)] private float dodgeFps = 32f;

        private Sprite[][] idleFrames;
        private Sprite[][] runFrames;
        private Sprite[] idFrames;
        private Sprite[] jumpFrames;
        private Sprite[] dodgeFrames;
        private Coroutine actionRoutine;
        private Action pendingImpact;
        private bool impactFired;
        private bool moving;
        private int runIndex;
        private float runTimer;
        private int attackCombo = -1;
        private string activeAction = string.Empty;

        public bool IsActing => actionRoutine != null;
        public bool IsJumping => activeAction == "jump";
        public bool IsDodging => activeAction == "dodge";

        private void Awake()
        {
            if (targetRenderer == null) targetRenderer = GetComponent<SpriteRenderer>();
            if (targetRenderer == null) targetRenderer = GetComponentInChildren<SpriteRenderer>();
            idleFrames = new[] { Load("Idle", 8) };
            runFrames = new[] { Load("Run", 8) };
            idFrames = Load("Id", 8);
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
                float frameTime = 1f / Mathf.Max(1f, runFps);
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

        /// <summary>三段平A依次播放；前两段沿用平A一段帧，第三段使用专属重击条带。</summary>
        public bool PlayAttack(Action impact)
        {
            attackCombo = (attackCombo + 1) % 3;
            string group = attackCombo == 2 ? "Attack3" : attackCombo == 1 ? "Attack2" : "Attack";
            int count = attackCombo == 2 ? 8 : attackCombo == 1 ? 3 : 8;
            Sprite[] frames = Load(group, count);
            return Play(frames, 2, attackFps, "attack", impact);
        }

        public bool PlayId(Action impact) => Play(idFrames, 8, idFps, "id", impact);
        public bool PlayEgo()
        {
            ShowEgoClock(1.15f);
            return Play(Load("Attack2", 3), 0, 12f, "ego", null);
        }

        /// <summary>「逆时」抵消致死一击时复用回溯表盘特效。</summary>
        public void PlayLethalRewindFx() => ShowEgoClock(0.85f);

        public bool PlaySuperego(Action impact)
        {
            return Play(Load("Attack3", 8), 8, 20f, "superego", impact);
        }

        public bool PlayJump() => Play(jumpFrames, int.MaxValue, 20f, "jump", null);
        public bool PlayDodge() => Play(dodgeFrames, int.MaxValue, dodgeFps, "dodge", null);

        public void PlayTimeField(float radiusWorldUnits, float duration)
        {
            StartCoroutine(TimeFieldRoutine(radiusWorldUnits, duration));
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
            // Visual 节点会抬到脚底之上做锚点补偿；领域需要以角色根节点的地面坐标为中心。
            field.transform.position = transform.parent != null ? transform.parent.position : transform.position;
            string[] names = { "Field_L0_底_漫过", "Field_L1_环_刻度", "Field_L2_扫_彗尾", "Field_L2b_秒跳", "Field_L2c_余波弧", "Field_L3_尘_悬停", "Field_L4_边_断续" };
            var renderers = new List<SpriteRenderer>(names.Length);
            float diameter = Mathf.Max(0.1f, radius * 2f);
            for (int i = 0; i < names.Length; i++)
            {
                Sprite sprite = LoadFx(names[i]);
                if (sprite == null) continue;
                var child = new GameObject(names[i]);
                child.transform.SetParent(field.transform, false);
                child.transform.localScale = Vector3.one * (diameter / Mathf.Max(0.01f, sprite.bounds.size.x));
                var sr = child.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.sortingOrder = 1 + i;
                sr.color = new Color(1f, 1f, 1f, 0f);
                renderers.Add(sr);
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
                    Color color = sr.color;
                    color.a = alpha * (i == 0 ? 0.42f : 0.78f);
                    sr.color = color;
                    if (i == 2 || i == 5) sr.transform.Rotate(0f, 0f, (i == 2 ? -90f : 8f) * Time.deltaTime);
                }
                yield return null;
            }
            Destroy(field);
        }

        private void ShowEgoClock(float duration)
        {
            StartCoroutine(EgoClockRoutine(duration));
        }

        private IEnumerator EgoClockRoutine(float duration)
        {
            GameObject clock = new GameObject("钟表师_回溯表盘");
            clock.transform.position = transform.position + Vector3.up * 0.65f;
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
            if (!FxSprites.TryGetValue(name, out Sprite sprite))
            {
                sprite = Resources.Load<Sprite>(FxPath + "/" + name);
                FxSprites[name] = sprite;
            }
            return sprite;
        }
    }
}
