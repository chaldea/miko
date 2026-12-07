using Miko.Common;
using Miko.Core.DomElements;
using Miko.Layout;
using Miko.Rendering;
using Miko.Styling;
using Shouldly;
using SkiaSharp;

namespace Miko.Tests.Rendering;

public class BackdropFilterTests
{
    [Fact]
    public void Should_FilterOnlyBackdropInsideRoundedBox()
    {
        using var bitmap = new SKBitmap(80, 60);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Red);
        var root = new DivElement { Style = new Style {
            Width = Length.Px(40), Height = Length.Px(40), BorderTopLeftRadius = Length.Px(16),
            BackdropFilter = new List<BackdropEffect> { new BackdropEffect.Invert(1) }
        } };
        root.AddChild(new DivElement { Style = new Style {
            Width = Length.Px(8), Height = Length.Px(8), BackgroundColor = Color.White,
            MarginLeft = Length.Px(20), MarginTop = Length.Px(20)
        } });
        var renderer = new RenderEngine();
        renderer.SetCanvas(canvas);
        renderer.Render(new LayoutEngine().Layout(root, [], 80, 60));

        bitmap.GetPixel(12, 12).ShouldBe(SKColors.Cyan);
        bitmap.GetPixel(22, 22).ShouldBe(SKColors.White);
        bitmap.GetPixel(0, 0).ShouldBe(SKColors.Red);
        bitmap.GetPixel(45, 20).ShouldBe(SKColors.Red);
    }

    [Fact]
    public void Should_BlurAcrossAPaintedEdgeAndRespectFilterOrder()
    {
        using var bitmap = new SKBitmap(100, 60);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        using var paint = new SKPaint { Color = SKColors.White };
        canvas.DrawRect(50, 0, 50, 60, paint);
        var pane = new DivElement { Style = new Style {
            Width = Length.Px(100), Height = Length.Px(60),
            BackdropFilter = new List<BackdropEffect> {
                new BackdropEffect.Blur(5), new BackdropEffect.Brightness(.5f), new BackdropEffect.Invert(1)
            }
        } };
        var renderer = new RenderEngine();
        renderer.SetCanvas(canvas);
        renderer.Render(new LayoutEngine().Layout(pane, [], 100, 60));

        bitmap.GetPixel(10, 30).Red.ShouldBe((byte)255);
        ((int)bitmap.GetPixel(90, 30).Red).ShouldBeInRange(127, 128);
        ((int)bitmap.GetPixel(49, 30).Red).ShouldBeInRange(155, 220);
    }
}
