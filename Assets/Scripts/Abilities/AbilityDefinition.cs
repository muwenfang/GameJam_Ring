using System;
using System.Collections.Generic;
using Ring.Characters;
using Ring.Core;

namespace Ring.Abilities
{
    /// <summary>技能的作用形状。只用于数据描述与后续战斗层分工，不影响属性计算。</summary>
    public enum AbilityShape
    {
        /// <summary>未指定（纯被动/纯数值效果）。</summary>
        None = 0,

        /// <summary>作用于自身。</summary>
        Self = 1,

        /// <summary>矩形（长 × 宽）。</summary>
        Rect = 2,

        /// <summary>直线弹道（长 × 宽）。</summary>
        Line = 3,

        /// <summary>扇形（射程 + 总散射角）。</summary>
        Fan = 4,

        /// <summary>圆形（半径）。</summary>
        Circle = 5,

        /// <summary>地面区域（可在前方指定格）。</summary>
        Ground = 6,
    }

    /// <summary>
    /// 一条能力的完整数值定义。25 条（5 人设 × 5 槽）的默认值在 <see cref="AbilityCatalog"/>，
    /// 这里只负责存数据、自检与摘要，不含任何运行时状态。
    ///
    /// 数值约定（避免用 nullable 造成 YAML 难读）：
    ///   · 0 = 该字段不生效；
    ///   · 倍率类字段 0 表示「无修正」，填 1.5 就是 ×1.5；
    ///   · 百分比类字段填 0.3 表示 30%。
    /// 冷却为 0 表示「跟随身体的基础攻击间隔」（普攻槽就是这样）。
    ///
    /// 增益/减益的归属约定：
    ///   · <see cref="AbilityShape.Self"/> 的技能，治疗/减伤/倍率类字段是**自己**的增益；
    ///   · 其余形状（矩形/扇形/直线/圆形/地面）的这些字段修饰的是**命中目标**（例如催龄的
    ///     攻速/防御 −20%）；控制类字段（减速/眩晕/定身/击退）永远作用于目标。
    ///   · 混合技能（狂战：投矛 Line + 自身狂战）用 <see cref="StatModifiersOnTargets"/> 显式区分：
    ///     置 true 表示倍率只挂目标，false（默认）表示同时挂施法者。
    /// 这套约定让「一条数据同时描述施法者与受害者」变得可判定，后续战斗层照此执行即可。
    /// </summary>
    [Serializable]
    public sealed class AbilityDefinition
    {
        // ---------- 身份 ----------
        public PersonaId Persona;
        public AbilitySlot Slot;
        public string AbilityName = string.Empty;
        public string Description = string.Empty;

        // ---------- 作用方式 ----------
        public AbilityShape Shape;

        /// <summary>需要鼠标指定位置（缚地荆棘是唯一一条）。</summary>
        public bool RequiresPointerTarget;

        /// <summary>施法期间无法移动（紧急排气/自然恩赐这类短暂停顿）。</summary>
        public float ImmobileSeconds;

        /// <summary>施法期间有无敌帧（绝对防御不是无敌，是减伤）。</summary>
        public bool InvulnerableDuring;

        /// <summary>可再次点击提前结束（绝对防御/沉腰调息）。</summary>
        public bool CanCancelEarly;

        // ---------- 时间 ----------
        public float CooldownSeconds;
        public float WindupSeconds;

        /// <summary>姿态/状态/地形的持续时间。</summary>
        public float DurationSeconds;

        // ---------- 空间 ----------
        public float RangeCells;
        public float AreaLengthCells;
        public float AreaWidthCells;
        public float RadiusCells;
        public float SpreadDegrees;

        // ---------- 伤害 ----------
        public float Damage;
        public float PelletDamage;
        public int PelletCount;

        /// <summary>弹丸速度（格/秒）。0 表示近战即时判定。</summary>
        public float ProjectileSpeed;

        /// <summary>弹丸飞到最远端后折返（时钟飞刃）。</summary>
        public bool Returns;

        /// <summary>折返/二段伤害（时钟飞刃回程 4、狂战投矛 8）。</summary>
        public float SecondaryDamage;

