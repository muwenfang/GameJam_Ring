# 项目长期约定（GameJam_Ring）

> 细节以 `Docs/*.md` 为准；本文件只留「必须记住的结论与坑」。

## UI 与场景
- **UI 手搭优先**：用户搭好拖 Inspector，代码只兜底补建并留开关（用户要求「UI 自己生成」时例外）。
- 层级：`battleCanvas`/`MainMenu` 0、`HudCanvas` 90、`RingCanvas` 100、`TopCanvas` **1000 常驻置顶**。
- 界面切换 = 单场景 + 整块 Canvas 显隐；`HideMenu()` 必须关整个主菜单 Canvas。
- **HUD 血条下固定 5 槽**（特质→普攻→本我→自我→超我），源 `Loadout`，槽宽 **148**；冷却 `CooldownMask`+`Cooldown`，**认槽位要排除 `Cooldown` 与 `KeyHint`**。
  槽格三行：13 槽位名 / 20 人设名 / **16** 按键提示（高 68，三行——`BattleHud.KeyHintFor` 读 `GameInput.Bindings`）。
  **但手搭的 `Trait_N` 实测只有 148×32** → 键位实际做成**贴右下角的白底黑字长方形角标**（高 18、宽按文案 20~52，字号 13），人设名改 **MiddleLeft** 让位。
  角标尺寸全部由槽格真实高度推导；`slotKeyFontSize` 已废弃不参与计算。
  **布局校准必须每帧幂等重算**，不能挂在「文案签名变化」的早退分支里（首帧 rect 还没算好，错一次就永久错）。
  **UI 字号红线**：HUD 按 1920×1080 缩放到实际屏幕，11 号字实际只有 3~5 px，最小 13~14；按键提示 16 且不带深色 Outline。
- `MapInfo` =「地图 · 机制」（≤24 字），宽 230 折两行。
- 角色面板 `UI/CharacterSheetPanel.cs`（`Docs/31`）：TopCanvas 下，`CharacterSheet` 按钮（仅 Collect/Elimination 显示）+ `Tab`；打开暂停并屏蔽输入；只读 `Player.Derived`/`Loadout`；`Esc` 由 `GameUiController.Update` 先调 `TickInput()` 吃掉，防同帧弹设置。按钮可由用户手搭（命名 `CharacterSheet` 自动认，或拖「Open Button」），**别同时留持久 OnClick**（有持久回调时代码不自动绑）。
- 主菜单扁平纯色（`Editor/MainMenuThemeTools.cs`）：零渐变、1920×1080 Match 0.5。
- **遮挡排查**：世界 `SpriteRenderer`（order −20~−4，角色 10/AI 5）永远在 Overlay Canvas 之下；先找未隐藏的不透明全屏 Image。
- `SampleScene.unity` 被 `.gitignore` 忽略；**Unity 常开** → 改场景走带 Undo 的编辑器菜单。

## 地图层（`Docs/20`/`29`）
- `Z1..Z6` 根 = 25×12 设计坐标→世界（16:9 scale 0.833），`MapScene.Enter()` 每次覆盖，**别手拖节点调构图**。
- 唯一几何实现 `MapStageBuilder.TryApply`；格宽 = 背景世界宽/25（0.8333），`GameInput.Grid` 与 `unitsPerCell` 必须同源。
- 地面贴图**按素材自动判定**（`GroundVisualMode.Auto`）：有单格 tile → Tiled 25×1，否则只留 `BoxCollider2D`。竹林/竞技场/钟塔/洞穴背景没画地面，一刀切关掉 = 角色站空中。判定 `IsGroundTile`/`SupportsTiling`；`MapSceneSetupTools.SyncGroundVisuals` 自动跑并激活隐藏的 Ground 节点。
- 三场 1v1 = 单图切镜（中轴左右各 3 格，其余停右边界外）。
- 移动 = 横版左右：`lockToGround`+`groundLineY`，A/D 走、**W 与 Space 都跳**；W 不能进 Jump 键位槽（`CollectIssues` 判 Error），由 `PlayerMotor` 解释。
- Z2 井盖取 `Manholes_25格`；别用 `Ground_地面25格` 的 `GetComponentsInChildren`（含自身）。

