using System.Drawing;

namespace BoxTo3D.Ui
{
    /// <summary>識別色（identity-color 淺色組），兩個對話框共用。</summary>
    internal static class Palette
    {
        public static readonly Color Accent = ColorTranslator.FromHtml("#008080");
        public static readonly Color OnAccent = ColorTranslator.FromHtml("#ffffff");
        public static readonly Color DisabledBack = ColorTranslator.FromHtml("#dde4e7");
        public static readonly Color DisabledText = ColorTranslator.FromHtml("#4e5c64");
        public static readonly Color Panel2 = ColorTranslator.FromHtml("#f2f5f6");
        public static readonly Color PanelWhite = ColorTranslator.FromHtml("#ffffff");
        public static readonly Color Text1 = ColorTranslator.FromHtml("#1a1d23");
        public static readonly Color Dim = ColorTranslator.FromHtml("#4e5c64");
        public static readonly Color Line2 = ColorTranslator.FromHtml("#bccad2");
        public static readonly Color Warn = ColorTranslator.FromHtml("#8a5d00");
    }
}