        /// <summary>需要命中多少枚弹丸才触发附加效果（高压喷射 ≥3 枚减速）。</summary>
        public int HitsRequiredForBonus;

        // ---------- 位移 ----------
        public float DashCells;
        public float DashSpeedCellsPerSecond;

        // ---------- 控制 ----------
        public float SlowPercent;
        public float SlowSeconds;
        public float StunSeconds;
        public float RootSeconds;
        public float KnockbackCells;

        /// <summary>易伤：目标受到伤害 +15% 时填 0.15。</summary>
        public float DamageTakenBonusPercent;

        // ---------- 治疗与增益 ----------
        public float HealAmount;
        public float HealPerSecond;

        /// <summary>
        /// 按生命上限百分比计算的每秒回复（斯巴达韧性 3% 填 0.03）。
        /// 与 <see cref="HealPerSecond"/> 相加：角色生命上限变化（复制体 −20%）时回复量同步缩放，
        /// 不会像固定值那样在复制体上「相对变强」。
        /// </summary>
        public float HealPercentPerSecond;

        /// <summary>
        /// **未集齐该人设整套**时的每秒回复百分比（斯巴达韧性：集齐 3% / 未集齐 2%，此处填 0.02）。
        /// 填 0 表示「未集齐也沿用 <see cref="HealPercentPerSecond"/>」，与旧资产行为一致。
        /// 「集齐」口径与钟声 B13/B14 相同：特质 + 本我/自我/超我 四格同人设（不含普攻）。
        /// </summary>
        public float HealPercentPerSecondIncomplete;

        public float ShieldAmount;
        public float ShieldSeconds;

        /// <summary>减伤绝对值加成（敛息 +30% 减伤填 0.3）。</summary>
        public float DamageReductionBonus;

        /// <summary>受伤倍率（紧急排气 受伤 −25% 填 0.75）。</summary>
        public float DamageTakenMultiplier;

        /// <summary>移速倍率（高性能模式 ×1.5、绝对防御 ×0.5）。</summary>
        public float MoveSpeedMultiplier;

        /// <summary>移速随当前生命比例缩放（过载损耗：移速 = 基础 × 当前生命 / 生命上限）。</summary>
        public bool MoveSpeedScalesWithHealth;

        /// <summary>攻击速度倍率（高性能模式 ×1.5）。</summary>
        public float AttackSpeedMultiplier;

        /// <summary>防御倍率（狂战 防御 −30% 填 0.7）。</summary>
        public float DefenseMultiplier;

        /// <summary>防御绝对值加成（斯巴达韧性 +8）。</summary>
        public float DefenseFlatBonus;

        /// <summary>直接覆盖攻击间隔（狂战单刀 0.5 秒）。</summary>
        public float AttackIntervalOverride;

        /// <summary>覆盖平A伤害（狂战单刀 2 点）。</summary>
        public float BasicAttackDamageOverride;

        /// <summary>
        /// 倍率字段（移速/攻速/防御）只作用于**命中目标**，不给施法者挂同名限时修正。
        ///
        /// 默认 false = 倾向施法者（自我增益、狂战这种「投矛 + 自身狂战」的混合技能）。
        /// 催龄、慢摆这类「削弱敌人」的技能必须置 true，否则施法者会吃到自己那 0.8 / 0.6 倍率。
        /// 依据见类注释的「增益/减益归属约定」：非 Self 形状的倍率默认描述目标。
        /// </summary>
        public bool StatModifiersOnTargets;

        // ---------- 层数 / 计数 ----------
        public int MaxStacks;
        public float StackDurationSeconds;

        /// <summary>每层增伤（剑意 0.1 = +10%）。</summary>
        public float StackDamageBonus;

        /// <summary>每层移速加成（风之优雅 0.05 = +5%）。</summary>
        public float StackMoveSpeedBonus;

        /// <summary>满层时下一次攻击的额外伤害（重箭 +2）。</summary>
        public float StackAttackDamageBonus;

        /// <summary>需要累计多少次才触发（力量 3 次平A / 过载损耗 3 次受击）。</summary>
        public int RequiredHitsForTrigger;

        /// <summary>计数窗口：多久没再次命中就清零（力量的 1.5 秒）。</summary>
        public float TriggerWindowSeconds;

