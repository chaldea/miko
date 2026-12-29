using Shouldly;

namespace Miko.Native.Tests.Desktop;

public class DesktopNativeAssetsTests
{
    [Fact]
    public void Default_desktop_app_has_no_Skia_or_HarfBuzz_dependency()
    {
        var files = Directory.EnumerateFiles(AppContext.BaseDirectory, "*", SearchOption.AllDirectories);
        files.Select(Path.GetFileName).ShouldNotContain(name =>
            name!.Contains("SkiaSharp") || name.Contains("HarfBuzzSharp"));
    }
}
