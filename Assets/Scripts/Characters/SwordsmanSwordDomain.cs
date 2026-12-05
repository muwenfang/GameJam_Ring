using System.Collections;
using System.Collections.Generic;
using Ring.Combat;
using Ring.Flow;
using UnityEngine;

namespace Ring.Characters
{
    /// <summary>
    /// 剑士超我「剑域」的地面表现与领域结算：
    /// 墨色环形领域铺在脚下，左右两把悬浮剑各自按不同相位上下浮动；
    /// 领域存在期间持续刷新域内对手的减速 / 易伤。
    ///
    /// 全屏剑气：剑士站在自己领域里时，任何一次攻击都会向全领域追加等量剑气，
    /// 同时播放一条横贯屏幕的白色剑光。素材到位前剑光由代码生成（PLACEHOLDER），
    /// 之后放到 <c>Resources/Swordsman/Field/Swordsman_Field_FullSlash.png</c> 即可自动替换。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/剑士剑气领域 SwordsmanSwordDomain")]
    public sealed class SwordsmanSwordDomain : MonoBehaviour
    {
        private const string ResourceFolder = "Swordsman/Field";
        private const string FullSlashResource = ResourceFolder + "/Swordsman_Field_FullSlash";
        private const float StatusTickSeconds = 0.15f;

        private static Sprite ringSprite;
        private static Sprite swordASprite;
        private static Sprite swordBSprite;
        private static Sprite fullSlashSprite;
        private static bool spritesLoaded;

        private CharacterInstance owner;
        private GameObject activeSlash;
        private int ownerId = -1;
        private int opponentId = -1;
        private float radius = 2.5f;
        private float duration = 2f;
        private float slowPercent;
        private float slowSeconds;
        private float vulnerabilityPercent;
        private float vulnerabilitySeconds;

        private Transform visual;
        private SpriteRenderer ringRenderer;
        private SpriteRenderer swordARenderer;
        private SpriteRenderer swordBRenderer;

        private float age;
        private float alpha = 1f;
        private float pop;
        private float statusTimer;
        private float baseSwordY = 0.9f;
        private float swordSpread = 3f;
        private float swordScale = 0.47f;
        private float swordBaseAngleA = 5f;
        private float swordBaseAngleB = -7f;

        /// <summary>
        /// 生成一片剑气领域。center 是施放瞬间的脚下位置，之后不再跟随角色。
        /// </summary>
        public static SwordsmanSwordDomain Spawn(Vector3 center, CharacterInstance owner, float radius,
            float duration, float slowPercent, float slowSeconds, float vulnerabilityPercent,
            float vulnerabilitySeconds, int opponentId)
        {
            GameObject go = new GameObject("SwordsmanSwordDomain");
            go.transform.position = new Vector3(center.x, center.y, 0f);
            SwordsmanSwordDomain domain = go.AddComponent<SwordsmanSwordDomain>();
            domain.Init(owner, radius, duration, slowPercent, slowSeconds,
                vulnerabilityPercent, vulnerabilitySeconds, opponentId);
            return domain;
        }

        private void Init(CharacterInstance ownerInstance, float domainRadius, float lifeSeconds,
            float slow, float slowTime, float vulnerability, float vulnerabilityTime, int pairedOpponentId)
        {
            owner = ownerInstance;
            ownerId = ownerInstance != null ? ownerInstance.Id : -1;
            opponentId = pairedOpponentId;
            radius = Mathf.Max(0.5f, domainRadius);
            duration = Mathf.Max(0.4f, lifeSeconds);
            slowPercent = Mathf.Max(0f, slow);
            slowSeconds = Mathf.Max(0.2f, slowTime);
            vulnerabilityPercent = Mathf.Max(0f, vulnerability);
            vulnerabilitySeconds = Mathf.Max(0.2f, vulnerabilityTime);

            LoadSprites();
            BuildVisual();
            pop = 0f;
            alpha = 0f;
        }

