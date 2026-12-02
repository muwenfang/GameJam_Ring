using UnityEngine;

namespace Ring.Stage
{
    /// <summary>
    /// CharacterStage 背景演示专用弹道：只做视觉，不接战斗判定。
    /// 发射由 StageBehaviorTree 在「出招」时调用 Fire()，本脚本只负责弹丸运动和外观。
    /// - 游侠：Resources 里的 ElfRanger_Arrow_00~11 序列帧
    /// - 机械师：程序化合成的椭圆黄铜光弹，4 枚散弹（-14/-4.7/+4.7/+14）
    /// - 钟表师：随机时针/分针/秒针，飞到尽头后折返，回到面前时触发接针（Attack3）
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StageAttackProjectiles : MonoBehaviour
    {
        [System.Serializable]
        public class Emitter
        {
            public string characterName;
            public float speed = 3.4f;
            public float range = 3.2f;
            public float muzzleHeight = 0.55f;
            public float muzzleForward = 0.35f;
        }

        public Emitter[] emitters =
        {
            new Emitter { characterName = "ElfRanger",     speed = 3.6f, range = 3.4f, muzzleHeight = 0.55f, muzzleForward = 0.35f },
            new Emitter { characterName = "SteamMechanic", speed = 4.2f, range = 3.6f, muzzleHeight = 0.55f, muzzleForward = 0.45f },
            new Emitter { characterName = "Clockmaker",    speed = 2.8f, range = 3.0f, muzzleHeight = 0.62f, muzzleForward = 0.30f },
        };

        [Header("战斗节奏总倍率（与角色行为树保持一致）")]
        [Tooltip("弹速与序列帧推进按此倍率加快，射程不变，所以飞行时间 ÷倍率。")]
        public float tempoScale = 3f;

        private float Tempo => Mathf.Max(0.05f, tempoScale);

        private sealed class Shot
        {
            public GameObject go;
            public SpriteRenderer sr;
            public TrailRenderer trail;
            public Sprite[] frames;
            public float frameInterval;
            public float frameTimer;
            public int frameIndex;
            public float speed;
            public float range;
            public float traveled;
            public bool returning;
            public bool isNeedle;
            public string ownerType;
            public Vector3 origin;
            public Vector2 direction;
        }

        private readonly System.Collections.Generic.List<Shot> shots = new System.Collections.Generic.List<Shot>();
        private Sprite bulletSprite;
        private Sprite[] arrowFrames;
        private Sprite[] needles;
        private StageBattleDirector director;

        private static readonly Color BulletCore = new Color(1f, 0.82f, 0.38f, 1f);
        private static readonly Color BulletBrass = new Color(0.72f, 0.48f, 0.16f, 1f);

        private void Awake()
        {
            ClearShots();
            bulletSprite = MakeBulletSprite();
            director = FindFirstObjectByType<StageBattleDirector>();

            arrowFrames = Resources.LoadAll<Sprite>("ElfRanger");
            System.Array.Sort(arrowFrames, (a, b) => string.CompareOrdinal(a.name, b.name));
            if (arrowFrames != null)
            {
                arrowFrames = System.Array.FindAll(arrowFrames, s => s.name.StartsWith("ElfRanger_Arrow_"));
            }
            needles = new[]
            {
                Resources.Load<Sprite>("Clockmaker/Needles/时针"),
                Resources.Load<Sprite>("Clockmaker/Needles/分针"),
                Resources.Load<Sprite>("Clockmaker/Needles/秒针"),
            };
        }

        /// <summary>交换时清空所有在飞弹丸，避免残留。</summary>
        public void ClearShots()
        {
            for (int i = shots.Count - 1; i >= 0; i--)
            {
                if (shots[i].go != null) Destroy(shots[i].go);
            }
            shots.Clear();
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Destroy(transform.GetChild(i).gameObject);
            }
        }

        private void Update()
        {
            for (int i = shots.Count - 1; i >= 0; i--)
            {
                var s = shots[i];
                if (s.go == null) { shots.RemoveAt(i); continue; }

                s.traveled += s.speed * Tempo * Time.deltaTime;
                float offset = s.returning
                    ? Mathf.Max(0f, 2f * s.range - s.traveled)
                    : Mathf.Min(s.traveled, s.range);
                var pos = s.origin + new Vector3(s.direction.x * offset, s.direction.y * offset, 0f);
                s.go.transform.position = pos;

                // 针：素材竖直，按飞行方向转成水平；折返时翻向
                if (s.isNeedle)
                {
                    float dirAngle = Mathf.Atan2(s.direction.y, s.direction.x) * Mathf.Rad2Deg;
                    s.go.transform.rotation = Quaternion.Euler(0f, 0f, dirAngle + (s.returning ? 90f : -90f));
                }

                // 箭矢序列帧推进
                if (s.frames != null && s.frames.Length > 1)
                {
                    s.frameTimer += Time.deltaTime * Tempo;
                    while (s.frameTimer >= s.frameInterval)
                    {
                        s.frameTimer -= s.frameInterval;
                        s.frameIndex = (s.frameIndex + 1) % s.frames.Length;
                        s.sr.sprite = s.frames[s.frameIndex];
                    }
                }

                if (s.isNeedle && !s.returning && s.traveled >= s.range)
                {
                    s.returning = true;
                    if (s.trail != null)
                    {
                        var c = s.trail.startColor; c.a = 0.55f; s.trail.startColor = c;
                        var c2 = s.trail.endColor; c2.a = 0f; s.trail.endColor = c2;
                    }
                }

                bool done = s.returning ? s.traveled >= s.range * 2f : s.traveled >= s.range;
                if (done)
                {
                    // 针回到钟表师面前 → 播放接针（第三段）
                    if (s.isNeedle && s.returning && director != null)
                    {
                        var clock = director.GetActive("Clockmaker");
                        if (clock != null) clock.OnNeedleCaught();
                    }
                    Destroy(s.go);
                    shots.RemoveAt(i);
                }
            }
        }

