# -*- coding: utf-8 -*-
"""给 AbilityTuning.asset 的钟表师「催龄」「慢摆」补 StatModifiersOnTargets: 1。"""
import io

path = "Assets/Data/Abilities/AbilityTuning.asset"
lines = io.open(path, encoding="utf-8-sig", newline="").readlines()

# 先切出每条定义的行区间
starts = []
for i, line in enumerate(lines):
    if line.startswith("    - Persona: "):
        starts.append(i)

blocks = []
for k, start in enumerate(starts):
    end = starts[k + 1] if k + 1 < len(starts) else len(lines)
    blocks.append((start, end))

targets = []
for start, end in blocks:
    persona = lines[start].strip().split(":")[1].strip()
    slot = None
    for i in range(start, end):
        if lines[i].strip().startswith("Slot: "):
            slot = lines[i].strip().split(":")[1].strip()
            break
    if persona == "4" and slot in ("2", "4"):
        targets.append((start, end, slot))

print("命中条目:", [(t[2]) for t in targets])

insert_at = []
for start, end, slot in targets:
    for i in range(start, end):
        if lines[i].strip().startswith("BasicAttackDamageOverride:"):
            insert_at.append((i + 1, slot))
            break

for offset, (idx, slot) in enumerate(sorted(insert_at)):
    lines.insert(idx + offset, "      StatModifiersOnTargets: 1\n")

io.open(path, "w", encoding="utf-8-sig", newline="").writelines(lines)
print("已写入", len(insert_at), "条")
