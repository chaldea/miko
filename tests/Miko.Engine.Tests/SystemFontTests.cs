using Miko.Graphics.Default;
using Xunit;

namespace Miko.Engine.Tests;

public class SystemFontTests
{
    [Fact]
    public void AppleFallbackCoversSimplifiedChineseAndSymbolsMissingFromPingFangHk()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS()) return;
        foreach (char c in "迈艳↻")
        {
            var face = RasterFontManager.Default.MatchCharacter(null, RasterFontStyleWeight.Normal,
                RasterFontStyleWidth.Normal, RasterFontStyleSlant.Upright, null, c);
            Assert.NotNull(face);
            Assert.NotEqual(0, face.Glyph(c));
        }
    }

    [Theory]
    [InlineData("AssetsV2/com_apple_MobileAsset_Font7/a.asset/AssetData/PingFang.ttc")]
    [InlineData("AssetsV2/com_apple_MobileAsset_Font10/a.asset/AssetData/PingFang.ttc")]
    [InlineData("Fonts/Hiragino Sans GB.ttc")]
    [InlineData("Fonts/STHeiti Light.ttc")]
    public void AppleFontDiscoveryFindsVersionedAssetsAndSystemAlternatives(string relativePath)
    {
        // Use a small, portable font to exercise discovery independently of the host's fonts.
        var library = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(library.FullName, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Inter.ttf"), file);
            if (relativePath.StartsWith("Fonts/", StringComparison.Ordinal))
                File.WriteAllBytes(Path.Combine(library.FullName, "Fonts", "PingFang.ttc"), []);

            using var face = RasterFontManager.LoadAppleCjk(library.FullName);
            Assert.NotNull(face);
            Assert.NotEqual(0, face.Glyph('A'));
        }
        finally
        {
            library.Delete(recursive: true);
        }
    }
}
