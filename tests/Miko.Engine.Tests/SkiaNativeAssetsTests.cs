using Xunit;

namespace Miko.Engine.Tests;

// The optional graphics package must supply both libraries, including the separate Linux assets.
public class SkiaNativeAssetsTests
{
    [Theory]
    [InlineData("linux-x64", "libSkiaSharp.so")]
    [InlineData("linux-x64", "libHarfBuzzSharp.so")]
    [InlineData("linux-arm64", "libSkiaSharp.so")]
    [InlineData("linux-arm64", "libHarfBuzzSharp.so")]
    [InlineData("osx", "libSkiaSharp.dylib")]
    [InlineData("osx", "libHarfBuzzSharp.dylib")]
    [InlineData("win-x64", "libSkiaSharp.dll")]
    [InlineData("win-x64", "libHarfBuzzSharp.dll")]
    public void Should_ship_the_renderer_native_libraries_with_a_desktop_app(string rid, string library)
    {
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "runtimes", rid, "native", library)));
    }
}
