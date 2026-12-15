#if OPENHARMONY_SURFACE_ACCESSIBILITY
using Miko.Common;
using Miko.Core;
using Miko.Core.DomElements;
using Miko.Graphics;
using Miko.Hosting;
using OpenHarmony.Accessibility;
using Shouldly;

namespace Miko.HarmonyOS.Tests;

public class AccessibilityTests
{
    [Theory]
    [InlineData("button", "Button")]
    [InlineData("checkbox", "Checkbox")]
    [InlineData("switch", "Toggle")]
    [InlineData("heading", "Text")]
    [InlineData("textbox", "TextInput")]
    [InlineData("link", "Hyperlink")]
    [InlineData("group", "Column")]
    public void MapsRolesAndPhysicalBounds(string role, string component)
    {
        var node = new AccessibilityNode(2, 1, role, "Save", new(2, 3, 4, 5), [])
            { Description = "Details", Disabled = true, Clickable = true };
        var result = HarmonyAccessibility.Map(node, 2);
        result.ComponentType.ShouldBe(component);
        result.Bounds.ShouldBe(new AccessibilityBounds(4, 6, 12, 16));
        result.Description.ShouldBe("Details");
        result.Enabled.ShouldBeFalse();
        result.Clickable.ShouldBeFalse();
    }

    [Fact]
    public void MapsChildrenAndOmitsPasswordValues()
    {
        var result = HarmonyAccessibility.Map(new(1, 0, "document", "", default,
        [
            new(2, 1, "textbox", "Password", default, []) { Password = true, Value = "secret" },
            new(3, 1, "checkbox", "Remember", default, []) { Mixed = true, Focused = true },
        ]), 1);
        result.Children[0].Password.ShouldBeTrue();
        result.Children[0].Value.ShouldBeNull();
        result.Children[1].Checkable.ShouldBeTrue();
        result.Children[1].Focused.ShouldBeTrue();
    }

    [Fact]
    public void ProviderExposesLiveControllerStateAndRejectsStaleClicks()
    {
        var input = new InputElement { Type = InputType.Checkbox, AriaLabel = "Remember" };
        using var app = MikoAppBuilder.CreateDefault().UseRootComponent(() => new DivElement { Children = { input } }).Build();
        using var surface = GraphicsDevice.Software.CreateSurface(300, 200)!;
        app.Controller.Initialize(surface.Context, 300, 200);
        using var provider = new HarmonyAccessibility(app.Controller);
        var node = provider.CreateRootNode()!.Children.Single();
        node.Checked.ShouldBeFalse();
        provider.OnClick(node.Id);
        input.Checked.ShouldBeTrue();
        provider.Density = 2;
        var updated = provider.CreateRootNode()!.Children.Single();
        updated.Id.ShouldBe(node.Id);
        updated.Checked.ShouldBeTrue();
        input.AriaHidden = true;
        provider.OnClick(node.Id);
        input.Checked.ShouldBeTrue();
        provider.CreateRootNode()!.Children.ShouldBeEmpty();
    }
}
#endif
