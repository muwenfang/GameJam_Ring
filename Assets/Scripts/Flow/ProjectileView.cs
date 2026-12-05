using UnityEngine;

namespace Ring.Flow
{
    /// <summary>弹道的轻量视觉：一个按格坐标同步的白色圆点，不做物理与碰撞。</summary>
    [DisallowMultipleComponent]
    public sealed class ProjectileView : MonoBehaviour
    {
        private static Sprite sharedSprite;
        private static Sprite clockBladeSprite;
        private static bool clockBladeLoaded;
        private static Sprite clockBladeFallback;
        private static Sprite steamPelletSprite;

        private SpriteRenderer spriteRenderer;
        private Color baseColor = Color.white;
        private float baseSize = 0.25f;

        private Sprite[] frames;
        private float frameInterval = 0.05f;
        private float frameTimer;
        private int frameIndex;
        private bool spinClockBlade;

        // 纯视觉偏移：判定仍走弹道自身的格坐标，这个偏移只影响画在哪里。
        private Vector2 visualOffset;

        /// <summary>
        /// 设置渲染相对判定点的偏移。横版角色根节点在脚底，
        /// 箭需要抬到胸口高度，否则会贴着地面水平滑行（判定不受影响）。
        /// </summary>
        public void SetVisualOffset(Vector2 offset)
        {
            visualOffset = offset;
        }

        /// <summary>覆盖基础着色。箭矢序列帧自带颜色，需要还原成原色（白）而不是弹道的类别色。</summary>
        public void SetTint(Color color)
        {
            baseColor = color;
            EnsureRenderer();
            spriteRenderer.color = color;
        }

        public static ProjectileView Create(Transform parent, Color color, float size)
        {
            GameObject go = new GameObject("Projectile");
            go.transform.SetParent(parent, false);
            ProjectileView view = go.AddComponent<ProjectileView>();
            view.Apply(color, size);
            return view;
        }

        public void Apply(Color color, float size)
        {
            baseColor = color;
            baseSize = Mathf.Max(0.05f, size);
            EnsureRenderer();
            spriteRenderer.color = baseColor;
            transform.localScale = Vector3.one * baseSize;
        }

        public void SetReturning(bool returning)
        {
            EnsureRenderer();
            Color color = baseColor;
            color.a = returning ? 0.55f : 1f;
            spriteRenderer.color = color;
        }

        /// <summary>
        /// 换成序列帧视觉（精灵游侠的箭矢）。<paramref name="worldLength"/> 为箭在画面上的世界长度，
        /// 按首帧贴图宽度换算缩放，避免受 PPU 与 Create 传入的尺寸双重影响。
        /// </summary>
        public void ApplyFrames(Sprite[] sprites, float fps, float worldLength, bool flipX)
        {
            if (sprites == null || sprites.Length == 0)
            {
                return;
            }

            EnsureRenderer();
            frames = sprites;
            frameInterval = 1f / Mathf.Max(1f, fps);
            frameIndex = 0;
            frameTimer = 0f;

            spriteRenderer.sprite = frames[0];
            spriteRenderer.flipX = flipX;
            spriteRenderer.color = baseColor;

            float native = frames[0].bounds.size.x;
            float scale = native > 0.0001f ? Mathf.Max(0.01f, worldLength) / native : 1f;
            transform.localScale = new Vector3(scale, scale, 1f);
        }

        /// <summary>钟表飞刃由表盘与指针合成，沿路径旋转并支持回程淡化。</summary>
        public void ApplyClockBlade(Sprite sprite, float worldDiameter)
        {
            if (sprite == null)
            {
                // 贴图缺失时不能让弹道退回 1×1 白点（表现为「飞刃没有贴图」），
                // 退到程序化表盘：至少能看出是一枚旋转的圆盘。
                sprite = ClockBladeFallback();
            }

            EnsureRenderer();
            frames = null;
            spriteRenderer.sprite = sprite;
            spriteRenderer.color = baseColor;
            float native = sprite.bounds.size.x;
            float scale = native > 0.0001f ? Mathf.Max(0.01f, worldDiameter) / native : 1f;
            transform.localScale = new Vector3(scale, scale, 1f);
            spinClockBlade = true;
        }

