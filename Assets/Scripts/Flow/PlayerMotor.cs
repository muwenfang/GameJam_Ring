using Ring.Characters;
using Ring.Combat;
using Ring.Inputs;
using UnityEngine;

namespace Ring.Flow
{
    /// <summary>
    /// 玩家输入适配层。移动/跳跃/闪避/击退的实际执行都在 <see cref="CombatBody"/>，
    /// 这样 AI 也能挂同一个运动体，而不必复制一份玩家逻辑。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterInstance))]
    [RequireComponent(typeof(CombatBody))]
    [AddComponentMenu("钟声/玩家移动 PlayerMotor")]
    public sealed class PlayerMotor : MonoBehaviour
    {
        [Header("场地")]
        [SerializeField] private float unitsPerCell = 1f;
        [SerializeField] private bool clampToArena = true;
        [SerializeField] private Vector2 arenaCenter;
        [SerializeField] private float arenaRadius = 6.5f;

        [Header("动作")]
        [SerializeField] private bool enableDodge = true;
        [SerializeField] private bool enableJump = true;
        [SerializeField] private bool logActionInputs;

        [Header("键位口径（横版地面）")]
        [Tooltip("开：W 与 Space 一样触发跳跃；S 不产生任何推进（角色只能在地面左右移动）。关：只认 Jump 键。")]
        [SerializeField] private bool moveUpAlsoJumps = true;

        private CharacterInstance instance;
        private CombatBody body;
        private SwordsmanSpriteAnimation spriteAnimation;
        private SpartanSpriteAnimation spartanAnimation;
        private ElfRangerSpriteAnimation rangerAnimation;
        private SteamMechanicSpriteAnimation steamAnimation;
        private ClockmakerSpriteAnimation clockmakerAnimation;
        private DefaultCharacterSpriteAnimation defaultAnimation;

        public bool HasDodgeInvulnerability => body != null && body.HasDodgeInvulnerability;

        private void Awake()
        {
            instance = GetComponent<CharacterInstance>();
            body = GetComponent<CombatBody>();
            // 横版口径：可走区间来自 Inspector 的圆形外接矩形，竖向由 CombatBody 锁定在地面线上。
            // 地面线先取出生的世界高度，避免生成后第一帧被拉回收起；落位层随后会用真实地图覆盖。
            body.ConfigureArenaRect(
                new Vector2(arenaCenter.x - arenaRadius, arenaCenter.y - arenaRadius),
                new Vector2(arenaCenter.x + arenaRadius, arenaCenter.y + arenaRadius),
                unitsPerCell, transform.position.y);
            body.SetActionEnabled(enableDodge, enableJump);
        }

