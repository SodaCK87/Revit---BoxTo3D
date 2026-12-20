namespace BoxTo3D.Core
{
    /// <summary>跟著游標的提示框放哪：預設在游標右下，超出螢幕工作區就翻到另一側，再夾在工作區內。</summary>
    public static class HintPlacement
    {
        public const int Offset = 20;

        public static (int X, int Y) Place(int cursorX, int cursorY, int width, int height,
            int areaLeft, int areaTop, int areaRight, int areaBottom, int offset = Offset)
        {
            int x = cursorX + offset;
            if (x + width > areaRight)
                x = cursorX - offset - width;
            int y = cursorY + offset;
            if (y + height > areaBottom)
                y = cursorY - offset - height;
            x = Clamp(x, areaLeft, areaRight - width);
            y = Clamp(y, areaTop, areaBottom - height);
            return (x, y);
        }

        private static int Clamp(int v, int min, int max) => max < min ? min : v < min ? min : v > max ? max : v;
    }
}
