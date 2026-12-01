# -*- coding: utf-8 -*-
"""按 (Persona, Slot) 精确修补 AbilityTuning.asset 里的斯巴达条目。

只做三件事：
1) 为所有定义补 HealPercentPerSecond: 0（新字段，旧资产没有）；
2) 斯巴达特质：HealPerSecond 0.5 -> 0，HealPercentPerSecond -> 0.03；
3) 斯巴达自我 CD 5 -> 3；斯巴达超我 MoveSpeedMultiplier 0 -> 1.5。
另外同步三条 Description / Notes 文本。
"""
import io
import os
import re

ASSET = os.path.join("Assets", "Data", "Abilities", "AbilityTuning.asset")


def esc(text):
    """按 Unity 的写法把文本编码成 YAML 双引号字符串（<0x100 -> \\xXX，其余 -> \\uXXXX）。"""
    out = ['"']
    for ch in text:
        code = ord(ch)
        if ch == '"':
            out.append('\\"')
        elif ch == '\\':
            out.append('\\\\')
        elif code < 0x100:
            if 0x20 <= code < 0x7F:
                out.append(ch)
            else:
                out.append('\\x%02X' % code)
        else:
            out.append('\\u%04X' % code)
    out.append('"')
    return "".join(out)


def split_block(lines):
    """返回 [(start, end, persona, slot)]，end 为下一条 '- Persona:' 之前。"""
    starts = []
    for i, line in enumerate(lines):
        if re.match(r"^    - Persona: \d+\s*$", line):
            starts.append(i)
    blocks = []
    for idx, s in enumerate(starts):
        e = starts[idx + 1] if idx + 1 < len(starts) else len(lines)
        persona = int(lines[s].split(":")[1].strip())
        slot = None
        for j in range(s, min(s + 3, e)):
            m = re.match(r"^      Slot: (\d+)\s*$", lines[j])
            if m:
                slot = int(m.group(1))
                break
        blocks.append((s, e, persona, slot))
    return blocks


def set_field(lines, start, end, name, value):
    """把 block 内 '      name: ...' 的值替换为 value（字符串原样写入）。"""
    for i in range(start, end):
        if re.match(r"^      " + re.escape(name) + r":", lines[i]):
            lines[i] = "      %s: %s\n" % (name, value)
            return True
    return False


def insert_after(lines, start, end, anchor, name, value):
    for i in range(start, end):
        if re.match(r"^      " + re.escape(anchor) + r":", lines[i]):
            lines.insert(i + 1, "      %s: %s\n" % (name, value))
            return True
    return False


def main():
    with io.open(ASSET, "r", encoding="utf-8-sig", newline="") as f:
        lines = f.readlines()

    # 1) 补齐新字段（倒序处理，避免索引位移）
    blocks = split_block(lines)
    for s, e, _, _ in reversed(blocks):
        if not any(re.match(r"^      HealPercentPerSecond:", lines[i]) for i in range(s, e)):
            insert_after(lines, s, e, "HealPerSecond", "HealPercentPerSecond", "0")

    # 2) 逐条修补
    blocks = split_block(lines)
    changed = []
    for s, e, persona, slot in blocks:
        if persona != 2:
            continue

        if slot == 0:  # 特质：斯巴达的韧性
            set_field(lines, s, e, "AbilityName", esc("斯巴达的韧性"))
            set_field(lines, s, e, "Description", esc(
                "「半举盾」姿态：基础防御 +8；每秒恢复 3% 生命上限（生命 116 时为 3.48/s，随生命上限缩放）。"))
            set_field(lines, s, e, "HealPerSecond", "0")
            set_field(lines, s, e, "HealPercentPerSecond", "0.03")
            set_field(lines, s, e, "Notes", esc(
                "3% 按生命上限结算而不是固定值：复制体生命 −20% 时回复量同步缩水，避免固定回血在低血量单位上「相对变强」。"))
            changed.append("特质")

        elif slot == 3:  # 自我：绝对防御
            set_field(lines, s, e, "Description", esc(
                "「全举盾」2s：正前方 180° 扇形受伤 −90%；自身移速 −50%；禁止普攻与本我技能；可再次点击提前解除；CD 3s。"))
            set_field(lines, s, e, "CooldownSeconds", "3")
            changed.append("自我")

        elif slot == 4:  # 超我：狂战
            set_field(lines, s, e, "Description", esc(
                "投矛前方 5 格（弹速 8 格/s，宽 1 格），首个目标 8 伤害；随后「单刀狂战」3s：防御 −30%、移速 +50%，"
                "平A 改单刀（射程 1 格、单发 2 伤害、间隔 0.5s）；姿态结束 1.5s「重新装备」硬直（移速 −30%、无法攻击）；CD 6s。"))
            set_field(lines, s, e, "MoveSpeedMultiplier", "1.5")
            set_field(lines, s, e, "Notes", esc(
                "单刀射程 1 格与结束后 1.5s 的 −30% 移速/禁止攻击写在描述里：这两项分别属于「平A 覆盖」"
                "（CombatStances.BerserkSpec.BasicAttackRangeOverride）与「脆弱期」（BerserkRecovery 姿态），"
                "战斗层按时间轴实现。移速 +50% 由本条定义注册为限时修正，姿态表不重复乘，避免叠成 ×2.25。"))
            changed.append("超我")

    with io.open(ASSET, "w", encoding="utf-8-sig", newline="") as f:
        f.writelines(lines)

    print("modified blocks:", ", ".join(changed))
    print("HealPercentPerSecond lines:", sum(1 for l in lines if l.startswith("      HealPercentPerSecond:")))


if __name__ == "__main__":
    main()