        /// <summary>触发后给目标的抗性时长（眩晕后 1.5 秒免疫）。</summary>
        public float StunResistanceSeconds;

        // ---------- 备注 ----------
        public string Notes = string.Empty;

        // ---------- 效果引用（effectRefs → 执行器映射） ----------
        /// <summary>
        /// 该能力用到的 13 类效果原语组合，即架构文档 §6 里的 <c>effectRefs[]</c>。
        /// 纯数据、资产里可增删改；运行时由 <see cref="AbilityExecutorRegistry"/> 按
        /// <see cref="AbilityEffectRef.EffectId"/> 解析成执行器，因此「改效果组合」不改代码。
        /// 代码种子构建的实例默认为空列表，<see cref="AbilityCatalog.CreateSeedDefinitions"/> 会按字段自动推导填好。
        /// </summary>
        public List<AbilityEffectRef> EffectRefs = new List<AbilityEffectRef>();

        /// <summary>是否是常驻被动。</summary>
        public bool IsPassive
        {
            get { return Slot.IsPassive(); }
        }

        /// <summary>是否是普攻槽。</summary>
        public bool IsBasicAttack
        {
            get { return Slot.IsBasicAttack(); }
        }

        /// <summary>是否有任意主动冷却（普攻为 false）。</summary>
        public bool HasCooldown
        {
            get { return CooldownSeconds > 0f; }
        }

        public AbilityDefinition Clone()
        {
            var copy = new AbilityDefinition();
            copy.CopyFrom(this);
            return copy;
        }

        public void CopyFrom(AbilityDefinition other)
        {
            if (other == null || ReferenceEquals(other, this))
            {
                return;
            }

            Persona = other.Persona;
            Slot = other.Slot;
            AbilityName = other.AbilityName;
            Description = other.Description;
            Shape = other.Shape;
            RequiresPointerTarget = other.RequiresPointerTarget;
            ImmobileSeconds = other.ImmobileSeconds;
            InvulnerableDuring = other.InvulnerableDuring;
            CanCancelEarly = other.CanCancelEarly;
            CooldownSeconds = other.CooldownSeconds;
            WindupSeconds = other.WindupSeconds;
            DurationSeconds = other.DurationSeconds;
            RangeCells = other.RangeCells;
            AreaLengthCells = other.AreaLengthCells;
            AreaWidthCells = other.AreaWidthCells;
            RadiusCells = other.RadiusCells;
            SpreadDegrees = other.SpreadDegrees;
            Damage = other.Damage;
            PelletDamage = other.PelletDamage;
            PelletCount = other.PelletCount;
            ProjectileSpeed = other.ProjectileSpeed;
            Returns = other.Returns;
            SecondaryDamage = other.SecondaryDamage;
            HitsRequiredForBonus = other.HitsRequiredForBonus;
            DashCells = other.DashCells;
            DashSpeedCellsPerSecond = other.DashSpeedCellsPerSecond;
            SlowPercent = other.SlowPercent;
            SlowSeconds = other.SlowSeconds;
            StunSeconds = other.StunSeconds;
            RootSeconds = other.RootSeconds;
            KnockbackCells = other.KnockbackCells;
            DamageTakenBonusPercent = other.DamageTakenBonusPercent;
            HealAmount = other.HealAmount;
            HealPerSecond = other.HealPerSecond;
            HealPercentPerSecond = other.HealPercentPerSecond;
            HealPercentPerSecondIncomplete = other.HealPercentPerSecondIncomplete;
            ShieldAmount = other.ShieldAmount;
            ShieldSeconds = other.ShieldSeconds;
            DamageReductionBonus = other.DamageReductionBonus;
            DamageTakenMultiplier = other.DamageTakenMultiplier;
            MoveSpeedMultiplier = other.MoveSpeedMultiplier;
            MoveSpeedScalesWithHealth = other.MoveSpeedScalesWithHealth;
            AttackSpeedMultiplier = other.AttackSpeedMultiplier;
            DefenseMultiplier = other.DefenseMultiplier;
            DefenseFlatBonus = other.DefenseFlatBonus;
            AttackIntervalOverride = other.AttackIntervalOverride;
            BasicAttackDamageOverride = other.BasicAttackDamageOverride;
            StatModifiersOnTargets = other.StatModifiersOnTargets;
            MaxStacks = other.MaxStacks;
            StackDurationSeconds = other.StackDurationSeconds;
            StackDamageBonus = other.StackDamageBonus;
            StackMoveSpeedBonus = other.StackMoveSpeedBonus;
            StackAttackDamageBonus = other.StackAttackDamageBonus;
            RequiredHitsForTrigger = other.RequiredHitsForTrigger;
            TriggerWindowSeconds = other.TriggerWindowSeconds;
            StunResistanceSeconds = other.StunResistanceSeconds;
            Notes = other.Notes;
            EffectRefs = CloneEffectRefs(other.EffectRefs);
        }

