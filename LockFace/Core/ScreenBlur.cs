using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace LockFace;

/// <summary>
/// 桌面截图 + 像素级模糊。
/// 隐私屏先截下当前桌面，再模糊后铺满遮罩，形成"毛玻璃"效果：
/// 既能透出一点桌面轮廓让人有上下文感，又看不出具体内容。
/// </summary>
public static class ScreenBlur
{
    /// <summary>截取整个虚拟桌面（多显示器时含全部屏幕）。</summary>
    public static BitmapSource? CaptureVirtualScreen()
    {
        try
        {
            // 用 System.Drawing 抓屏，跨显示器最省事
            var left = (int)SystemParameters.VirtualScreenLeft;
            var top = (int)SystemParameters.VirtualScreenTop;
            var width = (int)SystemParameters.VirtualScreenWidth;
            var height = (int)SystemParameters.VirtualScreenHeight;

            if (width <= 0 || height <= 0)
                return null;

            using var bmp = new System.Drawing.Bitmap(width, height,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(left, top, 0, 0,
                    new System.Drawing.Size(width, height),
                    System.Drawing.CopyPixelOperation.SourceCopy);
            }

            var hBitmap = bmp.GetHbitmap();
            try
            {
                var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap, IntPtr.Zero, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                DeleteObject(hBitmap);
            }
        }
        catch (Exception ex)
        {
            Store.Log($"截屏失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 把截图缩小再模糊再放大：这是实现大半径模糊的标准技巧，
    /// 比直接对 1080p 原图做高 Radius 模糊快一个数量级。
    /// </summary>
    /// <param name="source">原始截图</param>
    /// <param name="radius">模糊半径（WPF BlurEffect 单位，建议 12~40）</param>
    /// <param name="downscale">先缩小的倍数，越大越快也越糊</param>
    public static BitmapSource? Blur(BitmapSource source, double radius, int downscale = 4)
    {
        try
        {
            downscale = Math.Clamp(downscale, 1, 12);
            radius = Math.Clamp(radius, 0, 80);

            BitmapSource working = source;

            // 1) 缩小
            if (downscale > 1)
            {
                var small = new TransformedBitmap(source,
                    new ScaleTransform(1.0 / downscale, 1.0 / downscale));
                small.Freeze();
                working = small;
            }

            // 2) 模糊（在缩小后的图上做，半径也要同比缩小）
            if (radius > 0)
            {
                // BlurEffect 属于 Effect（不是已废弃的 BitmapEffect），
                // 不能走 DrawingContext.PushEffect，得挂在一个真实元素上再渲染。
                var blur = new BlurEffect
                {
                    Radius = radius / downscale,
                    KernelType = KernelType.Gaussian,
                    RenderingBias = RenderingBias.Performance,
                };

                var img = new System.Windows.Controls.Image
                {
                    Source = working,
                    Stretch = Stretch.Fill,
                    Effect = blur,
                    Width = working.PixelWidth,
                    Height = working.PixelHeight,
                };

                img.Measure(new Size(img.Width, img.Height));
                img.Arrange(new Rect(0, 0, img.Width, img.Height));
                img.UpdateLayout();

                var rtb = new RenderTargetBitmap(
                    working.PixelWidth, working.PixelHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(img);
                rtb.Freeze();
                working = rtb;
            }

            // 3) 放大回原尺寸（由 Image 控件的 Stretch 完成，这里保留小图即可，
            //    既能省内存，放大时线性插值本身又带来一层柔化）
            return working;
        }
        catch (Exception ex)
        {
            Store.Log($"模糊处理失败: {ex.Message}");
            return source;
        }
    }

    /// <summary>截图 + 模糊一步到位。</summary>
    public static BitmapSource? CaptureBlurred(double radius, int downscale = 4)
    {
        var shot = CaptureVirtualScreen();
        if (shot is null)
            return null;
        return Blur(shot, radius, downscale);
    }

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);
}
