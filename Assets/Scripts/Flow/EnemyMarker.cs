using Ring.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Ring.Flow
{
    /// <summary>
    /// 人机头顶的「敌人 N」白字标记：与 <see cref="PlayerMarker"/> 同一个位置、同一套跟随逻辑，
    /// 只是玩家用倒三角图，敌人用文字区分是哪一个。
    ///
    /// 为什么用 World Space Canvas 而不是 SpriteRenderer：
    /// 文本内容运行时才知道（敌人 1/2/3/4），没法预烘成图；uGUI Text 能直接改字符串，
    /// 且与 HUD 共用同一套中文字体（<see cref="UiBuilder.GetFont"/>），不会出现方框。
    ///
    /// 为什么是独立子物体（不挂 Visual 下）：与 PlayerMarker 同理——
    /// 1) 不吃 flipX，转身时文字不会镜像；
    /// 2) 不吃序列帧每帧改写的 localScale，换形象/翻滚不会把文字拉歪；
    /// 3) 跳跃位移由 <c>CombatBody.JumpHeight</c> 单独叠加。
    ///
    /// 高度直接复用 <see cref="PlayerMarker.DefaultHeadHeight"/>，两个标记在同一条高度线上。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/敌人标记 EnemyMarker")]
    public sealed class EnemyMarker : MonoBehaviour
    {
        private const string LabelChildName = "EnemyLabel";

        [Header("文本")]
        [Tooltip("编号格式，{0} 替换成敌人序号。")]
        [SerializeField] private string textFormat = "敌人{0}";
        [SerializeField] private Color textColor = Color.white;
        [SerializeField, Min(1)] private int fontSize = 32;
        [Tooltip("黑色描边：亮地面/浅色背景上白字也能看清。")]
        [SerializeField] private bool useOutline = true;
        [SerializeField] private Color outlineColor = new Color(0f, 0f, 0f, 0.85f);

        [Header("尺寸（Canvas 像素）")]
        [SerializeField] private Vector2 labelSize = new Vector2(240f, 80f);
        [Tooltip("1 Canvas 像素 = 多少世界单位。")]
        [SerializeField, Min(0.0001f)] private float canvasScale = 0.01f;

        [Header("排序")]
        [SerializeField] private string sortingLayerName = "Default";
        [Tooltip("必须高于角色的 10 / 5，否则会被身体挡住。")]
        [SerializeField] private int sortingOrder = 30;

        [Header("位置")]
        [Tooltip("文字中心相对角色脚底的高度；与玩家三角共用同一个默认值。")]
        [SerializeField, Min(0f)] private float headHeight = PlayerMarker.DefaultHeadHeight;
        [Tooltip("开：跳跃时标记跟着抬。")]
        [SerializeField] private bool followJump = true;

        [Header("动效")]
        [Tooltip("上下浮动幅度（世界单位）；0 = 完全静止。")]
        [SerializeField, Min(0f)] private float bobAmplitude = 0.025f;
        [SerializeField, Min(0f)] private float bobSpeed = 2.2f;

        private Canvas labelCanvas;
        private Text labelText;
        private CharacterInstance owner;
        private CombatBody body;
        private int enemyNumber = 1;

        private void Awake()
        {
            EnsureLabel();
            Rebind();
        }

        /// <summary>形象重建（初始化、PromoteToPlayer）之后由 CharacterInstance 调用，重新抓引用。</summary>
        public void Rebind()
        {
            owner = GetComponent<CharacterInstance>();
            body = GetComponent<CombatBody>();
            ApplyText();
        }

        /// <summary>由 MatchSpawner 按非玩家出场顺序分配 1、2、3…；0 表示不显示。</summary>
        public void Configure(int number)
        {
            enemyNumber = Mathf.Max(0, number);
            ApplyText();
        }

        private void LateUpdate()
        {
            if (labelCanvas == null)
            {
                return;
            }

            if (owner != null && owner.IsDead)
            {
                labelCanvas.enabled = false;
                return;
            }

            labelCanvas.enabled = true;
            EnsureCamera();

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

            Transform labelTransform = labelCanvas.transform;
            labelTransform.localPosition = new Vector3(0f, headHeight + jump + bob, 0f);
            labelTransform.localRotation = Quaternion.identity;

            // 父级若带缩放（地图根节点 scale 0.833），把 Canvas 的反向缩掉，
            // 保证文字世界尺寸恒定；位置仍走 localPosition，所以对齐关系不变。
            float parentScale = transform.lossyScale.x;
            float scale = parentScale > 0.0001f ? canvasScale / parentScale : canvasScale;
            labelTransform.localScale = new Vector3(scale, scale, 1f);
        }

        private void EnsureLabel()
        {
            if (labelText != null)
            {
                return;
            }

            Transform existing = transform.Find(LabelChildName);
            GameObject go;
            if (existing != null)
            {
                go = existing.gameObject;
            }
            else
            {
                go = new GameObject(LabelChildName);
                go.transform.SetParent(transform, false);
            }

            labelCanvas = go.GetComponent<Canvas>();
            if (labelCanvas == null)
            {
                labelCanvas = go.AddComponent<Canvas>();
            }

            labelCanvas.renderMode = RenderMode.WorldSpace;
            labelCanvas.sortingLayerName = sortingLayerName;
            labelCanvas.sortingOrder = sortingOrder;

            var rect = go.GetComponent<RectTransform>();
            if (rect == null)
            {
                rect = go.AddComponent<RectTransform>();
            }

            rect.sizeDelta = labelSize;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.localScale = new Vector3(canvasScale, canvasScale, 1f);

            labelText = go.GetComponent<Text>();
            if (labelText == null)
            {
                labelText = go.AddComponent<Text>();
            }

            labelText.font = UiBuilder.GetFont();
            labelText.fontSize = fontSize;
            labelText.color = textColor;
            labelText.alignment = TextAnchor.MiddleCenter;
            labelText.horizontalOverflow = HorizontalWrapMode.Overflow;
            labelText.verticalOverflow = VerticalWrapMode.Overflow;
            labelText.raycastTarget = false;

            var textRect = labelText.rectTransform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            Outline outline = go.GetComponent<Outline>();
            if (useOutline)
            {
                if (outline == null)
                {
                    outline = go.AddComponent<Outline>();
                }

                outline.effectColor = outlineColor;
                outline.effectDistance = new Vector2(1.5f, -1.5f);
            }
            else if (outline != null)
            {
                outline.enabled = false;
            }

            EnsureCamera();
            ApplyText();
        }

        private void EnsureCamera()
        {
            if (labelCanvas == null || labelCanvas.worldCamera != null)
            {
                return;
            }

            Camera main = Camera.main;
            if (main != null)
            {
                labelCanvas.worldCamera = main;
            }
        }

        private void ApplyText()
        {
            if (labelText == null)
            {
                return;
            }

            labelText.text = string.Format(textFormat, enemyNumber);
        }
    }
}