        private static List<AbilityEffectRef> CloneEffectRefs(List<AbilityEffectRef> source)
        {
            var copy = new List<AbilityEffectRef>();
            if (source == null)
            {
                return copy;
            }

            for (int i = 0; i < source.Count; i++)
            {
                copy.Add(source[i] != null ? source[i].Clone() : null);
            }

            return copy;
        }

        /// <summary>该能力的效果原语摘要（Editor 列表与文档生成用）。</summary>
        public string ToEffectSummary()
        {
            return AbilityEffectRefs.ToSummary(this);
        }

        /// <summary>把全部 effectRefs 解析成执行器实例，供战斗层与校验工具消费。</summary>
        public IReadOnlyList<AbilityEffectInstance> DescribeEffects()
        {
            return AbilityExecutorRegistry.DescribeAll(this);
        }

        /// <summary>技能卡上显示的名字：「剑客·本我 突进斩」。</summary>
        public string ToDisplayName()
        {
            string persona = PersonaIds.ToChineseName(Persona);
            return persona + "·" + Slot.ToDisplayName() + (string.IsNullOrEmpty(AbilityName) ? string.Empty : " " + AbilityName);
        }

        /// <summary>一行摘要，Editor 列表与日志用。</summary>
        public string ToSummary()
        {
            var builder = new System.Text.StringBuilder();
            builder.Append(ToDisplayName());

            if (Damage > 0f)
            {
                builder.Append("｜伤害 ").Append(AbilityMath.Number(Damage));
            }

            if (PelletCount > 0 && PelletDamage > 0f)
            {
                builder.Append("｜").Append(PelletCount).Append("×").Append(AbilityMath.Number(PelletDamage));
            }

            if (CooldownSeconds > 0f)
            {
                builder.Append("｜CD ").Append(AbilityMath.Number(CooldownSeconds)).Append("s");
            }

            if (WindupSeconds > 0f)
            {
                builder.Append("｜前摇 ").Append(AbilityMath.Number(WindupSeconds)).Append("s");
            }

            if (RangeCells > 0f)
            {
                builder.Append("｜射程 ").Append(AbilityMath.Number(RangeCells)).Append(" 格");
            }

            if (RadiusCells > 0f)
            {
                builder.Append("｜半径 ").Append(AbilityMath.Number(RadiusCells)).Append(" 格");
            }

            if (AreaLengthCells > 0f && AreaWidthCells > 0f)
            {
                builder.Append("｜").Append(AbilityMath.Number(AreaLengthCells)).Append("×")
                    .Append(AbilityMath.Number(AreaWidthCells));
            }

            if (MaxStacks > 0)
            {
                builder.Append("｜").Append(MaxStacks).Append(" 层");
            }

            return builder.ToString();
        }

