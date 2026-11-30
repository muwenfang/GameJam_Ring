# 斯巴达人物动画序列帧

## 帧图片

路径：Assets/Resources/Spartan/ImportedFrames/{动作}/
命名：Spartan_{动作}_{两位帧号}.png
所有图片已去除外围白底，统一为 1536×1536 画布，并使用一致的脚底锚点。

| 动作 | 顺序 | 帧文件 |
|---|---|---|
| Idle（站姿） | 站姿 | Spartan_Idle_00 |
| Shield（举盾） | 举盾1 → 举盾2 → 举盾3 | Spartan_Shield_00 → _01 → _02 |
| Fall（下落） | 下落1 → 下落2 → 下落3 | Spartan_Fall_00 → _01 → _02 |
| Jump（跳跃） | 跳跃1 → 跳跃2 | Spartan_Jump_00 → _01 |
| Thrust（突刺） | 突刺1 → 突刺2 → 突刺3 → 突刺4 | Spartan_Thrust_00 → _01 → _02 → _03 |

## Unity 动画片段

路径：Assets/Animations/Spartan/Imported/
片段命名：Spartan_Imported_{动作}.anim
片段速度：12 FPS。Idle 循环播放；其余动作播放一次。

这些片段和图片作为新增资源保存。它们还没有绑定到角色战斗脚本或 Animator Controller。