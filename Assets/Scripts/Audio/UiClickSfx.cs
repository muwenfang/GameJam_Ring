using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Ring.Audio
{
    /// <summary>
    /// 给按钮挂一下「界面点击音」。挂在按钮自己身上，点一次响一次。
    ///
    /// 两种用法：
    /// - 手搭界面时直接把这个组件加到按钮上（Inspector 里拖，符合项目「界面自己搭」的约定）；
    /// - 懒得一个个加：<see cref="InstallAll"/> 会扫一遍整棵界面树自动补，
    ///   HUD（<c>HudCanvas</c>）里的战斗按钮会被跳过 —— 那些按钮对应技能/攻击，已有各自的动作音，
    ///   再叠一层点击音反而糊。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("钟声/界面点击音 UiClickSfx")]
    public sealed class UiClickSfx : MonoBehaviour
    {
        /// <summary>这些 Canvas 下的按钮不自动挂点击音（战斗 HUD 的操作按钮）。</summary>
        private static readonly string[] IgnoredCanvasNames = { "HudCanvas" };

        private static readonly List<Button> Buffer = new List<Button>(64);

        [SerializeField]
        [Range(0f, 1f)]
        [Tooltip("点击音相对音量；界面音不宜盖过战斗音效。")]
        private float volumeScale = 0.7f;

        private Button button;

        /// <summary>给 root 下（含未激活）所有按钮补点击音；已挂的跳过。返回本次新增数量。</summary>
        public static int InstallAll(Transform root)
        {
            if (root == null)
            {
                return 0;
            }

            Buffer.Clear();
            root.GetComponentsInChildren(true, Buffer);
            int added = 0;
            for (int i = 0; i < Buffer.Count; i++)
            {
                Button candidate = Buffer[i];
                if (candidate == null
                    || candidate.GetComponent<UiClickSfx>() != null
                    || IsInIgnoredCanvas(candidate.transform))
                {
                    continue;
                }

                candidate.gameObject.AddComponent<UiClickSfx>();
                added++;
            }

            Buffer.Clear();
            return added;
        }

        private static bool IsInIgnoredCanvas(Transform node)
        {
            for (Transform t = node; t != null; t = t.parent)
            {
                Canvas canvas = t.GetComponent<Canvas>();
                if (canvas == null)
                {
                    continue;
                }

                for (int i = 0; i < IgnoredCanvasNames.Length; i++)
                {
                    if (string.Equals(t.name, IgnoredCanvasNames[i], System.StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                return false;
            }

            return false;
        }

        private void Awake()
        {
            button = GetComponent<Button>();
            if (button != null)
            {
                button.onClick.AddListener(PlayClick);
            }
        }

        private void OnDestroy()
        {
            if (button != null)
            {
                button.onClick.RemoveListener(PlayClick);
            }
        }

        private void PlayClick()
        {
            SfxPlayer.Play(SfxCue.UiClick, volumeScale);
        }
    }
}
