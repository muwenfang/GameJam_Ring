#if UNITY_EDITOR
// 菜单：钟声 / 地图 / ...
// 一次性在「当前打开的场景」里搭好六张地图根节点（背景 + 碰撞地面）并自动连线。
//
// 设计约束（与项目既有约定一致）：
// - 只在编辑器里、由用户点菜单触发；生成的是持久化场景物体，用户可在 Inspector 里随便改。
// - 运行时代码零 new GameObject / 零 Instantiate / 零 Resources.Load：贴图在编辑器里赋值并序列化。
// - 不碰角色、输入、钟声、技能、UI 层级；只创建地图物体与三条 Inspector 连线。
using System;
using System.IO;
using System.Linq;
using Ring.Maps;
using Ring.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class MapSceneSetupTools
{
    private const string MapRoot = "Assets/MapKit/Maps/";
    private const string ContainerName = "BattleMaps";
    private const string PresenterObjectName = "BattleMapPresenter";
    private const string BackgroundChildName = "BG_背景";
    private const string GroundChildName = "Ground_地面25格";

    // ---- 设计网格（与 Assets/MapKit/Resources/MapKit/map_config.json 一致）----
    // 六张背景图统一 1600×768、textureType=8(Sprite)、PPU=64、pivot=(0.5,0.5)
    //   → sprite 原始尺寸正好 25 × 12 世界单位；
    // grid: cols=25, rows=12, tileUnits=1；地面只有最底 1 行
    //   （ForestFireflies.groundHeight=1「地面高度（格，从背景底边算起）」、
    //    ForestMechanic.groundSurfaceY=1、SteamMechanic 的 25 个井盖格）。
    // 因此「地图图片中的地面」= 图片最底部 1/12 高度的那条带，碰撞地面只有这一层、不是全屏。
    //
    // 具体缩放与位置一律由 MapScreenFitter 按「相机视口」计算（cover 等比缩放：
    // 不变形、不留黑边，超出视口的部分由屏幕裁掉）。这里只留生成时的兜底数值，
    // 避免相机缺失时出现旧版那种 x/y 不等比的拉伸。
    private const float DesignCols = 25f;
    private const float DesignRows = 12f;
    private const float GroundRows = 1f;
    private const float FallbackScale = 10f / 12f; // 相机 orthographicSize=5 → 视口高 10，10/12 ≈ 0.833

    private const int BackgroundSortingOrder = -20;
    private const int GroundSortingOrder = -10;

    private const string MenuRoot = "钟声/地图/";

    // ---------------------------------------------------------------- 生成

    [MenuItem(MenuRoot + "生成六张地图与碰撞地面", false, 1)]
    public static void Generate()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
        {
            Debug.LogError("[地图工具] 没有已打开且可编辑的场景，请先在 Unity 里打开 SampleScene。");
            return;
        }

        if (string.IsNullOrEmpty(scene.path))
        {
            Debug.LogError("[地图工具] 当前场景还没保存过（没有路径）。请先 Ctrl+S 保存场景再生成，"
                           + "否则生成的物体无法持久化。");
            return;
        }

        GameObject container = FindRootOrChildNamed(null, ContainerName);
        if (container != null && !EditorUtility.DisplayDialog(
                "已存在 BattleMaps",
                "场景里已经有生成的地图容器。\n\n「重新生成」会删除现有六个地图根节点（你在这些物体上的手工调整会丢失）；"
                + "「只补连线」保留现有物体，仅重新连接展示器与界面引用。\n\n"
                + "若只是背景没和屏幕对齐 / 碰撞地面位置不对，请取消本对话框，"
                + "直接点「按屏幕重新对齐地图与碰撞地面」——不删任何物体。",
                "重新生成", "只补连线"))
        {
            RewireOnly(scene);
            return;
        }

        if (container != null)
        {
            Undo.DestroyObjectImmediate(container);
        }

        container = new GameObject(ContainerName);
        Undo.RegisterCreatedObjectUndo(container, "生成六张地图与碰撞地面");
        // 容器必须保持激活：否则六个子根节点即使被 Show() 激活，也会因为父物体隐藏而仍然不显示。
        container.SetActive(true);

        Camera sceneCamera = FindSceneCamera(scene);
        var roots = new GameObject[BattleMaps.Count];
        for (int i = 0; i < BattleMaps.Count; i++)
        {
            BattleMapInfo info = BattleMaps.Info(BattleMaps.FromIndex(i));
            roots[i] = BuildMapRoot(container.transform, info, i, sceneCamera);
        }

        BattleMapPresenter presenter = EnsurePresenter(scene);
        WritePresenterScenes(presenter, roots);
        WireUiController(scene, presenter);
        EnsureMapBackgroundVisible(scene);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();

        Debug.Log("[地图工具] 已生成六张地图根节点（背景 + 碰撞地面）、" + PresenterObjectName
                  + "，并保存场景 " + scene.path + "。\n"
                  + "背景按 25×12 设计网格 + 相机视口等比铺满（不变形、不留黑边）；"
                  + "碰撞地面只覆盖图片最底部 " + GroundRows + " 行（" + DesignRows + " 行中的一层），"
                  + "不是全屏；六个根节点已存成隐藏，Show() 只激活抽中的那张。\n"
                  + "注意：当前角色没有 Rigidbody2D，碰撞地面只作为地图实体/碰撞层存在，"
                  + "不会让角色物理站立（详见 Docs/09_按地图切换与碰撞地面.md）。");
    }

    /// <summary>
    /// 【就地修复】不删除任何物体、不动连线、不改 Map Id / 贴图 / 排序层，
    /// 只把已有六张图的背景缩放、位置和地面碰撞体重算成与当前屏幕对齐。
    /// 用户此前已点过「生成」时，用这个菜单修即可，不必重新生成（不会丢手工调整）。
    /// </summary>
    [MenuItem(MenuRoot + "按屏幕重新对齐地图与碰撞地面", false, 2)]
    public static void RealignToScreen()
    {
        RealignToScreen(true);
    }

    /// <summary>同上，但可选择是否立即保存场景（自动修复时不保存，只标脏）。</summary>
    public static void RealignToScreen(bool save)
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(scene.path))
        {
            Debug.LogError("[地图工具] 没有已打开且已保存的场景，请先打开 SampleScene 并 Ctrl+S。");
            return;
        }

        GameObject container = FindRootOrChildNamed(null, ContainerName);
        if (container == null)
        {
            Debug.LogError("[地图工具] 场景里没有 " + ContainerName + " 容器，请先执行「生成六张地图与碰撞地面」。");
            return;
        }

        Camera sceneCamera = FindSceneCamera(scene);
        if (sceneCamera == null)
        {
            Debug.LogWarning("[地图工具] 场景里没找到可用的正交相机，将退回 Camera.main；"
                             + "若仍为空，请把主相机拖进各 MapScreenFitter 的 Target Camera 槽位。");
        }

        int fixedCount = 0;
        for (int i = 0; i < container.transform.childCount; i++)
        {
            Transform mapRoot = container.transform.GetChild(i);
            MapScene mapScene = mapRoot.GetComponent<MapScene>();
            if (mapScene == null)
            {
                continue;
            }

            GameObject bgGo = FindChildNamed(mapRoot, BackgroundChildName);
            GameObject groundGo = FindChildNamed(mapRoot, GroundChildName);
            SpriteRenderer bg = bgGo != null ? bgGo.GetComponent<SpriteRenderer>() : null;
            BoxCollider2D box = groundGo != null ? groundGo.GetComponent<BoxCollider2D>() : null;
            if (bg == null || groundGo == null || box == null)
            {
                Debug.LogWarning("[地图工具] " + mapRoot.name + " 缺少 BG_背景 / Ground_地面25格 / BoxCollider2D，已跳过。"
                                 + "若物体被改过名，请手工把引用拖进 MapScreenFitter。");
                continue;
            }

            MapScreenFitter fitter = mapRoot.GetComponent<MapScreenFitter>();
            if (fitter == null)
            {
                fitter = Undo.AddComponent<MapScreenFitter>(mapRoot.gameObject);
            }

            const string undoLabel = "按屏幕重新对齐地图与碰撞地面";
            Undo.RecordObject(mapRoot, undoLabel);
            Undo.RecordObject(fitter, undoLabel);
            Undo.RecordObject(bg.transform, undoLabel);
            Undo.RecordObject(groundGo.transform, undoLabel);
            Undo.RecordObject(box, undoLabel);

            // 地面贴图也一并校正：Auto 模式下按素材自动判定（有单格地面 tile 就铺，没有就只做碰撞）。
            // 竹林/竞技场/钟塔/洞穴的背景图里没有画地面，必须真的铺一条；蒸汽（只有井盖）与丛林（无素材）
            // 保持只做碰撞，视觉地面由背景图承担。
            SpriteRenderer groundRenderer = groundGo.GetComponent<SpriteRenderer>();
            if (groundRenderer != null)
            {
                Undo.RecordObject(groundRenderer, undoLabel);
                ApplyGroundVisual(groundRenderer, BattleMaps.Info(mapScene.MapId),
                    fitter != null ? fitter.GroundVisual : GroundVisualMode.Auto);
            }

            fitter.Configure(sceneCamera, bg, groundGo.transform, box);
            fitter.Fit();

            // MapScene 的场地字段也补上：运行时即使没有 fitter，也能就地算出 25×12 场地。
            Undo.RecordObject(mapScene, undoLabel);
            WireStageFields(mapScene, sceneCamera, bg, groundGo.transform, box, fitter);

            EditorUtility.SetDirty(fitter);
            EditorUtility.SetDirty(bg.transform);
            EditorUtility.SetDirty(groundGo.transform);
            EditorUtility.SetDirty(box);
            fixedCount++;
        }

        EditorSceneManager.MarkSceneDirty(scene);
        if (save)
        {
            EditorSceneManager.SaveScene(scene);
        }

        Debug.Log("[地图工具] 已就地重新对齐 " + fixedCount + " 张地图：背景等比铺满视口、"
                  + "碰撞地面精确覆盖图片最底部 " + GroundRows + " 行（不是全屏）。"
                  + "地面贴图按素材自动判定已同步（有单格 tile 的四张图 Tiled 铺满，蒸汽/丛林只做碰撞）。"
                  + "Map Id、连线均未改动。想强制不画地面把 Ground Visual 改成 Collider Only；"
                  + "想调地面厚度改 Ground Rows。");
    }

    // ---------------------------------------------------------------- 地面贴图自动同步

    /// <summary>
    /// 按素材事实把一张图的地面 SpriteRenderer 调到正确状态，六张图零手工勾选：
    /// - 该图 Ground/ 里有单格地面 tile（且不是井盖/预警）→ Tiled 平铺 `DesignCols × GroundRows`；
    /// - 没有（蒸汽只有井盖、丛林无 Ground 目录）→ 关掉渲染器，只留碰撞。
    /// 幂等：重复调用不会产生副作用，也不会重导入已经正确的贴图。
    /// </summary>
    private static void ApplyGroundVisual(SpriteRenderer renderer, BattleMapInfo info, GroundVisualMode mode)
    {
        if (renderer == null)
        {
            return;
        }

        Sprite tile = LoadGroundStripSprite(info);
        if (renderer.sprite != tile)
        {
            renderer.sprite = tile;
        }

        bool wantTiles = mode == GroundVisualMode.Auto
                         && MapStageBuilder.IsGroundTile(tile, GroundRows);

        if (wantTiles)
        {
            // Tiled 的硬前提：FullRect 网格 + 未进图集。缺了会被 Unity 静默退回 Simple（一格拉满），
            // 所以这里先把导入设置改成 Full Rect 再判定。
            EnsureFullRectMesh(tile);
            wantTiles = MapStageBuilder.SupportsTiling(tile);
        }

        renderer.enabled = wantTiles;
        if (wantTiles)
        {
            ConfigureGroundTiling(renderer, tile);
        }

        EditorUtility.SetDirty(renderer);
    }

    /// <summary>
    /// 【自动】把六张图的地面贴图状态同步成 ApplyGroundVisual 的判定结果。
    /// 只改 SpriteRenderer 的 sprite / enabled / drawMode / tileMode / size，不动 transform、不动连线。
    /// </summary>
    /// <returns>实际修正的图数量。</returns>
    public static int SyncGroundVisuals(bool save)
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(scene.path))
        {
            return 0;
        }

        GameObject container = FindRootOrChildNamed(null, ContainerName);
        if (container == null)
        {
            return 0;
        }

        const string undoLabel = "同步地图地面贴图";
        int changed = 0;

        for (int i = 0; i < container.transform.childCount; i++)
        {
            Transform mapRoot = container.transform.GetChild(i);
            MapScene mapScene = mapRoot.GetComponent<MapScene>();
            if (mapScene == null)
            {
                continue;
            }

            GameObject groundGo = FindChildNamed(mapRoot, GroundChildName);
            SpriteRenderer renderer = groundGo != null ? groundGo.GetComponent<SpriteRenderer>() : null;
            if (renderer == null)
            {
                continue;
            }

            MapScreenFitter fitter = mapRoot.GetComponent<MapScreenFitter>();
            GroundVisualMode mode = fitter != null ? fitter.GroundVisual : GroundVisualMode.Auto;

            // 结构一致性：Ground 节点必须激活，否则碰撞条不生效（Z4 丛林曾被存成隐藏）。
            if (!groundGo.activeSelf)
            {
                Undo.RecordObject(groundGo, undoLabel);
                groundGo.SetActive(true);
                changed++;
            }

            if (!NeedsGroundFix(renderer, mapScene, mode))
            {
                continue;
            }

            Undo.RecordObject(renderer, undoLabel);
            ApplyGroundVisual(renderer, BattleMaps.Info(mapScene.MapId), mode);
            changed++;
        }

        if (changed > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            if (save)
            {
                EditorSceneManager.SaveScene(scene);
            }
        }

        return changed;
    }

    /// <summary>这张图的 Ground 渲染器是否与期望状态不一致（只读判断，不写任何东西）。</summary>
    public static bool NeedsGroundSync()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
        {
            return false;
        }

        GameObject container = FindRootOrChildNamed(null, ContainerName);
        if (container == null)
        {
            return false;
        }

        for (int i = 0; i < container.transform.childCount; i++)
        {
            Transform mapRoot = container.transform.GetChild(i);
            MapScene mapScene = mapRoot.GetComponent<MapScene>();
            if (mapScene == null)
            {
                continue;
            }

            GameObject groundGo = FindChildNamed(mapRoot, GroundChildName);
            SpriteRenderer renderer = groundGo != null ? groundGo.GetComponent<SpriteRenderer>() : null;
            if (renderer == null)
            {
                continue;
            }

            MapScreenFitter fitter = mapRoot.GetComponent<MapScreenFitter>();
            GroundVisualMode mode = fitter != null ? fitter.GroundVisual : GroundVisualMode.Auto;
            if (NeedsGroundFix(renderer, mapScene, mode))
            {
                return true;
            }
        }

        return false;
    }

    private static bool NeedsGroundFix(SpriteRenderer renderer, MapScene mapScene, GroundVisualMode mode)
    {
        BattleMapInfo info = BattleMaps.Info(mapScene.MapId);
        Sprite expected = LoadGroundStripSprite(info);
        if (renderer.sprite != expected)
        {
            return true;
        }

        bool wantTiles = mode == GroundVisualMode.Auto && MapStageBuilder.IsGroundTile(expected, GroundRows);
        if (!wantTiles)
        {
            return renderer.enabled;
        }

        if (!MapStageBuilder.SupportsTiling(expected))
        {
            // 素材还不是 FullRect：需要修导入设置，算作待同步。
            return true;
        }

        return !renderer.enabled
               || renderer.drawMode != SpriteDrawMode.Tiled
               || Mathf.Abs(renderer.size.x - DesignCols) > 0.01f
               || Mathf.Abs(renderer.size.y - GroundRows) > 0.01f;
    }

    /// <summary>取当前场景的正交相机；优先场景根级启用的 Camera，最后退回 Camera.main。</summary>
    private static Camera FindSceneCamera(Scene scene)
    {
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            foreach (Camera cam in go.GetComponentsInChildren<Camera>(true))
            {
                if (cam.enabled && cam.orthographic)
                {
                    return cam;
                }
            }
        }

        return Camera.main;
    }

    /// <summary>
    /// battleCanvas 下的 bg1 是 Screen Space Overlay 的纯色不透明 Image（无贴图），
    /// 会整块盖住世界空间里的地图背景 SpriteRenderer —— 不处理的话点完菜单仍看不到地图。
    /// 判定条件与 GameUiController.hideEmptyBackdrops 一致（无 sprite + 不透明），
    /// 只改一个 enabled 勾选、用 Undo 记录，用户随时能在 Inspector 里改回。
    /// </summary>
    private static void EnsureMapBackgroundVisible(Scene scene)
    {
        foreach (Image image in Resources.FindObjectsOfTypeAll<Image>())
        {
            if (image.gameObject.scene != scene || image.gameObject.name != "bg1")
            {
                continue;
            }

            if (!image.enabled || image.sprite != null || image.color.a < 0.99f)
            {
                continue;
            }

            Undo.RecordObject(image, "生成地图时隐藏 bg1 纯色背景");
            image.enabled = false;
            EditorUtility.SetDirty(image);
            Debug.Log("[地图工具] 已关闭 battleCanvas 下的 bg1 纯色 Image：它是 Screen Space Overlay、"
                      + "不透明且无贴图，会盖住世界空间的地图背景。地图背景改由各图 BG_背景 SpriteRenderer 提供；"
                      + "想恢复就在 Inspector 重新勾选该 Image（或 Ctrl+Z）。");
        }
    }

    /// <summary>保留现有物体，只重连三条 Inspector 引用（不删除、不覆盖手工调整）。</summary>
    private static void RewireOnly(Scene scene)
    {
        GameObject container = FindRootOrChildNamed(null, ContainerName);
        BattleMapPresenter presenter = EnsurePresenter(scene);
        var roots = new GameObject[BattleMaps.Count];

        if (container != null)
        {
            for (int i = 0; i < BattleMaps.Count; i++)
            {
                string zoneName = BattleMaps.Info(BattleMaps.FromIndex(i)).ZoneName;
                roots[i] = FindChildNamed(container.transform, zoneName);
                MapScene mapScene = roots[i] != null ? roots[i].GetComponent<MapScene>() : null;
                if (mapScene != null)
                {
                    AutoFillGroundReferences(mapScene);
                    // 只补连线：用户可能手工改过编号，只有非法值才纠正。
                    EnsureMapId(mapScene, i, false);
                }
            }
        }

        WritePresenterScenes(presenter, roots);
        WireUiController(scene, presenter);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[地图工具] 已保留现有物体并重新连线，详见「钟声 / 地图 / 校验地图接线」。\n"
                  + "注意：本菜单刻意不改动你手工调过的几何。若背景没和屏幕对齐，"
                  + "请另点「按屏幕重新对齐地图与碰撞地面」（只改缩放/位置/碰撞体，仍不动连线与贴图）。");
    }

    // ---------------------------------------------------------------- 校验

    [MenuItem(MenuRoot + "校验地图接线", false, 3)]
    public static void Validate()
    {
        BattleMapPresenter presenter = UnityEngine.Object.FindObjectOfType<BattleMapPresenter>(true);
        GameUiController ui = UnityEngine.Object.FindObjectOfType<GameUiController>(true);

        if (presenter == null)
        {
            Debug.LogWarning("[地图工具] 场景里没有 BattleMapPresenter，请先执行「生成六张地图与碰撞地面」。");
            return;
        }

        var so = new SerializedObject(presenter);
        SerializedProperty scenes = so.FindProperty("scenes");
        if (scenes == null || !scenes.isArray)
        {
            Debug.LogError("[地图工具] BattleMapPresenter 上找不到 scenes 数组，接线状态无法读取。");
            return;
        }

        int ok = 0;
        for (int i = 0; i < BattleMaps.Count; i++)
        {
            BattleMapInfo info = BattleMaps.Info(BattleMaps.FromIndex(i));
            if (i >= scenes.arraySize)
            {
                Debug.LogWarning("[地图工具] 槽位 " + i + "（" + info.DisplayName + "）越界：scenes 长度只有 " + scenes.arraySize + "。");
                continue;
            }

            SerializedProperty slot = scenes.GetArrayElementAtIndex(i);
            MapScene mapScene = slot.objectReferenceValue as MapScene;
            if (mapScene == null)
            {
                Debug.LogWarning("[地图工具] 槽位 " + i + "（" + info.DisplayName + "）为空。");
                continue;
            }

            bool idOk = mapScene.MapId == info.Id;
            bool groundOk = mapScene.HasGround;
            if (idOk && groundOk)
            {
                ok++;
            }

            MapScreenFitter fitter = mapScene.GetComponent<MapScreenFitter>();
            bool aligned = fitter != null;
            GameObject bgGo = FindChildNamed(mapScene.transform, BackgroundChildName);
            string scaleInfo = bgGo != null
                ? "根缩放=" + mapScene.transform.localScale.x.ToString("F3")
                  + "，BG设计缩放=(" + bgGo.transform.localScale.x.ToString("F3") + ", "
                  + bgGo.transform.localScale.y.ToString("F3") + ")"
                : "BG缺失";

            GameObject groundGo = FindChildNamed(mapScene.transform, GroundChildName);
            SpriteRenderer groundRenderer = groundGo != null ? groundGo.GetComponent<SpriteRenderer>() : null;
            string groundVisual;
            if (groundRenderer == null)
            {
                groundVisual = "无渲染器";
            }
            else if (!groundRenderer.enabled || groundRenderer.sprite == null)
            {
                groundVisual = "只碰撞（地面画在背景里）";
            }
            else
            {
                string mode = groundRenderer.drawMode == SpriteDrawMode.Tiled ? "Tiled" : "Simple(未平铺!)";
                groundVisual = groundRenderer.sprite.name + " / " + mode
                               + " " + groundRenderer.size.x.ToString("F0") + "×"
                               + groundRenderer.size.y.ToString("F2") + " 格";
            }

            Debug.Log("[地图工具] 槽位 " + i + " " + info.DisplayName
                      + " → " + mapScene.name
                      + " | MapId=" + mapScene.MapId + (idOk ? " ✓" : " ✗ 应为 " + info.Id)
                      + " | 地面=" + (groundOk ? "顶面 Y=" + mapScene.GroundSurfaceY.ToString("F2") : "未接")
                      + " | 地面贴图=" + groundVisual
                      + " | " + scaleInfo
                      + " | 屏幕对齐=" + (aligned ? "已挂 MapScreenFitter" : "未挂（MapScene 运行时仍会自动算）")
                      + " | 初始激活=" + mapScene.gameObject.activeSelf
                      + (mapScene.gameObject.activeSelf ? "（建议存成隐藏）" : ""));
        }

        bool uiWired = false;
        if (ui != null)
        {
            var uiSo = new SerializedObject(ui);
            uiWired = uiSo.FindProperty("battleMapPresenter").objectReferenceValue == presenter;
        }

        // 遮挡检查：bg1 若仍是不透明纯色 Image，地图背景会被整块盖住。
        foreach (Image image in Resources.FindObjectsOfTypeAll<Image>())
        {
            if (image.gameObject.scene != SceneManager.GetActiveScene()
                || image.gameObject.name != "bg1"
                || !image.enabled || image.sprite != null || image.color.a < 0.99f)
            {
                continue;
            }

            Debug.LogWarning("[地图工具] battleCanvas 下的 bg1 仍是启用状态的不透明纯色 Image，"
                             + "会盖住世界空间的地图背景。请在 Inspector 里取消勾选它的 Image 组件，"
                             + "或重新执行一次「生成六张地图与碰撞地面」。");
        }

        Debug.Log("[地图工具] 校验完成：" + ok + "/" + BattleMaps.Count + " 张地图接线完整；"
                  + "GameUiController.Battle Map Presenter " + (uiWired ? "已连" : "未连（会走自动查找，通常也能工作）") + "。");
    }

    // ---------------------------------------------------------------- 清理

    [MenuItem(MenuRoot + "移除生成的地图与展示器", false, 4)]
    public static void RemoveGenerated()
    {
        if (!EditorUtility.DisplayDialog(
                "移除地图物体",
                "将删除场景里的 BattleMaps 容器（六张地图根节点）与 BattleMapPresenter 物体，"
                + "并清空 GameUiController 上的展示器引用。此操作可用 Ctrl+Z 撤销。",
                "确认移除", "取消"))
        {
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        GameUiController ui = UnityEngine.Object.FindObjectOfType<GameUiController>(true);
        if (ui != null)
        {
            var uiSo = new SerializedObject(ui);
            uiSo.FindProperty("battleMapPresenter").objectReferenceValue = null;
            uiSo.ApplyModifiedProperties();
        }

        GameObject presenterGo = FindRootOrChildNamed(null, PresenterObjectName);
        if (presenterGo != null)
        {
            Undo.DestroyObjectImmediate(presenterGo);
        }

        GameObject container = FindRootOrChildNamed(null, ContainerName);
        if (container != null)
        {
            Undo.DestroyObjectImmediate(container);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[地图工具] 已移除生成的地图物体与展示器。");
    }

    // ---------------------------------------------------------------- 内部：搭一张地图

    private static GameObject BuildMapRoot(Transform parent, BattleMapInfo info, int index, Camera sceneCamera)
    {
        var root = new GameObject(info.ZoneName);
        Undo.RegisterCreatedObjectUndo(root, "生成地图 " + info.DisplayName);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = Vector3.zero;

        MapScene mapScene = root.AddComponent<MapScene>();
        // 新建对象没有手工值需要尊重，必须强制写入编号，否则六个 Map Id 会全是默认的 Map01。
        EnsureMapId(mapScene, index, true);

        // 背景：只赋值贴图与排序层。缩放 / 居中一律交给 MapScreenFitter 按相机视口算，
        // 这里给一个等比兜底值，绝不再用 x/y 不等比的 ScaleToSize（那会把 25:12 的图压变形）。
        // 贴图在编辑器里 Load 后序列化进场景，运行时零加载。
        Sprite bgSprite = LoadFirstSprite(MapRoot + info.ZoneFolder + "/Backgrounds");
        GameObject bg = CreateChild(root.transform, BackgroundChildName, Vector3.zero);
        var bgRenderer = bg.AddComponent<SpriteRenderer>();
        bgRenderer.sprite = bgSprite;
        bgRenderer.sortingOrder = BackgroundSortingOrder;
        bg.transform.localScale = Vector3.one * FallbackScale;
        if (bgSprite == null)
        {
            Debug.LogWarning("[地图工具] " + info.DisplayName + " 没找到背景 Sprite（" + info.ZoneFolder
                             + "/Backgrounds），已留空，请在 Inspector 里手工指定。");
        }

        // 地面：图片最底部 GroundRows 行的一整条，宽度与背景一致（不是全屏）。
        // 六张图统一走 ApplyGroundVisual 的自动判定：
        // - 竹林/竞技场/钟塔/洞穴的背景里没画地面（底部全黑竹子 / 纯墙 / 只有远景石笋），
        //   Ground/ 各有一张 128×128 @ PPU128 的单格 tile → Tiled 平铺 25×1，真的铺一条地板；
        // - 蒸汽的 Ground/ 只有井盖与预警道具，丛林没有 Ground 目录 → 只做碰撞，地面画在背景图里。
        Sprite groundSprite = LoadGroundStripSprite(info);
        var groundGo = CreateChild(root.transform, GroundChildName, Vector3.zero);
        var groundRenderer = groundGo.AddComponent<SpriteRenderer>();
        groundRenderer.sprite = groundSprite;
        groundRenderer.sortingOrder = GroundSortingOrder;
        groundRenderer.enabled = false;

        var box = groundGo.AddComponent<BoxCollider2D>();
        // size 用设计单位：25 宽 × 1 行高，配合根节点缩放 s 后世界尺寸 = (25s × 1s)，
        // 与背景图里那条地面带完全重合。
        box.size = new Vector2(DesignCols, GroundRows);
        box.offset = Vector2.zero;
        box.isTrigger = false;
        groundGo.transform.localScale = Vector3.one;

        var mapSo = new SerializedObject(mapScene);
        mapSo.FindProperty("groundRoot").objectReferenceValue = groundGo.transform;
        mapSo.FindProperty("groundCollider").objectReferenceValue = box;
        mapSo.ApplyModifiedPropertiesWithoutUndo();

        // 屏幕对齐组件：显式连好四条引用，并立刻算一次几何写进场景（静态值可在 Inspector 改）。
        var fitter = root.AddComponent<MapScreenFitter>();
        fitter.Configure(sceneCamera, bgRenderer, groundGo.transform, box);
        fitter.Fit();

        // 场地几何字段（25×12 格 / 地面顶面）也写到 MapScene 上，运行时无需再点菜单。
        WireStageFields(mapScene, sceneCamera, bgRenderer, groundGo.transform, box, fitter);

        // 六张根节点存成隐藏：Show() 只激活抽中的那张，初始全激活会叠在一起。
        root.SetActive(false);
        return root;
    }

    /// <summary>
    /// 地面条带贴图：只取 Ground/ 目录里「整条地面」的 tile。
    /// - 04_ElfForest 没有 Ground 目录 → 返回 null（视觉地面在背景里）；
    /// - 02_Steam 的 Ground/ 只有井盖道具（steam_manhole / _warn），不是地面条带 → 返回 null；
    /// - 其余四张各有一张 128×128 的单格地面 tile，用来平铺 25 格。
    /// </summary>
    private static Sprite LoadGroundStripSprite(BattleMapInfo info)
    {
        string groundDir = MapRoot + info.ZoneFolder + "/Ground";
        if (!Directory.Exists(groundDir))
        {
            return null;
        }

        foreach (string file in ImageFiles(groundDir))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            // 井盖 / 预警图是机制道具，铺成地板会变成一排井盖。
            if (name.IndexOf("manhole", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("warn", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                continue;
            }

            Sprite sprite = LoadSprite(file);
            if (sprite != null)
            {
                return sprite;
            }
        }

        return null;
    }

    /// <summary>
    /// 单格地面贴图必须用 Tiled 绘制模式（同一格重复 25 次），而不是把一个 1×1 的格子
    /// 横向拉长 25 倍。同时确保贴图是 FullRect 网格——Tiled 不支持 Tight 网格。
    /// </summary>
    private static void ConfigureGroundTiling(SpriteRenderer renderer, Sprite sprite)
    {
        if (renderer == null || sprite == null)
        {
            return;
        }

        EnsureFullRectMesh(sprite);
        // 先切模式再写 size：Simple 模式下 size 会被忽略。
        renderer.drawMode = SpriteDrawMode.Tiled;
        renderer.tileMode = SpriteTileMode.Continuous;
        renderer.size = new Vector2(DesignCols, GroundRows);
    }

    /// <summary>Tiled 绘制模式要求 FullRect 网格，缺了就改导入设置并重导入（只动这一个贴图）。</summary>
    private static void EnsureFullRectMesh(Sprite sprite)
    {
        string path = AssetDatabase.GetAssetPath(sprite);
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null)
        {
            return;
        }

        var settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        if (settings.spriteMeshType == SpriteMeshType.FullRect)
        {
            return;
        }

        settings.spriteMeshType = SpriteMeshType.FullRect;
        importer.SetTextureSettings(settings);
        importer.SaveAndReimport();
        Debug.Log("[地图工具] 已把 " + path + " 的网格类型改为 FullRect（Tiled 平铺要求）。");
    }

    // ---------------------------------------------------------------- 内部：连线

    private static BattleMapPresenter EnsurePresenter(Scene scene)
    {
        GameObject go = FindRootOrChildNamed(null, PresenterObjectName);
        if (go == null)
        {
            go = new GameObject(PresenterObjectName);
            Undo.RegisterCreatedObjectUndo(go, "创建 BattleMapPresenter");
            go.SetActive(true);
        }

        BattleMapPresenter presenter = go.GetComponent<BattleMapPresenter>();
        if (presenter == null)
        {
            presenter = go.AddComponent<BattleMapPresenter>();
        }

        return presenter;
    }

    private static void WritePresenterScenes(BattleMapPresenter presenter, GameObject[] roots)
    {
        var so = new SerializedObject(presenter);
        SerializedProperty scenes = so.FindProperty("scenes");
        if (scenes.arraySize != BattleMaps.Count)
        {
            scenes.arraySize = BattleMaps.Count;
        }

        for (int i = 0; i < BattleMaps.Count; i++)
        {
            MapScene mapScene = roots[i] != null ? roots[i].GetComponent<MapScene>() : null;
            if (mapScene == null)
            {
                // 只补连线时找不到对应根节点：保留槽位原值，绝不把用户手工连的线清空。
                Debug.LogWarning("[地图工具] 槽位 " + i + " 没找到对应根节点，已保留原有引用。");
                continue;
            }

            scenes.GetArrayElementAtIndex(i).objectReferenceValue = mapScene;
        }

        so.ApplyModifiedProperties();
    }

    private static void WireUiController(Scene scene, BattleMapPresenter presenter)
    {
        GameUiController[] all = Resources.FindObjectsOfTypeAll<GameUiController>();
        GameUiController ui = all.FirstOrDefault(c => c.gameObject.scene == scene);
        if (ui == null)
        {
            Debug.LogWarning("[地图工具] 场景里没有 GameUiController：运行时会自动查找 BattleMapPresenter，"
                             + "也可以稍后手工把它拖进 Battle Map Presenter 槽位。");
            return;
        }

        var so = new SerializedObject(ui);
        so.FindProperty("battleMapPresenter").objectReferenceValue = presenter;
        so.ApplyModifiedProperties();
    }

        /// <summary>
        /// force=true：新建对象，强制把 Map Id 写成槽位对应的编号（默认是 Map01，不写会六张全 0）。
        /// force=false：只补连线路径，用户手工设过的合法编号一律保留，仅纠正越界值。
        /// enum 字段用 enumValueIndex + enumNames 定位，不假设「索引 == 枚举值」。
        /// </summary>
        private static void EnsureMapId(MapScene mapScene, int index, bool force)
        {
            var so = new SerializedObject(mapScene);
            SerializedProperty prop = so.FindProperty("mapId");
            BattleMapId expected = BattleMaps.FromIndex(index);

            bool needWrite = force;
            if (!force)
            {
                int current = prop.enumValueIndex >= 0 && prop.enumValueIndex < prop.enumNames.Length
                    ? SafeParseEnum(prop.enumNames[prop.enumValueIndex])
                    : -1;
                needWrite = current < 0 || current >= BattleMaps.Count;
            }

            if (!needWrite)
            {
                return;
            }

            int target = Array.FindIndex(prop.enumNames, n => n == expected.ToString());
            prop.enumValueIndex = target >= 0 ? target : 0;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static int SafeParseEnum(string name)
        {
            return Enum.TryParse(name, out BattleMapId id) ? (int)id : -1;
        }

    /// <summary>手工接线的场景：只拖了 Ground Root 时，把碰撞体引用补上（不创建对象）。</summary>
    private static void AutoFillGroundReferences(MapScene mapScene)
    {
        var so = new SerializedObject(mapScene);
        SerializedProperty rootProp = so.FindProperty("groundRoot");
        SerializedProperty colProp = so.FindProperty("groundCollider");
        bool changed = false;

        if (colProp.objectReferenceValue == null && rootProp.objectReferenceValue is Transform t)
        {
            colProp.objectReferenceValue = t.GetComponent<Collider2D>();
            changed = colProp.objectReferenceValue != null;
        }

        if (changed)
        {
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    /// <summary>
    /// 把场地相关引用写到 MapScene 上（相机 / 背景 / 地面 / fitter）。
    /// 只改序列化引用，不创建、不移动任何物体；运行时即使删掉 fitter 也能就地算场地。
    /// </summary>
    private static void WireStageFields(
        MapScene mapScene, Camera camera, SpriteRenderer background, Transform ground, BoxCollider2D box, MapScreenFitter fitter)
    {
        if (mapScene == null)
        {
            return;
        }

        var so = new SerializedObject(mapScene);
        SetRef(so, "stageCamera", camera);
        SetRef(so, "background", background);
        SetRef(so, "groundRoot", ground);
        SetRef(so, "groundCollider", box);
        SetRef(so, "screenFitter", fitter);
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(mapScene);
    }

    private static void SetRef(SerializedObject so, string propertyName, UnityEngine.Object value)
    {
        SerializedProperty prop = so.FindProperty(propertyName);
        if (prop != null)
        {
            prop.objectReferenceValue = value;
        }
    }

    // ---------------------------------------------------------------- 内部：资源与查找

    private static Sprite LoadFirstSprite(string dir, string excludeKeyword = null)
    {
        string[] files = ImageFiles(dir);
        foreach (string file in files)
        {
            if (!string.IsNullOrEmpty(excludeKeyword)
                && file.IndexOf(excludeKeyword, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                continue;
            }

            Sprite s = LoadSprite(file);
            if (s != null)
            {
                return s;
            }
        }

        return LoadSprite(files.FirstOrDefault());
    }

    private static Sprite LoadSprite(string assetPath)
    {
        if (string.IsNullOrEmpty(assetPath))
        {
            return null;
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath.Replace('\\', '/'));
    }

    private static string[] ImageFiles(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return Array.Empty<string>();
        }

        return Directory.GetFiles(dir)
            .Where(f =>
            {
                string ext = Path.GetExtension(f);
                return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
            })
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.Replace('\\', '/'))
            .ToArray();
    }

    private static GameObject CreateChild(Transform parent, string childName, Vector3 localPosition)
    {
        var go = new GameObject(childName);
        Undo.RegisterCreatedObjectUndo(go, "生成 " + childName);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        return go;
    }

    /// <summary>在场景里按名字找根物体；parent 传 null 时只查场景根级，避免名字撞车。</summary>
    private static GameObject FindRootOrChildNamed(Transform parent, string objectName)
    {
        if (parent != null)
        {
            return FindChildNamed(parent, objectName);
        }

        Scene scene = SceneManager.GetActiveScene();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == objectName)
            {
                return root;
            }
        }

        return null;
    }

    private static GameObject FindChildNamed(Transform parent, string objectName)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child.name == objectName)
            {
                return child.gameObject;
            }
        }

        return null;
    }

    /// <summary>
    /// 场景里六张地图是否还是「没有进入 25×12 设计坐标系」的旧数值。
    /// 判据只有两条，避免误伤用户的手工调整：
    /// - 地图根 localScale.x ≈ 1（正常对齐后是相机视口算出来的 s，16:9 下 ≈ 0.83）；
    /// - 或地面节点横向被拉长（旧版把 1 格 tile 拉成 18 格）。
    /// </summary>
    public static bool NeedsRealign()
    {
        GameObject container = FindRootOrChildNamed(null, ContainerName);
        if (container == null)
        {
            return false;
        }

        for (int i = 0; i < container.transform.childCount; i++)
        {
            Transform mapRoot = container.transform.GetChild(i);
            if (mapRoot.GetComponent<MapScene>() == null)
            {
                continue;
            }

            if (Mathf.Abs(mapRoot.localScale.x - 1f) < 0.001f)
            {
                return true;
            }

            GameObject groundGo = FindChildNamed(mapRoot, GroundChildName);
            if (groundGo != null && groundGo.transform.localScale.x > 2f)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// 打开工程 / 切换场景后自动检查一次：如果六张地图还停在旧数值（根没缩放、地面被拉成一条），
/// 就地跑一次「按屏幕重新对齐」，不用用户手点菜单。
///
/// 只做一次：对齐后根缩放变成 s（≠1），<see cref="MapSceneSetupTools.NeedsRealign"/> 随即返回 false。
/// 带 Undo，不自动保存场景（只 MarkDirty），用户确认后自己 Ctrl+S。
/// </summary>
[InitializeOnLoad]
internal static class MapSceneAutoAlignOnLoad
{
    static MapSceneAutoAlignOnLoad()
    {
        EditorApplication.delayCall += TryRun;
        EditorSceneManager.sceneOpened += OnSceneOpened;
    }

    private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
    {
        EditorApplication.delayCall += TryRun;
    }

    private static void TryRun()
    {
        if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(scene.path))
        {
            return;
        }

        try
        {
            if (MapSceneSetupTools.NeedsRealign())
            {
                MapSceneSetupTools.RealignToScreen(false);
                return;
            }

            // 几何已对齐时只补地面贴图：六张图零手工勾选，进工程 / 打开场景就自动接好。
            // 只改 SpriteRenderer 的贴图与绘制模式，不动 transform、不动连线；带 Undo，不自动保存。
            int synced = MapSceneSetupTools.SyncGroundVisuals(false);
            if (synced > 0)
            {
                Debug.Log("[地图工具] 已自动同步 " + synced + " 张图的地面贴图（有单格地面 tile 的图 Tiled 铺满，"
                          + "蒸汽/丛林只做碰撞）。确认效果后 Ctrl+S 保存场景即可。");
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[地图工具] 自动对齐跳过（不影响手动菜单）：" + e.Message);
        }
    }
}
#endif