## 钟声 / 淘汰（`Docs/24`）
- 奖励二选一唯一入口 `KillRewardGate` → `GameFlow.HandleRewardResolved`。
- 收集期 B6（夺 1 张/追踪）；淘汰制 B11（池取 1 张/放弃回血：玩家 20%、人机 5%，`EliminationAiHealPercent`）。
- 复制体 id = `BellClone.IdOf` = 1000+本体，不注册进 `BellParticipantRegistry`；`ArenaPlanGenerator.Create` 必须传它；`FindById`/`ApplyCellScale`/`RefreshLoadouts` 都要覆盖。
- 交换源：击杀或 30s 归零，两边都计时；名册 <2 人 `TimerRunning=false`。
- 一次击杀只响一次钟（12-05 起）：追踪并入死亡钟 `NotifyDeath(dead, tracker, tracked)`，先选奖励再敲钟换场；`PositionBellEffect` 保证追踪双方同场，`BellResult.Trigger` 仍是 `Death`。旧「死亡+追踪两声」已废弃。

## 人设 / 人数 / 数值（`Docs/24`/`25`）
- 5 人设 0..4（剑客/蒸汽/斯巴达/精灵/钟表），**力士已移除**，`AbilityCatalog.TotalCount=25`；5 人 = 2 场 1v1 + 1 轮空（`SecondId=-1`）。
- 斯巴达韧性 = 防御+8 + 每秒回血（集齐整套 3% / 未集齐 2%，`HealPercentPerSecondIncomplete`，集齐口径=特质+3 技能）；绝对防御 CD 3s；狂战 CD 6s、移速 ×1.5、结束硬直 1.5s。
- **姿态加成只乘一处**：狂战写定义 `MoveSpeedMultiplier`、`BerserkSpec` 填 ×1；举盾相反。
- `BasicAttackDamageOverride` 需对应 `ModifierKind` 才生效。
- 折返弹要真实弹道；「未回归不能二次攻击」三处同口径（`LockSlot`/`HasReturningBasicAttackInFlight`/`FollowOwnerForReturningProjectiles`）。
- 削防走 `StatusKind.DefenseShred`（Value=1−倍率）。

## 形象 / 动画（`Docs/18`/`25`/`26`/`28`/`30`）
- 形象集齐 = 五格全同人设（`HasCompletePersonaVisual`），未集齐用 `Default`；**玩法集齐仍是四格**；判形象一律 `VisualSkin`。
- 序列帧缩放**组内固定比例**（帧 00 站姿定），放大 ≥2 倍预乘 alpha 双线性，锚点脚底质心。
- **身高统一 1.3781**（基准 441px/PPU320），`CharacterVisualFit.ScaleFor` 反算 `visualScale`；取待机首帧不取最高帧；校验 `.tools/verify_uniform_size.py`。
- 蒸汽 Run 6 帧（12-03）：460×512/PPU310/脚底 499，**整组统一平移**不逐帧对齐；工具 `.tools/steam_mech/`。
- 默认形象 Run **9 帧**（12-04 重制，12fps → 0.75s/圈）：512×512/PPU320/脚底 490/头球 r≈46.4，源图 9 姿态按序 0..8 全用、**头球圆心做水平锚点**（不取包围盒中心）、白底反解去亮边；`RunFrameCount=9` + `.anim` 9 条 PPtr/`m_StopTime 0.75`；工具 `.tools/default_run/build_run.py`，旧图备份同目录 `backup_old_run/`。
- **`Resources.LoadAll` 会递归** → 新组件用显式 `Resources.Load<Sprite>` 路径。
- 分镜驱动点走 `CombatBody.SetMoveInput`/`RequestJump` → `NotifyVisual*`；跳跃 0.45s 同源；地面特效 order < AI(5)。
- 头顶标记 `PlayerMarker`(20)/`EnemyMarker`(30)，挂在 `BuildVisual()` 末尾 `RefreshMarker()`，高度 `DefaultHeadHeight=1.62` **不读包围盒**；敌人编号由 `MatchSpawner` 统一分配。
- 阶段标识在倒计时底牌内部（`phaseLabel`），**别挪 RoundValue/MapInfo**；底牌色取 `EliminationActive`。
- 剑士白边 = 12px alpha 255 柔光带，**只能压暗边缘 RGB**、不能动 alpha；工具 `.tools/swordsman_fix/fix.py`（`Docs/08` 十一）。
- **荆棘（`ElfRangerBramble*`）方向本来是对的，别翻图**：素材是「地面贴底边」画布 876×292（=3 格×1 格），
  Grow 逐帧从底部往上长（行域 259→182→109）。`ElfRangerBrambleZone` 里 `scaleX=lengthCells/3`、`scaleY=widthCells/1`，
  `position.y = groundY + widthCells*0.5` 让画布底边贴地；**缩放绝不能读精灵 bounds**（空帧会被压成 1px → 整片缩成一条线）。