        private static void LoadSprites()
        {
            if (spritesLoaded)
            {
                return;
            }

            spritesLoaded = true;
            ringSprite = Resources.Load<Sprite>(ResourceFolder + "/Swordsman_Field_Ring");
            swordASprite = Resources.Load<Sprite>(ResourceFolder + "/Swordsman_Field_Sword_A");
            swordBSprite = Resources.Load<Sprite>(ResourceFolder + "/Swordsman_Field_Sword_B");
            fullSlashSprite = Resources.Load<Sprite>(FullSlashResource);

            if (ringSprite == null)
            {
                Debug.LogWarning("[剑域] 没找到 " + ResourceFolder + "/Swordsman_Field_Ring，领域只保留结算与剑气。");
            }
        }

        private void BuildVisual()
        {
            GameObject visualGo = new GameObject("Visual");
            visual = visualGo.transform;
            visual.SetParent(transform, false);
            visual.localPosition = Vector3.zero;

            if (ringSprite != null)
            {
                GameObject ringGo = new GameObject("FieldRing");
                ringGo.transform.SetParent(visual, false);
                ringGo.transform.localPosition = new Vector3(0f, 0.04f, 0f);
                // 贴图按 PPU 100 导入，bounds.size.x 就是世界宽度；缩放后领域直径正好 2×radius。
                float ringScale = (radius * 2f) / Mathf.Max(0.01f, ringSprite.bounds.size.x);
                ringGo.transform.localScale = new Vector3(ringScale, ringScale, 1f);
                ringRenderer = ringGo.AddComponent<SpriteRenderer>();
                ringRenderer.sprite = ringSprite;
                ringRenderer.sortingOrder = 1;
            }

            // 两把剑放在领域左右外沿，offset 比半径再外扩一点，避免被环的墨迹吃掉。
            swordSpread = radius + 0.55f;
            baseSwordY = 0.95f;
            swordScale = 0.47f;
            swordARenderer = BuildSword("SwordLeft", swordASprite, -swordSpread, swordScale);
            swordBRenderer = BuildSword("SwordRight", swordBSprite, swordSpread, swordScale);
        }

        private SpriteRenderer BuildSword(string name, Sprite sprite, float x, float scale)
        {
            if (sprite == null)
            {
                return null;
            }

            GameObject go = new GameObject(name);
            go.transform.SetParent(visual, false);
            go.transform.localPosition = new Vector3(x, baseSwordY, 0f);
            go.transform.localScale = new Vector3(scale, scale, 1f);
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            // 剑在角色前面（玩家 10 / 敌人 5），领域环在角色后面。
            renderer.sortingOrder = 12;
            return renderer;
        }

        private void OnDestroy()
        {
            // 领域先于剑光协程被销毁时（寿命到点 / 角色退场），剑光不会自己收尾。
            StopAllCoroutines();
            if (activeSlash != null) Destroy(activeSlash);
            activeSlash = null;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            age += dt;

            if (age >= duration)
            {
                Destroy(gameObject);
                return;
            }

            // 出现时 0.12s 长出来，结束前 0.3s 淡出。
            float fadeIn = Mathf.Clamp01(age / 0.12f);
            float fadeOut = Mathf.Clamp01((duration - age) / 0.30f);
            alpha = Mathf.Min(fadeIn, fadeOut);
            pop = Mathf.MoveTowards(pop, 1f, dt / 0.16f);
            float popScale = Mathf.Lerp(0.82f, 1f, pop);
            visual.localScale = new Vector3(popScale, popScale, 1f);

            AnimateSwords();
            ApplyAlpha();
            TickStatuses(dt);
        }

        private void AnimateSwords()
        {
            float time = Time.time;
            // 左剑与右剑使用不同角速度与相位：不会同步成一根横杆，能看出「各自上下浮动」。
            if (swordARenderer != null)
            {
                float y = baseSwordY + Mathf.Sin(time * 4.6f) * 0.18f;
                swordARenderer.transform.localPosition =
                    new Vector3(-swordSpread, y, 0f);
                float angle = swordBaseAngleA + Mathf.Sin(time * 3.1f) * 2.4f;
                swordARenderer.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
            }

            if (swordBRenderer != null)
            {
                float y = baseSwordY + Mathf.Sin(time * 5.7f + Mathf.PI) * 0.15f;
                swordBRenderer.transform.localPosition =
                    new Vector3(swordSpread, y, 0f);
                float angle = swordBaseAngleB + Mathf.Sin(time * 3.7f + 0.8f) * 2.2f;
                swordBRenderer.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
            }
        }

