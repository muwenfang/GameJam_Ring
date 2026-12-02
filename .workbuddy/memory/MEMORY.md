# 项目长期约定（GameJam_Ring）

## UI 与场景
- **UI 优先用户在 Unity 手工搭再拖 Inspector**，代码只在兜底时运行时补建，且都要留开关。
- 层级：`battleCanvas`/`MainMenu` 0、`HudCanvas` 90、`RingCanvas` 100、`TopCanvas` **1000 常驻置顶**。`TopCanvas` 永不隐藏、永不降级，新顶层界面挂在它下面。
- **界面切换 = 单场景 + 整块 Canvas 显隐**；`HideMenu()` 要关整个主菜单 Canvas（漏项会残留全屏背景）。
- **HUD 血条下方 = 固定 5 个技能槽**：顺序 `AbilitySlots.All`（特质→普攻→本我→自我→超我），每格显示该槽装的人设名，空槽灰色只留槽位名；数据源 `CharacterInstance.Loadout`；槽数不可配（`maxTraitSlots` 已删）。手搭可单行（1 个 Text）或两行（Caption + Label），不足 5 格由运行时补建。
- **槽格宽度 148**：单行式最长文案「特质 蒸汽机械师」（17 号 ≈128px）需要内宽 ≥132，格子 112 会溢出并被邻格底色盖住（表现为「字缺一截」）。5×148+4×8=772 ≤ 行宽 796 / 血条 817。老场景用菜单「钟声/界面/加宽 HUD 技能槽格（场景）」按行宽反算（带 Undo）。
- **Unity 常开着工程**（`Temp/UnityLockfile`）：改场景里的尺寸/引用一律走带 Undo 的编辑器菜单，不直接写 `SampleScene.unity`（存盘会覆盖）。
- **槽格冷却**：`CooldownMask`（Image 铺满、Filled/Vertical/Bottom 负责变灰）+ `Cooldown`（Text 秒数），顺序「蒙版在秒数前、都在 Label 后」；缺件按 `buildCooldownIfMissing` 补建。**认槽位时必须排除 `Cooldown` 这个 Text**，否则单行式格子会被误判成两行式。分母缓存 `cooldownTotals`，普攻默认不参与（`cooldownIncludeBasicAttack`）。
- **倒计时下方 = 「地图 · 机制」一行**：`MapInfo`（Text，字段 `mapInfo`），文案 `mapInfoFormat`（`{0} · {1}`）= `GameFlow.CurrentMap` 显示名 + `BattleMapInfo.MechanicShort`（极简版 ≤24 字；完整版 `MechanicSummary` 只给文档 / 日志 / `mapNameLabel`）。宽度压到中间空带 **230**（1920 下两侧技能槽框 28..845 / 1075..1892），超长折两行，不压虚线框；缺件按 `buildMapInfoIfMissing` 补建；**换图（位置钟声 / B8 死亡重分配）立即换字**（`MapChanged` → `RefreshHud`，另有 0.12s 轮询兜底）。
- **遮挡排查**：地图 / 角色是世界空间 `SpriteRenderer`（order −20~−4）走 Main Camera；UI Canvas 全是 Overlay，永远画在相机之上。「开局后战场看不到」先找未隐藏的不透明全屏 Overlay Image。

## 地图层
- `Z1..Z6` 根节点 = 「25×12 设计坐标 → 世界」变换（16:9 下 scale 0.833，原点在背景左下）；`BG_背景` / `Ground_地面25格` 按设计单位摆，运行时 `MapScene.Enter()` 会重算覆盖，**别靠拖根节点调构图**。
- 唯一几何实现 `MapStageBuilder.TryApply`（`Assets/Scripts/Maps/MapStage.cs`），`MapScreenFitter` 只是 Inspector 外壳；格宽 = 背景世界宽/25（0.8333），`GameInput.Grid` 与 `CombatBody/PlayerMotor/AbilityCaster.unitsPerCell` 必须同源。
- **三场 1v1 = 单图切镜**：只把玩家那场摆进展示地图（中轴左右各 3 格、脚底贴地面上沿），其余停地图右边界外；相机 `CameraFollow` Clamp To Stage。
- **移动 = 横版地面左右**：`CombatBody.lockToGround`（默认开）+ `groundLineY` → `MotionSolver.MoveGround`（只解 X）；A/D 左右、**W 与 Space 都跳**中、S 无功能；跳跃只抬 `JumpOffset`。落位 `ConfigureArenaRect(min,max,units,groundY)`，地面线 = `stage.GroundSurfaceY + groundClearance`；四向移动只在 `lockToGround=false`。详见 `Docs/22`。
- **W 不进 Jump 键位槽**：`InputBindingTable.CollectIssues` 把「一键两动作」判 Error → 清档回退；W 保持 `MoveUp`，由 `PlayerMotor` 解释成跳跃。
- **Z2 蒸汽井盖**格子取自 `Manholes_25格`（`SteamMechanic` 有 Build Manholes If Missing 兜底 25 个 1×1）；不要用 `Ground_地面25格` 的 `GetComponentsInChildren<SpriteRenderer>`（含自身，只得 1 格）。

