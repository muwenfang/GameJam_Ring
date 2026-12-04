import os, sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, ".tools", "elf_ranger"))
import png_io as P

OUT = os.path.join(ROOT, ".tools", "steam_mech")
BG = (38, 40, 48, 255)

BUNDLES = [
    {
        "name": "preview.png",
        "dir": os.path.join(ROOT, "Assets", "Resources", "SteamMechanic"),
        "scale": 0.5,
        # (标签, 子目录, 前缀, 帧数)
        "groups": [
            ("Idle", "", "SteamMechanic_Idle_", 4),
            ("Run", "", "SteamMechanic_Run_", 6),
            ("Attack", "", "SteamMechanic_Attack_", 4),
            ("Dodge", "", "SteamMechanic_Dodge_", 4),
            ("Jump", "", "SteamMechanic_Jump_", 4),
            ("Id", "", "SteamMechanic_Id_", 4),
            ("Ego", "", "SteamMechanic_Ego_", 4),
            ("Superego", "", "SteamMechanic_Superego_", 4),
        ],
    },
    {
        "name": "preview_default.png",
        "dir": os.path.join(ROOT, "Assets", "Resources", "DefaultCharacter"),
        "scale": 0.4,
        "groups": [
            ("Idle", "Idle", "Default_Idle_", 1),
            ("Run", "Run", "Default_Run_", 9),
            ("Jump", "Jump", "Default_Jump_", 7),
            ("Dodge", "Dodge", "Default_Dodge_", 7),
        ],
    },
]


def sheet_for(bundle):
    groups = bundle["groups"]
    F = bundle["scale"]
    cols = max(g[3] for g in groups)
    rows = len(groups)
    cw = ch = int(512 * F)
    W, H = cw * cols, ch * rows
    sheet = P.new_canvas(W, H, BG)
    filled = 0
    for r, (label, sub, prefix, frames) in enumerate(groups):
        for c in range(frames):
            assert c < cols, "%s 帧数 %d 超出列数 %d" % (label, frames, cols)
            p = os.path.join(bundle["dir"], sub, prefix + "%02d.png" % c)
            if not os.path.exists(p):
                continue
            w, h, buf = P.decode(p)
            sw, sh, sb = P.scale_nearest(w, h, buf, F)
            if sw > cw or sh > ch:
                raise RuntimeError("%s 缩放后 %dx%d 超出格 %dx%d" % (p, sw, sh, cw, ch))
            P.blit(W, H, sheet, sw, sh, sb,
                   c * cw + (cw - sw) // 2, r * ch + (ch - sh))
            filled += 1
    return W, H, sheet, filled


for b in BUNDLES:
    w, h, sheet, n = sheet_for(b)
    P.encode(os.path.join(OUT, b["name"]), w, h, sheet)
    print("%-22s %dx%d 帧 %d" % (b["name"], w, h, n))
