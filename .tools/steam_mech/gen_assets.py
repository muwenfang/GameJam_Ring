# -*- coding: utf-8 -*-
"""为蒸汽机械师 / 默认人物生成 .meta（PPU）与 AnimationClip。

- png 的 GUID 优先沿用已有 .meta（.anim 与将来的 prefab 都靠它引用），缺失时用确定性 md5 生成；
- 已有 .meta 只补丁必要字段（spritePixelsToUnits / alignment / spriteMode / textureType），
  不整体重写，避免丢掉 Unity 里手工改过的设置；
- 剪辑帧序与 Assets/Scripts/Characters/*SpriteAnimation.cs 里的常量严格一致。

用法：python .tools/steam_mech/gen_assets.py [--force]
"""
import argparse
import glob
import hashlib
import os
import re
import sys
import uuid

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ANIM_ROOT = os.path.join(ROOT, "Assets", "Animations")

META_TEMPLATE = """fileFormatVersion: 2
guid: __GUID__
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {}
  serializedVersion: 12
  mipmaps:
    mipMapMode: 0
    enableMipMap: 0
    sRGBTexture: 1
  isReadable: 0
  streamingMipmaps: 0
  textureType: 8
  textureShape: 1
  maxTextureSize: 2048
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 1
    mipBias: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  spriteMode: 1
  spritePixelsToUnits: __PPU__
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  alphaIsTransparency: 1
  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    physicsShape: []
    bones: []
    spriteID: __SPRITE_ID__
    internalID: 0
  platformSettings: []
  userData:
  assetBundleName:
  assetBundleVariant:
"""

CLIP_TEMPLATE = """%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!74 &7400000
AnimationClip:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_Name: __NAME__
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
__CURVE__
    attribute: m_Sprite
    path: 
    classID: 212
    script: {fileID: 0}
    flags: 2
  m_SampleRate: __FPS__
  m_WrapMode: 0
  m_Bounds:
    m_Center: {x: 0, y: 0, z: 0}
    m_Extent: {x: 0, y: 0, z: 0}
  m_ClipBindingConstant:
    genericBindings:
    - serializedVersion: 2
      path: 0
      attribute: 0
      script: {fileID: 0}
      typeID: 212
      customType: 23
      isPPtrCurve: 1
      isIntCurve: 0
      isSerializeReferenceCurve: 0
    pptrCurveMapping:
__MAPPING__
  m_AnimationClipSettings:
    serializedVersion: 2
    m_AdditiveReferencePoseClip: {fileID: 0}
    m_AdditiveReferencePoseTime: 0
    m_StartTime: 0
    m_StopTime: __STOP__
    m_OrientationOffsetY: 0
    m_Level: 0
    m_CycleOffset: 0
    m_HasAdditiveReferencePose: 0
    m_LoopTime: __LOOP__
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
  m_EulerCurves: []
  m_HasGenericRootTransform: 0
  m_HasMotionFloatCurves: 0
  m_Events: []
"""

CLIP_META = """fileFormatVersion: 2
guid: __GUID__
NativeFormatImporter:
  externalObjects: {}
  mainObjectFileID: 7400000
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

FOLDER_META = """fileFormatVersion: 2
guid: __GUID__
folderAsset: yes
DefaultImporter:
  externalObjects: {}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def frames(prefix, group, count, start=0):
    return ["%s%s_%02d" % (prefix, group, i) for i in range(start, start + count)]


# (文件夹, 是否递归, 前缀, PPU, 盐, [(剪辑名, 帧名, fps, 循环)])
BUNDLES = [
    (
        "SteamMechanic", False, "SteamMechanic_", 310, "steammech-2026-12-02",
        [
            ("SteamMechanic_Idle", frames("SteamMechanic_", "Idle", 4), 5, True),
            # 12-03：Run 6 帧已重裁到 460×512 / PPU 310，不再借 Dodge 踏步帧
            ("SteamMechanic_Run", frames("SteamMechanic_", "Run", 6), 12, True),
            ("SteamMechanic_Attack", frames("SteamMechanic_", "Attack", 4), 10, False),
            ("SteamMechanic_Id", frames("SteamMechanic_", "Id", 4), 10, False),
            ("SteamMechanic_Ego", frames("SteamMechanic_", "Ego", 4), 8, False),
            ("SteamMechanic_Superego", frames("SteamMechanic_", "Superego", 4), 8, False),
            ("SteamMechanic_Jump", frames("SteamMechanic_", "Jump", 4), 8, False),
            ("SteamMechanic_Dodge", frames("SteamMechanic_", "Dodge", 4), 16, False),
        ],
    ),
    (
        "DefaultCharacter", True, "Default_", 320, "defaultchar-2026-12-02",
        [
            ("DefaultCharacter_Idle", ["Default_Idle_00"], 2, True),
            ("DefaultCharacter_Run", frames("Default_", "Run", 9), 12, True),
            # 没有专用攻击帧：与组件一致，借 Dodge 的突进分镜当匕首突刺
            ("DefaultCharacter_Attack", frames("Default_", "Dodge", 7), 18, False),
            ("DefaultCharacter_Jump", frames("Default_", "Jump", 7), 12, False),
            ("DefaultCharacter_Dodge", frames("Default_", "Dodge", 7), 18, False),
        ],
    ),
]


def fmt(value):
    return ("%.7f" % value).rstrip("0").rstrip(".")