## 钟声淘汰制
- 奖励二选一唯一入口：`KillRewardGate`（决策 / 排队）→ `GameFlow.HandleRewardResolved`（唯一结算）。别处直接调 `TryStealOneCard` / `TryTakeCardFromPool` / `Heal` 会出现两套结算。
- 阶段二分：收集阶段击杀 → B6「夺 1 张 / 追踪」；淘汰制击杀 → B11「池取 1 张 / 放弃回血 20%」（`NotifyDeath` 已先把死者牌入池，夺取必空手）。
- **复制体 id = `BellClone.IdOf` = 1000 + 本体**，**不注册**进 `BellParticipantRegistry`（不计淘汰、不进池，死亡只报 `MatchSpawner.CloneDefeated`）；`ArenaPlanGenerator.Create` 必须传 `BellClone.IdOf` 作 `cloneIdSelector`，否则落单场 `SecondId = -1`，AI / 平A 找不到对手。复制体在 `EnsureClones` 生成且**早于 StagePlan**，`FindById` / `ApplyCellScale` / `RefreshLoadouts` 都要覆盖。
- 「追踪」会让一次死亡连响两声位置钟声（死亡 + 追踪），按 `BellResult.Trigger` 区分，不是 bug。
- 规则②「集齐不被钟声随机分配」由 B13 实现（特质 / 技能钟声都只从 `GetRedistributable` 配对）；击杀夺取与替换不受 B13 限制。
- 交换触发源（12-02 修订）：击杀（B3 位置钟声）或 30s 倒计时归零，**收集阶段与淘汰赛都计时**；`BellRuntime.RingNextTimerBell` 归零时从随机起点挑第一个可执行的钟声（位置兜底），每响一次 `ResetTimer` 归零计时。`TimerRunning` 在名册 <2 人时为 false，HUD 显示「—」而不是 0；倒计时数字由 `BattleHud.RefreshDynamic` 每帧读 `SecondsUntilNextBell`。

## 人设与人数
- 5 人设 `PersonaId` 0..4（剑客 / 蒸汽机械师 / 斯巴达 / 精灵游侠 / 钟表师）；**力士已整体移除**（技能、资源、`Character_Strongman.asset`、`Docs/13` 全删），`AbilityCatalog.TotalCount = 25`。
- 5 人开局 = 2 场 1v1 + 1 人轮空：`ArenaDuel.SecondId = -1` 表示轮空，`MatchSpawner.StageDuel/ParkDuel/PlaceDuelLegacy` 都有 `< 0` 分支（落单站中轴 / 排到边界外）；淘汰制用复制体补齐。
- 不要再写「六人设 / 6 人 / 3 场 1v1 / 30 条」描述现行工程。