## 击杀替换（`Docs/24`）
- `UI/KillRewardPanel.cs` 挂 TopCanvas，五槽全可选；**五槽快照必须在 `BellRuntime.NotifyDeath` 之前抓**。
- 被夺方立刻从总池补同槽位异人设牌（`GiveVictimRandomTrait/Skill`），夺取不再越打越空。
- 锁定策略最终态：**面板不灰显、不锁**；普攻分支提前到 participant 守卫之前；淘汰制允许 victim 名册缺失（死亡钟声已 Despawn 注销），特质/技能从组件池取。
- 淘汰制也弹面板（回血玩家 20%/人机 5%；收集期玩家 100%/人机 10%，统一走 `GameFlow.EliminationHealRatio`）；玩家攻击 **+20%** 仅玩家（`BaseDamageDealtMultiplier`）。
- 属性混合：未集齐按特质张数加权 `CharacterStatBlock.Blend`，写进 `CreateRuntimeCopy()`，不改资产。

## 特效生命周期（`Docs/36`）
- **铁律：`new GameObject` 的特效必须挂到角色节点下，或在 `OnDestroy` 里显式回收**。角色被 `Destroy` 会中断协程，协程末尾的 `Destroy` 永不执行 → 特效孤儿跨局残留。
- 已修：钟表师慢摆领域/回溯表盘（`activeFx` + `OnDestroy`）、全屏剑气（挂领域根下）、剑域（`AbilityCaster.OnDestroy` 销毁）、弹道视图（`ClearProjectileViews` 挂 `OnDisable/OnDestroy`）。
- 弹道贴图按名加载一律走 **静态缓存 + 缺失兜底**：`ProjectileView.ClockBladeSprite()` → 失败退 `ClockBladeFallback()` 程序化表盘，绝不退回 1×1 白点。
- `Resources.Load` 失败**不要写进缓存**（`ClockmakerSpriteAnimation.LoadFx` 曾把 null 存进字典，一次失败永久失效）。

## 展示场景（`Docs/27`）
- `CharacterStage.unity` 不在 Build Settings，纯演示，不引用 `Ring.Flow`。
- 游戏内 = 代码切帧，展示 = Animator + `StageUnified`；**同一角色不能混用两套素材**。

## 音效（`Docs/33`）
- 唯一出口 `Ring.Audio.SfxPlayer.Play(cue, volumeScale, pitchScale)` / `PlayLoop`+`StopLoop`（环境音）；素材留 `Assets/Sound/音效`，由 `Assets/Resources/Audio/SfxLibrary.asset` 引用，**不要按文件名 `Resources.Load`**。
- 23 槽：平A×5、技能×10、破风/钟声/点击、环境×4；技能 → 槽位由 `AbilitySfxMap` 按 **(技能所属人设, 槽位)** 决定，没配的 7 条保持静音。
- 音效跟**起手**不跟命中帧（例外：催龄命中帧补 13b）；人机倍率 0.35~0.6；钟声只 `Executed` 才响；逆时走 `AbilityRuntime.Rewound` 事件（特质不走 `Cast()`）。
- 界面点击 `UiClickSfx.InstallAll` 扫全部 Canvas，跳过 `HudCanvas`；地图环境挂在机制脚本里（Bamboo `OnEnable/OnDisable`、Steam 预警/喷发、Forest 每批一声）。
- 加槽位：枚举末尾追加 → `SfxCues.Count/Names/FileHints` → `SfxLibrary.CreateEntry` → `AbilitySfxMap`；再跑菜单「钟声/音效/从素材生成音效库」补数组。
- **全局静音坑**：uGUI `Slider` 序列化默认 `m_Value = 0`；`ApplySavedPlayerSettings` 无存档时必须默认 1，不能拿滑条初值兜底，否则首启 `AudioListener.volume = 0` 并被存进 `PlayerPrefs("Ring.Volume")` → 全哑。`SfxPlayer.WarnIfMasterSilent` 会告警。

## 工具链
- 校验：`dotnet build .check/check.csproj --no-restore -v q --nologo`；编辑器工具另加 `/p:DefineConstants=UNITY_EDITOR`。
- 解析 `.unity`：中文物体名是 `\uXXXX`，扫描脚本写成 `.tools/*.py`。
- **禁止 `git rm` 配通配符**；误删先 `git reset HEAD -- Assets Docs` 再分批 `checkout`。
- 本机无 Pillow/cv2/numpy，切图走 `.tools/elf_ranger/png_io.py`。