        private void Update()
        {
            // 场景中可能残留旧的测试 PlayerMotor；只有真正的玩家角色读取全局输入。
            if (instance == null || body == null || !instance.IsPlayer || instance.IsDead)
            {
                return;
            }

            GameInput input = GameInput.Instance;
            if (input == null)
            {
                return;
            }

            // 横版地面：只取水平分量。W/S 不再产生推进（S 完全无功能，W 改为跳跃）。
            // 竖向移动由 CombatBody 的地面锁定兜底，这里不把 W/S 传给运动体，避免「按住 W 一直往上飘」。
            Vector2 axis = input.MoveAxis;
            Vec2 move = new Vec2(axis.x, 0f);
            // 攻击动画期间保留施放时锁定的朝向，避免移动输入把 SpriteRenderer.flipX 改回去。
            // 跳跃 / 闪避不算：这两个动作期间仍允许（跳跃）或本来就禁止（闪避）转身。
            SpartanSpriteAnimation spartanMotion = SpartanAnimation;
            SteamMechanicSpriteAnimation steamMotion = SteamAnimation;
            ClockmakerSpriteAnimation clockmakerMotion = ClockmakerAnimation;
            DefaultCharacterSpriteAnimation defaultMotion = DefaultAnimation;
            bool actionPlaying = (SpriteAnimation != null && SpriteAnimation.IsActing)
                                 || (spartanMotion != null && spartanMotion.IsActing
                                     && !spartanMotion.IsJumping && !spartanMotion.IsDodging)
                                 || (RangerAnimation != null && RangerAnimation.IsActing)
                                 || (steamMotion != null && steamMotion.IsActing
                                     && !steamMotion.IsJumping && !steamMotion.IsDodging)
                                 || (clockmakerMotion != null && clockmakerMotion.IsActing
                                     && !clockmakerMotion.IsJumping && !clockmakerMotion.IsDodging)
                                 || (defaultMotion != null && defaultMotion.IsActing
                                     && !defaultMotion.IsJumping && !defaultMotion.IsDodging);

            // 先处理闪避，再更新朝向：闪避方向要按「按下瞬间的朝向」判前后，
            // 而且闪避过程中 SetMoveInput 不能翻转朝向，否则后撤会被渲染成前冲。
            Vec2 facingBeforeDodge = body.FacingVector;
            bool dodged = input.DodgePressed && body.RequestDodge(move);
            body.SetMoveInput(move, updateFacing: !actionPlaying && !body.IsDodging);

            // 和 CombatBody 实际会不会动保持一致：施法锁 / 冲刺锁期间不出跑步分镜，
            // 避免「脚不动、跑步动画照播」这种看起来像卡死的表现。
            bool moving = move.SqrMagnitude > CombatMath.Epsilon
                          && !body.IsDodging
                          && !body.MovementLocked
                          && !instance.Combat.Immobile && !instance.Derived.Immobile;
            SetAnimationsMoving(moving);

            if (dodged)
            {
                // 文档口径：输入方向为后撤方向；无输入时向背后退，播 DodgeBack。
                ElfRangerSpriteAnimation ranger = RangerAnimation;
                if (ranger != null)
                {
                    bool forward = Vec2.Dot(body.DodgeDirection, facingBeforeDodge) > 0f;
                    ranger.PlayDodge(forward);
                }

                // 斯巴达没有专用闪避序列帧：用 Fall 的腾空收腿姿态顶替（0.25s，正好是闪避时长）。
                spartanMotion?.PlayDodge();

                // 蒸汽机械师 / 默认形象各有 4 / 7 帧闪避分镜。
                steamMotion?.PlayDodge();
                clockmakerMotion?.PlayDodge();
                defaultMotion?.PlayDodge();

                // 剑士有 6 帧翻滚（24fps = 0.25s，与闪避位移同步）。
                // 素材固定朝右，往左闪时传 -1 做水平镜像，避免「向左位移、向右翻滚」；
                // 镜像只改自己的 localScale.x，不动 CombatBody 的 flipX 口径。
                SwordsmanSpriteAnimation sword = SpriteAnimation;
                if (sword != null)
                {
                    sword.PlayDodge(body.DodgeDirection.X);
                }
            }

            // W 与 Space 同为跳跃键；W 走 MoveUp 动作的按下沿，按住不会连跳。
            bool jumpPressed = input.JumpPressed
                               || (moveUpAlsoJumps && input.WasPressed(InputActionId.MoveUp));

            if (jumpPressed && body.RequestJump())
            {
                // 跳跃分镜显式绑定：与 SetMoving / PlayPunch / PlayDash 一样由输入适配层驱动。
                // 游侠有 Jump_00~05；斯巴达用 7 帧 JumpSheet；剑士没有跳跃序列帧，保持当前帧。
                // 动画组件内部对 IsAirborne 的轮询仅作兜底（覆盖 AI / 技能起跳），并做幂等保护。
                RangerAnimation?.PlayJump();
                spartanMotion?.PlayJump();
                steamMotion?.PlayJump();
                clockmakerMotion?.PlayJump();
                defaultMotion?.PlayJump();
            }

            if (logActionInputs && (input.DodgePressed || jumpPressed))
            {
                Debug.Log("[" + instance.DisplayName + "] 输入 闪避=" + input.DodgePressed
                          + " 跳跃=" + jumpPressed, this);
            }
        }