        /// <summary>数据自检：只查「明显不可能是策划意图」的配置错误与遗漏。</summary>
        public void CollectIssues(ValidationReport report)
        {
            if (report == null)
            {
                return;
            }

            string context = ToDisplayName();

            if (!PersonaIds.IsDefined(Persona))
            {
                report.Error(context, "人设标识未定义。");
            }

            if (!Slot.IsDefined())
            {
                report.Error(context, "槽位未定义。");
            }

            if (string.IsNullOrWhiteSpace(AbilityName))
            {
                report.Warn(context, "没有填技能名。");
            }

            if (CooldownSeconds < 0f)
            {
                report.Error(context, "冷却不能为负。");
            }

            if (WindupSeconds < 0f)
            {
                report.Error(context, "前摇不能为负。");
            }

            if (WindupSeconds > 0f && CooldownSeconds > 0f && WindupSeconds >= CooldownSeconds)
            {
                report.Warn(context, "前摇长于等于冷却，技能永远无法转好。");
            }

            if (RangeCells < 0f || AreaLengthCells < 0f || AreaWidthCells < 0f || RadiusCells < 0f)
            {
                report.Error(context, "射程/范围不能为负。");
            }

            if (PelletCount > 0 && PelletDamage <= 0f)
            {
                report.Warn(context, "有多发弹丸但没有弹丸伤害。");
            }

            if (PelletCount <= 0 && PelletDamage > 0f)
            {
                report.Warn(context, "填了弹丸伤害但弹丸数量为 0。");
            }

            if (Returns && ProjectileSpeed <= 0f)
            {
                report.Warn(context, "折返弹丸没有弹速。");
            }

            if (MaxStacks > 0 && StackDurationSeconds <= 0f)
            {
                report.Warn(context, "层数上限 > 0 但层数持续时间为 0，层会立刻消失。");
            }

            if (MaxStacks > 0 && StackDamageBonus <= 0f && StackMoveSpeedBonus <= 0f && StackAttackDamageBonus <= 0f)
            {
                report.Warn(context, "有层数但没有层收益。");
            }

            if (RequiredHitsForTrigger > 0 && StunSeconds <= 0f && KnockbackCells <= 0f && SlowPercent <= 0f
                && DamageTakenBonusPercent <= 0f && MaxStacks <= 0)
            {
                report.Warn(context, "填了触发次数但没有触发效果。");
            }

            if (StunSeconds > 0f && StunResistanceSeconds <= 0f)
            {
                report.Info(context, "有眩晕但没有眩晕抗性时长。");
            }

            if (Shape == AbilityShape.Fan && SpreadDegrees <= 0f)
            {
                report.Warn(context, "扇形技能没有散射角。");
            }

            if (Shape == AbilityShape.Circle && RadiusCells <= 0f)
            {
                report.Warn(context, "圆形技能没有半径。");
            }

            if (Shape == AbilityShape.Rect && (AreaLengthCells <= 0f || AreaWidthCells <= 0f))
            {
                report.Warn(context, "矩形技能缺少长或宽。");
            }

            if (HealPerSecond > 0f && DurationSeconds <= 0f && Slot.IsSkill())
            {
                report.Info(context, "持续回血但持续时间为 0，会按一次性处理。");
            }

            if (HealPercentPerSecondIncomplete > HealPercentPerSecond && HealPercentPerSecond > 0f)
            {
                report.Warn(context, "未集齐时的每秒回复高于集齐时（"
                    + (HealPercentPerSecondIncomplete * 100f).ToString("0.##") + "% > "
                    + (HealPercentPerSecond * 100f).ToString("0.##") + "%），可能填反了。");
            }

            if (MoveSpeedMultiplier > 0f && AbilityMath.Approximately(MoveSpeedMultiplier, 1f))
            {
                report.Info(context, "移速倍率填了 1（等于没有修正），可以留 0。");
            }

            // effectRefs → 执行器映射的合法性：ID 必须属于 13 类原语，且必须有已登记的执行器。
            // 代码种子的 definitions 默认是空列表（未推导），此时不产生任何提示，保证既有回归不变。
            if (EffectRefs != null)
            {
                var seenEffects = new HashSet<AbilityEffectId>();
                for (int i = 0; i < EffectRefs.Count; i++)
                {
                    AbilityEffectRef reference = EffectRefs[i];
                    if (reference == null)
                    {
                        report.Error(context, "effectRefs[" + i + "] 为空。");
                        continue;
                    }

                    reference.CollectIssues(report, context + "·effectRefs[" + i + "]");
                    if (AbilityEffectIds.IsDefined(reference.EffectId) && !seenEffects.Add(reference.EffectId))
                    {
                        report.Warn(context, "效果原语「" + AbilityEffectIds.ToDisplayName(reference.EffectId)
                            + "」被重复引用，通常合并成一条即可。");
                    }
                }
            }
        }
    }
}
