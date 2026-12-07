using Miko.Common;
using Shouldly;
using static Miko.Razor.Compiler.Tests.CssTestHelpers;

namespace Miko.Razor.Compiler.Tests;

public class BackdropFilterTests
{
    [Fact]
    public void Should_CompileOrderedFunctionsAndGlassParameters()
    {
        var style = BuildStyle("backdrop-filter: blur(10px) invert(80%) sepia(.9) glass(3px, 120%, rgba(20,40,60,.5))");
        var effects = style.BackdropFilter.ShouldNotBeNull().Value;
        effects.Count.ShouldBe(4);
        effects[0].ShouldBe(new BackdropEffect.Blur(10));
        effects[1].ShouldBe(new BackdropEffect.Invert(.8f));
        effects[2].ShouldBe(new BackdropEffect.Sepia(.9f));
        var material = effects[3].ShouldBeOfType<BackdropEffect.Glass>().Material;
        material.BlurRadius.ShouldBe(3);
        material.Saturation.ShouldBe(1.2f);
        material.Tint.A.ShouldBe((byte)128);
        BuildStyle("backdrop-filter: none").BackdropFilter.ShouldNotBeNull().Value.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("glass(missing)")]
    [InlineData("glass(10px, red)")]
    [InlineData("invert(-1)")]
    [InlineData("blur(10%)")]
    [InlineData("blur(3px) unknown(4)")]
    public void Should_RejectInvalidFilterList(string value)
    {
        var (block, diagnostics) = Declarations("backdrop-filter: " + value);
        block.IsEmpty.ShouldBeTrue();
        diagnostics.ShouldHaveSingleItem();
    }
}
