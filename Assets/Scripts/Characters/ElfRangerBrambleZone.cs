using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Ring.Flow;
using Ring.Maps;
using UnityEngine;

namespace Ring.Characters
{
    /// <summary>
    /// 精灵游侠超我「缚地荆棘」的地形表现与「离开即缠绕」判定。
    ///
    /// 表现：BrambleGrow（8 帧 16fps，0.5s 长出）→ BrambleIdle（6 帧 8fps 循环）
    /// → BrambleFade（3 帧 10fps，0.3s 消散）→ 销毁。
    /// 素材 876×292、PPU 292，正好是 3 格长 × 1 格宽；摆放在施法时锁定的朝向轴上。
    ///
    /// 判定：只对「曾经在范围内、之后走出矩形」的目标生效，命中即定身（默认 0.75s）；
    /// 施法者本人不受影响（规格：游侠自身穿越不受影响）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ElfRangerBrambleZone : MonoBehaviour
    {
        private const string ResourceFolder = "ElfRanger";

        /// <summary>素材画布：876×292，等于 3 格长 × 1 格宽，内容贴底边画（地面在画布底）。</summary>
        private const float CanvasWidthPixels = 876f;
        private const float CanvasHeightPixels = 292f;
        private const float PixelUnit = 292f;

        [SerializeField, Min(1f)] private float growFps = 16f;
        [SerializeField, Min(1f)] private float idleFps = 8f;
        [SerializeField, Min(1f)] private float fadeFps = 10f;
        [SerializeField, Min(0f)] private float exitRootSeconds = 0.75f;

        private Constraint grow, idle, fade;
        private SpriteRenderer spriteRenderer;
        private readonly HashSet<int> inside = new HashSet<int>();
        private readonly List<int> leaving = new List<int>(8);

        private int ownerId;
        private float lengthCells = 3f;
        private float widthCells = 1f;
        private Vector2 lengthAxis = Vector2.right;
        private float duration = 2f;

        /// <summary>
        /// 一格对应的世界单位（= 地图 <c>CellSize</c>）。地图背景按视口等比缩放，
        /// 一格通常不是 1 世界单位（本项目 25×12 的地图约 0.83），所以格数必须乘上它再摆。
        /// </summary>
        private float cellUnits = 1f;

        /// <summary>命中判定的容差：角色脚底正好压在荆棘底边上，浮点误差会让边界判定漏掉。</summary>
        private const float BoundaryEpsilon = 0.02f;

        /// <summary>要贴住的地面高度（世界 Y）。</summary>
        private float groundY;
        private Coroutine routine;

        /// <summary>
        /// 在 <paramref name="center"/> 生成一片荆棘。<paramref name="direction"/> 决定长边朝向，
        /// <paramref name="ownerId"/> 为施法者（不受缠绕）。
        /// </summary>
        public static ElfRangerBrambleZone Spawn(Vector3 center, Vector2 direction,
            float lengthCells, float widthCells, float duration, int ownerId, float unitsPerCell = 1f)
        {
            GameObject go = new GameObject("BrambleZone");
            go.transform.position = center;

            ElfRangerBrambleZone zone = go.AddComponent<ElfRangerBrambleZone>();
            zone.Init(direction, lengthCells, widthCells, duration, ownerId, unitsPerCell);
            return zone;
        }

        private void Init(Vector2 direction, float length, float width, float lifetime, int owner, float unitsPerCell = 1f)
        {
            lengthCells = Mathf.Max(0.5f, length);
            widthCells = Mathf.Max(0.5f, width);
            duration = Mathf.Max(0.2f, lifetime);
            ownerId = owner;
            cellUnits = unitsPerCell > 0f ? unitsPerCell : 1f;

            if (direction.sqrMagnitude > 0.0001f)
            {
                lengthAxis = direction.normalized;
            }

            // 地面线：优先用当前地图的地面顶面（横版里角色脚底落在那里），
            // 取不到时退回施法落点的 Y（调用方给的就是鼠标落点，通常正好在脚下）。
            groundY = transform.position.y;
            BattleMapPresenter presenter = FindAnyObjectByType<BattleMapPresenter>();
            if (presenter != null && presenter.HasGroundSurface)
            {
                groundY = presenter.CurrentGroundSurfaceY;
            }

            // 素材是一张「内容贴底边、向上生长」的竖画布。整体转 180° 会把贴图倒过来，
            // 长出帧也会变成从上往下掉，所以超出 ±90° 的朝向只做水平镜像，不再整张转 180°。
            float angle = Mathf.Atan2(lengthAxis.y, lengthAxis.x) * Mathf.Rad2Deg;
            bool mirror = angle > 90f || angle < -90f;
            if (mirror)
            {
                angle -= Mathf.Sign(angle) * 180f;
            }

            transform.rotation = Quaternion.Euler(0f, 0f, angle);

            LoadFrames();
            EnsureRenderer();

            if (spriteRenderer != null)
            {
                spriteRenderer.flipX = mirror;
            }

            // 先摆好位置再换贴图：旋转绕 Z 轴，只有 Y 方向下沉，两者不会互相影响。
            if (spriteRenderer != null && grow.frames.Length > 0)
            {
                SetSprite(grow.frames[0]);
            }

            routine = StartCoroutine(PlaySequence());
        }

        private void Update()
        {
            // 逐帧刷新「谁在荆棘里」，离开者立刻结算缠绕。
            CharacterInstance[] all = FindObjectsByType<CharacterInstance>(FindObjectsInactive.Exclude);
            leaving.Clear();

            for (int i = 0; i < all.Length; i++)
            {
                CharacterInstance candidate = all[i];
                if (candidate == null || candidate.IsDead || candidate.Id == ownerId)
                {
                    continue;
                }

                if (candidate.Participant != null && !candidate.Participant.IsInPlay)
                {
                    continue;
                }

                bool inZone = Contains(candidate.transform.position);
                if (inZone)
                {
                    inside.Add(candidate.Id);
                }
                else if (inside.Contains(candidate.Id))
                {
                    inside.Remove(candidate.Id);
                    leaving.Add(candidate.Id);
                }
            }

            for (int i = 0; i < leaving.Count; i++)
            {
                CharacterInstance victim = FindById(all, leaving[i]);
                if (victim != null && !victim.IsDead && exitRootSeconds > 0f)
                {
                    victim.ApplyRoot(exitRootSeconds);
                }
            }
        }

        private bool Contains(Vector3 worldPosition)
        {
            Vector2 offset = (Vector2)(worldPosition - transform.position);
            float along = Mathf.Abs(Vector2.Dot(offset, lengthAxis));
            float across = Mathf.Abs(Vector2.Dot(offset, new Vector2(-lengthAxis.y, lengthAxis.x)));
            return along <= lengthCells * cellUnits * 0.5f
                && across <= widthCells * cellUnits * 0.5f + BoundaryEpsilon;
        }

        private static CharacterInstance FindById(CharacterInstance[] all, int id)
        {
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].Id == id)
                {
                    return all[i];
                }
            }

            return null;
        }

        private IEnumerator PlaySequence()
        {
            float growTime = 1f / Mathf.Max(1f, growFps);
            for (int i = 0; i < grow.frames.Length; i++)
            {
                SetSprite(grow.frames[i]);
                yield return new WaitForSeconds(growTime);
            }

            // 保持段：扣掉长出与消散的时间，剩余时长循环播放 idle。
            float tail = fade.frames.Length / Mathf.Max(1f, fadeFps);
            float holdSeconds = Mathf.Max(0f, duration - grow.frames.Length / Mathf.Max(1f, growFps) - tail);
            float idleTime = 1f / Mathf.Max(1f, idleFps);
            float elapsed = 0f;
            int index = 0;

            while (elapsed < holdSeconds && idle.frames.Length > 0)
            {
                SetSprite(idle.frames[index]);
                index = (index + 1) % idle.frames.Length;
                elapsed += idleTime;
                yield return new WaitForSeconds(idleTime);
            }

            float fadeTime = 1f / Mathf.Max(1f, fadeFps);
            for (int i = 0; i < fade.frames.Length; i++)
            {
                SetSprite(fade.frames[i]);
                yield return new WaitForSeconds(fadeTime);
            }

            routine = null;
            Destroy(gameObject);
        }

        /// <summary>
        /// 摆放缩放与贴地位置。
        ///
        /// 荆棘素材是「地面贴底边」画布（876×292，长出的 8 帧内容只在底部一小条、逐帧往上长）。
        /// 有三个坑，都在这里一次性解决：
        /// 1）不能用精灵自己的 bounds 算缩放——长出第 0 帧与消散最后帧像素极少，Unity 会把它们
        ///    压成 1×1 世界单位，按那个尺寸缩，整片荆棘会瞬间缩成一条线。统一用满画布 3×1。
        /// 2）横向 = 技能长度格数、纵向 = 技能宽度格数，与 <see cref="Contains"/> 的判定同口径。
        /// 3）画布内容贴底边，按中心 pivot 摆会把整片荆棘顶到地面以上半格（看起来像飘在空中），
        ///    所以整片下沉半格，让画布底边落在地面线上。
        /// </summary>
        private void AlignToGround()
        {
            if (spriteRenderer == null || spriteRenderer.sprite == null)
            {
                return;
            }

            // 满画布尺寸（876×292 ÷ PPU 292 = 3 × 1 世界单位）。
            float fullWidth = CanvasWidthPixels / PixelUnit;
            float fullHeight = CanvasHeightPixels / PixelUnit;

            // 技能定义里的格数是「地图格」，一格 = cellUnits 世界单位（本项目约 0.83），
            // 直接用格数当世界单位会整体偏大，所以先换算成世界尺寸再摊到画布上。
            float worldLength = lengthCells * cellUnits;
            float worldWidth = widthCells * cellUnits;

            float scaleX = worldLength / Mathf.Max(0.01f, fullWidth);
            float scaleY = worldWidth / Mathf.Max(0.01f, fullHeight);

            transform.localScale = new Vector3(scaleX, scaleY, 1f);

            // 画布底边对齐地面：内容贴底边往上长，下沉半个画布高后底边正好落在地面线上。
            Vector3 position = transform.position;
            position.y = groundY + worldWidth * 0.5f;
            transform.position = position;
        }

        private void SetSprite(Sprite sprite)
        {
            if (spriteRenderer != null && sprite != null)
            {
                spriteRenderer.sprite = sprite;
                AlignToGround();
            }
        }

        private void EnsureRenderer()
        {
            spriteRenderer = GetComponent<SpriteRenderer>();
            if (spriteRenderer == null)
            {
                spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
            }

            // 地形压在地图之上、角色之下。
            spriteRenderer.sortingOrder = 2;
            spriteRenderer.color = Color.white;
        }

        private void LoadFrames()
        {
            Sprite[] all = Resources.LoadAll<Sprite>(ResourceFolder);
            if (all == null || all.Length == 0)
            {
                Debug.LogWarning("[游侠动画] 荆棘地形没找到 Sprite，将不可见。", this);
                grow = idle = fade = Constraint.Empty;
                return;
            }

            grow = new Constraint(Filter(all, "BrambleGrow_"), CanvasWidthPixels, CanvasHeightPixels);
            idle = new Constraint(Filter(all, "BrambleIdle_"), CanvasWidthPixels, CanvasHeightPixels);
            fade = new Constraint(Filter(all, "BrambleFade_"), CanvasWidthPixels, CanvasHeightPixels);
        }

        private static Sprite[] Filter(Sprite[] all, string suffixPrefix)
        {
            string prefix = ResourceFolder + "_" + suffixPrefix;
            return all
                .Where(s => s != null && s.name.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(s => s.name, StringComparer.Ordinal)
                .ToArray();
        }

        private void OnDestroy()
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }
        }

        /// <summary>
        /// 一组序列帧 + 这组画的「满画布尺寸」（世界单位）。
        /// 单独存画布尺寸是因为空帧（长出第 0 帧、消散最后一帧）的 bounds 会被 Unity 压成 1px，
        /// 用它算缩放会把整片荆棘缩成一条线。
        /// </summary>
        private readonly struct Constraint
        {
            public static readonly Constraint Empty = new Constraint(Array.Empty<Sprite>(), 3f, 1f);

            public readonly Sprite[] frames;
            public readonly Vector2 canvasWorldSize;

            public Constraint(Sprite[] frames, float canvasWidthPixels, float canvasHeightPixels)
            {
                this.frames = frames ?? Array.Empty<Sprite>();
                canvasWorldSize = new Vector2(canvasWidthPixels / PixelUnit, canvasHeightPixels / PixelUnit);
            }
        }
    }
}