## 斯巴达 / 钟表师口径
- 斯巴达韧性 = 防御 +8 + 每秒 3% 生命上限（`HealPercentPerSecond = 0.03`；**别写固定 0.5/s**，复制体 −20% 生命时要同步缩水）；绝对防御 CD **3s**；狂战 CD 6s、单刀（射程 1 / 伤害 2 / 间隔 0.5s）+ 移速 ×1.5、结束 1.5s 硬直（移速 0.7、禁普攻与技能）。
- **姿态加成只在一处乘**：狂战移速写在技能定义 `MoveSpeedMultiplier`，`CombatStances.BerserkSpec` 必须 ×1（两处都填 = ×2.25）；举盾相反——姿态表给倍率，`ApplyStance` 会 `CancelModifiers` 掉定义里的同类修正。
- `BasicAttackDamageOverride` 必须有 `ModifierKind.BasicAttackDamageOverride` 才生效（枚举加在末尾，`RestoreModifiers` 上界同步）。
- 折返弹必须有真实弹道：`ResolveBasicAttack` 远程分支的条件要含 `definition.Returns`（不能只看有没有序列帧组件，否则退回 5 格瞬发）。
- 「未回归不能二次攻击」三处同口径：`LockSlot(BasicAttack, 2×射程/弹速)` + `HasReturningBasicAttackInFlight()` + `FollowOwnerForReturningProjectiles`。
- `StatModifiersOnTargets`（默认 false）决定倍率挂谁：true 只挂命中目标（催龄 / 慢摆），false 也挂施法者（自我增益 / 狂战 Line + 自身狂战）；目标侧减益时长取 `max(effectDuration, SlowSeconds)`。
- 削防走 `StatusKind.DefenseShred`（Value = 1 − 倍率）→ `CombatStatus.DefenseMultiplier` → 派生防御 → 防御/500 重算减伤；不要用负的 `DefenseBuff`。

## 击杀替换（12-01）
- 收集阶段玩家击杀 → `Assets/Scripts/UI/KillRewardPanel.cs`（挂 `TopCanvas`）：展示被击败者五槽，时停至选完；点一张替换自己同槽，或「放弃替换，回满血」；保留追踪；普攻展示但不可替换。
- 结算仍只在 `GameFlow.HandleRewardResolved`（`SwapCard` → `TryApplyReplacement`，失败回滚并回满血）。
- **五槽快照必须在 `BellRuntime.NotifyDeath` 之前抓**（淘汰制会 `StoreAllFrom` 移牌 + `RefreshLoadouts` 清空 Loadout，晚一步面板就是空的）。
- AI 不弹面板，`PickAutomaticChoice()` 随机选；淘汰制 B11 未并入面板（要并入改 `OfferEliminationReward`）。

## 形象皮肤（12-02）
- 形象 ≠ 人设：`VisualSkin { Default, Swordsman, SteamMechanic, Spartan, Ranger, Clockmaker }`（`Assets/Scripts/Characters/VisualSkin.cs`）。**形象集齐 = 五格（特质/普攻/本我/自我/超我）全同人设**（`CharacterInstance.HasCompletePersonaVisual`，五个人设都有美术）；未集齐 → **Default**（`Resources/DefaultCharacter` 忍者剪影，只有待机/移动/跳跃/闪避）；集齐 → 本命；施放任何技能（含普攻）→ 临时切形（`BeginSkillVisual`）。玩法集齐（B13/B14、HUD 金字）仍是四格（特质+三个技能），两者刻意分开。
- `CharacterInstance.VisualPersona` 只作展示用途，**判形象一律用 `VisualSkin`**（`RefreshVisualAnimation` 吃的是它）。
- **平A 也切形**（12-02 收口）：默认形象没有攻击帧，剑士平A 也会临时切成剑客；`BeginSkillVisual` 无 `keepDefaultSkin` 例外。五个人设现在都有美术，不再有「无美术人设用匕首突进兜底」的分支。
- 蒸汽机械师 8 组（无 Run，`SteamMechanic_Run` 借 Dodge 4 帧）；开火帧 2=0.20s、喷射帧 3=0.30s，与技能表前摇对齐。
- **钟表师**（`Docs/26`）9 组：`Attack` 8 / `Attack2` **6**（源条带 1920 宽画了 6 个人，不是 3）/ `Attack3` 8 / `Id` 8 / `Jump` 10 / `Dodge` 8 / `Run` 4 / `Idle` 8（= Attack 拷贝，只用帧00）/ `Superego` 7。帧 640×1024、PPU 640、脚底 `y=1023`、**脚底质心 `x=320`（画布中心）**，组件常量 `feetOffsetPixels = 512`。平A 三段命中帧都取 2（0.2s）；催龄/慢摆的结算落在播完（0.4s）。
- **地面特效的 sortingOrder 必须 < AI 角色**：玩家 10 / AI 5 / `SkillGroundRing` 4。钟表师慢摆领域 8 层原来写 `1+i`(1..7)，后三层会盖住 AI 身体，改成 `1+i/2`(1..4)。
- **`Resources.LoadAll` 会递归**：`Resources/SteamMechanic` 下 `Id/`、`Superego/` 两批旧图与前缀同名 → 新组件一律按显式路径 `Resources.Load<Sprite>("SteamMechanic/SteamMechanic_Idle_00")`。
- **素材接触表用 `.tools/steam_mech/preview_all.py`**（一次出 `preview.png` + `preview_default.png`）。列数必须按「该 bundle 最大帧数」定，按固定列数硬塞会把超出的帧写到画布外、看起来像重叠乱码。
- **白底稿的「亮白」不一定是没抠干净**：`build_frames.py` 对贴背景一圈做颜色反解 `C=(P-(1-a)·255)/a`，蒸汽原画本来就是白的，反解会忠实还原。要压暗在反解**之后**再加一道染色，别回头改洪水填充阈值。
- **序列帧缩放必须「组内固定比例」**：按帧 00 站姿高算出比例后全组共用。逐帧自适应会让「跳起收腿」的矮帧被放大成气球。放大 ≥2 倍时必须预乘 alpha 双线性（最近邻出锯齿）。
- **锚点选脚底质心，不选整体包围盒**：手臂前伸会让包围盒中心偏移，人物会横移。但原画若逐帧画在不同位置（钟表师 Jump 漂 0.12 格），任何锚点都消不掉——选脚底对齐，脚滑比整个人晃自然。