        private void ApplyAlpha()
        {
            Color color = new Color(1f, 1f, 1f, alpha);
            if (ringRenderer != null)
            {
                ringRenderer.color = color;
            }

            if (swordARenderer != null)
            {
                swordARenderer.color = color;
            }

            if (swordBRenderer != null)
            {
                swordBRenderer.color = color;
            }
        }

        private void TickStatuses(float dt)
        {
            if (age <= 0.08f || age >= duration - 0.08f)
            {
                return;
            }

            statusTimer -= dt;
            if (statusTimer > 0f)
            {
                return;
            }

            statusTimer = StatusTickSeconds;
            CharacterInstance[] all = FindObjectsOfType<CharacterInstance>();
            for (int i = 0; i < all.Length; i++)
            {
                CharacterInstance target = all[i];
                if (!IsValidOpponent(target))
                {
                    continue;
                }

                if (!Contains(target.transform.position))
                {
                    continue;
                }

                if (slowPercent > 0f)
                {
                    target.ApplySlow(slowPercent, slowSeconds);
                }

                if (vulnerabilityPercent > 0f)
                {
                    target.ApplyVulnerability(vulnerabilityPercent, vulnerabilitySeconds);
                }
            }
        }

        /// <summary>域内判定只算 XY 平面，和战斗核心的 2D 距离口径一致。</summary>
        public bool Contains(Vector3 worldPoint)
        {
            Vector2 a = new Vector2(transform.position.x, transform.position.y);
            Vector2 b = new Vector2(worldPoint.x, worldPoint.y);
            return (a - b).sqrMagnitude <= radius * radius;
        }

        /// <summary>
        /// 剑士在域内挥出任意一击时调用：
        /// 向域内所有「这次攻击没打到」的对手追加等量剑气，并播放全屏剑光。
        /// alreadyHit 传入主攻击已命中的 Id，避免同一目标吃两次；
        /// 主目标即使被排除，剑光也会照常播放，让玩家看到「攻击化成了全领域剑气」。
        /// </summary>
        public void ApplySwordAura(CharacterInstance attacker, float rawDamage, int tags,
            IList<int> alreadyHit, string sourceName)
        {
            if (owner == null || owner.IsDead || attacker != owner)
            {
                return;
            }

            if (rawDamage <= 0f || !Contains(owner.transform.position))
            {
                return;
            }

            PlayFullSlash();

            CharacterInstance[] all = FindObjectsOfType<CharacterInstance>();
            for (int i = 0; i < all.Length; i++)
            {
                CharacterInstance target = all[i];
                if (!IsValidOpponent(target))
                {
                    continue;
                }

                if (alreadyHit != null && alreadyHit.Contains(target.Id))
                {
                    continue;
                }

                if (!Contains(target.transform.position))
                {
                    continue;
                }

                Vector2 from = new Vector2(owner.transform.position.x, owner.transform.position.y);
                Vector2 to = new Vector2(target.transform.position.x, target.transform.position.y);
                float dx = to.x - from.x;
                float dy = to.y - from.y;
                float length = Mathf.Sqrt(dx * dx + dy * dy);
                if (length < 0.0001f)
                {
                    dx = 1f;
                    dy = 0f;
                }
                else
                {
                    dx /= length;
                    dy /= length;
                }

                target.TakeDamage(new DamageRequest
                {
                    AttackerId = owner.Id,
                    OutgoingMultiplier = owner.Derived.DamageDealtMultiplier,
                    TargetId = target.Id,
                    RawDamage = rawDamage,
                    Tags = tags,
                    Direction = new Vec2(dx, dy),
                    HitPoint = new Vec2(to.x, to.y),
                    KnockbackCells = 0f,
                    Source = string.IsNullOrEmpty(sourceName) ? "剑域" : sourceName
                });
            }
        }

