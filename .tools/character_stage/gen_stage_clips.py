# -*- coding: utf-8 -*-
"""把 CharacterStage 控制器里「还在用游戏内素材」的状态，换成基于 StageUnified 图集的新剪辑。

背景（2026-12-02 排查）：
    展示场景的三个角色混用了两套素材——
      · StageUnified 图集：800x600 一格、PPU 783.78、pivot 底边中（统一取景）；
      · Resources 逐帧：ElfRanger 800x800@292、SteamMechanic 460x512@310（游戏内取景）。
    同一角色 Idle 用前者、Attack 用后者，切状态时角色世界尺寸会跳 2~3.6 倍。
    本脚本为缺的状态生成「StageUnified 版剪辑」，控制器只换成这些新剪辑，游戏内剪辑保持不动。

用法：python .tools/character_stage/gen_stage_clips.py [--dry]
"""
import os
import re
import sys
import glob
import uuid

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
STAGE_SHEETS = os.path.join(ROOT, 'Assets', 'StageUnified')
OUT_ROOT = os.path.join(ROOT, 'Assets', 'CharacterStage', 'Compat', 'Animations')
GAME_CLIPS = os.path.join(ROOT, 'Assets', 'Animations')

# (角色, 状态名, 图集文件名, 取计时的游戏内剪辑相对路径)
PLAN = [
    ('ElfRanger', 'Attack', 'ElfRanger_Attack', 'ElfRanger/ElfRanger_Attack.anim'),
    ('ElfRanger', 'Run', 'ElfRanger_Run', 'ElfRanger/ElfRanger_Run.anim'),
    ('ElfRanger', 'Jump', 'ElfRanger_Jump', 'ElfRanger/ElfRanger_Jump.anim'),
    ('ElfRanger', 'Dodge', 'ElfRanger_Dodge', 'ElfRanger/ElfRanger_DodgeFwd.anim'),
    # Heavy 没有独立图集，复用 Attack 的 10 帧，时长沿用游戏内 Heavy 剪辑
    ('ElfRanger', 'Heavy', 'ElfRanger_Attack', 'ElfRanger/ElfRanger_Heavy.anim'),
    ('SteamMechanic', 'Attack', 'SteamMechanic_Attack', 'SteamMechanic/SteamMechanic_Attack.anim'),
    ('SteamMechanic', 'Dodge', 'SteamMechanic_Dodge', 'SteamMechanic/SteamMechanic_Dodge.anim'),
    ('SteamMechanic', 'Jump', 'SteamMechanic_Jump', 'SteamMechanic/SteamMechanic_Jump.anim'),
]

CLIP_TEMPLATE = """%YAML 1.1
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
  m_SampleRate: {sample}
  m_WrapMode: 0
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
  m_EulerEditorCurves: []
  m_HasGenericRootTransform: 0
  m_HasMotionFloatCurves: 0
  m_Events: []
"""

CLIP_META = """fileFormatVersion: 2
guid: {guid}
NativeFormatImporter:
  externalObjects: {{}}
  mainObjectFileID: 7400000
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def sheet_frames(sheet_name):
    """返回 [(spriteName, internalID, x)]，按 x 排序。"""
    meta = os.path.join(STAGE_SHEETS, os.path.dirname(sheet_name), sheet_name + '.png.meta')
    if not os.path.exists(meta):
        # 图集按角色分目录：Assets/StageUnified/<Char>/<sheet>.png.meta
        hits = glob.glob(os.path.join(STAGE_SHEETS, '*', sheet_name + '.png.meta'))
        if not hits:
            raise SystemExit('找不到图集 meta: ' + sheet_name)
        meta = hits[0]
    text = open(meta, encoding='utf-8').read()
    sheet_guid = re.search(r'^guid: ([0-9a-f]{32})', text, re.M).group(1)
    frames = []
    for block in re.split(r'\n    - serializedVersion: 2\n', text)[1:]:
        name = re.search(r'name: (.*)', block)
        x = re.search(r'x: (-?\d+)', block)
        iid = re.search(r'internalID: (-?\d+)', block)
        if name and x and iid:
            frames.append((name.group(1).strip(), int(iid.group(1)), int(x.group(1))))
    frames.sort(key=lambda f: f[2])
    return sheet_guid, frames


def game_clip_timing(rel):
    path = os.path.join(GAME_CLIPS, rel)
    text = open(path, encoding='utf-8').read()
    sample = re.search(r'm_SampleRate: ([\d.]+)', text).group(1)
    stop = re.search(r'm_StopTime: ([\d.]+)', text)
    loop = re.search(r'm_LoopTime: (\d)', text)
    return sample, (float(stop.group(1)) if stop else 1.0), (loop.group(1) if loop else '0')


def build(character, state, sheet, game_clip, dry=False):
    sheet_guid, frames = sheet_frames(sheet)
    sample, stop, loop = game_clip_timing(game_clip)
    n = len(frames)
    step = stop / n
    curve = []
    mapping = []
    for i, (_, iid, _) in enumerate(frames):
        t = round(i * step, 8)
        curve.append('    - time: %s\n      value: {fileID: %d, guid: %s, type: 3}'
                     % (repr(t).rstrip('0').rstrip('.') if t else '0', iid, sheet_guid))
        mapping.append('    - {fileID: %d, guid: %s, type: 3}' % (iid, sheet_guid))

    text = CLIP_TEMPLATE.format(
        name='%s_%s' % (character, state),
        curve='\n'.join(curve),
        mapping='\n'.join(mapping),
        sample=sample,
        stop=repr(stop).rstrip('0').rstrip('.'),
        loop=loop,
    )

    out_dir = os.path.join(OUT_ROOT, character)
    os.makedirs(out_dir, exist_ok=True)
    out = os.path.join(out_dir, '%s_%s.anim' % (character, state))
    # 已存在就沿用原 GUID：控制器是按 GUID 指的，重跑不能把引用打断
    guid = uuid.uuid4().hex
    if os.path.exists(out + '.meta'):
        old = re.search(r'^guid: ([0-9a-f]{32})', open(out + '.meta', encoding='utf-8').read(), re.M)
        if old:
            guid = old.group(1)
    if dry:
        print('[dry] %-46s <- %s  (%d 帧 @%sfps, %.3fs)' % (out, sheet, n, sample, stop))
        return guid, n
    open(out, 'w', encoding='utf-8', newline='\n').write(text)
    open(out + '.meta', 'w', encoding='utf-8', newline='\n').write(CLIP_META.format(guid=guid))
    print('%-58s <- %s  (%d 帧 @%sfps, %.3fs)' % (out, sheet, n, sample, stop))
    return guid, n


def main():
    dry = '--dry' in sys.argv
    print('== 生成 StageUnified 版剪辑 ==')
    for character, state, sheet, game in PLAN:
        build(character, state, sheet, game, dry)


if __name__ == '__main__':
    main()