        /// <summary>由行为树在出招时调用。facing: 1=朝右, -1=朝左。</summary>
        public void Fire(Transform owner, int facing, string charType)
        {
            Emitter e = null;
            if (emitters != null)
            {
                foreach (var em in emitters)
                {
                    if (em.characterName == charType) { e = em; break; }
                }
            }
            if (e == null) return;

            // 机械师平A：4 枚散弹，总散射角 28°（-14/-4.7/+4.7/+14），见《钟声V2》策划案
            float[] offsets = charType == "SteamMechanic"
                ? new[] { -14f, -4.7f, 4.7f, 14f }
                : new[] { 0f };
            float baseAngle = facing < 0 ? 180f : 0f;

            for (int k = 0; k < offsets.Length; k++)
            {
                float angle = baseAngle + offsets[k] * facing;
                float rad = angle * Mathf.Deg2Rad;

                var go = new GameObject("StageProjectile");
                go.transform.position = owner.position + new Vector3(e.muzzleForward * facing, e.muzzleHeight, 0f);
                go.transform.SetParent(transform, true);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sortingOrder = 30;

                var s = new Shot
                {
                    go = go, sr = sr, speed = e.speed, range = e.range,
                    origin = go.transform.position, traveled = 0f,
                    direction = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)),
                    ownerType = charType,
                };

                if (charType == "ElfRanger")
                {
                    go.transform.rotation = Quaternion.Euler(0f, 0f, angle);
                    if (arrowFrames != null && arrowFrames.Length > 0)
                    {
                        s.frames = arrowFrames; s.frameInterval = 1f / 30f; s.frameIndex = 0;
                        sr.sprite = arrowFrames[0];
                        go.transform.localScale = Vector3.one * 0.22f;
                    }
                    else { sr.sprite = bulletSprite; go.transform.localScale = Vector3.one * 0.35f; }
                    AddTrail(go, new Color(0.72f, 0.9f, 0.55f, 0.7f), new Color(0.4f, 0.6f, 0.3f, 0f), 0.05f, 0.10f);
                }
                else if (charType == "SteamMechanic")
                {
                    go.transform.rotation = Quaternion.Euler(0f, 0f, angle);
                    sr.sprite = bulletSprite;
                    go.transform.localScale = Vector3.one * 0.16f;
                    AddTrail(go, new Color(1f, 0.82f, 0.5f, 0.95f), new Color(0.78f, 0.78f, 0.8f, 0f), 0.05f);
                }
                else // Clockmaker
                {
                    s.isNeedle = true;
                    var pick = needles != null && needles[0] != null
                        ? needles[Random.Range(0, needles.Length)]
                        : bulletSprite;
                    sr.sprite = pick;
                    go.transform.localScale = Vector3.one * 0.30f;
                    go.transform.rotation = Quaternion.Euler(0f, 0f, facing < 0 ? 90f : -90f);
                    AddTrail(go, new Color(0.95f, 0.85f, 0.5f, 0.85f), new Color(0.9f, 0.7f, 0.3f, 0f), 0.04f, 0.10f);
                }

                shots.Add(s);
            }
        }

        private static Shader trailShader;
        private static Material trailMaterial;

        private void AddTrail(GameObject go, Color start, Color end, float width, float time = 0.22f)
        {
            try
            {
                if (trailShader == null)
                {
                    trailShader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                                  ?? Shader.Find("Sprites/Default")
                                  ?? Shader.Find("Unlit/Color");
                }
                if (trailShader == null) return;
                if (trailMaterial == null) trailMaterial = new Material(trailShader);
                var tr = go.AddComponent<TrailRenderer>();
                if (tr == null) return;
                // 拖尾按 tempo 缩短，弹速提高后拖尾长度才不会甩出半屏
                tr.time = time / Tempo;
                tr.startWidth = width;
                tr.endWidth = 0f;
                tr.startColor = start;
                tr.endColor = end;
                tr.material = trailMaterial;
            }
            catch (System.Exception)
            {
                // 拖尾是装饰，失败不影响弹丸本体
            }
        }

        /// <summary>程序化合成椭圆弹丸：左暗右亮的黄铜光弹。</summary>
        private static Sprite MakeBulletSprite()
        {
            int w = 20, h = 10;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color[w * h];
            const float cx = 10f, cy = 5f;
            const float rx = 9f, ry = 4f;
            var brassDark = new Color(BulletBrass.r * 0.7f, BulletBrass.g * 0.7f, BulletBrass.b * 0.7f, 1f);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = Color.clear;
                    float nx = (x + 0.5f - cx) / rx;
                    float ny = (y + 0.5f - cy) / ry;
                    if (nx * nx + ny * ny <= 1f)
                    {
                        float t = Mathf.Clamp01((x + 0.5f) / w);
                        c = Color.Lerp(brassDark, BulletCore, t);
                        if (y == 4 || y == 5) c = new Color(1f, 0.95f, 0.76f, 1f);
                    }
                    pixels[y * w + x] = c;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.1f, 0.5f), 20f);
        }
    }
}
