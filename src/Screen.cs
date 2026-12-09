// Small helper around WinForms Screen so both the pets and the bubble can deal with
// multi-monitor work areas without depending on WPF's primary-screen APIs.
using System.Drawing;
using System.Windows.Forms;

namespace BalancePet
{
    internal sealed class ScreenArea
    {
        public double Left;
        public double Top;
        public double Right;
        public double Bottom;
        // 整块屏幕的边界（含任务栏）：多屏探测用，判断某侧是否还有另一块屏。
        public double BoundsLeft;
        public double BoundsTop;
        public double BoundsRight;
        public double BoundsBottom;

        public static ScreenArea ForPoint(double x, double y)
        {
            Screen screen = Screen.FromPoint(new Point((int)x, (int)y));
            Rectangle work = screen.WorkingArea;
            Rectangle bounds = screen.Bounds;
            ScreenArea area = new ScreenArea();
            area.Left = work.Left;
            area.Top = work.Top;
            area.Right = work.Right;
            area.Bottom = work.Bottom;
            area.BoundsLeft = bounds.Left;
            area.BoundsTop = bounds.Top;
            area.BoundsRight = bounds.Right;
            area.BoundsBottom = bounds.Bottom;
            return area;
        }

        /// <summary>某个屏幕坐标是否落在真实屏幕内（多屏探测：FromPoint 会回最近的屏，要再判边界）。</summary>
        public static bool HasScreenAt(double x, double y)
        {
            Screen screen = Screen.FromPoint(new Point((int)x, (int)y));
            Rectangle bounds = screen.Bounds;
            return x >= bounds.Left && x < bounds.Right && y >= bounds.Top && y < bounds.Bottom;
        }
    }
}
