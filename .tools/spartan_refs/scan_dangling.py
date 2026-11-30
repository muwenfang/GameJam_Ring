# -*- coding: utf-8 -*-
"""扫描 Assets 内的悬空 GUID 引用（引用了不存在的 .meta）。

注意：不要把正则写在 bash heredoc 里 —— `\s` 会被 shell 吞掉，导致永远匹配不到。
"""
import os
import re

GUID_RE = re.compile(r"guid:[ \t]*([0-9a-f]{32})")
ASSET_EXTS = (".unity", ".prefab", ".anim", ".controller", ".asset", ".mat",
              ".spriteatlas", ".playable", ".mask")


def main():
    known = set()
    metas = 0
    for dirpath, _dirs, files in os.walk("Assets"):
        for name in files:
            if not name.endswith(".meta"):
                continue
            metas += 1
            try:
                text = open(os.path.join(dirpath, name), encoding="utf-8", errors="ignore").read()
            except OSError:
                continue
            m = GUID_RE.search(text)
            if m:
                known.add(m.group(1))

    print("meta 数:", metas, " 已知 GUID:", len(known))

    bad = {}
    for dirpath, _dirs, files in os.walk("Assets"):
        for name in files:
            if not name.endswith(ASSET_EXTS):
                continue
            p = os.path.join(dirpath, name)
            try:
                text = open(p, encoding="utf-8", errors="ignore").read()
            except OSError:
                continue
            for g in set(GUID_RE.findall(text)):
                if g not in known:
                    bad.setdefault(g, []).append(p.replace("\\", "/"))

    print("悬空 GUID 数:", len(bad))
    for g, users in sorted(bad.items(), key=lambda kv: -len(kv[1])):
        print(" ", g, "->", users[:4])


if __name__ == "__main__":
    main()
