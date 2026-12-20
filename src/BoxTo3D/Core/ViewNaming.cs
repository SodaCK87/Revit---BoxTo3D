using System.Linq;

namespace BoxTo3D.Core
{
    public static class ViewNaming
    {
        public const string Prefix = "框選3D";

        // Revit 視圖名稱不接受這些字元
        private const string Forbidden = "\\:{}[]|;<>?`~";

        /// <summary>每人一張固定的 3D 視圖：「框選3D - 使用者名稱」。</summary>
        public static string For(string userName)
        {
            var clean = Clean(userName);
            return clean.Length == 0 ? Prefix : Prefix + " - " + clean;
        }

        /// <summary>去頭尾空白，Revit 名稱不接受的字元換成底線；null 回空字串。</summary>
        public static string Clean(string s) =>
            new string((s ?? string.Empty).Trim().Select(c => Forbidden.IndexOf(c) >= 0 ? '_' : c).ToArray());
    }
}
