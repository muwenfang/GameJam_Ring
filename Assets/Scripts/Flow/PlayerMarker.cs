using UnityEngine;

namespace Ring.Flow
{
    /// <summary>
    /// 玩家头顶的倒三角标记：用来一眼区分「玩家」与「人机 / B12 复制体」。
    ///
    /// 角色是 MatchSpawner 运行时 new 出来的（没有预制体），所以标记也只能运行时挂：
    /// <see cref="CharacterInstance.BuildVisual"/> 末尾只给 <c>IsPlayer</c> 的实例加这个组件，
    /// 人机与复制体的 <c>IsPlayer</c> 都是 false，不会挂。
    ///
    /// 标记是独立子物体（不挂在 JumpOffset/Visual 下）：
    /// 1) 不吃角色的 flipX —— 转身时三角形不会镜像；
    /// 2) 不吃序列帧每帧改写的 localScale —— 换形象、闪避翻滚都不会被拉歪；
    /// 3) 跳跃位移由 <c>CombatBody.JumpHeight</c> 单独叠加（见 <c>followJump</c>）。
    ///
    /// 高度用固定值而不是读渲染包围盒：五套素材的画布留白差异很大（剑士 256×240、
    /// 斯巴达 1536×1536、钟表师 640×1024），包围盒顶边会飘到头顶上方 1 个单位以上。
    /// 五个人设的实际身高是 1.33~1.48，<c>headHeight</c> 取 1.62（= 三角形中心）时
    /// 尖端（再往下半个三角形高）落在 1.47 左右，正好贴住所有人的头顶。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/玩家标记 PlayerMarker")]
    public sealed class PlayerMarker : MonoBehaviour
    {
        private const string DefaultResourcePath = "PlayerMarker";
        private const string MarkerChildName = "MarkerVisual";

        /// <summary>
        /// 标记中心相对角色脚底的高度（世界单位）。敌人文字标记（<see cref="EnemyMarker"/>）
        /// 也取这个值，保证「同一个位置」——两个标记永远在同一高度线上。
        /// </summary>
        public const float DefaultHeadHeight = 1.62f;

        [Header("外观")]
        [Tooltip("留空时从 Resources/PlayerMarker 加载（切好的倒三角）。")]
        [SerializeField] private Sprite markerSprite;
        [SerializeField, Min(0.05f)] private float markerScale = 0.72f;
        [SerializeField] private Color tint = Color.white;
        [SerializeField] private string sortingLayerName = "Default";
        [Tooltip("必须高于玩家的 10，否则会被角色挡住。")]
        [SerializeField] private int sortingOrder = 20;

        [Header("位置")]
        [Tooltip("三角形中心相对角色脚底的高度（世界单位）。尖端比它低半个三角形高。")]
        [SerializeField, Min(0f)] private float headHeight = DefaultHeadHeight;
        [Tooltip("开：跳跃时标记跟着抬。")]
        [SerializeField] private bool followJump = true;

        [Header("动效")]
        [Tooltip("上下浮动幅度（世界单位）；0 = 完全静止。")]
        [SerializeField, Min(0f)] private float bobAmplitude = 0.025f;
        [SerializeField, Min(0f)] private float bobSpeed = 2.2f;

        private SpriteRenderer markerRenderer;
        private CharacterInstance owner;
        private CombatBody body;
        private bool spriteWarned;

        private void Awake()
        {
            EnsureRenderer();
            Rebind();
        }

        /// <summary>
        /// 形象重建（初始化、PromoteToPlayer）之后由 CharacterInstance 调用，重新抓引用。
        /// </summary>
        public void Rebind()
        {
            owner = GetComponent<CharacterInstance>();
            body = GetComponent<CombatBody>();
        }

        private void LateUpdate()
        {
            if (markerRenderer == null)
            {
                return;
            }

            if (owner != null && owner.IsDead)
            {
                markerRenderer.enabled = false;
                return;
            }

            markerRenderer.enabled = true;
            EnsureSprite();

            float jump = 0f;
            if (followJump && body != null)
            {
                jump = body.JumpHeight * body.UnitsPerCell;
            }

            float bob = 0f;
            if (bobAmplitude > 0f)
            {
                bob = Mathf.Sin(Time.time * bobSpeed) * bobAmplitude;
            }

            Transform markerTransform = markerRenderer.transform;
            markerTransform.localPosition = new Vector3(0f, headHeight + jump + bob, 0f);
            markerTransform.localRotation = Quaternion.identity;
            markerTransform.localScale = new Vector3(markerScale, markerScale, 1f);
        }

        private void EnsureRenderer()
        {
            if (markerRenderer != null)
            {
                return;
            }

            Transform existing = transform.Find(MarkerChildName);
            if (existing != null)
            {
                markerRenderer = existing.GetComponent<SpriteRenderer>();
            }

            if (markerRenderer == null)
            {
                var go = new GameObject(MarkerChildName);
                go.transform.SetParent(transform, false);
                markerRenderer = go.AddComponent<SpriteRenderer>();
            }

            markerRenderer.sortingLayerName = sortingLayerName;
            markerRenderer.sortingOrder = sortingOrder;
            markerRenderer.color = tint;
            EnsureSprite();
        }

        private void EnsureSprite()
        {
            if (markerRenderer == null)
            {
                return;
            }

            if (markerSprite == null)
            {
                markerSprite = Resources.Load<Sprite>(DefaultResourcePath);
            }

            if (markerSprite == null)
            {
                if (!spriteWarned)
                {
                    spriteWarned = true;
                    Debug.LogWarning(
                        "[玩家标记] 找不到 Sprite：Resources/" + DefaultResourcePath
                        + "（检查图片 Texture Type 是否为 Sprite (2D and UI)）。", this);
                }

                return;
            }

            if (markerRenderer.sprite != markerSprite)
            {
                markerRenderer.sprite = markerSprite;
            }
        }
    }
}
