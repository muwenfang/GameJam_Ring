"""核对 Swordsman_Imported_Dodge.anim 的帧 GUID 与实际闪避帧是否一一对应。"""
import os
import re

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DODGE = os.path.join(ROOT, "Assets", "Resources", "Swordsman", "ImportedFrames", "Dodge")
ANIM = os.path.join(ROOT, "Assets", "Animations", "Swordsman", "Swordsman_Imported_Dodge.anim")

GUID = re.compile(r"guid:[ \t]*([0-9a-f]{32})")
CURVE = re.compile(r"value: \{fileID: 21300000, guid: ([0-9a-f]{32})")


def main():
    guide = {}
    for name in sorted(os.listdir(DODGE)):
        if not name.endswith(".png.meta"):
            continue
        text = open(os.path.join(DODGE, name), encoding="utf-8", errors="ignore").read()
        m = GUID.search(text)
        if m:
            guide[m.group(1)] = name[:-5]

    anim = open(ANIM, encoding="utf-8", errors="ignore").read()
    seq = CURVE.findall(anim)
    print("闪避帧数:", len(guide), " 剪辑引用数:", len(seq))
    for i, g in enumerate(seq):
        print("  [%d] %s" % (i, guide.get(g, "缺失 " + g)))
    unused = [v for k, v in guide.items() if k not in seq]
    print("未被剪辑引用:", unused if unused else "无")


if __name__ == "__main__":
    main()
