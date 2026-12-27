using TMPro;
using UnityEngine;

namespace ChessClient.UI
{
    /// <summary>
    /// The font of every text. To change it, put another .ttf in Assets/Resources/Fonts, with its
    /// license, and write its name here.
    /// </summary>
    public static class GameFont
    {
        private const string Path = "Fonts/Oxanium-Regular";

        private static TMP_FontAsset _asset;

        /// <summary>Made from the .ttf at the first use. It adds each character when it is needed.</summary>
        public static TMP_FontAsset Asset
        {
            get
            {
                if (_asset != null) return _asset;

                var font = Resources.Load<Font>(Path);
                if (font != null) _asset = TMP_FontAsset.CreateFontAsset(font);
                if (_asset == null)
                {
                    Debug.LogError("The font " + Path + " could not be loaded. The default one is used.");
                    _asset = TMP_Settings.defaultFontAsset;
                }

                return _asset;
            }
        }
    }
}
