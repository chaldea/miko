using Miko.Graphics.Default;
using Miko.Graphics;
using Miko.Common;
using Xunit;

namespace Miko.Engine.Tests;

public class RasterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadPixelsPreservesOpaqueAndTranslucentRowsAndPadding(bool bgra)
    {
        using var bitmap = new RasterBitmap(37, 2);
        Array.Fill(bitmap.Pixels, new RasterColor(21, 48, 170).Packed);
        bitmap.Pixels[38] = new RasterColor(120, 64, 48, 127).Packed;
        bitmap.Pixels[^1] = 0;
        int stride = bitmap.Width * 4 + 3;
        var bytes = new byte[stride * 2];
        Array.Fill(bytes, (byte)0x77);
        bitmap.Read(bytes, bgra, stride);
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                var expected = new[] { bgra ? pixel.Blue : pixel.Red, pixel.Green, bgra ? pixel.Red : pixel.Blue, pixel.Alpha };
                Assert.Equal(expected, bytes.AsSpan(y * stride + x * 4, 4).ToArray());
            }
            Assert.Equal(new byte[] { 0x77, 0x77, 0x77 }, bytes.AsSpan((y + 1) * stride - 3, 3).ToArray());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DisplayInitializationDefersOnlyTheFirstPaint(bool defer)
    {
        using var context = Hosting.MikoAppBuilder.CreateDefault().UseRootComponent(() =>
            new Core.DomElements.DivElement
            {
                Style = new Styling.Style
                {
                    Width = Length.Px(12), Height = Length.Px(12), BackgroundColor = new Color(204, 32, 61)
                }
            }).Build();
        using var surface = GraphicsDevice.Software.CreateSurface(24, 24)!;
        surface.Context.Clear(Color.White);
        byte RedAtCenter()
        {
            using var snapshot = surface.Snapshot();
            var pixels = new byte[24 * 24 * 4];
            Assert.True(snapshot.ReadPixels(pixels, ImagePixelFormat.Rgba8888));
            return pixels[(6 * 24 + 6) * 4];
        }

        if (defer) context.Controller.InitializeForRenderFrame(surface.Context, 12, 12, 2);
        else context.Controller.Initialize(surface.Context, 12, 12);
        Assert.NotNull(context.Engine.GetCurrentLayout());
        Assert.Equal(defer ? 255 : 204, RedAtCenter());
        context.Controller.RenderFrame(surface.Context, 12, 12, 0, canvas =>
        {
            canvas.Save();
            canvas.Scale(2, 2);
            context.Engine.Render(canvas);
            canvas.Restore();
        });
        Assert.Equal(204, RedAtCenter());
    }

    private static RasterBitmap LoadPoster()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "poster.jpg"));
        return RasterBitmap.DecodeResource(stream)!;
    }

    private static Layout.LayoutBox PosterBox(RasterBitmap bitmap, float y, float x = 0) => new()
    {
        Element = new Core.DomElements.ImageElement { Image = new DefaultImage(bitmap) },
        ComputedStyle = new(),
        BoxModel = new() { Content = new(x, y, 300, 400) }
    };

    [Fact]
    public void FirstFrameDecodesVisiblePackagedImagesOnly()
    {
        using var a = LoadPoster();
        using var b = LoadPoster();
        using var offscreen = LoadPoster();
        using var hidden = LoadPoster();
        var root = new Layout.LayoutBox
        {
            ComputedStyle = new(),
            ScrollTop = 400,
            Children = { PosterBox(offscreen, 0), PosterBox(a, 400), PosterBox(b, 800), PosterBox(hidden, 400) }
        };
        root.Children[3].ComputedStyle.Opacity = 0;
        FirstFrameImages.Prepare(root, 300, 800, 2);
        Assert.True(offscreen.IsDeferred);
        Assert.True(hidden.IsDeferred);
        Assert.Equal(Environment.ProcessorCount == 1, a.IsDeferred);
        Assert.Equal(Environment.ProcessorCount == 1, b.IsDeferred);
        Assert.Equal(400, root.Children[1].BoxModel.Content.Y);
    }

    [Fact]
    public void GpuPreparationCachesOnlyVisibleTemplateIconsAtThePaintSize()
    {
        if (Environment.ProcessorCount < 2) return;
        static BackgroundImage Icon()
        {
            using var stream = new MemoryStream("""<svg viewBox="0 0 32 32"><circle cx="16" cy="16" r="10"/></svg>"""u8.ToArray());
            var icon = BackgroundImage.FromSvgStream(stream);
            icon.IsTemplate = true;
            return icon;
        }
        static Layout.LayoutBox Box(BackgroundImage icon, int y) => new()
        {
            ComputedStyle = new() { BackgroundImage = icon, BackgroundSize = BackgroundSize.Contain },
            BoxModel = new() { Content = new(0, y, 36, 24) }
        };
        var a = Icon();
        var b = Icon();
        var outside = Icon();
        var root = new Layout.LayoutBox
        {
            ComputedStyle = new(),
            ScrollTop = 100,
            Children = { Box(outside, 0), Box(a, 100), Box(a, 140), Box(b, 180) }
        };
        Assert.True(a.NeedsRaster(72, 72));
        FirstFrameImages.Prepare(root, 300, 200, 2.625f, gpu: true);
        Assert.False(a.NeedsRaster(72, 72));
        Assert.False(b.NeedsRaster(72, 72));
        Assert.True(outside.NeedsRaster(72, 72));
        var cached = a.RenderAtSize(72, 72);
        Assert.Equal(Icon().RenderAtSize(72, 72)!.Pixels, cached!.Pixels);
        FirstFrameImages.Prepare(root, 300, 200, 2.625f, gpu: true);
        Assert.Same(cached, a.RenderAtSize(72, 72));
    }

    [Fact]
    public void NextScreenImagesArePreparedAfterPaintWithinScrollBounds()
    {
        if (Environment.ProcessorCount < 2) return;
        using var next = LoadPoster();
        using var far = LoadPoster();
        using var hidden = LoadPoster();
        using var outside = LoadPoster();
        var root = new Layout.LayoutBox
        {
            ComputedStyle = new() { OverflowY = Overflow.Scroll },
            ScrollTop = 400,
            Children = { PosterBox(next, 1200), PosterBox(far, 2000), PosterBox(hidden, 1400), PosterBox(outside, 1200, 300) }
        };
        root.Children[2].ComputedStyle.Opacity = 0;
        var prepareNext = FirstFrameImages.Prepare(root, 300, 800, 2);
        Assert.NotNull(prepareNext);
        Assert.True(next.IsDeferred);
        root.Children.Clear();
        prepareNext();
        Assert.False(next.IsDeferred);
        Assert.True(far.IsDeferred);
        Assert.True(hidden.IsDeferred);
        Assert.True(outside.IsDeferred);
    }

    [Fact]
    public void PrefetchRespectsPixelBudgetAndDoesNotReplaceVisibleThumbnails()
    {
        if (Environment.ProcessorCount < 2) return;
        using var shared = LoadPoster();
        using var second = LoadPoster();
        using var third = LoadPoster();
        var root = new Layout.LayoutBox
        {
            ComputedStyle = new() { OverflowY = Overflow.Scroll },
            Children = { PosterBox(shared, 800), PosterBox(shared, 800), PosterBox(second, 800), PosterBox(third, 800) }
        };
        // Three different 750 x 1000 images would exceed the two-megapixel budget.
        var prepareNext = FirstFrameImages.Prepare(root, 300, 800, 2.5f);
        Assert.NotNull(prepareNext);
        var image = Rendering.Painter.ImageFor(shared)!;
        var thumbnail = image.GetScaled(90, 120, RasterFilterMode.Linear, null);
        prepareNext();
        Assert.True(shared.IsDeferred);
        Assert.Same(thumbnail, image.GetScaled(90, 120, RasterFilterMode.Linear, null));
        Assert.False(second.IsDeferred);
        Assert.True(third.IsDeferred);
    }

    [Fact]
    public void ClippedLayerBlendsOnceAndRestoresTransform()
    {
        using var bitmap = new RasterBitmap(12, 10);
        using var canvas = new RasterCanvas(bitmap);
        canvas.Clear(RasterColors.White);
        int count = canvas.Save();
        canvas.Translate(2, 3);
        canvas.ClipRect(new(0, 0, 5, 4));
        canvas.SaveLayer(new RasterPaint { Color = new(0, 0, 0, 128) });
        canvas.Clear(new(255, 0, 0));
        canvas.DrawRect(new(0, 0, 4, 3), new() { Color = new(0, 0, 255) });
        canvas.RestoreToCount(count);
        Assert.Equal(new RasterColor(127, 127, 255), bitmap.GetPixel(2, 3));
        Assert.Equal(new RasterColor(255, 127, 127), bitmap.GetPixel(6, 6));
        Assert.Equal(RasterColors.White, bitmap.GetPixel(7, 6));
        Assert.Equal(RasterMatrix.Identity, canvas.TotalMatrix);
    }

    [Fact]
    public void MappedFontRemainsReadableAfterClosingStream()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Inter.ttf");
        using var expected = RasterTypeface.FromOwnedBytes(File.ReadAllBytes(path));
        Assert.NotNull(expected);
        MappedFontFile file;
        using (var stream = File.OpenRead(path)) file = new(stream);
        using (file)
        {
            using var face = RasterTypeface.FromOwnedBytes(file.Bytes);
            Assert.NotNull(face);
            Assert.Equal(expected.FamilyName, face.FamilyName);
            foreach (var ch in "AiWé")
            {
                var glyph = expected.Glyph(ch);
                Assert.Equal(glyph, face.Glyph(ch));
                Assert.Equal(expected.Advance(glyph), face.Advance(glyph));
                using var a = expected.Outline(glyph, 1);
                using var b = face.Outline(glyph, 1);
                a.GetTightBounds(out var bounds);
                b.GetTightBounds(out var mapped);
                Assert.Equal(bounds, mapped);
            }
        }
    }

    [Fact]
    public void DisposingTwiceCannotRentTheSamePathToTwoDraws()
    {
        var path = RasterPath.Rent();
        path.MoveTo(10, 20);
        path.Dispose();
        path.Dispose();
        using var first = RasterPath.Rent();
        using var second = RasterPath.Rent();
        Assert.True(first.IsEmpty);
        first.MoveTo(1, 2);
        Assert.True(second.IsEmpty);
        Assert.Single(first.Contours[0]);
    }

    [Fact]
    public void MetalUploadSwapsChannelsWithoutChangingAlphaOrPadding()
    {
        uint[] source = [0, 0x40102030, 0xff11aabb, 0x20201001, 0x70605040, 0xffabcdef, 0xffffffff];
        uint[] expected = [0, 0x40302010, 0xffbbaa11, 0x20011020, 0x70405060, 0xffefcdab, 0xffffffff];
        for (int count = 0; count <= source.Length; count++)
        {
            var target = new uint[8];
            target.AsSpan().Fill(0xdeadbeef);
            RasterBitmap.CopyBgraRow(source.AsSpan(0, count), target);
            Assert.Equal(expected[..count], target[..count]);
            Assert.Equal(0xdeadbeefu, target[count]);
        }
    }

    [Fact]
    public void LargeClippedClearOnlyUpdatesCoveredRows()
    {
        using var bitmap = new RasterBitmap(257, 20);
        using var canvas = new RasterCanvas(bitmap);
        canvas.Clear(new(10, 20, 30));
        canvas.ClipRect(new(0, 1, 257, 19));
        canvas.Clear(RasterColors.White);
        Assert.Equal(new RasterColor(10, 20, 30), bitmap.GetPixel(256, 0));
        Assert.Equal(new RasterColor(10, 20, 30), bitmap.GetPixel(0, 19));
        Assert.True(bitmap.Pixels.AsSpan(257, 257 * 18).IndexOfAnyExcept(uint.MaxValue) < 0);
    }

    [Fact]
    public void ProgressiveDcOnlyScanIgnoresRecycledAcCoefficients()
    {
        // One 8x8 grayscale block, unit quantizers and a single zero DC code.
        byte[] data = [
            255, 216, 255, 219, 0, 67, 0, .. Enumerable.Repeat((byte)1, 64),
            255, 194, 0, 11, 8, 0, 8, 0, 8, 1, 1, 17, 0,
            255, 196, 0, 20, 0, 1, .. new byte[16],
            255, 218, 0, 8, 1, 1, 0, 0, 0, 0, 127, 255, 217
        ];
        Assert.Null(RasterBitmap.Decode(data.AsSpan(0, data.Length - 2)));
        var pool = System.Buffers.ArrayPool<short>.Shared;
        var previous = pool.Rent(64);
        previous.AsSpan().Fill(64);
        pool.Return(previous);
        using var bitmap = RasterBitmap.Decode(data);
        Assert.NotNull(bitmap);
        Assert.All(bitmap.Pixels, pixel => Assert.Equal(0xff808080u, pixel));
    }

    [Fact]
    public void GlyphOutlineAndAdvanceComeFromFont()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Inter.ttf"));
        using var face = RasterTypeface.FromStream(input);
        Assert.NotNull(face);
        using var font = new RasterFont(face, 32);
        Assert.True(font.MeasureText("W") > font.MeasureText("i"));
        using var bitmap = new RasterBitmap(80, 50);
        using var canvas = new RasterCanvas(bitmap);
        canvas.DrawText("A", 4, 40, RasterTextAlign.Left, font, new());
        Assert.InRange(bitmap.Pixels.Count(p => p != 0), 50, 500);
    }

    [Fact]
    public void SurfaceSnapshotAndPngPreserveColor()
    {
        using var surface = GraphicsDevice.Software.CreateSurface(14, 12)!;
        surface.Context.Clear(new Color(10, 40, 90));
        using var snapshot = surface.Snapshot();
        byte[] png = surface.EncodePng();
        surface.Context.Clear(Color.White);
        using var decoded = surface.Context.Graphics.DecodeImage(png);
        Assert.NotNull(decoded);
        byte[] bytes = new byte[14 * 12 * 4];
        Assert.True(snapshot.ReadPixels(bytes, ImagePixelFormat.Rgba8888));
        Assert.Equal(10, bytes[0]);
        Assert.True(decoded.ReadPixels(bytes, ImagePixelFormat.Rgba8888));
        Assert.Equal(90, bytes[2]);
    }

    [Fact]
    public void VectorScalesAndKeepsHole()
    {
        using var surface = GraphicsDevice.Software.CreateSurface(20, 20)!;
        surface.Context.Clear(Color.White);
        using var icon = surface.Context.Graphics.DecodeImage(
            """<svg width="10" height="10" viewBox="0 0 10 10"><path fill="#ff0000" d="M0 0H10V10H0Z M2 2V8H8V2Z"/></svg>"""u8);
        Assert.NotNull(icon);
        Assert.True(icon.IsVector);
        surface.Context.DrawImage(icon, new RectF(0, 0, 20, 20));
        Assert.Equal(0, surface.GetPixel(1, 1).G);
        Assert.Equal(255, surface.GetPixel(10, 10).G);
    }

    [Fact]
    public void AnimePosterDecodesAndRejectsTruncation()
    {
        byte[] data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "poster.jpg"));
        using var poster = RasterBitmap.Decode(data);
        Assert.NotNull(poster);
        Assert.True(poster.Width > 1 && poster.Height > 1);
        Assert.Contains(poster.Pixels, p => p != poster.Pixels[0]);
        Assert.Null(RasterBitmap.Decode(data.AsSpan(0, 10)));
    }

    [Theory]
    [InlineData(14, 14, 7, 7)] // Ionic MD toggle track
    [InlineData(100, 50, 14, 7)]
    public void RoundedCornersKeepTheirAspectRatioAcrossFillPathAndClip(float rx, float ry, float expectedX, float expectedY)
    {
        var rect = RasterRect.Create(2, 2, 36, 14);
        uint[] Render(RasterPoint radius, Action<RasterCanvas, RasterPoint> draw)
        {
            using var bitmap = new RasterBitmap(120, 48);
            using var canvas = new RasterCanvas(bitmap);
            canvas.Scale(3, 2);
            draw(canvas, radius);
            return bitmap.Pixels;
        }

        void Check(Action<RasterCanvas, RasterPoint> draw)
            => Assert.Equal(Render(new(expectedX, expectedY), draw), Render(new(rx, ry), draw));

        Check((canvas, r) => canvas.DrawRoundRect(rect, r.X, r.Y, new()));
        Check((canvas, r) =>
        {
            using var path = new RasterPath();
            path.AddRoundRect(rect, r, r, r, r);
            canvas.DrawPath(path, new());
        });
        Check((canvas, r) =>
        {
            using var round = new RasterRoundRect();
            round.SetRectRadii(rect, [r, r, r, r]);
            canvas.ClipRoundRect(round, true);
            canvas.Clear(RasterColors.White);
        });
    }

    [Fact]
    public void UnequalCornersShareTheScaleOfTheMostConstrainedSide()
    {
        using var bitmap = new RasterBitmap(36, 14);
        using var canvas = new RasterCanvas(bitmap);
        using var path = new RasterPath();
        // Left edge: 24 + 4 must fit in 14. All four radii become 12, 4, 4, 2.
        path.AddRoundRect(new(0, 0, 36, 14), new(24, 24), new(8, 8), new(8, 8), new(4, 4));
        canvas.DrawPath(path, new());
        Assert.Equal(0, bitmap.GetPixel(3, 1).Alpha);
        Assert.Equal(255, bitmap.GetPixel(33, 1).Alpha);
        Assert.Equal(255, bitmap.GetPixel(1, 12).Alpha);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScaledLoadingShadowMatchesSkiaFalloff(bool cached)
    {
        const float density = 2.625f;
        var box = RasterRect.Create(40, 32, 144, 64);
        var shadow = RasterRect.Create(40, 48, 144, 64);
        using var bitmap = new RasterBitmap(588, 400);
        using var canvas = new RasterCanvas(bitmap);
        canvas.Scale(density);
        using var paint = new RasterPaint { Color = new(0, 0, 0, 102), MaskFilter = new(10) };
        if (cached)
            Assert.True(canvas.TryDrawBoxShadow(box, shadow, 2, 2, 2, 2, 0, paint));
        else
        {
            using var path = new RasterPath();
            using var source = new RasterRoundRect(box, 2);
            path.AddRoundRect(source);
            canvas.ClipPath(path, RasterClipOperation.Difference, true);
            canvas.DrawRoundRect(shadow, 2, 2, paint);
        }

        using var reference = new SkiaSharp.SKBitmap(588, 400);
        using var skia = new SkiaSharp.SKCanvas(reference);
        skia.Clear(SkiaSharp.SKColors.Transparent);
        skia.Scale(density);
        using var blur = SkiaSharp.SKMaskFilter.CreateBlur(SkiaSharp.SKBlurStyle.Normal, 10);
        using var skPaint = new SkiaSharp.SKPaint { Color = new(0, 0, 0, 102), MaskFilter = blur, IsAntialias = true };
        skia.DrawRoundRect(new SkiaSharp.SKRect(40, 48, 184, 112), 2, 2, skPaint);

        Assert.Equal(0, bitmap.GetPixel(294, 240).Alpha);
        // Sample only the exterior. The source cutout must not truncate the blur.
        for (int y = 254; y <= 370; y += 4)
        {
            int expected = reference.GetPixel(294, y).Alpha;
            Assert.InRange((int)bitmap.GetPixel(294, y).Alpha, expected - 5, expected + 5);
        }
    }

    [Fact]
    public void FractionalRoundRectKeepsItsClippedEdge()
    {
        using var bitmap = new RasterBitmap(10, 10);
        using var canvas = new RasterCanvas(bitmap);
        canvas.ClipRect(new(2, 0, 10, 10));
        canvas.DrawRoundRect(new(.5f, .5f, 8.5f, 8.5f), 2, 2, new());
        Assert.Equal(0, bitmap.GetPixel(1, 4).Alpha);
        Assert.Equal(255, bitmap.GetPixel(2, 4).Alpha);
        Assert.InRange(bitmap.GetPixel(8, 4).Alpha, (byte)127, (byte)128);
        Assert.Equal(0, bitmap.GetPixel(8, 0).Alpha);
    }

    [Fact]
    public void LayerVectorAndTailAgreeWithSourceOver()
    {
        using var bitmap = new RasterBitmap(67, 3);
        using var canvas = new RasterCanvas(bitmap);
        var background = new RasterColor(106, 83, 55, 190);
        canvas.Clear(background);
        canvas.SaveLayer(new RasterPaint { Color = new(255, 255, 255, 187) });
        for (int i = 0; i < bitmap.Width; i++)
            canvas.DrawRect(new(i, 0, i + 1, 3), new() { Color = new(200, 123, 250, (byte)(i * 3)) });
        canvas.Restore();
        for (int i = 0; i < bitmap.Pixels.Length; i++)
        {
            var color = new RasterColor(200, 123, 250, (byte)(i % bitmap.Width * 3));
            Assert.Equal(RasterColor.Over(RasterColor.Scale(color.Packed, 187), background.Packed), bitmap.Pixels[i]);
        }
    }

    [Fact]
    public void ScrollingByOnePixelKeepsHalfPixelImageSizeAndSamples()
    {
        using var source = new RasterBitmap(2, 2);
        source.Pixels.AsSpan().Fill(RasterColors.White.Packed);
        using var image = RasterImage.FromBitmap(source);
        using var target = new RasterBitmap(6, 6);
        using var canvas = new RasterCanvas(target);
        var filter = new RasterSamplingOptions(RasterFilterMode.Linear);
        var rect = new RasterRect(0, 0, 3.5f, 3.5f);
        canvas.DrawImage(image, rect, filter);
        Assert.Equal(RasterColors.White, target.GetPixel(3, 3));

        canvas.Clear(RasterColors.Transparent);
        canvas.Translate(1, 1);
        canvas.ClipRect(new(0, 3, 5, 5));
        canvas.DrawImage(image, rect, filter);
        Assert.Equal(RasterColors.Transparent, target.GetPixel(3, 3));
        Assert.Equal(RasterColors.White, target.GetPixel(4, 4));
        Assert.Equal(RasterColors.Transparent, target.GetPixel(5, 5));
    }

    [Fact]
    public void ScaledImageTracksSamplingAndClipAcrossDraws()
    {
        using var bitmap = new RasterBitmap(12, 6);
        using var canvas = new RasterCanvas(bitmap);
        using var image = RasterImage.FromPixelCopy(new RasterImageInfo(2, 1),
            new byte[] { 128, 0, 0, 128, 0, 0, 255, 255 });
        canvas.Clear(RasterColors.White);
        canvas.Save();
        canvas.ClipRect(new(1, 0, 5, 1));
        canvas.DrawImage(image, new RasterRect(0, 0, 6, 1), new(RasterFilterMode.Nearest));
        canvas.Restore();
        Assert.Equal(RasterColors.White, bitmap.GetPixel(0, 0));
        Assert.Equal(new RasterColor(255, 127, 127), bitmap.GetPixel(2, 0));
        Assert.Equal(new RasterColor(0, 0, 255), bitmap.GetPixel(3, 0));
        Assert.Equal(RasterColors.White, bitmap.GetPixel(5, 0));

        canvas.DrawImage(image, new RasterRect(0, 1, 6, 2), new(RasterFilterMode.Linear));
        Assert.InRange(bitmap.GetPixel(2, 1).Blue, (byte)160, (byte)180);
        canvas.Translate(3, 2);
        canvas.DrawImage(image, new RasterRect(0, 1, 6, 2), new(RasterFilterMode.Linear));
        Assert.Equal(bitmap.GetPixel(2, 1), bitmap.GetPixel(5, 3));
        canvas.DrawImage(image, new RasterRect(0, 2, 2, 3), new(RasterFilterMode.Linear));
        Assert.Equal(new RasterColor(0, 0, 255), bitmap.GetPixel(4, 4));
    }

    [Fact]
    public void WidePathMaskRetainsPartialEdgesAndHole()
    {
        using var bitmap = new RasterBitmap(100, 8);
        using var canvas = new RasterCanvas(bitmap);
        using var path = RasterPath.ParseSvgPathData("M0.25 0H99.75V8H0.25Z M20 2V6H80V2Z")!;
        canvas.ClipPath(path, RasterClipOperation.Intersect, true);
        canvas.Clear(RasterColors.White);
        Assert.Equal(191, bitmap.GetPixel(0, 3).Alpha);
        Assert.Equal(191, bitmap.GetPixel(99, 3).Alpha);
        Assert.Equal(255, bitmap.GetPixel(19, 3).Alpha);
        Assert.Equal(0, bitmap.GetPixel(20, 3).Alpha);
        Assert.Equal(255, bitmap.GetPixel(80, 3).Alpha);
        Assert.Equal(255, bitmap.GetPixel(45, 1).Alpha);
    }

    [Fact]
    public void InlineSvgStyleOverridesAttributesAndPreservesOpenCenters()
    {
        const string svg = """
            <svg viewBox="0 0 24 24">
              <circle cx="12" cy="12" r="8" fill="red" style="fill:none;stroke:#00f;stroke-width:2px"/>
              <path style="fill-rule:evenodd;fill:#fff" d="M8 8H16V16H8Z M10 10H14V14H10Z"/>
            </svg>
            """;
        using var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svg));
        using var picture = new RasterSvg();
        picture.Load(input);
        using var bitmap = new RasterBitmap(24, 24);
        using var canvas = new RasterCanvas(bitmap);
        canvas.DrawPicture(picture.Picture!);
        Assert.Equal(0, bitmap.GetPixel(12, 12).Alpha);
        Assert.Equal(RasterColors.White, bitmap.GetPixel(9, 9));
        Assert.Equal(255, bitmap.GetPixel(19, 12).Blue);
    }

    [Theory]
    [InlineData(2.5f, 0, 0)]
    [InlineData(5, -2.625f, 0)]
    [InlineData(4.2f, 0, 19.25f)]
    public void WideHeaderShadowMatchesFullBlur(float sigma, float spread, float shift)
    {
        var box = new RasterRect(21.125f, 20.75f, 401.875f, 85.25f);
        var shadow = new RasterRect(box.Left + shift - spread, box.Top + 5 - spread,
            box.Right + shift + spread, box.Bottom + 5 + spread);
        using var paint = new RasterPaint { Color = new(140, 60, 220, 130), MaskFilter = new(sigma) };
        using var actual = new RasterBitmap(454, 130);
        using var expected = new RasterBitmap(454, 130);
        foreach (var bitmap in new[] { actual, expected })
        {
            using var canvas = new RasterCanvas(bitmap);
            canvas.Clear(RasterColors.White);
            canvas.ClipRect(new(12, 0, 448, 120));
            if (bitmap == actual)
                Assert.True(canvas.TryDrawBoxShadow(box, shadow, 0, 0, 0, 0, spread, paint));
            else
            {
                canvas.ClipRect(box, RasterClipOperation.Difference, true);
                canvas.DrawRect(shadow, paint);
            }
        }
        Assert.Equal(expected.Pixels, actual.Pixels);
    }

    [Fact]
    public void HighDpiPreviewShadowCachesTheRoundedEdgesAndMatchesFullBlur()
    {
        using var actual = new RasterBitmap(960, 1500);
        using var expected = new RasterBitmap(960, 1500);
        var color = new RasterColor(38, 43, 64, 51);
        using (var canvas = new RasterCanvas(actual))
        {
            canvas.Scale(2);
            Assert.True(canvas.TryDrawBoxShadow(RasterRect.Create(60, 60, 360, 620),
                RasterRect.Create(60, 74, 360, 620), 28, 28, 28, 28, 0, color, 17));
        }

        // The cache constructs curves in device pixels. Use the same tessellation
        // for the full-size reference so only the stretched middle differs.
        using var reference = new RasterCanvas(expected);
        using var source = new RasterRoundRect(RasterRect.Create(120, 120, 720, 1240), 56);
        using var path = new RasterPath();
        path.AddRoundRect(source);
        reference.ClipPath(path, RasterClipOperation.Difference, true);
        using var paint = new RasterPaint { Color = color, MaskFilter = new(34) };
        reference.DrawRoundRect(RasterRect.Create(120, 148, 720, 1240), 56, 56, paint);
        Assert.True(expected.Pixels.AsSpan().SequenceEqual(actual.Pixels));
    }

    [Fact]
    public void ShadowCacheExcludesSourceAndReplaysOutsideOriginalClip()
    {
        using var bitmap = new RasterBitmap(80, 40);
        using var canvas = new RasterCanvas(bitmap);
        using var paint = new RasterPaint { MaskFilter = new(2), Color = new(255, 0, 0) };
        var box = new RasterRect(6, 6, 30, 30);
        bool Draw() => canvas.TryDrawBoxShadow(box, box, 4, 4, 4, 4, 0, paint);
        canvas.Save();
        canvas.ClipRect(new(0, 0, 18, 40));
        Assert.True(Draw());
        canvas.Restore();
        Assert.Equal(0, bitmap.GetPixel(30, 18).Alpha);
        canvas.Translate(40, 0);
        Assert.True(Draw());
        Assert.Equal(0, bitmap.GetPixel(60, 18).Alpha);
        Assert.True(bitmap.GetPixel(70, 18).Alpha > 0);
        Assert.Equal(bitmap.GetPixel(5, 18), bitmap.GetPixel(45, 18));
        paint.Color = new(0, 255, 0);
        canvas.Clear(default);
        Assert.True(Draw());
        Assert.Equal(255, bitmap.GetPixel(70, 18).Green);
    }

    [Fact]
    public void RoundedClipReusesOnlyLocalCoverage()
    {
        using var bitmap = new RasterBitmap(40, 20);
        using var canvas = new RasterCanvas(bitmap);
        canvas.Save();
        canvas.ClipRect(new(0, 0, 10, 20));
        canvas.ClipRoundRect(new(new(0, 0, 20, 20), 6), true);
        canvas.Clear(RasterColors.White);
        canvas.Restore();
        canvas.Translate(20, 0);
        canvas.ClipRoundRect(new(new(0, 0, 20, 20), 6), true);
        canvas.Clear(RasterColors.White);
        Assert.Equal(0, bitmap.GetPixel(15, 10).Alpha);
        Assert.Equal(0, bitmap.GetPixel(20, 0).Alpha);
        Assert.Equal(255, bitmap.GetPixel(35, 10).Alpha);
        Assert.Equal(bitmap.GetPixel(2, 1), bitmap.GetPixel(22, 1));
    }

    [Theory]
    [InlineData(2, 1, 39.4f, 11.1f)]
    [InlineData(79, 37, 41.7f, 16.8f)]
    [InlineData(19, 23, 63.6f, 49.9f)]
    public void LinearResizeMatchesScalarAtFractionalEdges(int w, int h, float width, float height)
    {
        using var bitmap = new RasterBitmap(w, h);
        var random = new Random(51);
        for (int i = 0; i < bitmap.Pixels.Length; i++)
            bitmap.Pixels[i] = RasterColor.Scale((uint)random.NextInt64(1L << 32) | 0xff000000, (byte)random.Next(256));
        using var image = RasterImage.FromBitmap(bitmap);
        var resized = image.GetScaled(width, height, RasterFilterMode.Linear, null).Bitmap;
        static uint Mix(uint a, uint b, uint t) => RasterColor.Scale(a, 255 - t) + RasterColor.Scale(b, t);
        for (int y = 0; y < resized.Height; y++)
        for (int x = 0; x < resized.Width; x++)
        {
            float u = Math.Max(0, (x + .5f) * w / width - .5f);
            float v = Math.Max(0, (y + .5f) * h / height - .5f);
            int l = (int)u, r = Math.Min(l + 1, w - 1);
            uint t = (uint)((u - l) * 255);
            uint Row(int j) => Mix(bitmap.Pixels[j * w + l], bitmap.Pixels[j * w + r], t);
            Assert.Equal(Mix(Row((int)v), Row(Math.Min((int)v + 1, h - 1)), (uint)((v - (int)v) * 255)),
                resized.Pixels[y * resized.Width + x]);
        }
    }

    [Fact]
    public void ImageInsideNestedRoundedClipsMatchesSolidFill()
    {
        using var source = new RasterBitmap(80, 63);
        var color = new RasterColor(83, 155, 213, 169);
        source.Pixels.AsSpan().Fill(color.Packed);
        using var image = RasterImage.FromBitmap(source);
        using var actual = new RasterBitmap(80, 63);
        using var expected = new RasterBitmap(80, 63);
        foreach (var bitmap in new[] { actual, expected })
        {
            using var canvas = new RasterCanvas(bitmap);
            canvas.Clear(RasterColors.White);
            canvas.ClipRoundRect(new(new(1.2f, 0, 68.3f, 62), 15), true);
            canvas.ClipRoundRect(new(new(2.4f, 3.7f, 70, 59), 11), true);
            if (bitmap == actual) canvas.DrawImage(image, 0, 0, new(RasterFilterMode.Nearest));
            else canvas.DrawRect(new(0, 0, 80, 63), new() { Color = color });
        }
        Assert.Equal(expected.Pixels, actual.Pixels);
    }

    [Fact]
    public void FractionalImageScaleAndTintArePartOfCacheKey()
    {
        using var image = RasterImage.FromPixelCopy(new(2, 1), new byte[] { 0, 0, 0, 0, 255, 255, 255, 255 });
        using var bitmap = new RasterBitmap(10, 3);
        using var canvas = new RasterCanvas(bitmap);
        var filter = new RasterSamplingOptions(RasterFilterMode.Linear);
        using var paint = new RasterPaint { ColorFilter = new(new(255, 0, 0), RasterBlendMode.SrcIn) };
        canvas.DrawImage(image, new(0, 0, 6.4f, 1), filter, paint);
        paint.ColorFilter = new(new(0, 0, 255), RasterBlendMode.SrcIn);
        canvas.DrawImage(image, new(0, 1, 6.4f, 2), filter, paint);
        canvas.DrawImage(image, new(0, 2, 5.6f, 3), filter, paint);
        Assert.Equal(255, bitmap.GetPixel(3, 0).Red);
        Assert.Equal(255, bitmap.GetPixel(3, 1).Blue);
        Assert.True(bitmap.GetPixel(3, 1).Alpha < bitmap.GetPixel(3, 2).Alpha);
    }

    [Fact]
    public void OpaqueLayerRunsAndMixedTailMatchScalarCompositing()
    {
        using var bitmap = new RasterBitmap(71, 1);
        using var canvas = new RasterCanvas(bitmap);
        var src = new RasterColor(125, 128, 254);
        var dst = new RasterColor(37, 138, 234, 193);
        for (int alpha = 0; alpha <= 255; alpha++)
        {
            canvas.Clear(dst);
            canvas.SaveLayer(new RasterPaint { Color = new(0, 0, 0, (byte)alpha) });
            canvas.Clear(src);
            canvas.Restore();
            uint expected = RasterColor.Over(RasterColor.Scale(src.Packed, (uint)alpha), dst.Packed);
            Assert.All(bitmap.Pixels, value => Assert.Equal(expected, value));
        }
    }

    [Theory]
    [InlineData(60)]
    [InlineData(100)]
    public void CameraJpegPreservesColorAndPartialBlocks(int quality)
    {
        using var bitmap = new RasterBitmap(19, 11);
        using var canvas = new RasterCanvas(bitmap);
        canvas.Clear(new(200, 70, 90));
        canvas.DrawRect(new(8, 0, 16, 11), new() { Color = new(20, 130, 250) });
        var bytes = new JpegEncoder().Encode(bitmap, quality);
        using var decoded = RasterBitmap.Decode(bytes);
        Assert.NotNull(decoded);
        Assert.Equal((19, 11), (decoded.Width, decoded.Height));
        Assert.InRange((int)decoded.GetPixel(18, 10).Red, 196, 204);
        Assert.InRange((int)decoded.GetPixel(12, 5).Blue, 246, 254);
    }

    [Fact]
    public void SparseGlyphPaintMatchesMaskedPaintAtLayerOffset()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Inter.ttf"));
        using var face = RasterTypeface.FromStream(input);
        using var font = new RasterFont(face!, 16);
        uint[] Render(bool useMask)
        {
            using var bitmap = new RasterBitmap(170, 48);
            using var canvas = new RasterCanvas(bitmap);
            canvas.SaveLayer(new(6, 2, 164, 46), new());
            canvas.Clear(new(40, 10, 138, 150));
            if (useMask)
            {
                using var path = RasterPath.ParseSvgPathData("M6.25 2H164V46H6.25Z")!;
                canvas.ClipPath(path, RasterClipOperation.Intersect, true);
            }
            canvas.DrawText("Fresh Ink", 6, 30, RasterTextAlign.Left, font, new() { Color = new(210, 50, 10, 147) });
            canvas.Restore();
            return bitmap.Pixels;
        }
        Assert.Equal(Render(false), Render(true));
    }
}
