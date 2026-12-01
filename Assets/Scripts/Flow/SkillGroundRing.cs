using UnityEngine;

namespace Ring.Flow
{
    /// <summary>
    /// 增益技能没有专属动画时，在角色脚下播放一次性的地面光圈。
    ///
    /// 光圈是角色根节点的子物体，会跟着角色移动；只做视觉，不参与判定。
    /// 贴图在运行时生成一次（白色圆环），颜色由 <see cref="SkillRingPalette"/> 按
    /// 「技能所属人设」染色，因此五个人设可以共用同一张资源，颜色仍可在 Inspector 里自由修改。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SkillGroundRing : MonoBehaviour
    {
        private const float YSquash = 0.42f;
        private const float GrowDuration = 0.18f;
        private const float FadeStart = 0.70f;
        private const float FadeDuration = 0.16f;

        private static Sprite sharedRingSprite;

        private SpriteRenderer spriteRenderer;
        private Color baseColor = Color.white;
        private float diameter = 1f;
        private float duration = 1f;
        private float elapsed;

        /// <summary>
        /// 在 <paramref name="owner"/> 脚下生成一个光圈。owner 为空或颜色全透明时直接跳过。
        /// </summary>
        /// <param name="owner">角色根节点（脚底为原点）。</param>
        /// <param name="color">光圈颜色，alpha 控制整体亮度。</param>
        /// <param name="diameter">光圈世界直径（横向）。</param>
        /// <param name="duration">从出现到消失的总时长。</param>
        public static SkillGroundRing Spawn(Transform owner, Color color, float diameter, float duration)
        {
            if (owner == null || color.a <= 0.001f)
            {
                return null;
            }

            var go = new GameObject("SkillGroundRing");
            go.layer = owner.gameObject.layer;
            go.transform.SetParent(owner, false);
            go.transform.localPosition = new Vector3(0f, 0.02f, 0f);

            SkillGroundRing ring = go.AddComponent<SkillGroundRing>();
            ring.Play(color, diameter, duration);
            return ring;
        }

        /// <summary>播放一次光圈动画；重复调用会从头开始。</summary>
        public void Play(Color color, float worldDiameter, float seconds)
        {
            baseColor = color;
            diameter = Mathf.Max(0.1f, worldDiameter);
            duration = Mathf.Max(0.35f, seconds);
            elapsed = 0f;

            EnsureRenderer();
            Apply(0f);
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            float t = duration > 0.0001f ? Mathf.Clamp01(elapsed / duration) : 1f;
            Apply(t);

            if (t >= 1f)
            {
                Destroy(gameObject);
            }
        }

        private void Apply(float t)
        {
            if (spriteRenderer == null)
            {
                return;
            }

            // 光圈要“来得快、收得也快”：0.00–0.14 淡入，0.18 就扩到最大；
            // 0.70 开始收，0.16 内迅速消失，不再拖一条长长的尾光。
            float appear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.14f));
            float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - FadeStart) / FadeDuration));
            float grow = Mathf.Lerp(0.68f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / GrowDuration)));

            float width = diameter * grow;
            transform.localScale = new Vector3(width, width * YSquash, 1f);

            // 深色（墨蓝 / 深绿 / 深黄）在雨夜、洞窟等暗背景上容易糊掉，
            // 统一往白色提亮一点，保留色相但保证地面反馈看得见。
            Color color = Color.Lerp(baseColor, Color.white, 0.18f);
            color.a *= appear * fade;
            spriteRenderer.color = color;
        }

        private void EnsureRenderer()
        {
            if (spriteRenderer != null)
            {
                return;
            }

            spriteRenderer = GetComponent<SpriteRenderer>();
            if (spriteRenderer == null)
            {
                spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
            }

            spriteRenderer.sprite = GetSharedRingSprite();
            // 角色渲染顺序：玩家 10、人机 5；光圈压在他们下面，同时盖住地面。
            spriteRenderer.sortingOrder = 4;
        }

        private static Sprite GetSharedRingSprite()
        {
            if (sharedRingSprite != null)
            {
                return sharedRingSprite;
            }

            const int size = 128;
            const float feather = 4f;
            const float glowWidth = 10f;

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.name = "SkillGroundRing_White";
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;

            float center = (size - 1) * 0.5f;
            float outer = size * 0.47f;
            float inner = size * 0.29f;
            float middle = (outer + inner) * 0.5f;
            float halfBand = (outer - inner) * 0.5f;

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - center;
                    float dy = y - center;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);

                    // 主环：中心实、内外边缘柔化。
                    float ring = 1f - Mathf.Clamp01((Mathf.Abs(distance - middle) - halfBand) / feather);
                    // 外圈微光：让深色在暗背景上也能看见。
                    float glow = 1f - Mathf.Clamp01((Mathf.Abs(distance - middle) - halfBand) / glowWidth);
                    // 环内淡光：在角色脚下铺一层很淡的色池，避免只有一条细线、暗图里看不见。
                    float fill = 1f - Mathf.Clamp01(distance / (size * 0.31f));
                    float alpha = Mathf.Max(ring, glow * 0.42f, fill * 0.20f);

                    pixels[y * size + x] = new Color32(255, 255, 255,
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();

            // PPU = size：精灵世界尺寸正好 1×1，调用方用缩放控制实际直径。
            sharedRingSprite = Sprite.Create(
                texture,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                size);
            sharedRingSprite.name = "SkillGroundRing_White";
            sharedRingSprite.hideFlags = HideFlags.HideAndDontSave;
            return sharedRingSprite;
        }
    }
}
