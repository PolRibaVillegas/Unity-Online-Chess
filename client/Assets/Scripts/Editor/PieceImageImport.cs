using UnityEditor;

namespace ChessClient.EditorTools
{
    /// <summary>
    /// Import settings for the piece images, so that a new or replaced one needs no manual steps.
    /// They stay sharp when the board is small.
    /// </summary>
    public sealed class PieceImageImport : AssetPostprocessor
    {
        private const string Folder = "Assets/Resources/Sprites/Pieces/";

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder)) return;

            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
