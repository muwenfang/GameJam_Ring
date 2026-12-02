using UnityEngine;

namespace Ring.Stage
{
    /// <summary>
    /// 展示场景专用轻量行为树：攻击欲望 / 感知威胁 / 闪避(冷却+成功率) / 跳跃躲避 / 按职业走位。
    /// 不接真实战斗系统——没有 HP、伤害、死亡、胜负，纯粹是背景表演。
    /// 走位定义：持续左右行走改变站位，动机按职业不同：
    ///   - 游侠：拉开距离，保持在射程内即可；
    ///   - 机械师：贴近对手，散弹越近命中越多；
    ///   - 钟表师：针射出后朝发射方向前冲，尽快回收，接针后回中距。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StageBehaviorTree : MonoBehaviour
    {
        [Header("身份与朝向")]
        public string charType = "ElfRanger"; // ElfRanger / SteamMechanic / Clockmaker
        public int facing = 1;                // 1=朝右, -1=朝左（靠 SpriteRenderer.flipX 镜像）

        [Header("战斗节奏总倍率")]
        [Tooltip("整条时间轴的整体缩放。1=原速；3=三倍速（出招间隔、冷却、走位节拍、动作时长、动画播放全部 ÷3，走位速度与弹速 ×3）。")]
        public float tempoScale = 3f;

        [Header("行为参数")]
        public float dodgeCooldown = 0.35f;
        public float dodgeSuccessRate = 0.75f; // 被瞄准时成功做出闪避/跳开的比例
        public float attackDesire = 0.75f;    // 每次决策的攻击倾向
        public float dodgeDistance = 0.45f;   // 闪避横向位移
        public float jumpHeight = 0.90f;      // 跳跃弧顶高度（约 2.4 格）
        public float jumpDrift = 0.45f;       // 跳跃同时的横向位移，落地换位

        [Header("走位：左右行走改变站位")]
        public float walkSpeed = 0.62f;       // 行走速度（世界单位/秒）
        public float walkStepMin = 0.45f;     // 单段行走最短时长
        public float walkStepMax = 1.05f;     // 单段行走最长时长
        public float walkPauseMin = 0.12f;    // 两段行走之间的停顿
        public float walkPauseMax = 0.38f;
        public float arenaHalfWidth = 3.3f;   // 活动边界：离地面边缘留 1 格，别贴边站
        public float rangerDistance = 2.6f;   // 游侠：拉开到射程内（射程 3.4）
        public float mechanicDistance = 1.1f; // 机械师：贴近放散弹
        public float clockDistance = 2.1f;    // 钟表师：待机中距
        public float clockChaseDistance = 0.9f;// 钟表师：针飞行中前冲去回收
        public float standoffEpsilon = 0.10f; // 距离死区，避免左右抖动

        [Header("对手行为反应（策略）")]
        public float personalSpace = 1.30f;        // 警戒距离：对手进这个圈就算贴脸压制
        public float evadeBackoff = 1.40f;         // 被压制时的后退速度倍率（要高于追击的 1.25 才退得开）
        public float pressureDodgeCooldown = 1.20f;// 被逼近时翻滚换位的冷却
        public float pressureDodgeChance = 0.85f;  // 被逼近时选择翻滚而不是硬退的比例
        public float needleChaseMaxWait = 1.10f;   // 钟表师等安全窗口的上限，超时就不等了
        public float attackHoldChance = 0.65f;     // 对手正在空中/翻滚时，选择延后出招的比例
        public float evadeBonus = 0.90f;           // 被压制时额外拉开的目标距离

        [Header("主动跳跃节拍（提升观赏性）")]
        public float jumpShowcaseMin = 5.0f;
        public float jumpShowcaseMax = 7.5f;

        [Header("目标距离摆动（避免站定不动，制造持续拉扯）")]
        public float wobbleAmount = 0.70f;    // 理想距离的摆动幅度（世界单位）
        public float wobbleSpeed = 0.55f;     // 摆动角速度

        [Header("换人瞬间兜底图（统一资源首帧）")]
        public Sprite initialSprite;

        private Animator anim;
        private SpriteRenderer sr;
        private StageBattleDirector director;
        private StageAttackProjectiles projectiles;

        private float decisionTimer;
        private float attackCdTimer;
        private float dodgeCdTimer;
        private float actionTimer;
        private bool threatPending;
        private bool dodging;
        private bool jumping;

        // 动作位移：0=无 1=闪避 2=跳跃。用曲线逐帧推进，不能瞬移。
        private int motionType;
        private float motionElapsed;
        private float motionDuration;
        private Vector3 motionBase;

        // 走位 / 动画状态
        private bool chasingNeedle;           // 钟表师：针飞行中，朝发射方向前冲回收
        private float attackAnimTimer;        // 出招动画硬直，期间不切跑动动画
        private string currentAnim;           // 当前动画状态，避免每帧 Play 重置
        private float jumpShowcaseTimer;      // 展示性跳跃计时
        private int dodgeDir = -1;            // 闪避方向：恒为背向对手
        private float wobblePhase;            // 目标距离摆动相位，各角色随机错开
        private float groundY;                // 本角色落地高度，任何动作结束后强制归位
        private int jumpDir;                  // 本次跳跃的横向方向
        private float jumpTravel;             // 本次跳跃的横向位移量

        // 对手行为反应
        private float pressureDodgeCd;        // 被逼近时的翻滚冷却
        private float needleWaitTimer;        // 钟表师：出针后等待安全窗口的计时
        private float attackCommitTimer;      // 出招后的硬直窗口，供对手判断“它正在收招”
        private float suppressDesireTimer;    // 主动压住出招的剩余时间（换时机）

        /// <summary>走位可达的横向边界：比场地边界再收 0.45，别贴着画面边缘磨。</summary>
        public float WalkLimit => Mathf.Max(0.6f, arenaHalfWidth - 0.45f);

        /// <summary>是否正在行走（供对手判断“它是不是朝我走过来”）。</summary>
        public bool IsMoving => motionType == 0 && walkDir != 0 && walkStepTimer > 0f;

        /// <summary>当前行走方向：1 右、-1 左、0 站定。</summary>
        public int WalkDir => walkDir;

        /// <summary>是否正在闪避/跳跃（此时打它大概率空，可以换个时机）。</summary>
        public bool IsBusy => motionType != 0 || actionTimer > 0f;

        /// <summary>是否刚出过招、正处于收招硬直（对手可以趁这段空档做事）。</summary>
        public bool IsCommitted => attackCommitTimer > 0f;

        // 走位节拍：走一段 → 停一下 → 再走，避免每帧在死区边缘反复启停
        private int walkDir;
        private float walkStepTimer;
        private float walkPauseTimer;

        // —— 节奏换算：所有“秒”走 T()，所有“每秒”走 V() ——
        // 这样调整 tempoScale 一处即可整体变速，不必逐个参数改。
        private float Tempo => Mathf.Max(0.05f, tempoScale);
        /// <summary>时间量（冷却/时长/间隔）：倍率越高越短。</summary>
        private float T(float seconds) => seconds / Tempo;
        /// <summary>速率量（速度/角速度）：倍率越高越快。</summary>
        private float V(float speed) => speed * Tempo;

        public void Setup(StageBattleDirector d, StageAttackProjectiles p)
        {
            director = d;
            projectiles = p;
            anim = GetComponent<Animator>();
            sr = GetComponent<SpriteRenderer>();
            // 动画播放也要跟着变速，否则动作时长缩短后动画只播到前三成就被切断
            if (anim != null) anim.speed = Tempo;
            ResetState();
        }

        /// <summary>每次置入场地时调用：重置决策状态、朝向、回到平A。</summary>
        public void ResetState()
        {
            decisionTimer = Random.Range(0f, T(0.1f));
            attackCdTimer = 0f;
            dodgeCdTimer = 0f;
            actionTimer = 0f;
            threatPending = false;
            dodging = false;
            jumping = false;
            motionType = 0;
            chasingNeedle = false;
            attackAnimTimer = 0f;
            currentAnim = null;
            jumpShowcaseTimer = Random.Range(T(0.8f), T(1.6f));
            dodgeDir = -1;
            wobblePhase = Random.Range(0f, 6.283f);
            walkDir = 0;
            walkStepTimer = 0f;
            walkPauseTimer = Random.Range(T(walkPauseMin), T(walkPauseMax));
            jumpDir = 1;
            jumpTravel = 0f;
            pressureDodgeCd = 0f;
            needleWaitTimer = 0f;
            attackCommitTimer = 0f;
            suppressDesireTimer = 0f;
            // 记录落地高度：ResetState 都是在角色被摆到槽位之后调用
            transform.position = new Vector3(transform.position.x, transform.position.y, 0f);
            groundY = transform.position.y;
            // 刚被激活时 Animator 可能要下一帧才写入 sprite，先兜底，避免换人瞬间角色消失
            if (sr != null && initialSprite != null && sr.sprite == null)
                sr.sprite = initialSprite;
            ApplyFacing();
            PlayAttack();
        }

        private void ApplyFacing()
        {
            if (sr != null) sr.flipX = facing < 0;
        }

        public void SetAlpha(float a)
        {
            if (sr != null)
            {
                var c = sr.color;
                c.a = a;
                sr.color = c;
            }
        }

        private void Update()
        {
            if (director == null || director.IsSwapping) return;

            float dt = Time.deltaTime;
            dodgeCdTimer -= dt;
            attackCdTimer -= dt;
            attackAnimTimer -= dt;
            pressureDodgeCd -= dt;
            attackCommitTimer -= dt;

            UpdateMotion(dt);
            UpdateWalk(dt);
            ApplyFacing();

            // 主动跳跃节拍：没人打的时候也会带位移地跃一下，纯粹是走位表演
            jumpShowcaseTimer -= dt;
            if (jumpShowcaseTimer <= 0f)
            {
                jumpShowcaseTimer = Random.Range(T(jumpShowcaseMin), T(jumpShowcaseMax));
                if (motionType == 0 && actionTimer <= 0f) DoJump();
            }

            if (actionTimer > 0f)
            {
                actionTimer -= dt;
                if (actionTimer <= 0f)
                {
                    // 动作结束：只把高度归位并夹回场地。
                    // 横向位移保留——跳跃/闪避的价值就在于换了个站位。
                    motionType = 0;
                    float x = Mathf.Clamp(transform.position.x, -WalkLimit, WalkLimit);
                    transform.position = new Vector3(x, groundY, 0f);
                    dodging = false;
                    jumping = false;
                    walkPauseTimer = Random.Range(T(walkPauseMin), T(walkPauseMax));
                    walkDir = 0;
                    PlayAttack();
                }
            }

            decisionTimer -= dt;
            if (decisionTimer <= 0f)
            {
                decisionTimer = T(0.1f);
                Decide();
            }

            // 威胁反应：不等 0.1s 的决策节拍，每个 tick 都判一次。
            // 动作（跳跃/闪避）刚结束的这一帧也立刻接得上，不会白白吃掉一次躲闪机会。
            if (threatPending && motionType == 0 && actionTimer <= 0f)
            {
                threatPending = false;
                if (dodgeCdTimer <= 0f && Random.value < dodgeSuccessRate)
                {
                    if (Random.value < 0.55f) DoDodge(); else DoJump(true);
                }
            }

            // 贴脸反应：对手一路逼到面前（典型是机械师要贴近打满散弹），
            // 远程职业不能站着照样摆平A，退不开就翻滚换位，把距离重新拉开。
            if (charType != "SteamMechanic") ReactToPressure(dt);

            if (suppressDesireTimer > 0f) suppressDesireTimer -= dt;
        }

        /// <summary>读取对手的走位方向，判断它是不是正朝我压过来，并据此换位。</summary>
        private void ReactToPressure(float dt)
        {
            if (motionType != 0 || actionTimer > 0f || pressureDodgeCd > 0f) return;
            var opp = director.GetOpponent(this);
            if (opp == null) return;

            float myX = transform.position.x;
            float oppX = opp.transform.position.x;
            float dist = Mathf.Abs(oppX - myX);
            if (dist > personalSpace * 1.05f) return;

            bool closing = opp.IsMoving && opp.WalkDir != 0 && (myX - oppX) * opp.WalkDir > 0;
            if (!closing && dist > personalSpace * 0.8f) return;

            // 被逼到墙角时退无可退，交给 UpdateWalk 转成正面还手，不要在那儿翻滚
            bool pinned = (myX >= WalkLimit - 0.05f && oppX > myX) || (myX <= -WalkLimit + 0.05f && oppX < myX);
            if (pinned) return;

            pressureDodgeCd = T(pressureDodgeCooldown);
            if (Random.value < pressureDodgeChance) DoDodge();
        }

        /// <summary>轻量行为树的一次决策：威胁已在 Update 里即时处理，这里只负责攻击欲望与出手时机。</summary>
        private void Decide()
        {
            // 正在做动作（闪避/跳跃）时不做任何新决策，否则会在空中再次起跳、越跳越高
            if (motionType != 0 || actionTimer > 0f) return;

            if (attackCdTimer > 0f) return;

            if (suppressDesireTimer > 0f) return;

            // 换个时机：对手正在空中或翻滚，这一发大概率打空，先压一拍等它落地
            var opp = director != null ? director.GetOpponent(this) : null;
            if (opp != null && opp.IsBusy && Random.value < attackHoldChance)
            {
                suppressDesireTimer = T(0.20f);
                return;
            }

            // 攻击欲望：冷却结束且时机合适就出招
            if (Random.value < attackDesire)
            {
                DoAttack();
            }
        }

        /// <summary>
        /// 持续左右行走：按职业动机靠近/拉开对手，改变自身站位。
        /// 节奏是「走一段 → 停一下」，不是每帧重算方向。旧写法每帧判断一次距离，
        /// 一进入死区就停、下一帧 wobble 又让目标偏出死区，于是 1 帧走 1 帧停，
        /// 看上去就是卡住不动。
        /// 朝向规则：站着时面向对手；走动时朝向“行走方向”（向左走就转身，不会滑步）。
        /// </summary>
        private void UpdateWalk(float dt)
        {
            if (motionType != 0) return;
            var opp = director.GetOpponent(this);
            if (opp == null) return;

            float myX = transform.position.x;
            float oppX = opp.transform.position.x;
            float dist = Mathf.Abs(oppX - myX);
            int toward = oppX >= myX ? 1 : -1;

            // —— 读对手：它是不是正朝我走过来 ——
            bool oppClosing = opp.IsMoving && opp.WalkDir != 0 && (myX - oppX) * opp.WalkDir > 0;
            // 远程职业被贴脸就是被压制：放弃自己的站位意图，先拉开
            bool oppressed = charType != "SteamMechanic" && (oppClosing || dist < personalSpace);

            float baseDesired;
            if (charType == "ElfRanger") baseDesired = rangerDistance;
            else if (charType == "SteamMechanic") baseDesired = mechanicDistance;
            else baseDesired = clockDistance;

            // 钟表师：针射出去以后要不要现在就冲去回收，得看窗口。
            // 对手正逼过来、或者已经贴脸时，冲过去等于自己往散弹里送 —— 先等；
            // 对手正在收招硬直，才是回收针的安全空档，立刻前冲。
            bool needleChase = false;
            if (charType == "Clockmaker" && chasingNeedle)
            {
                needleWaitTimer += dt;
                bool safeWindow = opp.IsCommitted || (!oppClosing && dist > personalSpace * 0.95f);
                if (safeWindow || needleWaitTimer >= T(needleChaseMaxWait)) needleChase = true;
            }
            if (needleChase) baseDesired = clockChaseDistance;

            // 理想距离缓慢摆动：双方不会“各自满意”之后永久站定，形成持续的贴近/拉开
            float wobble = Mathf.Sin(Time.time * V(wobbleSpeed) + wobblePhase) * wobbleAmount;
            float desired = Mathf.Max(0.55f, baseDesired + wobble);

            // 被压制：不只是退得快，目标距离本身要拉开，否则它照样按原来的站位站着不动
            if (oppressed && !needleChase)
                desired = Mathf.Max(desired, baseDesired + evadeBonus);
            // 上限就是场地半宽：这样对手无论在哪儿，总有一侧站得下，
            // 不会出现“两侧都被墙顶住”导致来回摇摆。
            desired = Mathf.Min(desired, WalkLimit);

            if (walkDir != 0 && walkStepTimer > 0f)
            {
                // 行走段：按上一拍定下的方向走完，不再每帧改主意。
                // 注意必须同时判 walkDir：只判计时器的话，方向被清成 0 之后
                // 还会在这个分支里播 Run 却位移 0——就是“放着走路动画却原地不动”。
                walkStepTimer -= dt;
                // 追击比后退快：两边同速的话，一个逃一个追距离永远不变，
                // 实测距离会恒定卡在 4.7，机械师一辈子贴不上来。
                // 被压制时的后退要再快一档，否则一样逃不出追击速度。
                float gain;
                if (walkDir == toward) gain = dist > 3f ? 1.8f : 1.25f;
                else gain = oppressed ? evadeBackoff : 0.8f;
                float nx = myX + walkDir * V(walkSpeed) * gain * dt;
                if (nx > WalkLimit || nx < -WalkLimit)
                {
                    // 撞到场地边界：这一段提前结束，把摆动相位翻半圈，
                    // 下一拍就会改往反方向要距离，不会贴边站死
                    nx = Mathf.Clamp(nx, -WalkLimit, WalkLimit);
                    wobblePhase += Mathf.PI;
                    walkStepTimer = 0f;
                    walkPauseTimer = Random.Range(T(walkPauseMin), T(walkPauseMax));
                }
                transform.position = new Vector3(nx, groundY, 0f);
                // 走路朝向 = 行走方向：向左挪就镜像成朝左
                facing = walkDir;
                PlayAnim("Run");
                return;
            }
            walkStepTimer = 0f;

            // 停顿段：站着面向对手
            facing = toward;
            if (attackAnimTimer <= T(0.12f)) PlayAnim(AttackState());

            walkPauseTimer -= dt;
            if (walkPauseTimer > 0f) return;

            // 目标位置：站在对手外侧 desired 处。用“位置差”而不是“距离差”决定方向，
            // 这样被墙夹住时目标位置直接被 clamp 在墙内，角色会自然停下，
            // 而不是一直贴着墙往外推（旧写法实测把角色推到 x=4.5，跳出地面边缘）。
            float side = myX <= oppX ? -1f : 1f;
            float targetX = oppX + side * desired;

            // 这一侧站不开（目标落在场地外）：换到对手另一侧去。
            // 场上角色之间没有碰撞体积，直接走过去即可，所以不会“被堵在墙角”。
            // 不加这段的话，被逼到墙边的一方会一直站在 x=±WalkLimit 一动不动——
            // 探针实测游侠在墙边贴着对手站了 20 多秒，全程 walkDir=0。
            if (targetX > WalkLimit || targetX < -WalkLimit)
            {
                float alt = Mathf.Clamp(oppX - side * desired, -WalkLimit, WalkLimit);
                if (Mathf.Abs(alt - myX) > Mathf.Abs(Mathf.Clamp(targetX, -WalkLimit, WalkLimit) - myX))
                    targetX = alt;
            }
            targetX = Mathf.Clamp(targetX, -WalkLimit, WalkLimit);
            float dx = targetX - myX;

            if (Mathf.Abs(dx) < standoffEpsilon)
            {
                walkDir = 0;
                walkPauseTimer = Random.Range(T(walkPauseMin), T(walkPauseMax));
                return;
            }

            int move = dx > 0f ? 1 : -1;

            // 不设“太近就不许靠近”的硬挡：两人之间没有碰撞体积，靠各自的目标距离自然分开。

            // 已经顶到要去的边界就没必要再往前挤
            if ((move > 0 && myX > WalkLimit - 0.12f) || (move < 0 && myX < -WalkLimit + 0.12f))
            {
                walkDir = 0;
                walkPauseTimer = Random.Range(T(walkPauseMin), T(walkPauseMax));
                return;
            }

            walkDir = move;
            walkStepTimer = Mathf.Clamp(T(walkStepMin) + Mathf.Abs(dx) * T(0.45f), T(walkStepMin), T(walkStepMax));
        }

        private void DoAttack()
        {
            // 出招必须面向对手：走位时 facing 跟着移动方向，这里纠正回来，否则子弹会朝背后打
            var opp = director != null ? director.GetOpponent(this) : null;
            if (opp != null) facing = opp.transform.position.x >= transform.position.x ? 1 : -1;
            ApplyFacing();

            PlayAttack();
            attackCdTimer = AttackPeriod();
            attackCommitTimer = T(0.35f); // 收招硬直窗口：对手会读到“它正在收招”
            if (projectiles != null) projectiles.Fire(transform, facing, charType);
            // 钟表师：针射出，进入待回收状态——但真正前冲要等安全窗口
            if (charType == "Clockmaker")
            {
                chasingNeedle = true;
                needleWaitTimer = 0f;
            }
            // 从出招起手开始，对手就能感知到威胁
            if (director != null) director.NotifyAttack(this);
        }

        private void DoDodge()
        {
            if (motionType != 0 || actionTimer > 0f) return; // 动作中不允许叠加
            float dur = T(0.50f);
            dodgeCdTimer = T(dodgeCooldown);
            actionTimer = dur;
            dodging = true;
            jumping = false;
            // 闪避方向恒为背向对手（与当前 facing 无关）
            var opp = director != null ? director.GetOpponent(this) : null;
            int toward = opp != null && opp.transform.position.x >= transform.position.x ? 1 : -1;
            dodgeDir = -toward;
            // 退无可退时别扭一下原地：往另一侧闪，真的换掉站位
            float probe = transform.position.x + dodgeDir * dodgeDistance;
            if (probe > WalkLimit || probe < -WalkLimit) dodgeDir = toward;
            // 背向对手闪身：位置真的往后挪，不是原地抖一下
            jumpDir = dodgeDir;
            jumpTravel = dodgeDistance;
            StartMotion(1, dur);
            PlayAnim("Dodge");
        }

        private void DoJump(bool asDodge = false)
        {
            if (motionType != 0 || actionTimer > 0f) return; // 动作中不允许叠加，否则起跳基座越来越高
            float dur = T(0.80f);
            // 只有“为了躲”的跳跃才占闪避冷却；纯走位跳跃不该堵住后面真的闪避
            if (asDodge) dodgeCdTimer = T(dodgeCooldown);
            actionTimer = dur;
            dodging = false;
            jumping = true;

            var opp = director != null ? director.GetOpponent(this) : null;
            int toward = opp != null && opp.transform.position.x >= transform.position.x ? 1 : -1;
            // 跳跃一定要换位置：一半概率后撤拉开，一半概率前压逼近
            jumpDir = (asDodge || Random.value < 0.5f) ? -toward : toward;
            jumpTravel = jumpDrift;
            if ((jumpDir > 0 && transform.position.x > WalkLimit - 0.2f) ||
                (jumpDir < 0 && transform.position.x < -WalkLimit + 0.2f))
            {
                jumpDir = -jumpDir;
            }
            StartMotion(2, dur);
            PlayAnim("Jump");
        }

        private void StartMotion(int type, float duration)
        {
            motionType = type;
            motionElapsed = 0f;
            motionDuration = duration;
            motionBase = transform.position;
        }

        private void UpdateMotion(float dt)
        {
            if (motionType == 0) return;
            motionElapsed += dt;
            float t = Mathf.Clamp01(motionElapsed / motionDuration);
            Vector3 p;

            if (motionType == 1)
            {
                // 闪身：位移单调推到终点（不回弹），落地就留在新位置
                float ease = 1f - (1f - t) * (1f - t);
                p = motionBase + Vector3.right * (jumpDir * jumpTravel * ease);
            }
            else
            {
                // 跳跃：纵向抛物线 + 横向匀速漂移，落地在新位置
                float up = Mathf.Sin(Mathf.PI * t);
                float drift = Mathf.SmoothStep(0f, 1f, t);
                p = motionBase + Vector3.right * (jumpDir * jumpTravel * drift);
                p.y = motionBase.y + jumpHeight * up;
            }

            // 动作位移也要夹在场地内，否则跳一下就越过地面边缘
            p.x = Mathf.Clamp(p.x, -WalkLimit, WalkLimit);
            transform.position = p;
        }

        private string AttackState()
        {
            return charType == "Clockmaker" ? "Attack1" : "Attack";
        }

        /// <summary>统一动画入口：只在状态变化时 Play，避免每帧重置导致动画卡住。</summary>
        private void PlayAnim(string state)
        {
            if (anim == null || string.IsNullOrEmpty(state)) return;
            if (currentAnim == state) return;
            currentAnim = state;
            anim.Play(state, 0, 0f);
        }

        private void PlayAttack()
        {
            attackAnimTimer = T(0.35f);
            PlayAnim(AttackState());
        }

        /// <summary>对手出招起手时由导演调用。</summary>
        public void NotifyThreat()
        {
            threatPending = true;
        }

        /// <summary>针折返到钟表师面前时调用：播放第三段接针。</summary>
        public void OnNeedleCaught()
        {
            // 接针可能发生在跳跃/闪避中途：只把高度归位，横向站位保留
            motionType = 0;
            float x = Mathf.Clamp(transform.position.x, -WalkLimit, WalkLimit);
            transform.position = new Vector3(x, groundY, 0f);
            chasingNeedle = false;
            actionTimer = T(0.5f);
            dodging = false;
            jumping = false;
            attackAnimTimer = T(0.5f);
            PlayAnim("Attack3");
        }

        private float AttackPeriod()
        {
            if (charType == "ElfRanger") return T(0.9f);
            if (charType == "SteamMechanic") return T(0.86f);
            return T(1.2f);
        }
    }
}
