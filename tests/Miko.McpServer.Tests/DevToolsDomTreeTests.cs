using Miko.Core.DomElements;
using Miko.DevTools;
using Miko.DevTools.Panels;
using Miko.DevTools.Styles;
using Miko.Events;
using Miko.Hosting;
using Miko.Layout;

namespace Miko.McpServer.Tests;

public class DevToolsDomTreeTests
{
    [Fact]
    public void Toggle_Draws_Filled_Triangles_And_Toggles_Without_Selecting_The_Row()
    {
        var app = new MikoEngineBuilder().Build();
        var main = new DivElement();
        main.AddChild(new SpanElement { TextContent = "Hello" });
        var bridge = new DevToolsBridge(new DevToolsOptions());
        var engine = new MikoEngineBuilder().Build();
        using var surface = engine.Graphics.CreateSurface(320, 120);
        app.Initialize(main, [], surface.Context, 320, 120);
        bridge.Initialize(app);

        RenderAndCheck(collapsed: false);
        RenderAndCheck(collapsed: true);
        RenderAndCheck(collapsed: false);

        void RenderAndCheck(bool collapsed)
        {
            var root = new DivElement { Class = "devtools-root" };
            root.AddChild(DomTreeBuilder.Build(bridge));
            engine.Initialize(root, [DevToolsStyleSheet.Create()], surface.Context, 320, 120);
            surface.Flush();

            var slots = Toggles(engine.GetCurrentLayout()!).ToList();
            Assert.Equal(collapsed ? 1 : 3, slots.Count);
            Assert.All(slots.Skip(1), slot => Assert.Null(slot.Element.OnClick));
            var toggle = slots[0];
            Assert.IsType<CanvasElement>(toggle.Element);
            var box = toggle.BoxModel.Content;
            float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;

            // 实心三角形的中心始终亮。右向覆盖左下，向下覆盖右上。
            bool Lit(float dx, float dy) => surface.GetPixel((int)(x + dx), (int)(y + dy)).R > 160;
            Assert.True(Lit(0, 0));
            Assert.Equal(collapsed, Lit(-2.5f, 2));
            Assert.Equal(!collapsed, Lit(2, -2.5f));

            var target = engine.HitTest(x, y);
            Assert.Same(toggle.Element, target);
            var args = new MouseEventArgs { Target = target!, X = x, Y = y };
            new EventDispatcher().Dispatch(target!, EventTypes.Click, args);
            Assert.True(args.IsPropagationStopped);
            Assert.Null(bridge.SelectedElement);
        }
    }

    private static IEnumerable<LayoutBox> Toggles(LayoutBox box)
    {
        if (box.Element.HasClass("tree-toggle")) yield return box;
        foreach (var child in box.Children)
            foreach (var toggle in Toggles(child)) yield return toggle;
    }
}
