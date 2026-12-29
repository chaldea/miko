using Miko.Graphics;
using Miko.Graphics.Default;

namespace Miko.Platform.Video;

/// <summary>YUV→RGB 的色彩矩阵系数。窄带（limited/video range）输入。</summary>
public enum VideoColorSpace
{
    /// <summary>BT.601，标清内容与多数摄像头输出。</summary>
    Bt601,

    /// <summary>BT.709，高清内容（720p 及以上）的常规选择。</summary>
    Bt709,
}

/// <summary>
/// 将 NV12 的 Y 和 UV 平面合成为可绘制的 RGB 图像。优先使用设备提供的
/// <see cref="INv12Composer"/>，否则由内置渲染器在 CPU 上转换可读的位图平面。
/// 所有方法只在渲染线程调用。
/// </summary>
public static class Nv12FrameComposer
{
    public static string? ShaderError => null;

    public static Image? Compose(Image yImage, Image uvImage, int width, int height, GraphicsDevice device,
        VideoColorSpace colorSpace = VideoColorSpace.Bt709)
    {
        if (device is INv12Composer composer)
            return composer.Compose(yImage, uvImage, width, height, colorSpace);
        var y = DefaultImage.Require(yImage).ToSKImage()?.Bitmap;
        var uv = DefaultImage.Require(uvImage).ToSKImage()?.Bitmap;
        if (y == null || uv == null || width <= 0 || height <= 0 || width > y.Width || height > y.Height) return null;
        var m = ColumnMajorMatrix(colorSpace);
        var result = new SKBitmap(width, height);
        for (int row = 0; row < height; row++)
        for (int col = 0; col < width; col++)
        {
            var luma = y.GetPixel(col, row).Red - 16;
            var chroma = uv.GetPixel(col * uv.Width / width, row * uv.Height / height);
            byte Channel(int i) => (byte)Math.Clamp(m[i] * luma + m[i + 3] * (chroma.Red - 128)
                + m[i + 6] * (chroma.Green - 128), 0, 255);
            result.Pixels[row * width + col] = new SKColor(Channel(0), Channel(1), Channel(2)).Packed;
        }
        return new DefaultImage(result);
    }

    public static VideoColorSpace SelectColorSpace(int height)
        => height >= 720 ? VideoColorSpace.Bt709 : VideoColorSpace.Bt601;

    /// <summary>
    /// 窄带 YUV→RGB 矩阵，列主序展开。
    /// Y 系数 1.164 = 255/219，补偿窄带亮度只用 16..235 的范围。
    /// </summary>
    private static float[] ColumnMajorMatrix(VideoColorSpace colorSpace) => colorSpace switch
    {
        // BT.601: R = 1.164Y + 1.596V, G = 1.164Y - 0.392U - 0.813V, B = 1.164Y + 2.017U
        VideoColorSpace.Bt601 =>
        [
            1.164f,  1.164f,  1.164f,   // 第 1 列：Y 对 R/G/B 的贡献
            0.000f, -0.392f,  2.017f,   // 第 2 列：U
            1.596f, -0.813f,  0.000f,   // 第 3 列：V
        ],

        // BT.709: R = 1.164Y + 1.793V, G = 1.164Y - 0.213U - 0.533V, B = 1.164Y + 2.112U
        _ =>
        [
            1.164f,  1.164f,  1.164f,
            0.000f, -0.213f,  2.112f,
            1.793f, -0.533f,  0.000f,
        ],
    };
}

/// <summary>Optional native composition of video texture planes on the owning device.</summary>
public interface INv12Composer
{
    Image? Compose(Image y, Image uv, int width, int height, VideoColorSpace colorSpace);
}
