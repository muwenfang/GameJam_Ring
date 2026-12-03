# 27 角色展示舞台 CharacterStage

> 2026-12-02。合并 `feature/character-stage` 分支后的现状说明 + 本轮「两套素材混用」的修复记录。
> 场景：`Assets/Scenes/CharacterStage.unity`（**未加入 Build Settings**，只在编辑器里 Play 用）。
> 脚本：`Assets/Scripts/Stage/`（`StageMainMenu` / `StageBattleDirector` / `StageBehaviorTree` / `StageAttackProjectiles`）。

---

## 一、这个场景是什么

纯展示用的小舞台，和 `SampleScene` 的玩法完全隔离（不引用 `Ring.Flow` / `GameFlow` / `BattleHud`）：

| 物体 | 作用 |
| --- | --- |
| `GroundMap` + `Cell_00..24` + `BaseSlab` | 25 格棋盘地面（`ground_mid` / `ground_dark` 两张小贴图染色） |
| `ElfRanger` / `SteamMechanic` / `Clockmaker` | 三个角色，各挂 `Animator` + `StageBehaviorTree`，常驻但只上场两个 |
| `StageBattleDirector` | 每 15s（`swapInterval`，再按 `tempoScale` 压缩）交叉淡入淡出换人，继承槽位与朝向 |
| `StageAttackProjectiles` | 弹道：游侠箭（`ElfRanger_Arrow_*`）、机械师散弹（程序生成圆点）、钟表师针（`Clockmaker/Needles/`） |
| `StageMainMenu` | **运行时**搭的菜单（`UiBuilder`，`StageMenuCanvas` sortingOrder 500）：「开始游戏」只是淡出关闭菜单，不加载别的场景 |

角色的 `SpriteRenderer` order = 10，地面 −20，`BaseSlab` −30，弹道 30 —— 与主场景的「地图 −20 / AI 5 / 玩家 10 / 地面特效 ≤4」同一套区间，不冲突。

---

## 二、为什么有 `Assets/StageUnified`

游戏内的序列帧是**每人设各自一套取景**（剑客 640×1024@640、蒸汽 460×512@310、游侠 800×800@292……），
世界尺寸与脚底锚点都不一样，直接并排摆会出现「一个高一个矮、脚不在一条线上」。

`Assets/StageUnified/<人设>/` 是为此重新切的一套图集：**统统 800×600 一格、PPU 783.78、pivot 底边中**，
三个角色因此等高、脚底同线。代价是它和 `Assets/Resources/<人设>/` 是两套独立素材，
**改任何一个角色的美术都要改两处**（或者接受展示场景与游戏内不一致）。

---

## 三、本轮修掉的冲突：同一角色混用两套素材

### 症状

合并后的三个控制器里，只有 `Idle` 用的是 StageUnified 剪辑，
其余状态还指着**游戏内剪辑**（`Assets/Animations/<人设>/*.anim` → `Resources` 逐帧）：

| 角色 | 原本用游戏内素材的状态 | 世界尺寸落差 |
| --- | --- | --- |
| `ElfRanger` | Attack / Run / Jump / Dodge / Heavy | 0.77 → 2.74 单位高（**3.6 倍**） |
| `SteamMechanic` | Attack / Dodge / Jump | 0.77 → 1.65 单位高（**2.2 倍**） |
| `Clockmaker` | 无（已是全 StageUnified） | — |

也就是「待机时小小一只，一出手突然胀大两三倍」。因为 `Animator` 只换 `SpriteRenderer.sprite`，
不同 PPU/pivot 的精灵贴上去，世界尺寸就跟着变了。

### 修法

1. `.tools/character_stage/gen_stage_clips.py`：按 StageUnified 图集切出的精灵，为缺的状态生成新剪辑
   （`Assets/CharacterStage/Compat/Animations/<人设>/`）。帧数取图集实际切片数，
   **时长沿用原本那个游戏内剪辑的 `m_StopTime`**，`m_LoopTime` 也照抄 —— 行为树按固定秒数等待，时长不能变。
   - ElfRanger：Attack / Run / Jump / Dodge / Heavy（Heavy 没有独立图集，复用 Attack 的 10 帧）
   - SteamMechanic：Attack / Dodge / Jump
   - 生成物：`ElfRanger_{Attack,Run,Jump,Dodge,Heavy}.anim`、`SteamMechanic_{Attack,Dodge,Jump}.anim`
2. 三个控制器只改 `m_Motion` 的 guid，其它字段（过渡、参数、速度）一个字不动。
3. 顺手把误放在 `Assets/Animations/Clockmaker/Clockmaker_Attack1.anim`（内容其实指向 StageUnified 图集）
   移到 `Assets/CharacterStage/Compat/Animations/Clockmaker/`，让「游戏内剪辑目录」里只剩游戏内素材。

结果：**18 个状态全部只引用 StageUnified 图集**，展示场景内部不再有尺寸跳变；
游戏内剪辑一个没删、一个没改，`SampleScene` 的代码切帧链路完全不受影响。

### 校验口径

```bash
python - <<'PY'
# 每个控制器状态的 m_Motion 解析到哪套素材
# 期望：全部命中 Assets/StageUnified/**，不出现 Assets/Resources/**
PY
```

改完跑一次：`.check/check.csproj` 0 错误；全工程 `guid` 无重复、无悬空引用（除 uGUI 包内 GUID）。

---

## 四、维护约定

- **展示场景只认 StageUnified**：新增状态时从 StageUnified 图集生成剪辑，别去拖 `Assets/Animations/*`。
- **游戏内只认 `Assets/Animations/*` + `Resources/*` 逐帧**：`Assets/Animations` 下不要再放指向 StageUnified 的剪辑。
- 两套素材的帧数可以不同（图集更新更多帧），但**剪辑时长必须一致**，否则行为树的固定等待会与动画脱节。
- 想调展示节奏：`StageBattleDirector.tempoScale`（默认 3）会同时乘给 `Animator.speed` 与所有等待，
  改它等于整段演示变速。
- 第 5 格之类的 HUD 约定与本场景无关：本场景没有 `HudCanvas`，菜单是 `StageMenuCanvas`（500）。

---

## 五、未做 / 建议

- `CharacterStage` 没进 `Build Settings`：要单机打包演示需要手动加（`Build Settings → Add Open Scenes`）。
- 展示场景的菜单是运行时搭的（`StageMainMenu.Build()`），与「UI 手搭优先」的约定不一致；
  想改版式目前只能改代码，或另建一套手搭 Canvas 再让脚本只负责显隐。