        /// <summary>
        /// 时钟飞刃贴图。<c>Resources.Load</c> 结果做静态缓存：折返弹会反复生成视图，
        /// 每次新建都重新查资源既浪费又容易在首帧拿到未就绪的结果。
        /// </summary>
        public static Sprite ClockBladeSprite()
        {
            if (clockBladeLoaded)
            {
                return clockBladeSprite;
            }

            clockBladeLoaded = true;
            clockBladeSprite = Resources.Load<Sprite>("ClockmakerFX/ClockBlade");
            if (clockBladeSprite == null)
            {
                Debug.LogWarning("[弹道] 缺少 Resources/ClockmakerFX/ClockBlade（需导入为 Sprite），" +
                                 "时钟飞刃改用程序化表盘兜底。");
            }

            return clockBladeSprite;
        }

        /// <summary>程序化表盘兜底：外圈 + 12 道刻度 + 三根指针，一次性生成后缓存。</summary>
        private static Sprite ClockBladeFallback()
        {
            if (clockBladeFallback != null)
            {
                return clockBladeFallback;
            }

            const int size = 128;
            float half = (size - 1) * 0.5f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float angle = Mathf.Atan2(dy, dx);

                    // 盘面：中心偏白的淡金，边缘一圈亮环。
                    float alpha = 0f;
                    if (r <= 0.98f)
                    {
                        alpha = Mathf.Lerp(0.92f, 0.55f, r);
                        if (r > 0.86f) alpha = 0.95f;
                    }

                    // 12 道刻度：靠近外圈的一段径向线段。
                    float tick = Mathf.Abs(Mathf.Sin(angle * 6f));
                    if (r > 0.62f && r < 0.8f && tick > 0.985f) alpha = 1f;

                    // 指针：时针 / 分针 / 秒针各占一个方向。
                    alpha = Mathf.Max(alpha, Hand(dx, dy, 0.55f, 0.10f, 0.045f));
                    alpha = Mathf.Max(alpha, Hand(dx, dy, -0.35f, 0.13f, 0.038f));
                    alpha = Mathf.Max(alpha, Hand(dx, dy, 1.75f, 0.22f, 0.024f));

                    pixels[y * size + x] = new Color32(255, 236, 176, (byte)(Mathf.Clamp01(alpha) * 255f));
                }
            }

            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);

            clockBladeFallback = Sprite.Create(texture, new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f), size);
            clockBladeFallback.hideFlags = HideFlags.HideAndDontSave;
            return clockBladeFallback;
        }

        /// <summary>一条从圆心指向 <paramref name="angle"/> 的指针，返回该像素的不透明度。</summary>
        private static float Hand(float dx, float dy, float angle, float length, float width)
        {
            float cos = Mathf.Cos(angle);
            float sin = Mathf.Sin(angle);
            float along = dx * cos + dy * sin;
            if (along < 0f || along > length) return 0f;
            float across = Mathf.Abs(-dx * sin + dy * cos);
            return across <= width ? 1f : 0f;
        }

        /// <summary>
        /// 蒸汽铳弹丸：贴图在运行时生成（项目里没有弹丸素材），<paramref name="worldLength"/>
        /// 是弹丸在画面上的世界长度，横向按贴图宽高比换算。
        /// 与箭矢一样属于「自带颜色」的素材，调用方应把着色还原成白色。
        /// </summary>
        public void ApplySteamPellet(float worldLength)
        {
            Sprite sprite = SteamPelletSprite();
            if (sprite == null)
            {
                return;
            }

            EnsureRenderer();
            frames = null;
            spinClockBlade = false;
            spriteRenderer.sprite = sprite;
            spriteRenderer.color = baseColor;
            float native = sprite.bounds.size.x;
            float scale = native > 0.0001f ? Mathf.Max(0.01f, worldLength) / native : 1f;
            transform.localScale = new Vector3(scale, scale, 1f);
        }

        /// <summary>
        /// 蒸汽弹丸贴图：黄铜弹体 + 前端高光 + 尾焰，一次性生成后静态缓存。
        /// 生成手法与 <see cref="ClockBladeFallback"/> 一致（<see cref="HideFlags.HideAndDontSave"/>，
        /// 不进资源库、不随场景保存）。轴心放在偏尾部（0.18），让弹丸看起来是「从枪口探出」，
        /// 而不是以几何中心压在枪口上。
        /// </summary>
        public static Sprite SteamPelletSprite()
        {
            if (steamPelletSprite != null)
            {
                return steamPelletSprite;
            }

            const int width = 32;
            const int height = 18;
            float halfH = (height - 1) * 0.5f;
            // 弹体半径留 1px 边距：顶满画布会在上下边缘被裁成直角，放大后很难看。
            float radius = halfH - 1f;

            // 弹体配色：尾部暗铜 → 弹头亮黄铜，前端再压一层高光。
            var brassDark = new Color(0.58f, 0.36f, 0.11f, 1f);
            var brass = new Color(0.86f, 0.60f, 0.22f, 1f);
            var core = new Color(1f, 0.86f, 0.46f, 1f);
            var highlight = new Color(1f, 0.97f, 0.84f, 1f);

            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    // 横向 t：0 = 尾，1 = 头。弹体占 0.32..1.0，尾焰占 0..0.38（重叠处取亮者）。
                    float t = x / (float)(width - 1);
                    float alpha = 0f;
                    Color rgb = brassDark;

                    // ---- 弹体：圆柱 + 收尖的头部，比纯椭圆更像「子弹」 ----
                    if (t >= 0.30f)
                    {
                        // 头部 t>0.80 收尖；尾端 t<0.40 略收 10%，避免与尾焰之间出现硬台阶。
                        float taper = t > 0.80f ? Mathf.Lerp(1f, 0.28f, (t - 0.80f) / 0.20f) : 1f;
                        if (t < 0.40f)
                        {
                            taper *= Mathf.Lerp(0.86f, 1f, (t - 0.30f) / 0.10f);
                        }

                        float ny = (y - halfH) / Mathf.Max(0.01f, radius * taper);
                        float radial = Mathf.Abs(ny);
                        if (radial <= 1f)
                        {
                            // 侧面柔化 0.72→1.0；圆柱体不需要椭圆曲率，横向保持饱满。
                            alpha = 1f - Mathf.Clamp01((radial - 0.72f) / 0.28f) * 0.50f;
                            rgb = Color.Lerp(brassDark, brass, Mathf.Clamp01((t - 0.30f) * 1.7f));
                            if (t > 0.50f)
                            {
                                rgb = Color.Lerp(rgb, core, Mathf.Clamp01((t - 0.50f) / 0.40f));
                            }

                            // 上半明、下半暗：横版侧视的圆柱受光。
                            rgb = Color.Lerp(rgb, brassDark, Mathf.Clamp01((ny + 0.25f) / 1.25f) * 0.35f);

                            // 弹头高光带：沿中线的一条亮线，越靠前越亮。
                            if (Mathf.Abs(ny) < 0.24f && t > 0.42f)
                            {
                                rgb = Color.Lerp(rgb, highlight, 0.45f + 0.40f * t);
                            }

                            // 弹底收口：一条稍暗的竖直带，区分「弹体」与「尾焰」。
                            if (t < 0.38f)
                            {
                                rgb = Color.Lerp(rgb, brassDark, 0.35f);
                            }
                        }
                    }

                    // ---- 尾焰：从弹底向外收成锥形，长度越远越淡 ----
                    if (t < 0.40f)
                    {
                        float tail = Mathf.Clamp01((0.40f - t) / 0.40f);
                        float spread = Mathf.Lerp(0.72f, 0.04f, tail * tail);
                        float ty = (y - halfH) / Mathf.Max(0.01f, radius * spread);
                        float radial = ty * ty;
                        if (radial <= 1f)
                        {
                            float soft = 1f - Mathf.Clamp01((radial - 0.10f) / 0.90f);
                            float tailAlpha = (1f - tail * 0.88f) * 0.92f * soft;
                            if (tailAlpha > alpha)
                            {
                                alpha = tailAlpha;
                                rgb = Color.Lerp(new Color(1f, 0.60f, 0.14f, 1f),
                                    new Color(1f, 0.96f, 0.80f, 1f), 1f - tail);
                            }
                        }
                    }

                    if (alpha <= 0f)
                    {
                        pixels[y * width + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    pixels[y * width + x] = new Color32(
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(rgb.r) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(rgb.g) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(rgb.b) * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
                }
            }

            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.name = "SteamPellet";
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);

            // PPU = 宽：贴图世界宽度正好 1，调用方按 worldLength 缩放。
            steamPelletSprite = Sprite.Create(texture, new Rect(0f, 0f, width, height),
                new Vector2(0.18f, 0.5f), width);
            steamPelletSprite.name = "SteamPellet";
            steamPelletSprite.hideFlags = HideFlags.HideAndDontSave;
            return steamPelletSprite;
        }

        /// <summary>
        /// 弹丸打到东西时的一小簇白汽。纯程序化贴图 + 一次性扩散淡出，
        /// 生成后 0.22s 自行销毁，不挂在角色身上（命中点可能离角色很远）。
        /// </summary>
        public static void SpawnSteamPuff(Vector3 worldPosition, float worldSize)
        {
            GameObject go = new GameObject("SteamPuff");
            go.transform.position = worldPosition;
            SteamPuff puff = go.AddComponent<SteamPuff>();
            puff.Play(Mathf.Max(0.08f, worldSize));
        }

        private void Update()
        {
            if (spinClockBlade) transform.Rotate(0f, 0f, 540f * Time.deltaTime);
            if (frames == null || frames.Length <= 1 || spriteRenderer == null)
            {
                return;
            }

            frameTimer += Time.deltaTime;
            if (frameTimer < frameInterval)
            {
                return;
            }

            while (frameTimer >= frameInterval)
            {
                frameTimer -= frameInterval;
                frameIndex = (frameIndex + 1) % frames.Length;
            }

            spriteRenderer.sprite = frames[frameIndex];
        }

        public void SetWorldPosition(Vector3 position)
        {
            transform.position = new Vector3(
                position.x + visualOffset.x,
                position.y + visualOffset.y,
                position.z);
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

            spriteRenderer.sprite = GetSharedSprite();
            spriteRenderer.sortingOrder = 20;
        }

        private static Sprite GetSharedSprite()
        {
            if (sharedSprite != null)
            {
                return sharedSprite;
            }

            Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.SetPixel(0, 0, Color.white);
            texture.Apply();
            sharedSprite = Sprite.Create(texture, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
            sharedSprite.hideFlags = HideFlags.HideAndDontSave;
            return sharedSprite;
        }
    }

    /// <summary>
    /// 蒸汽弹丸的命中白汽：一团柔边白雾，0.22s 内扩散并淡出，然后自毁。
    ///
    /// 它不挂在角色节点下 —— 命中点可能在离施法者很远的地方，跟着角色走会跑位；
    /// 但生命周期完全由自己掌控（协程跑完即 Destroy），不存在跨局残留的孤儿。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SteamPuff : MonoBehaviour
    {
        private const float Life = 0.22f;
        private const float GrowFrom = 0.55f;
        private const float GrowTo = 1.45f;

        private static Sprite sharedPuffSprite;

        private SpriteRenderer spriteRenderer;
        private float size = 0.3f;
        private float elapsed;

        public static Sprite PuffSprite()
        {
            if (sharedPuffSprite != null)
            {
                return sharedPuffSprite;
            }

            const int res = 64;
            float center = (res - 1) * 0.5f;
            var pixels = new Color32[res * res];
            for (int y = 0; y < res; y++)
            {
                for (int x = 0; x < res; x++)
                {
                    float dx = (x - center) / center;
                    float dy = (y - center) / center;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    // 中心实、外沿柔；叠一层极低幅度的高频起伏，破掉「完美圆球」的呆板感。
                    // 幅度必须小：0.12 的振幅配 5 倍角频率会画出五角星，0.04 才是云团。
                    float wobble = 1f + 0.04f * Mathf.Sin(Mathf.Atan2(dy, dx) * 3f);
                    // 用 smoothstep 而不是平方：平方会把中心压成一整块实心白，出现一圈硬边。
                    float edge = Mathf.Clamp01(1f - r * wobble);
                    float alpha = edge * edge * (3f - 2f * edge);
                    pixels[y * res + x] = new Color32(255, 252, 244, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            Texture2D texture = new Texture2D(res, res, TextureFormat.RGBA32, false);
            texture.name = "SteamPuff";
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);

            sharedPuffSprite = Sprite.Create(texture, new Rect(0f, 0f, res, res),
                new Vector2(0.5f, 0.5f), res);
            sharedPuffSprite.name = "SteamPuff";
            sharedPuffSprite.hideFlags = HideFlags.HideAndDontSave;
            return sharedPuffSprite;
        }

        public void Play(float worldSize)
        {
            size = Mathf.Max(0.05f, worldSize);
            elapsed = 0f;
            spriteRenderer = GetComponent<SpriteRenderer>();
            if (spriteRenderer == null)
            {
                spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
            }

            spriteRenderer.sprite = PuffSprite();
            // 弹道自身是 20，白汽压在它下面一层，不遮住还在飞的其它弹丸。
            spriteRenderer.sortingOrder = 19;
            Apply(0f);
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / Life);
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

            float scale = size * Mathf.Lerp(GrowFrom, GrowTo, t);
            transform.localScale = new Vector3(scale, scale * 0.8f, 1f);
            Color color = spriteRenderer.color;
            color.a = (1f - t) * 0.85f;
            spriteRenderer.color = color;
        }

        private void OnDestroy()
        {
            // 场景切换/对象被提前销毁时不需要额外清理：贴图是静态共享资源。
        }
    }
}
