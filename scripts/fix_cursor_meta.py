"""
Repair the cursor-size PNG .meta files.

Two problems this fixes, both of which silently change what the cursor looks like:

  * `npotScale: 1` (Unity's default) rounds an NPOT texture up to a power of two, so a 43px
    cursor imports as 64px and a size sweep stops being the sizes that were generated.
  * `filterMode: 1` (Bilinear). Bilinear cannot help a 1:1 cursor and guarantees blur the
    moment anything scales it.

The GUIDs must be preserved: each CursorProfile asset binds to its textures by GUID, so a
regenerated meta with a fresh GUID would leave the profile pointing at nothing. Each profile
already records the GUID it expects, so read them from there rather than inventing new ones.

Run it, then let Unity reimport (assets-refresh).
"""

from __future__ import annotations

import os
import re
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SERIES_ROOT = os.path.join(REPO, "Assets", "01_Game", "01_Core", "Cursor", "Resources", "CursorSizes")

META_TEMPLATE = """fileFormatVersion: 2
guid: {guid}
TextureImporter:
  internalIDToNameTable: []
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
  isReadable: 1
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
    filterMode: 0
    aniso: 1
    mipBias: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  nPOTScale: 0
  lightmap: 0
  compressionQuality: 50
  spriteMode: 0
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  spritePivot: {{x: 0.5, y: 0.5}}
  spritePixelsToUnits: 100
  spriteBorder: {{x: 0, y: 0, z: 0, w: 0}}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: 1
  alphaIsTransparency: 1
  spriteTessellationDetail: -1
  textureType: 7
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
  platformSettings: []
  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    physicsShape: []
    bones: []
    spriteID: 
    internalID: 0
    vertices: []
    indices: 
    edges: []
    weights: []
    secondaryTextures: []
    nameFileIdTable: {{}}
  mipmapLimitGroupName: 
  pSDRemoveMatte: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

TEXTURE_REF = re.compile(r"Texture: \{fileID: 2800000, guid: ([0-9a-f]{32}), type: 3\}")
ICON_BLOCK = re.compile(r"- Intent: (\d+)(.*?)(?=\n  - Intent:|\Z)", re.S)


def expected_guids(profile_path):
    """Read the texture GUIDs a profile expects, in (default, attack) order."""
    with open(profile_path, "r", encoding="utf-8") as fh:
        text = fh.read()

    found = {}
    for m in ICON_BLOCK.finditer(text):
        intent = int(m.group(1))
        ref = TEXTURE_REF.search(m.group(2))
        if ref:
            found[intent] = ref.group(1)
    return found


def main() -> int:
    if not os.path.isdir(SERIES_ROOT):
        sys.exit("no series root: %s" % SERIES_ROOT)

    fixed = 0
    for size in sorted(os.listdir(SERIES_ROOT)):
        folder = os.path.join(SERIES_ROOT, size)
        if not os.path.isdir(folder):
            continue

        profile = os.path.join(folder, "CursorProfile%s.asset" % size)
        if not os.path.exists(profile):
            print("  %-4s no profile, skipped" % size)
            continue

        guids = expected_guids(profile)
        names = {0: "cursor_default.png", 1: "cursor_sword.png"}

        for intent, png in names.items():
            guid = guids.get(intent)
            if not guid:
                print("  %-4s %s: profile has no guid for intent %d" % (size, png, intent))
                continue

            meta_path = os.path.join(folder, png + ".meta")
            with open(meta_path, "w", encoding="utf-8") as fh:
                fh.write(META_TEMPLATE.format(guid=guid))
            fixed += 1

        print("  %-4s wrote metas for %s" % (size, ", ".join(names.values())))

    print()
    print("Rewrote %d texture meta(s), GUIDs preserved from the profiles." % fixed)
    print("Now run assets-refresh so Unity reimports with nPOTScale=0 and filterMode=Point.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
