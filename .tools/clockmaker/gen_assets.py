# -*- coding: utf-8 -*-
"""补 .meta、生成 AnimationClip。

- 缺失 meta 的帧用现有 meta 作模板（只换 guid），保证导入设置一致。
- 全部 meta 校验：PPU 640、alignment 0（Center）、spriteMode 1、alphaIsTransparency 1。
- .anim 按帧数与帧率重写，帧序必须与文件名序号一致。
"""
import hashlib
import io
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
FRAMES = os.path.join(ROOT, "Assets", "Resources", "Clockmaker")
ANIMS = os.path.join(ROOT, "Assets", "Animations", "Clockmaker")
TEMPLATE = os.path.join(FRAMES, "Clockmaker_Idle_00.png.meta")

PPU = 640

# (剪辑名, 组名, 帧数, 帧率)
CLIPS = [
    ("Clockmaker_Idle",     "Idle",     8,  5.0),
    ("Clockmaker_Run",      "Run",      4,  12.0),
    ("Clockmaker_Attack",   "Attack",   8,  10.0),
    ("Clockmaker_Attack2",  "Attack2",  6,  10.0),
    ("Clockmaker_Attack3",  "Attack3",  8,  10.0),
    ("Clockmaker_Id",       "Id",       8,  20.0),
    ("Clockmaker_Jump",     "Jump",     10, 20.0),
    ("Clockmaker_Dodge",    "Dodge",    8,  32.0),
    ("Clockmaker_Superego", "Superego", 7,  17.5),
]


def guid_for(name):
    return hashlib.md5(("Clockmaker/" + name).encode("utf-8")).hexdigest()


def ensure_meta():
    tpl = io.open(TEMPLATE, encoding="utf-8").read()
    made = 0
    for f in sorted(os.listdir(FRAMES)):
        if not f.endswith(".png"):
            continue
        mp = os.path.join(FRAMES, f + ".meta")
        if not os.path.exists(mp):
            g = guid_for(f)
            body = re.sub(r"^guid: [0-9a-f]{32}$", "guid: " + g, tpl, count=1, flags=re.M)
            body = re.sub(r"spriteID: [0-9a-f]+", "spriteID: " + guid_for(f + "/sprite"), body)
            io.open(mp, "w", encoding="utf-8", newline="\n").write(body)
            made += 1
    return made


def check_meta():
    bad = []
    for f in sorted(os.listdir(FRAMES)):
        if not f.endswith(".png.meta"):
            continue
        p = os.path.join(FRAMES, f)
        t = io.open(p, encoding="utf-8").read()
        m = re.search(r"spritePixelsToUnits:\s*([\d.]+)", t)
        a = re.search(r"alignment:\s*(\d)", t)
        s = re.search(r"spriteMode:\s*(\d)", t)
        al = re.search(r"alphaIsTransparency:\s*(\d)", t)
        issues = []
        if not m or abs(float(m.group(1)) - PPU) > 0.01:
            issues.append("PPU=%s" % (m.group(1) if m else "?"))
        if not a or a.group(1) != "0":
            issues.append("alignment=%s" % (a.group(1) if a else "?"))
        if not s or s.group(1) != "1":
            issues.append("spriteMode=%s" % (s.group(1) if s else "?"))
        if not al or al.group(1) != "1":
            issues.append("alpha=%s" % (al.group(1) if al else "?"))
        if issues:
            bad.append((f, ",".join(issues)))
    return bad


def read_guid(png_name):
    mp = os.path.join(FRAMES, png_name + ".meta")
    t = io.open(mp, encoding="utf-8").read()
    return re.search(r"^guid: ([0-9a-f]{32})$", t, re.M).group(1)


