# -*- coding: utf-8 -*-
"""从 .tools/spartan_refs/backup 恢复被误删的未跟踪帧（Sweep / JumpSheet），
重建它们与 ShieldHold 的 .meta 与 .anim。

背景：git rm 的 pathspec 里 `*` 会跨目录匹配，误删了大量资产；
已跟踪文件用 git checkout 恢复，未跟踪的新帧只能从本目录的清理前备份重建。
"""
import os
import random
import shutil
import sys
import uuid

sys.path.insert(0, os.path.dirname(__file__))
from probe_white_bg import decode_rgba, FRAMES  # noqa: E402
from purge_white import purge, encode_png  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
BACKUP = os.path.join(os.path.dirname(__file__), "backup")
ANIM_DIR = os.path.join(ROOT, "Assets", "Animations", "Spartan", "Imported")
ANIM_TEMPLATE = os.path.join(ANIM_DIR, "Spartan_Imported_Shield.anim")

META_TEMPLATE = """fileFormatVersion: 2
guid: {guid}
TextureImporter:
  internalIDToNameTable:
  - first:
      213: {internal_id}
    second: {sprite_name}
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 0
    sRGBTexture: 1
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  bumpmap:
    convertToNormalMap: 0
    externalNormalMap: 0
    heightScale: 0.25
    normalMapFilter: 0
    flipGreenChannel: 0
  isReadable: 0
  streamingMipmaps: 0
  streamingMipmapsPriority: 0
  vTOnly: 0
  ignoreMipmapLimit: 0
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: 2048
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 1
    mipBias: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  nPOTScale: 0
  lightmap: 0
  compressionQuality: 50
  spriteMode: 1
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 9
  spritePivot: {{x: 0.5, y: 0.0625}}
  spritePixelsToUnits: 780
  spriteBorder: {{x: 0, y: 0, z: 0, w: 0}}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: 1
  alphaIsTransparency: 1
  spriteTessellationMethod: 0
  spriteTessellationDetail: -1
  spriteGeometrySubdivision: -1
  textureType: 8
  textureShape: 1
  singleChannelComponent: 0
  flipbookRows: 1
  flipbookColumns: 1
  maxTextureSizeSet: 0
  compressionQualitySet: 0
  textureFormatSet: 0
  ignorePngGamma: 0
  applyGammaDecoding: 0
  swizzle: 50462976
  cookieLightType: 0
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 1
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  spriteSheet:
    serializedVersion: 2
    sprites:
    - serializedVersion: 2
      name: {sprite_name}
      rect:
        serializedVersion: 2
        x: 0
        y: 0
        width: 1536
        height: 1536
      alignment: 0
      pivot: {{x: 0, y: 0}}
      border: {{x: 0, y: 0, z: 0, w: 0}}
      customData: 
      outline: []
      physicsShape: []
      tessellationDetail: -1
      bones: []
      spriteID: {sprite_id}
      internalID: {internal_id}
      vertices: []
      indices: 
      edges: []
      weights: []
    outline: []
    customData: 
    physicsShape: []
    bones: []
    spriteID: 5e97eb03825dee720800000000000000
    internalID: 0
    vertices: []
    indices: 
    edges: []
    weights: []
    secondaryTextures: []
    spriteCustomMetadata:
      entries: []
    nameFileIdTable:
      {sprite_name}: {internal_id}
  mipmapLimitGroupName: 
  pSDRemoveMatte: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def restore_frames(action, count):
    src_dir = os.path.join(BACKUP, action)
    dst_dir = os.path.join(FRAMES, action)
    os.makedirs(dst_dir, exist_ok=True)
    guids = {}
    for i in range(count):
        name = f"Spartan_{action}_{i:02d}.png"
        src = os.path.join(src_dir, name)
        dst = os.path.join(dst_dir, name)
        if not os.path.exists(src):
            print("!! 备份缺失", src)
            continue
        shutil.copyfile(src, dst)

        # 恢复后再清一次白底残留
        w, h, rows = decode_rgba(dst)
        rows = [bytearray(r) for r in rows]
        cleared, _rim = purge(rows, w, h)
        if cleared:
            encode_png(dst, w, h, rows)

        guid = uuid.uuid4().hex
        guids[i] = guid
        sprite_name = f"Spartan_{action}_{i:02d}_0"
        internal_id = random.getrandbits(63)
        sprite_id = uuid.uuid4().hex[:16] + "0800000000000000"
        meta = META_TEMPLATE.format(
            guid=guid, internal_id=internal_id, sprite_name=sprite_name, sprite_id=sprite_id)
        with open(dst + ".meta", "w", encoding="utf-8", newline="\n") as f:
            f.write(meta)
        print(f"restored {action}/{name} cleared={cleared} guid={guid[:8]}")
    return guids


def build_anim(name, guids, fps=12, loop=False, hold_frame=None):
    lines = open(ANIM_TEMPLATE, encoding="utf-8").read().split("\n")
    frames = [guids[i] for i in sorted(guids)]
    if hold_frame is not None:
        frames = [hold_frame]

    out = []
    i = 0
    while i < len(lines):
        line = lines[i]
        if line.strip() == "curve:":
            out.append(line)
            i += 1
            while i < len(lines) and (lines[i].strip().startswith("- time:")
                                      or lines[i].strip().startswith("value:")):
                i += 1
            for idx, g in enumerate(frames):
                out.append(f"    - time: {idx / fps:.8f}".rstrip("0").rstrip("."))
                out.append(f"      value: {{fileID: 21300000, guid: {g}, type: 3}}")
            continue
        if line.strip() == "pptrCurveMapping:":
            out.append(line)
            i += 1
            while i < len(lines) and lines[i].strip().startswith("- {fileID: 21300000"):
                i += 1
            for g in frames:
                out.append(f"    - {{fileID: 21300000, guid: {g}, type: 3}}")
            continue
        out.append(line)
        i += 1

    text = "\n".join(out)
    text = text.replace("m_Name: Spartan_Imported_Shield", "m_Name: " + name)
    text = text.replace("    m_StopTime: 0.25", f"    m_StopTime: {len(frames) / fps:.8f}".rstrip("0").rstrip("."))
    text = text.replace("    m_LoopTime: 0", "    m_LoopTime: 1" if loop else "    m_LoopTime: 0")

    path = os.path.join(ANIM_DIR, name + ".anim")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    with open(path + ".meta", "w", encoding="utf-8", newline="\n") as f:
        f.write(f"""fileFormatVersion: 2
guid: {uuid.uuid4().hex}
NativeFormatImporter:
  externalObjects: {{}}
  mainObjectFileID: 7400000
  userData: 
  assetBundleName: 
  assetBundleVariant: 
""")
    print("anim written", name, len(frames), "frames")


def main():
    sweep = restore_frames("Sweep", 6)
    jump_sheet = restore_frames("JumpSheet", 7)
    build_anim("Spartan_Imported_Sweep", sweep)
    build_anim("Spartan_Imported_JumpSheet", jump_sheet)

    # 举盾保持帧：取已有 Shield_02 的 guid
    shield_meta = os.path.join(FRAMES, "Shield", "Spartan_Shield_02.png.meta")
    hold_guid = None
    for line in open(shield_meta, encoding="utf-8"):
        if line.startswith("guid:"):
            hold_guid = line.split(":", 1)[1].strip()
            break
    build_anim("Spartan_Imported_ShieldHold", {0: hold_guid}, loop=True)


if __name__ == "__main__":
    main()
