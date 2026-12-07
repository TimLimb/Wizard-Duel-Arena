using UnityEditor;
using UnityEngine;

/// <summary>Imports the character sheets in Resources/Sprites/Anim as crisp pixel art:
/// point filtering, no compression, no mipmaps, no power-of-two resize (which would break slicing).</summary>
public class PixelArtImporter : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        if (!assetPath.Replace('\\', '/').Contains("/Resources/Sprites/Anim/")) return;
        var ti = (TextureImporter)assetImporter;
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.filterMode = FilterMode.Point;
        ti.mipmapEnabled = false;
        ti.npotScale = TextureImporterNPOTScale.None;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.alphaIsTransparency = true;
        ti.maxTextureSize = 4096;
    }
}
