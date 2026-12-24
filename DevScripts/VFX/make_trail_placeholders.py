"""
Generates the placeholder strips of the slash trail profiles (see SOPs/add_new_slash_trail.md and Game Details/Slash_Trails.md)

Each strip is 32 x 8 pixels in Assets/Resources/VFX/Trails/Textures/<Profile>.png:
    X goes from the blade (left, the newest part of the trail) to the end of the tail (right)
    Y goes from the blade's base (bottom row) to its tip (top row)
    The tip row is the brightest (the blade's edge glint), and the tail eats away from the base side, so it ends as a thin crescent along the tip
    Alpha only takes hard steps (255, 170, 85, 0), with no anti-aliasing: the strip's alpha is the trail's fade

A strip is only written if it doesn't exist yet, so repainted strips are never overwritten (use --force to overwrite them).
Its .meta (Point filter, Clamp, no mipmaps, uncompressed) is only written when missing, so its GUID never changes.

Usage: python DevScripts/VFX/make_trail_placeholders.py [--force]
"""
import os
import sys
import uuid

from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
FOLDER = os.path.join(ROOT, "Assets", "Resources", "VFX", "Trails", "Textures")
WIDTH = 32
HEIGHT = 8

# Name: (edge, light, mid, dark colors, alpha of each band from the blade to the tail, how fast the tail thins out)
PROFILES = {
    "Steel": (("#F4F6F8", "#C9D1D9", "#8E9AA6", "#5E6873"), (255, 170, 85), 1.0),
    "Iron": (("#D8D4CC", "#A8A39A", "#77736C", "#4E4B47"), (255, 170, 85), 1.4),
    "Ember": (("#FFF2B0", "#FFC84A", "#F07A1E", "#A8341A"), (255, 170, 85), 0.9),
    "Wind": (("#FFFFFF", "#E8EEF2", "#C6D0D8", "#AAB4BC"), (170, 85, 85), 1.2),
    "Claw": (("#C9C49A", "#8E9460", "#646A3E", "#44482C"), (255, 170, 85), 1.2),
}

META = """fileFormatVersion: 2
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
  spriteTessellationMethod: 0
  spriteTessellationDetail: -1
  spriteGeometrySubdivision: -1
  textureType: 0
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
    textureCompression: 0
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  - serializedVersion: 4
    buildTarget: Standalone
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 0
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    customData:
    physicsShape: []
    bones: []
    spriteID:
    internalID: 0
    vertices: []
    indices:
    edges: []
    weights: []
    secondaryTextures: []
    spriteCustomMetadata:
      entries: []
    nameFileIdTable: {{}}
  mipmapLimitGroupName:
  pSDRemoveMatte: 0
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def hex_to_rgb(value):
    value = value.lstrip("#")
    return tuple(int(value[i:i + 2], 16) for i in (0, 2, 4))


def band_alpha(x, alphas):
    # Hard steps from the blade to the tail: 10, 8 and 8 columns, then the last columns are empty
    if x < 10:
        return alphas[0]
    if x < 18:
        return alphas[1]
    if x < 28:
        return alphas[2]
    return 0


def rows_shown(x, thinning):
    # The tail eats away from the base: all 8 rows next to the blade, 1 row (the edge) at the end
    remaining = 1.0 - (x / float(WIDTH)) ** (1.0 / thinning)
    return max(1, int(round(HEIGHT * remaining)))


def build(colors, alphas, thinning):
    edge, light, mid, dark = (hex_to_rgb(c) for c in colors)
    image = Image.new("RGBA", (WIDTH, HEIGHT), (0, 0, 0, 0))

    for x in range(WIDTH):
        alpha = band_alpha(x, alphas)
        shown = rows_shown(x, thinning)

        if alpha == 0:
            continue

        # Row 0 of the image is its top: the blade's tip
        for row in range(shown):
            if row == 0:
                color = edge
            elif row <= 2:
                color = light
            elif row <= 5:
                color = mid
            else:
                color = dark
            image.putpixel((x, row), color + (alpha,))

    return image


def main():
    force = "--force" in sys.argv[1:]
    os.makedirs(FOLDER, exist_ok=True)

    for name, (colors, alphas, thinning) in PROFILES.items():
        path = os.path.join(FOLDER, name + ".png")
        meta = path + ".meta"

        if force or not os.path.exists(path):
            build(colors, alphas, thinning).save(path)
            print("Wrote " + os.path.relpath(path, ROOT))
        else:
            print("Kept " + os.path.relpath(path, ROOT) + " (use --force to overwrite it)")

        if not os.path.exists(meta):
            with open(meta, "w", encoding="utf-8", newline="\n") as file:
                file.write(META.format(guid=uuid.uuid4().hex))
            print("Wrote " + os.path.relpath(meta, ROOT))


if __name__ == "__main__":
    main()
