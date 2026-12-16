using Microsoft.Extensions.DependencyInjection;
using Miko.Common;
using Miko.Components;
using Miko.Core;
using Miko.Core.DomElements;
using Miko.Hosting;
using Shouldly;
using SkiaSharp;

namespace Miko.Tests.Core;

public class AccessibilityTests
{
    [Fact]
    public void AttributesSurviveBuilderAndAreRemovedDuringReconciliation()
    {
        var builder = new RenderTreeBuilder();
        var element = builder.OpenElement<DivElement>();
        builder.AddAttribute(1, "role", "switch");
        builder.AddAttribute(2, "aria-checked", false);
        element.Role.ShouldBe("switch");
        element.TryGetAttributeValue("aria-checked", out var value).ShouldBeTrue();
        value.ShouldBe("false");
        element.AdoptStateFrom(new DivElement());
        element.Role.ShouldBeNull();
        element.GetAccessibilityAttribute("aria-checked").ShouldBeNull();
    }

    [Fact]
    public void LazyTreeFlattensWrappersAndInvalidatesOncePerRead()
    {
        using var services = new ServiceCollection().AddMikoEngine().BuildServiceProvider();
        var engine = services.GetRequiredService<MikoEngine>();
        var manager = services.GetRequiredService<IAccessibilityManager>();
        manager.ShouldBeSameAs(engine.Accessibility);
        var button = new ButtonElement { Children = { new SpanElement { TextContent = "Save" } } };
        var root = new DivElement { Children = { new DivElement { Role = "presentation", Children = { button } } } };
        using var surface = SKSurface.Create(new SKImageInfo(300, 300));
        int changes = 0;
        manager.Invalidated += () => changes++;
        engine.Initialize(root, [], surface.Canvas, 300, 300);
        changes.ShouldBe(0);
        var tree = manager.GetTree();
        tree.ShouldBeSameAs(manager.GetTree());
        var node = tree.Root!.Children.Single();
        node.Name.ShouldBe("Save");
        node.Children.ShouldBeEmpty();
        node.Bounds.Width.ShouldBeGreaterThan(0);
        button.AriaLabel = "Store";
        button.SetAccessibilityAttribute("aria-disabled", "true");
        changes.ShouldBe(1);
        var updated = manager.GetTree().Root!.Children.Single();
        updated.Id.ShouldBe(node.Id);
        updated.Name.ShouldBe("Store");
        updated.Disabled.ShouldBeTrue();
        button.AriaHidden = true;
        manager.GetTree().Root!.Children.ShouldBeEmpty();
        root.Children.Clear();
        manager.GetTree().Find(node.Id).ShouldBeNull();
    }

    [Fact]
    public void ReferencesAndFormSemanticsDoNotExposeSecrets()
    {
        var engine = new MikoEngineBuilder().Build();
        var input = new InputElement { Id = "user", Type = InputType.Password, Value = "secret" };
        var check = new InputElement { Type = InputType.Checkbox, AriaLabel = "fallback" };
        check.SetAccessibilityAttribute("aria-labelledby", "missing label");
        check.SetAccessibilityAttribute("aria-describedby", "hint");
        var root = new DivElement { Children = {
            new LabelElement { For = "user", TextContent = "Password" }, input,
            new SpanElement { Id = "label", AriaHidden = true, TextContent = "Remember" },
            new SpanElement { Id = "hint", Style = new() { Display = Display.None }, TextContent = "Optional" },
            check
        }};
        using var surface = SKSurface.Create(new SKImageInfo(300, 300));
        engine.Initialize(root, [], surface.Canvas, 300, 300);
        var nodes = engine.Accessibility.GetTree().Root!.Children;
        var password = nodes.Single(n => n.Role == "textbox");
        password.Name.ShouldBe("Password");
        password.Value.ShouldBeNull();
        var toggle = nodes.Single(n => n.Role == "checkbox");
        toggle.Name.ShouldBe("Remember");
        toggle.Description.ShouldBe("Optional");
        toggle.Checked.ShouldBe(false);
        check.Checked = true;
        engine.Accessibility.GetTree().Find(toggle.Id)!.Checked.ShouldBe(true);
    }