        public void SetArenaCenter(Vector3 worldCenter)
        {
            arenaCenter = new Vector2(worldCenter.x, worldCenter.y);
            body?.SetArenaCenter(arenaCenter);
        }

        public void SetArenaCenter(Vector2 center)
        {
            arenaCenter = center;
            body?.SetArenaCenter(center);
        }

        /// <summary>
        /// 同步「一格 = 多少世界单位」。只改格距，不动场地半径——
        /// 半径由落位层按地图场地单独配置（见 MatchSpawner）。
        /// </summary>
        public void SetUnitsPerCell(float units)
        {
            unitsPerCell = units > 0f ? units : 1f;
            body?.SetUnitsPerCell(unitsPerCell);
        }

        private void SetAnimationsMoving(bool moving)
        {
            // 每帧都同步：五套动画组件常驻、按形象切换 enabled，被禁用的那套不会收到
            // SetMoving，重新启用时（技能结束切回）需要下一帧立刻纠正到真实移动状态。
            // 组件自身对相同值会早退。
            SwordsmanSpriteAnimation animation = SpriteAnimation;
            if (animation != null)
            {
                animation.SetMoving(moving);
            }

            SpartanAnimation?.SetMoving(moving);
            RangerAnimation?.SetMoving(moving);
            SteamAnimation?.SetMoving(moving);
            ClockmakerAnimation?.SetMoving(moving);
            DefaultAnimation?.SetMoving(moving);
        }

        // 技能临时换形时组件只是切 enabled：缓存只在仍启用时复用。
        private SwordsmanSpriteAnimation SpriteAnimation
        {
            get
            {
                if (spriteAnimation == null || !spriteAnimation.enabled)
                {
                    spriteAnimation = instance != null
                        ? instance.GetVisualComponent<SwordsmanSpriteAnimation>()
                        : GetComponentInChildren<SwordsmanSpriteAnimation>();
                }

                return spriteAnimation;
            }
        }

        private SpartanSpriteAnimation SpartanAnimation
        {
            get
            {
                if (spartanAnimation == null || !spartanAnimation.enabled)
                {
                    spartanAnimation = instance != null
                        ? instance.GetVisualComponent<SpartanSpriteAnimation>()
                        : GetComponentInChildren<SpartanSpriteAnimation>();
                }

                return spartanAnimation;
            }
        }

        private ElfRangerSpriteAnimation RangerAnimation
        {
            get
            {
                if (rangerAnimation == null || !rangerAnimation.enabled)
                {
                    rangerAnimation = instance != null
                        ? instance.GetVisualComponent<ElfRangerSpriteAnimation>()
                        : GetComponentInChildren<ElfRangerSpriteAnimation>();
                }

                return rangerAnimation;
            }
        }

        private SteamMechanicSpriteAnimation SteamAnimation
        {
            get
            {
                if (steamAnimation == null || !steamAnimation.enabled)
                {
                    steamAnimation = instance != null
                        ? instance.GetVisualComponent<SteamMechanicSpriteAnimation>()
                        : GetComponentInChildren<SteamMechanicSpriteAnimation>();
                }

                return steamAnimation;
            }
        }

        private DefaultCharacterSpriteAnimation DefaultAnimation
        {
            get
            {
                if (defaultAnimation == null || !defaultAnimation.enabled)
                {
                    defaultAnimation = instance != null
                        ? instance.GetVisualComponent<DefaultCharacterSpriteAnimation>()
                        : GetComponentInChildren<DefaultCharacterSpriteAnimation>();
                }

                return defaultAnimation;
            }
        }

        private ClockmakerSpriteAnimation ClockmakerAnimation
        {
            get
            {
                if (clockmakerAnimation == null || !clockmakerAnimation.enabled)
                {
                    clockmakerAnimation = instance != null
                        ? instance.GetVisualComponent<ClockmakerSpriteAnimation>()
                        : GetComponentInChildren<ClockmakerSpriteAnimation>();
                }

                return clockmakerAnimation;
            }
        }
    }
}