ANIM_TPL = """%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!74 &7400000
AnimationClip:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {name}
  serializedVersion: 7
  m_Legacy: 0
  m_Compressed: 0
  m_UseHighQualityCurve: 1
  m_RotationCurves: []
  m_CompressedRotationCurves: []
  m_EulerCurves: []
  m_PositionCurves: []
  m_ScaleCurves: []
  m_FloatCurves: []
  m_PPtrCurves:
  - serializedVersion: 2
    curve:
{curve}
    attribute: m_Sprite
    path: 
    classID: 212
    script: {{fileID: 0}}
    flags: 2
  m_SampleRate: {fps}
  m_WrapMode: {wrap}
  m_Bounds:
    m_Center: {{x: 0, y: 0, z: 0}}
    m_Extent: {{x: 0, y: 0, z: 0}}
  m_ClipBindingConstant:
    genericBindings:
    - serializedVersion: 2
      path: 0
      attribute: 0
      script: {{fileID: 0}}
      typeID: 212
      customType: 23
      isPPtrCurve: 1
      isIntCurve: 0
      isSerializeReferenceCurve: 0
    pptrCurveMapping:
{mapping}
  m_AnimationClipSettings:
    serializedVersion: 2
    m_AdditiveReferencePoseClip: {{fileID: 0}}
    m_AdditiveReferencePoseTime: 0
    m_StartTime: 0
    m_StopTime: {stop}
    m_OrientationOffsetY: 0
    m_Level: 0
    m_CycleOffset: 0
    m_HasAdditiveReferencePose: 0
    m_LoopTime: {loop}
    m_LoopBlend: 0
    m_LoopBlendOrientation: 0
    m_LoopBlendPositionY: 0
    m_LoopBlendPositionXZ: 0
    m_KeepOriginalOrientation: 0
    m_KeepOriginalPositionY: 1
    m_KeepOriginalPositionXZ: 0
    m_HeightFromFeet: 0
    m_Mirror: 0
  m_EditorCurves: []
  m_EditorPositionCurves: []
  m_EditorRotationCurves: []
  m_EditorScaleCurves: []
  m_EditorFloatCurves: []
  m_EditorObjectReferenceCurves: []
  m_EventHash: 0
  m_EditorAssetBundleName: 
  m_EditorAssetBundleVariant: 
"""

LOOP_GROUPS = {"Idle", "Run"}


def fmt(v):
    s = ("%.6f" % v).rstrip("0").rstrip(".")
    return s if s else "0"


def build_anim(clip_name, group, count, fps):
    guids = []
    for i in range(count):
        png = "Clockmaker_%s_%02d.png" % (group, i)
        if not os.path.exists(os.path.join(FRAMES, png)):
            raise RuntimeError("缺帧 " + png)
        guids.append(read_guid(png))
    curve = "\n".join(
        "    - time: %s\n      value: {fileID: 21300000, guid: %s, type: 3}" % (fmt(i / fps), g)
        for i, g in enumerate(guids))
    mapping = "\n".join(
        "    - {fileID: 21300000, guid: %s, type: 3}" % g for g in guids)
    body = ANIM_TPL.format(
        name=clip_name, curve=curve, fps=fmt(fps), mapping=mapping,
        stop=fmt(count / fps), wrap=2 if group in LOOP_GROUPS else 0,
        loop=1 if group in LOOP_GROUPS else 0)
    path = os.path.join(ANIMS, clip_name + ".anim")
    io.open(path, "w", encoding="utf-8", newline="\n").write(body)
    return count / fps


def main():
    made = ensure_meta()
    print("补 meta: %d" % made)
    bad = check_meta()
    if bad:
        print("meta 异常 %d 项:" % len(bad))
        for f, why in bad:
            print("  %-34s %s" % (f, why))
    else:
        print("meta 全部合规（PPU=%d / Center / Single / alpha）" % PPU)

    for clip, group, count, fps in CLIPS:
        dur = build_anim(clip, group, count, fps)
        print("  %-22s %2d 帧 @%-5s = %.3fs" % (clip, count, fmt(fps), dur))


if __name__ == "__main__":
    main()