def render(template, **tokens):
    text = template
    for key, value in tokens.items():
        text = text.replace("__" + key.upper() + "__", str(value))
    return text


def deterministic_guid(salt, name):
    return hashlib.md5((salt + "|guid|" + name).encode("utf-8")).hexdigest()


def collect_taken():
    taken = set()
    for meta in glob.glob(os.path.join(ROOT, "Assets", "**", "*.meta"), recursive=True):
        try:
            text = open(meta, encoding="utf-8", errors="ignore").read()
        except OSError:
            continue
        m = re.search(r"^guid:\s*([0-9a-fA-F]{32})\s*$", text, re.M)
        if m:
            taken.add(m.group(1))
    return taken


def read_guid(path):
    if not os.path.exists(path):
        return None
    m = re.search(r"^guid:\s*([0-9a-fA-F]{32})\s*$", open(path, encoding="utf-8").read(), re.M)
    return m.group(1) if m else None


def patch_meta(meta_path, ppu, salt, name):
    if not os.path.exists(meta_path):
        guid = deterministic_guid(salt, name)
        sprite_id = hashlib.md5((salt + "|sprite|" + name).encode("utf-8")).hexdigest()
        open(meta_path, "w", encoding="utf-8", newline="\n").write(
            render(META_TEMPLATE, guid=guid, ppu=ppu, sprite_id=sprite_id))
        return guid, True

    text = open(meta_path, encoding="utf-8").read()
    changed = False
    for pattern, repl in (
        (r"(?m)^(\s*spritePixelsToUnits:).*$", r"\g<1> " + str(ppu)),
        (r"(?m)^(\s*textureType:).*$", r"\g<1> 8"),
        (r"(?m)^(\s*spriteMode:).*$", r"\g<1> 1"),
        (r"(?m)^(\s*alignment:).*$", r"\g<1> 0"),
        (r"(?m)^(\s*alphaIsTransparency:).*$", r"\g<1> 1"),
        (r"(?m)^(\s*filterMode:).*$", r"\g<1> 1"),
    ):
        new = re.sub(pattern, repl, text)
        if new != text:
            text, changed = new, True
    if changed:
        open(meta_path, "w", encoding="utf-8", newline="\n").write(text)
    return read_guid(meta_path), False


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--force", action="store_true", help="覆盖已存在的 .anim")
    args = parser.parse_args()

    taken = collect_taken()

    for folder, recurse, prefix, ppu, salt, specs in BUNDLES:
        res_dir = os.path.join(ROOT, "Assets", "Resources", folder)
        pngs = {}
        walker = os.walk(res_dir) if recurse else [(res_dir, [], os.listdir(res_dir))]
        for base, _dirs, files in walker:
            for f in files:
                if f.lower().endswith(".png"):
                    pngs[os.path.splitext(f)[0]] = os.path.join(base, f)

        if not pngs:
            raise SystemExit("没有 png: " + res_dir)

        created = patched = 0
        for name, path in sorted(pngs.items()):
            guid, is_new = patch_meta(path + ".meta", ppu, salt, name)
            taken.add(guid)
            created += 1 if is_new else 0
            patched += 0 if is_new else 1
        print("[%s] png=%d 新建 meta=%d 补丁 meta=%d PPU=%d" % (folder, len(pngs), created, patched, ppu))

        out_dir = os.path.join(ANIM_ROOT, folder)
        os.makedirs(out_dir, exist_ok=True)
        folder_meta = os.path.join(ANIM_ROOT, folder + ".meta")
        if not os.path.exists(folder_meta):
            guid = uuid.uuid5(uuid.NAMESPACE_URL, "ring/anim/" + folder).hex
            open(folder_meta, "w", encoding="utf-8", newline="\n").write(
                render(FOLDER_META, guid=guid))

        for clip_name, frame_names, fps, loop in specs:
            missing = [f for f in frame_names if f not in pngs]
            if missing:
                raise SystemExit("%s 缺帧: %s" % (clip_name, missing))
            guids = [read_guid(pngs[f] + ".meta") for f in frame_names]

            curve = "".join(
                "    - time: %s\n      value: {fileID: 21300000, guid: %s, type: 3}\n"
                % (fmt(i / float(fps)), g) for i, g in enumerate(guids))
            mapping = "".join("    - {fileID: 21300000, guid: %s, type: 3}\n" % g for g in guids)
            text = render(CLIP_TEMPLATE, name=clip_name, curve=curve.rstrip("\n"),
                          mapping=mapping.rstrip("\n"), fps=fps,
                          stop=fmt(len(frame_names) / float(fps)), loop=1 if loop else 0)

            path = os.path.join(out_dir, clip_name + ".anim")
            if os.path.exists(path) and not args.force:
                print("  = 跳过 " + clip_name + ".anim（已存在，--force 覆盖）")
            else:
                open(path, "w", encoding="utf-8", newline="\n").write(text)
                print("  + %-32s %2d 帧 @%2dfps loop=%s" % (clip_name, len(frame_names), fps, loop))

            meta_path = path + ".meta"
            if not os.path.exists(meta_path):
                guid = uuid.uuid5(uuid.NAMESPACE_URL, "ring/anim/" + folder + "/" + clip_name).hex
                while guid in taken:
                    guid = uuid.uuid5(uuid.NAMESPACE_URL, guid).hex
                taken.add(guid)
                open(meta_path, "w", encoding="utf-8", newline="\n").write(
                    render(CLIP_META, guid=guid))

    print("\n完成")


if __name__ == "__main__":
    main()
