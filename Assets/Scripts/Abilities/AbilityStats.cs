using System;
using System.Collections.Generic;
using Ring.Characters;

namespace Ring.Abilities
{
    /// <summary>
    /// 角色「身体」的基础数值——生命、防御、移速、攻击间隔。
    /// 技能与特质都只通过这个接口读身体数值，因此离线测试可以用
    /// <see cref="CharacterStatBlock"/> 代替 Unity 的 ScriptableObject。
    /// </summary>
    public interface IAbilityStats
    {
        /// <summary>生命上限。</summary>
        float MaxHealth { get; }

        /// <summary>防御（文档公式 减伤 = 防御 / 500）。</summary>
        float Defense { get; }

        /// <summary>减伤 0~1（文档给的折算结果，游侠是特例 12.5%）。</summary>
        float DamageReduction { get; }

        /// <summary>文档的原始速度值。</summary>
        float Speed { get; }

        /// <summary>移速（格/秒）。</summary>
        float MoveSpeedCellsPerSecond { get; }

        /// <summary>跳跃高度（格）。</summary>
        float JumpHeightCells { get; }

        /// <summary>基础攻击间隔（秒）。</summary>
        float AttackIntervalSeconds { get; }
    }

    /// <summary>
    /// 身体数值的不可变快照。离线测试用 <see cref="FromDocument"/> 拿文档值，
    /// 运行时由 Characters 层的适配器从 <c>CharacterBaseStats</c> 转过来。
    /// </summary>
    public readonly struct CharacterStatBlock : IAbilityStats
    {
        public CharacterStatBlock(
            PersonaId persona,
            float maxHealth,
            float defense,
            float damageReduction,
            float speed,
            float moveSpeedCellsPerSecond,
            float jumpHeightCells,
            float attackIntervalSeconds)
        {
            Persona = persona;
            MaxHealth = maxHealth;
            Defense = defense;
            DamageReduction = damageReduction;
            Speed = speed;
            MoveSpeedCellsPerSecond = moveSpeedCellsPerSecond;
            JumpHeightCells = jumpHeightCells;
            AttackIntervalSeconds = attackIntervalSeconds;
        }

        public PersonaId Persona { get; }

        public float MaxHealth { get; }

        public float Defense { get; }

        public float DamageReduction { get; }

        public float Speed { get; }

        public float MoveSpeedCellsPerSecond { get; }

        public float JumpHeightCells { get; }

        public float AttackIntervalSeconds { get; }

        /// <summary>按文档总表取某个人设的身体数值。</summary>
        public static CharacterStatBlock FromDocument(PersonaId persona)
        {
            switch (persona)
            {
                case PersonaId.Swordsman:
                    return new CharacterStatBlock(persona, 100f, 70f, 0.14f, 130f, 3.9f, 2f, 0.7f);
                case PersonaId.SteamMechanic:
                    return new CharacterStatBlock(persona, 110f, 82f, 0.164f, 108f, 3.24f, 2f, 0.8f);
                case PersonaId.Spartan:
                    return new CharacterStatBlock(persona, 116f, 120f, 0.24f, 72f, 2.16f, 2f, 0.9f);
                case PersonaId.Ranger:
                    // Q1：减伤统一由 BalanceDecision 的文档默认决策解析（当前 12.5%，公式 15%），
                    // 这里不再保留第二份硬编码真源；改策略只需改资产。
                    return new CharacterStatBlock(persona, 75f, 75f,
                        BalanceDecision.DocumentDefault.ResolveReduction(persona, 75f), 110f, 3.3f, 2f, 0.6f);
                case PersonaId.Clockmaker:
                    return new CharacterStatBlock(persona, 96f, 96f, 0.192f, 108f, 3.24f, 2f, 0.8f);
                default:
                    return new CharacterStatBlock(persona, 100f, 70f, 0.14f, 130f, 3.9f, 2f, 0.7f);
            }
        }

        /// <summary>
        /// 12-03 规则：未集齐人设时，身体数值按所持各人设特质的数量占比加权求和。
        /// 返回的 <see cref="Persona"/> 取权重最大的那个人设（并列时取更靠前的一项），
        /// 供减伤策略 / 形象提示使用；数值全部按权重归一化后相加。
        /// 权重全为 0 或没有有效项时返回 <paramref name="fallback"/>。
        /// </summary>
        public static CharacterStatBlock Blend(
            IReadOnlyList<CharacterStatBlock> blocks,
            IReadOnlyList<float> weights,
            CharacterStatBlock fallback)
        {
            if (blocks == null || weights == null)
            {
                return fallback;
            }

            int count = blocks.Count < weights.Count ? blocks.Count : weights.Count;
            float total = 0f;
            int dominant = -1;
            float dominantWeight = 0f;
            for (int i = 0; i < count; i++)
            {
                float weight = weights[i];
                if (weight <= 0f)
                {
                    continue;
                }

                total += weight;
                if (weight > dominantWeight)
                {
                    dominantWeight = weight;
                    dominant = i;
                }
            }

            if (total <= 0f || dominant < 0)
            {
                return fallback;
            }

            float maxHealth = 0f;
            float defense = 0f;
            float damageReduction = 0f;
            float speed = 0f;
            float moveSpeed = 0f;
            float jumpHeight = 0f;
            float attackInterval = 0f;
            for (int i = 0; i < count; i++)
            {
                float weight = weights[i];
                if (weight <= 0f)
                {
                    continue;
                }

                CharacterStatBlock block = blocks[i];
                maxHealth += block.MaxHealth * weight;
                defense += block.Defense * weight;
                damageReduction += block.DamageReduction * weight;
                speed += block.Speed * weight;
                moveSpeed += block.MoveSpeedCellsPerSecond * weight;
                jumpHeight += block.JumpHeightCells * weight;
                attackInterval += block.AttackIntervalSeconds * weight;
            }

            return new CharacterStatBlock(
                blocks[dominant].Persona,
                maxHealth / total,
                defense / total,
                AbilityMath.Clamp01(damageReduction / total),
                speed / total,
                moveSpeed / total,
                jumpHeight / total,
                attackInterval / total);
        }

        /// <summary>五份文档快照，顺序同 <see cref="PersonaIds.All"/>。</summary>
        public static IReadOnlyList<CharacterStatBlock> All
        {
            get { return AllBlocks; }
        }

        private static readonly CharacterStatBlock[] AllBlocks =
        {
            FromDocument(PersonaId.Swordsman),
            FromDocument(PersonaId.SteamMechanic),
            FromDocument(PersonaId.Spartan),
            FromDocument(PersonaId.Ranger),
            FromDocument(PersonaId.Clockmaker),
        };

        public override string ToString()
        {
            return PersonaIds.ToChineseName(Persona) + " 生命 " + MaxHealth.ToString("0.##") + " 防御 "
                + Defense.ToString("0.##") + " 移速 " + MoveSpeedCellsPerSecond.ToString("0.##") + " 格/s";
        }
    }

    /// <summary>技能系统内部用的纯数学工具（不引用 UnityEngine，离线测试可编译）。</summary>
    public static class AbilityMath
    {
        public const float Epsilon = 0.0005f;

        public static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }

        public static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }

        public static float Max(float a, float b)
        {
            return a > b ? a : b;
        }

        public static float Min(float a, float b)
        {
            return a < b ? a : b;
        }

        public static bool Approximately(float a, float b)
        {
            return Math.Abs(a - b) <= Epsilon;
        }

        /// <summary>保留两位小数的百分比文本，日志与 UI 用。</summary>
        public static string Percent(float value, int decimals = 1)
        {
            return (value * 100f).ToString("0." + new string('#', decimals)) + "%";
        }

        public static string Number(float value)
        {
            return value.ToString("0.###");
        }
    }
}