    [Fact]
    public void DelegatedClicksDoNotSwallowControlsAndStaleIdsCannotFire()
    {
        int clicks = 0;
        var check = new InputElement { Type = InputType.Checkbox, AriaLabel = "Toggle" };
        var shell = new DivElement { OnClick = _ => clicks++, Children = { check } };
        using var app = MikoAppBuilder.CreateDefault().UseRootComponent(() => shell).Build();
        using var surface = app.Engine.Graphics.CreateSurface(300, 300)!;
        app.Controller.Initialize(surface.Context, 300, 300);
        var tree = app.Controller.GetAccessibilityTree();
        var toggle = tree.Root!.Children.Single();
        toggle.Role.ShouldBe("checkbox");
        app.Controller.PerformAccessibilityAction(toggle.Id).ShouldBeTrue();
        clicks.ShouldBe(1);
        check.Checked.ShouldBeTrue();
        app.Controller.GetAccessibilityTree().Find(toggle.Id)!.Checked.ShouldBe(true);
        check.SetState(ElementState.Disabled);
        app.Controller.PerformAccessibilityAction(toggle.Id).ShouldBeFalse();
        shell.RemoveChild(check);
        app.Controller.PerformAccessibilityAction(toggle.Id).ShouldBeFalse();
        clicks.ShouldBe(1);
    }

    [Fact]
    public void UpdatesBoundsNamesAndStateWithoutLeakingAcrossEngines()
    {
        var engine = new MikoEngineBuilder().Build();
        var other = new MikoEngineBuilder().Build();
        var button = new ButtonElement { TextContent = "Old" };
        var root = new DivElement { Children = { button } };
        using var surface = SKSurface.Create(new SKImageInfo(300, 300));
        engine.Initialize(root, [], surface.Canvas, 300, 300);
        var initial = engine.Accessibility.GetTree().Root!.Children.Single();
        var untouched = other.Accessibility.GetTree();
        root.LayoutBox!.ScrollTop = 7;
        button.TextContent = "New";
        button.SetState(ElementState.Focus);
        var tree = engine.Accessibility.GetTree();
        var updated = tree.Find(initial.Id)!;
        updated.Name.ShouldBe("New");
        updated.Focused.ShouldBeTrue();
        updated.Bounds.Top.ShouldBe(initial.Bounds.Top - 7);
        tree.HitTest(updated.Bounds.Left + 1, updated.Bounds.Top + 1).ShouldBeSameAs(updated);
        other.Accessibility.GetTree().ShouldBeSameAs(untouched);
    }

    [Fact]
    public void ExplicitSemanticsHiddenBranchesAndDecorativeImages()
    {
        var engine = new MikoEngineBuilder().Build();
        var toggle = new DivElement { Role = "switch", AriaLabel = "Wifi" };
        toggle.SetAccessibilityAttribute("aria-checked", "mixed");
        var image = new ImageElement();
        image.SetAccessibilityAttribute("alt", "");
        var root = new DivElement { Children = {
            new DivElement { AriaHidden = true, Children = { new ButtonElement { AriaLabel = "Secret" } } },
            new ButtonElement { Style = new() { Visibility = Visibility.Hidden }, TextContent = "Hidden" },
            toggle, image
        }};
        using var surface = SKSurface.Create(new SKImageInfo(300, 300));
        engine.Initialize(root, [], surface.Canvas, 300, 300);
        var node = engine.Accessibility.GetTree().Root!.Children.Single();
        node.Mixed.ShouldBeTrue();
        node.Name.ShouldBe("Wifi");
        node.Role.ShouldBe("switch");
    }
}
