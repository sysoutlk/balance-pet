// 计算一张图的“可见包围盒”（相对 0..1），供碰撞与贴边使用。
// 角色素材普遍带透明边距，直接用窗口矩形做碰撞会隔空弹开，所以只扫描 alpha。
using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BalancePet
{
    internal static class AlphaBounds
    {
        private const byte VisibleAlpha = 8;

        public static Rect Of(BitmapSource source)
        {
            if (source == null) return new Rect(0, 0, 1, 1);
            try
            {
                BitmapSource bgra = source;
                if (bgra.Format != PixelFormats.Bgra32)
                {
                    bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                }
                int width = bgra.PixelWidth;
                int height = bgra.PixelHeight;
                if (width <= 0 || height <= 0) return new Rect(0, 0, 1, 1);
                int stride = width * 4;
                byte[] pixels = new byte[stride * height];
                bgra.CopyPixels(pixels, stride, 0);
                int minX = width;
                int minY = height;
                int maxX = -1;
                int maxY = -1;
                for (int y = 0; y < height; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < width; x++)
                    {
                        if (pixels[row + x * 4 + 3] <= VisibleAlpha) continue;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
                if (maxX < minX || maxY < minY) return new Rect(0, 0, 1, 1);
                return new Rect(
                    (double)minX / width,
                    (double)minY / height,
                    (double)(maxX - minX + 1) / width,
                    (double)(maxY - minY + 1) / height);
            }
            catch
            {
                return new Rect(0, 0, 1, 1);
            }
        }
    }
}
