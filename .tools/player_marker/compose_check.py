# -*- coding: utf-8 -*-
"""把标记按游戏内真实尺寸叠到默认角色 Idle 帧上，目视检查比例与头顶位置。

世界→像素换算：角色帧 PPU 320，脚底在 y=490；标记 PPU 320，scale 0.72，
中心高度 1.62 世界单位 = 518 px（在脚底上方）。
"""
import sys, os
sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "elf_ranger"))
import png_io

HERE = os.path.dirname(os.path.abspath(__file__))
CHAR = r"Assets/Resources/DefaultCharacter/Idle/Default_Idle_00.png"
MARK = os.path.join(HERE, "marker.png")

cw, ch, cbuf = png_io.decode(CHAR)
mw, mh, mbuf = png_io.decode(MARK)

PPU = 320.0
MARK_SCALE = 0.72
HEAD_HEIGHT = 1.62

# 标记缩放到游戏内尺寸
sw, sh, sbuf = png_io.scale_bilinear(mw, mh, mbuf, MARK_SCALE)
print("marker scaled", sw, sh)

# 画布
W, H = cw, 820
canvas = png_io.new_canvas(W, H, (30, 32, 36, 255))

# 角色贴在画布下方，脚底 y = H - 120
char_ox, char_oy = 0, H - 120 - ch
png_io.blit(W, H, canvas, cw, ch, cbuf, char_ox, char_oy)

feet_y = char_oy + 490
mark_cx = W // 2
mark_cy = int(feet_y - HEAD_HEIGHT * PPU)
png_io.blit(W, H, canvas, sw, sh, sbuf, mark_cx - sw // 2, mark_cy - sh // 2)

png_io.encode(os.path.join(HERE, "compose_check.png"), W, H, canvas)
print("feet_y", feet_y, "marker center y", mark_cy, "tip y", mark_cy + sh // 2)
print("char head top y", char_oy + 50)
