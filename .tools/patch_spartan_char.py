# -*- coding: utf-8 -*-
import io, re
p = "Assets/Data/Characters/Character_Spartan.asset"

def esc(text):
    out = ['"']
    for ch in text:
        c = ord(ch)
        if ch == '"': out.append('\\"')
        elif ch == '\\': out.append('\\\\')
        elif c < 0x100:
            out.append(ch if 0x20 <= c < 0x7F else '\\x%02X' % c)
        else:
            out.append('\\u%04X' % c)
    out.append('"')
    return "".join(out)

note = ("特质「半举盾」的 +8 防御与每秒 3% 生命回复属于特质逻辑，不在基础数值内。"
        "闪避 1 格 / 0.5s 冷却 / 0.1s 无敌帧已按 12-01 技能修正确认，与 CombatBody 默认值一致。")

with io.open(p, "r", encoding="utf-8-sig", newline="") as f:
    lines = f.readlines()
for i, l in enumerate(lines):
    if l.startswith("  designNotes:"):
        lines[i] = "  designNotes: " + esc(note) + "\n"
with io.open(p, "w", encoding="utf-8-sig", newline="") as f:
    f.writelines(lines)
print("ok")
