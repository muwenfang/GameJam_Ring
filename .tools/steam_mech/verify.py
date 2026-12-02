# -*- coding: utf-8 -*-
"""校验两套新素材：png 数量 / meta PPU / .anim 引用的 GUID 与帧序是否对得上。

纯文本比对，不依赖 Unity。用法：python .tools/steam_mech/verify.py
"""
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

BUNDLES = [
    ("SteamMechanic", False, 310),
    ("DefaultCharacter", True, 320),
]

# 剪辑名 -> 期望帧名（顺序）
EXPECT = {
    "SteamMechanic_Idle": ["SteamMechanic_Idle_%02d" % i for i in range(4)],
    "SteamMechanic_Run": ["SteamMechanic_Dodge_%02d" % i for i in range(4)],
    "SteamMechanic_Attack": ["SteamMechanic_Attack_%02d" % i for i in range(4)],
    "SteamMechanic_Id": ["SteamMechanic_Id_%02d" % i for i in range(4)],
    "SteamMechanic_Ego": ["SteamMechanic_Ego_%02d" % i for i in range(4)],
    "SteamMechanic_Superego": ["SteamMechanic_Superego_%02d" % i for i in range(4)],
    "SteamMechanic_Jump": ["SteamMechanic_Jump_%02d" % i for i in range(4)],
    "SteamMechanic_Dodge": ["SteamMechanic_Dodge_%02d" % i for i in range(4)],
    "DefaultCharacter_Idle": ["Default_Idle_00"],
    "DefaultCharacter_Run": ["Default_Run_%02d" % i for i in range(6)],
    "DefaultCharacter_Attack": ["Default_Dodge_%02d" % i for i in range(7)],
    "DefaultCharacter_Jump": ["Default_Jump_%02d" % i for i in range(7)],
    "DefaultCharacter_Dodge": ["Default_Dodge_%02d" % i for i in range(7)],
}


def read_guid(path):
    text = open(path, encoding="utf-8", errors="ignore").read()
    m = re.search(r"^guid:\s*([0-9a-fA-F]{32})\s*$", text, re.M)
    return m.group(1) if m else None


def read_ppu(path):
    text = open(path, encoding="utf-8", errors="ignore").read()
    m = re.search(r"spritePixelsToUnits:\s*([0-9.]+)", text)
    return float(m.group(1)) if m else None


def main():
    ok = True
    guid2name = {}

    for folder, recurse, ppu in BUNDLES:
        res = os.path.join(ROOT, "Assets", "Resources", folder)
        walker = os.walk(res) if recurse else [(res, [], os.listdir(res))]
        pngs = []
        for base, _d, files in walker:
            for f in files:
                if f.endswith(".png"):
                    p = os.path.join(base, f)
                    meta = p + ".meta"
                    if not os.path.exists(meta):
                        print("FAIL 缺 meta: " + p)
                        ok = False
                        continue
                    got = read_ppu(meta)
                    if got is None or abs(got - ppu) > 0.01:
                        print("FAIL PPU %s: 期望 %s 实际 %s" % (f, ppu, got))
                        ok = False
                    guid = read_guid(meta)
                    if not guid:
                        print("FAIL 缺 guid: " + meta)
                        ok = False
                        continue
                    name = os.path.splitext(f)[0]
                    if name in guid2name:
                        print("WARN 重名（不致命，组件按路径加载）: " + name)
                    guid2name[name] = guid
                    pngs.append(name)
        print("[%s] png=%d 全部有 meta，PPU=%d" % (folder, len(pngs), ppu))

    for clip, frames in EXPECT.items():
        path = os.path.join(ROOT, "Assets", "Animations", clip.split("_")[0], clip + ".anim")
        if not os.path.exists(path):
            print("FAIL 缺剪辑: " + path)
            ok = False
            continue
        text = open(path, encoding="utf-8").read()
        guids = re.findall(r"guid: ([0-9a-fA-F]{32})", text)
        times = re.findall(r"- time: ([0-9.]+)", text)
        expected = [guid2name.get(f) for f in frames]
        if any(g is None for g in expected):
            print("FAIL 帧缺失 %s: %s" % (clip, [f for f, g in zip(frames, expected) if g is None]))
            ok = False
            continue
        expected_guids = [guid2name[f] for f in frames]
        problems = []
        if len(times) != len(frames):
            problems.append("time 数 %d != %d" % (len(times), len(frames)))
        if guids[:len(frames)] != expected_guids:
            problems.append("curve GUID 顺序不符")
        if guids[len(frames):] != expected_guids:
            problems.append("mapping GUID 顺序不符")
        name_ok = ("m_Name: " + clip) in text
        if not name_ok:
            problems.append("m_Name 不符")
        print("%-30s %2d 帧  %s" % (clip, len(times), "OK" if not problems else "FAIL " + "、".join(problems)))
        ok = ok and not problems

    print("\n结果: " + ("全部通过" if ok else "存在失败项"))
    return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