        private bool IsValidOpponent(CharacterInstance target)
        {
            if (target == null || target == owner || target.IsDead)
            {
                return false;
            }

            if (target.Participant != null && !target.Participant.IsInPlay)
            {
                return false;
            }

            // 有配对关系时只打对手；没有配对（练习场/复制体）时退回「除自己以外」。
            if (opponentId >= 0 && target.Id != opponentId)
            {
                return false;
            }

            return target.Id != ownerId;
        }

        /// <summary>
        /// 全屏剑气占位表现：横贯当前镜头宽度的白色墨痕，0.18s 闪一下。
        /// 素材就绪后把同名 Sprite 放进 Resources 即会替换，不需要再改这里。
        /// </summary>
        private void PlayFullSlash()
        {
            Sprite sprite = fullSlashSprite != null ? fullSlashSprite : BuildPlaceholderSlash();
            if (sprite == null)
            {
                return;
            }

            Camera camera = Camera.main;
            float cameraWidth = 20f;
            if (camera != null && camera.orthographic)
            {
                cameraWidth = camera.orthographicSize * 2f * Mathf.Max(1f, camera.aspect);
            }

            GameObject go = new GameObject("FullScreenSwordAura");
            // 挂到领域根节点下：领域被销毁（寿命结束 / 角色阵亡清理）时剑气一起走，
            // 否则协程被中断会让这条全屏剑光永久留在场上。
            go.transform.SetParent(transform, false);
            Vector3 center = camera != null
                ? new Vector3(camera.transform.position.x, transform.position.y + 0.78f, 0f)
                : transform.position + new Vector3(0f, 0.85f, 0f);
            go.transform.position = center;
            activeSlash = go;
            // 素材是横向墨痕：等比缩放到略宽于镜头，保持原画比例，不要压扁。
            float width = sprite.bounds.size.x;
            float scale = cameraWidth * 1.08f / Mathf.Max(0.01f, width);
            go.transform.localScale = new Vector3(scale, scale, 1f);
            go.transform.rotation = Quaternion.identity;

            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            // 剑气在角色之后：先看到剑士本人，再看到他的全屏剑气。
            renderer.sortingOrder = 5;
            StartCoroutine(FadeSlash(renderer, go));
        }

        private IEnumerator FadeSlash(SpriteRenderer renderer, GameObject go)
        {
            const float life = 0.26f;
            float elapsed = 0f;
            while (elapsed < life)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / life);
                // 先快速亮起，再收尾淡出。
                float a = Mathf.Sin(t * Mathf.PI) * 0.88f;
                renderer.color = new Color(1f, 1f, 1f, a);
                yield return null;
            }

            if (go != null)
            {
                if (ReferenceEquals(activeSlash, go)) activeSlash = null;
                Destroy(go);
            }
        }

        private static Sprite BuildPlaceholderSlash()
        {
            if (fullSlashSprite != null)
            {
                return fullSlashSprite;
            }

            const int width = 256;
            const int height = 64;
            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.name = "Swordsman_Field_FullSlash_Placeholder";
            texture.wrapMode = TextureWrapMode.Clamp;
            Color32[] pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                float ny = Mathf.Abs((y / (height - 1f)) * 2f - 1f);
                float vertical = Mathf.Pow(Mathf.Clamp01(1f - ny), 1.7f);
                for (int x = 0; x < width; x++)
                {
                    float nx = Mathf.Abs((x / (width - 1f)) * 2f - 1f);
                    // 中间厚、两端尖：用两个不同次方叠出刀刃的收尖。
                    float body = Mathf.Pow(Mathf.Clamp01(1f - nx), 0.55f);
                    float tip = Mathf.Pow(Mathf.Clamp01(1f - nx), 5.5f);
                    float a = Mathf.Clamp01(body * 0.45f + tip) * vertical;
                    pixels[y * width + x] = new Color32(255, 255, 255, (byte)(a * 235f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            fullSlashSprite = Sprite.Create(texture, new Rect(0f, 0f, width, height),
                new Vector2(0.5f, 0.5f), 100f);
            fullSlashSprite.name = "Swordsman_Field_FullSlash_Placeholder";
            return fullSlashSprite;
        }
    }
}
