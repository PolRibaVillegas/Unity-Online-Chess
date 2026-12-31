using UnityEditor;

namespace ChessClient.EditorTools
{
    /// <summary>
    /// Import settings for the piece images, the small icons and the game's icon, so that a new or replaced one needs no manual steps.
    /// They stay sharp when the board is small.
    /// </summary>
    public sealed class PieceImageImport : AssetPostprocessor
    {
        private const string Pieces = "Assets/Resources/Sprites/Pieces/";
        private const string Icons = "Assets/Resources/Sprites/Icons/";
        private const string Icon = "Assets/Icon/";

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Pieces) && !assetPath.StartsWith(Icons) && !assetPath.StartsWith(Icon)) return;

            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
