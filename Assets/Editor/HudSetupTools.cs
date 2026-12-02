using Ring.Abilities;
using Ring.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Ring.EditorTools
{
    /// <summary>
    /// 把战斗 HUD 落成场景里的真实物体，方便在 Hierarchy / Inspector 里自由改。
    ///
    /// 为什么要这个菜单：运行时用代码搭 UI 只解决了「有界面」，改位置配色还得回来改代码；
    /// 生成一次之后，左右两块、中间倒计时、五个技能槽都是普通 GameObject + RectTransform，
    /// 拖动、改颜色、换字体、加图标都能直接在编辑器里做，代码只在运行时负责填数值。
    ///
    /// 圆角与虚线描边是运行时按实际像素尺寸生成的（<see cref="HudSprites"/>），
    /// 所以编辑器里看到的是直角矩形，按 Play 才会变成设计稿那样；自己给 Image 指定贴图就不会被覆盖。
    /// </summary>
    public static class HudSetupTools
    {
        private const string HudCanvasName = "HudCanvas";
        private const string HudRootName = "BattleHud";

        /// <summary>HUD 画布的层级：压住 battleCanvas（0），但低于 RingCanvas 的结算面板（100）与设置面板（300）。</summary>
        private const int HudSortingOrder = 90;

        [MenuItem("钟声/界面/生成战斗 HUD（场景）", false, 40)]
        private static void CreateHudInScene()
        {
            BattleHud existing = Object.FindObjectOfType<BattleHud>(true);
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                EditorUtility.DisplayDialog(
                    "已经有一套 HUD",
                    "场景里已经存在 BattleHud（" + existing.name + "）。\n"
                    + "重复生成会出现两套血条，所以这次没有新建。要重做请先用「删除战斗 HUD（场景）」。",
                    "知道了");
                return;
            }

            Canvas canvas = CreateCanvas();
            Undo.RegisterCreatedObjectUndo(canvas.gameObject, "生成战斗 HUD");

            BattleHud hud = BattleHudBuilder.Build(canvas.transform, HudRootName);
            hud.gameObject.SetActive(true);

            WireController(hud);

            EditorSceneManager.MarkSceneDirty(canvas.gameObject.scene);
            Selection.activeGameObject = hud.gameObject;

            Debug.Log(
                "[HUD] 已在场景里生成 " + HudCanvasName + " / " + HudRootName
                + "（Sorting Order " + HudSortingOrder + "）。"
                + "左右两块与中间的引用已经自动填好，之后可以直接改位置/配色/字号。\n"
                + "圆角与虚线框在按 Play 时生成；想换成自己的美术图，给对应 Image 指定 Sprite 即可（不会被覆盖）。",
                hud);
        }

        [MenuItem("钟声/界面/删除战斗 HUD（场景）", false, 41)]
        private static void RemoveHudFromScene()
        {
            BattleHud hud = Object.FindObjectOfType<BattleHud>(true);
            if (hud == null)
            {
                Debug.Log("[HUD] 场景里没有 BattleHud，无需删除。");
                return;
            }

            // HUD 一般挂在自己生成的画布下；连着画布一起删，免得留一个空 Canvas。
            Canvas canvas = hud.GetComponentInParent<Canvas>();
            bool deleteWholeCanvas = canvas != null && canvas.name == HudCanvasName;
            GameObject target = deleteWholeCanvas ? canvas.gameObject : hud.gameObject;

            Undo.DestroyObjectImmediate(target);

            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Debug.Log("[HUD] 已删除场景里的战斗 HUD。运行时仍会自动兜底搭一套默认布局。");
        }

        [MenuItem("钟声/界面/补建 HUD 地图说明（场景）", false, 43)]
        private static void CreateMapInfoInScene()
        {
            BattleHud hud = Object.FindObjectOfType<BattleHud>(true);
            if (hud == null)
            {
                Debug.LogWarning("[HUD] 场景里没有 BattleHud，先用「钟声 / 界面 / 生成战斗 HUD（场景）」。");
                return;
            }

            var so = new SerializedObject(hud);
            SerializedProperty property = so.FindProperty("mapInfo");
            if (property != null && property.objectReferenceValue != null)
            {
                Selection.activeObject = property.objectReferenceValue;
                Debug.Log("[HUD] mapInfo 已经指定：" + property.objectReferenceValue.name + "，没有重复创建。", hud);
                return;
            }

            Transform parent = ResolveCenterParent(hud, so);
            if (parent == null)
            {
                Debug.LogWarning("[HUD] 找不到倒计时所在的 Center 节点，无法定位地图说明。", hud);
                return;
            }

            if (parent.Find("MapInfo") != null)
            {
                Debug.LogWarning("[HUD] " + parent.name + " 下已经有 MapInfo，直接拖进 mapInfo 字段即可。", hud);
                return;
            }

            var go = new GameObject("MapInfo", typeof(RectTransform), typeof(Text));
            Undo.RegisterCreatedObjectUndo(go, "补建 HUD 地图说明");
            Undo.SetTransformParent(go.transform, parent, "补建 HUD 地图说明");

            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(230f, 44f);
            rect.anchoredPosition = new Vector2(0f, MapInfoTop(so, parent));

            var text = go.GetComponent<Text>();
            text.font = UiBuilder.GetFont();
            text.fontSize = 15;
            text.color = new Color(0.86f, 0.91f, 0.98f, 0.92f);
            text.alignment = TextAnchor.UpperCenter;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.text = "地图 · 机制";

            var outline = go.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            if (property != null)
            {
                property.objectReferenceValue = text;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            EditorSceneManager.MarkSceneDirty(go.scene);
            Selection.activeGameObject = go;
            Debug.Log("[HUD] 已在 " + parent.name + " 下补建 MapInfo，运行时按当前区域填「地图 · 机制」，换图自动换字。", hud);
        }

        /// <summary>倒计时那一层：优先用 bellBadge 的父节点，其次按名字找 Center。</summary>
        private static Transform ResolveCenterParent(BattleHud hud, SerializedObject so)
        {
            SerializedProperty badge = so.FindProperty("bellBadge");
            var badgeImage = badge != null ? badge.objectReferenceValue as Image : null;
            if (badgeImage != null && badgeImage.transform.parent != null)
            {
                return badgeImage.transform.parent;
            }

            Transform found = hud.transform.Find("Center");
            return found != null ? found : hud.transform;
        }

        /// <summary>纵向位置：有回合行就贴它下面，没有就贴底牌下沿（与 BattleHud.MapInfoTop 同口径）。</summary>
        private static float MapInfoTop(SerializedObject so, Transform parent)
        {
            const float gap = 4f;

            SerializedProperty round = so.FindProperty("roundValue");
            var roundText = round != null ? round.objectReferenceValue as Text : null;
            RectTransform roundRect = roundText != null ? roundText.rectTransform : null;
            if (roundRect != null && roundRect.parent == parent)
            {
                return roundRect.anchoredPosition.y - roundRect.sizeDelta.y - gap;
            }

            SerializedProperty badge = so.FindProperty("bellBadge");
            var badgeImage = badge != null ? badge.objectReferenceValue as Image : null;
            RectTransform badgeRect = badgeImage != null ? badgeImage.rectTransform : null;
            if (badgeRect != null && badgeRect.parent == parent)
            {
                return badgeRect.anchoredPosition.y - badgeRect.sizeDelta.y - gap;
            }

            return -(112f + gap);
        }

        [MenuItem("钟声/界面/校验 HUD 接线", false, 42)]
        private static void ValidateHud()
        {
            BattleHud hud = Object.FindObjectOfType<BattleHud>(true);
            if (hud == null)
            {
                Debug.LogWarning(
                    "[HUD] 场景里没有 BattleHud。运行时会自动搭一套兜底布局；"
                    + "想手工调界面就用菜单「钟声 / 界面 / 生成战斗 HUD（场景）」。");
                return;
            }

            Undo.RecordObject(hud, "校验 HUD 接线");
            var missing = new System.Collections.Generic.List<string>();

            SerializedObject so = new SerializedObject(hud);
            CheckProperty(so, "playerName", missing);
            CheckProperty(so, "playerBarFill", missing);
            CheckProperty(so, "playerTraitRow", missing);
            CheckProperty(so, "opponentName", missing);
            CheckProperty(so, "opponentBarFill", missing);
            CheckProperty(so, "opponentTraitRow", missing);
            CheckProperty(so, "bellValue", missing);
            CheckProperty(so, "roundValue", missing);

            var tooFewSlots = new System.Collections.Generic.List<string>();
            CheckSlotRow(so, "playerTraitRow", "玩家", tooFewSlots);
            CheckSlotRow(so, "opponentTraitRow", "对手", tooFewSlots);

            CheckMapInfo(so);

            if (missing.Count == 0 && tooFewSlots.Count == 0)
            {
                Debug.Log("[HUD] 接线完整：玩家/对手血条、五个技能槽、倒计时与回合数都已指定。", hud);
                return;
            }

            if (missing.Count > 0)
            {
                Debug.LogWarning(
                    "[HUD] 以下字段为空（留空时运行时会按名字在子物体里找，找不到就不显示）："
                    + string.Join("、", missing), hud);
            }

            if (tooFewSlots.Count > 0)
            {
                Debug.LogWarning(
                    "[HUD] 技能槽格不足 5 个：" + string.Join("；", tooFewSlots)
                    + "。运行时会把缺的格子补出来（沿用第 1 格的尺寸），但编辑器里看不到；"
                    + "想手工调就在场景里复制一个格子改成第 5 格。", hud);
            }
        }

        /// <summary>
        /// 倒计时下方的地图机制说明是可选零件：没拖引用时会按名字找 `MapInfo`，
        /// 再找不到就运行时补建。这里只提示一句，不算「接线缺失」。
        /// </summary>
        private static void CheckMapInfo(SerializedObject so)
        {
            SerializedProperty show = so.FindProperty("showMapInfo");
            if (show != null && !show.boolValue)
            {
                return;
            }

            SerializedProperty property = so.FindProperty("mapInfo");
            if (property != null && property.objectReferenceValue != null)
            {
                return;
            }

            Debug.Log("[HUD] 没有 MapInfo 文本：运行时会在倒计时下方补建一行「地图 · 机制」。"
                + "想自己调位置 / 字号，用菜单「钟声 / 界面 / 补建 HUD 地图说明（场景）」，"
                + "或手搭一个 Text 命名 MapInfo 再拖进 mapInfo 字段。");
        }

        /// <summary>槽位数固定是 <see cref="AbilitySlots.Count"/>（特质/普攻/本我/自我/超我），格子少了给个提示。</summary>
        private static void CheckSlotRow(SerializedObject so, string propertyName, string side, System.Collections.Generic.List<string> tooFewSlots)
        {
            SerializedProperty property = so.FindProperty(propertyName);
            RectTransform row = property != null ? property.objectReferenceValue as RectTransform : null;
            if (row == null)
            {
                return;
            }

            if (row.childCount < AbilitySlots.Count)
            {
                tooFewSlots.Add(side + " " + propertyName + " 只有 " + row.childCount + " 格");
            }
        }

        private static void CheckProperty(SerializedObject so, string name, System.Collections.Generic.List<string> missing)
        {
            SerializedProperty property = so.FindProperty(name);
            if (property == null || property.objectReferenceValue == null)
            {
                missing.Add(name);
            }
        }

        // ---------- 内部 ----------

        private static Canvas CreateCanvas()
        {
            var go = new GameObject(
                HudCanvasName,
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));

            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = HudSortingOrder;

            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            return canvas;
        }

        /// <summary>把 GameUiController 的 battleHud 引用填上，免得它再去场景里找。</summary>
        private static void WireController(BattleHud hud)
        {
            GameUiController controller = Object.FindObjectOfType<GameUiController>(true);
            if (controller == null)
            {
                return;
            }

            SerializedObject so = new SerializedObject(controller);
            SerializedProperty property = so.FindProperty("battleHud");
            if (property == null || property.objectReferenceValue != null)
            {
                return;
            }

            property.objectReferenceValue = hud;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(controller);
        }
    }
}
