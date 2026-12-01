# -*- coding: utf-8 -*-
"""补钟表师角色资产的特质说明与策划备注。"""
import io

path = "Assets/Data/Characters/Character_Clockmaker.asset"


def esc(text):
    out = ['"']
    for ch in text:
        c = ord(ch)
        if ch == '"':
            out.append('\\"')
        elif ch == '\\':
            out.append('\\\\')
        elif c < 0x100:
            out.append(ch if 0x20 <= c < 0x7F else '\\x%02X' % c)
        else:
            out.append('\\u%04X' % c)
    out.append('"')
    return "".join(out)


trait = "受到必定致死的一击时，把自身状态（生命、坐标、增益/减益）倒回 3 秒前，该次致死伤害作废；CD 30 秒。"
notes = ("时钟飞刃去程/回程各 4 点，走真实折返弹道；往返 1.25s，未回归前普攻锁死（冷却抬到 1.25s）。"
         "「逆时」致死回滚冷却 30 秒属于特质逻辑。催龄/慢摆的 −20% 与 ×0.6 只作用于目标，施法者不受影响。"
         "闪避 1 格 / 0.5s 冷却 / 0.1s 无敌帧与全局默认一致。")

lines = io.open(path, encoding="utf-8-sig", newline="").readlines()
for i, line in enumerate(lines):
    if line.startswith("  traitDescription:"):
        lines[i] = "  traitDescription: " + esc(trait) + "\n"
    elif line.startswith("  designNotes:"):
        lines[i] = "  designNotes: " + esc(notes) + "\n"

io.open(path, "w", encoding="utf-8-sig", newline="").writelines(lines)
print("ok")