## 文档
- 一般文字说明 → docx；代码相关说明 → `Docs/*.md`。
- 改 UI 层级 / 显隐 / HUD 版式 → 同步 `Docs/03`；地图几何 / 落位 / 切镜 → `Docs/20`；移动 / 跳跃 → `Docs/22`。

## 工具链与素材
- 校验：`dotnet build .check/check.csproj --no-restore -v q --nologo`（含 `Assets/Editor`；**必须 `--no-restore`**，本机 Git Bash 缺 `APPDATA`/`PROGRAMDATA` 会报 NETSDK1060 `path1`）。belltest 同样编译后直接跑 `dotnet .check/belltest/bin/Debug/net10.0/belltest.dll`（`dotnet run` 会失败）。改纯 C# 数据表（如 `BattleMapInfo`）后必须跑一次 belltest。
- heredoc 里正则不可靠（`\s` 被吞，模式退化），扫描脚本写成 `.tools/*.py`；解析 `SampleScene.unity` 用纯字符串 split + 逐行状态机。
- **禁止 `git rm` 配通配符删资产**：`*` 会跨 `/`，`Assets/Resources/Spartan/*.png` 会匹配 Resources 下所有 PNG。用完整路径逐个删或 `os.remove`；误删恢复 `git reset HEAD -- Assets Docs` 再对 ` D` 文件分批 `checkout`（未跟踪文件必须提前备份）。
- 序列帧可能来自不同批次（PPU / pivot / 画布不同）：`ApplyFrame` 按每套素材自己的 PPU 换算脚底偏移，别写死常量。
- **朝向翻转的实际口径（12-02 核对）**：`CombatBody.UpdateFacing` 写的是 `SpriteRenderer.flipX = sign < 0`（不是 localScale 符号）。所以动画组件的 `ApplyFrame` 只设 `localScale` 的**绝对值** + `localPosition`，不碰 `flipX` —— 两者作用在不同对象上，不会互相覆盖。唯一额外写符号的是剑客闪避（`SwordsmanSpriteAnimation` 用 `scale * sign` 做翻滚方向镜像），它同时承受 flipX，属既有遗留，改前先验证。
- 源素材可能在 OneDrive 重定向的桌面：`C:\Users\Muwen\OneDrive\Desktop\...`，`C:\Users\Muwen\Desktop` 是空的。找「桌面上的素材」要去 OneDrive 那份。
- 动画打断语义：连续攻击打断上一段 → `FireImpact()` 补发；闪避 / 主动取消 → 作废不补发。
- 切图前先确认源图是否已有 alpha：`to_rgba` 只适合白底不透明源图；直通 alpha 源图沿用原 alpha 并外扩 RGB 1~2 轮。本机无图像库（无 Pillow / cv2 / numpy），走 `.tools/elf_ranger/png_io.py`（纯标准库）。
