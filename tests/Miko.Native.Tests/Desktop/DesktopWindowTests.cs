using Miko.Common;
using Miko.Events;
using Miko.Platform;
using Miko.Windowing;
using Miko.Windowing.Common;
using Shouldly;

namespace Miko.Native.Tests.Desktop;

public sealed class DesktopWindowTests
{
    [Fact]
    public void X11_icon_uses_native_longs_and_straight_argb_with_bounded_request_size()
    {
        var icon = X11Window.IconProperty(2, 1, [255, 0, 0, 128, 0, 0, 255, 255]);
        icon.ShouldBe(new nuint[] { 2, 1, 0x80ff0000, 0xff0000ff });
        var large = X11Window.IconProperty(1024, 512, new byte[1024 * 512 * 4]);
        large.Length.ShouldBeLessThan(65535 - 6);
        large[0].ShouldBe(large[1] * 2);
    }

    private sealed class TestWindow() : DesktopWindow(new WindowOptions { Title = "Test", Size = new(320, 240) })
    {
        public int DestroyCount;
        public bool Visible;
        protected override void CreateWindow() => Handle = 1;
        protected override void Show() => Visible = true;
        protected override void Destroy() => DestroyCount++;
        public override void DoEvents() { }
        public override void SetCursor(Cursor cursor, CursorImage? image = null) { }
        protected override void ResizeWindow(WindowPoint size) => UpdateSize(size);
        public void Scale(double scale) => UpdateSize(Size, scale);
        public void SendKey(MikoKey key, bool down) => Key(key, down);
        public void SendText(string text) => Text(text);
        public void BeginDrag() => Button(MouseButton.Left, true, 7, 9);
        public void Blur() => Focus(false);
    }

    [Fact]
    public void Load_precedes_show_and_worker_close_waits_for_owner_disposal()
    {
        var window = new TestWindow();
        window.Load += () =>
        {
            window.Handle.ShouldNotBe(0);
            window.Visible.ShouldBeFalse();
        };
        window.Initialize();
        window.Visible.ShouldBeTrue();
        var worker = new Thread(window.Close);
        worker.Start();
        worker.Join();
        window.IsClosing.ShouldBeTrue();
        window.DestroyCount.ShouldBe(0);
        window.Dispose();
        window.Dispose();
        window.DestroyCount.ShouldBe(1);
        Should.Throw<ObjectDisposedException>(window.Initialize);
    }

    [Fact]
    public void Resizing_and_backing_scale_changes_report_distinct_sizes()
    {
        using var window = new TestWindow();
        window.Initialize();
        List<WindowPoint> logical = [], pixels = [];
        window.Resize += logical.Add;
        window.FramebufferResize += pixels.Add;
        window.SetSize(new(400, 300));
        window.Scale(2);
        window.Scale(2);
        logical.ShouldBe(new[] { new WindowPoint(400, 300) });
        pixels.ShouldBe(new[] { new WindowPoint(400, 300), new WindowPoint(800, 600) });
        Should.Throw<ArgumentOutOfRangeException>(() => window.SetSize(new(-1, 100)));
    }

    [Fact]
    public void Focus_loss_releases_held_keys_and_buttons_without_duplicate_ups()
    {
        using var window = new TestWindow();
        List<SilkInputMessage> events = [];
        window.Input += events.Add;
        window.SendKey(MikoKey.ShiftLeft, true);
        window.SendKey(MikoKey.ShiftRight, true);
        window.SendKey(MikoKey.ShiftLeft, false);
        window.SendKey(MikoKey.Backspace, true);
        window.SendKey(MikoKey.Backspace, true);
        window.BeginDrag();
        window.Blur();
        window.SendKey(MikoKey.Backspace, false);
        events.Count.ShouldBe(8);
        events[3].Modifiers.ShouldBe(MikoKeyModifiers.Shift);
        events.Count(e => e.Kind == SilkInputMessageKind.KeyUp && e.Key == MikoKey.Backspace).ShouldBe(1);
        events[^1].Kind.ShouldBe(SilkInputMessageKind.PointerUp);
        events[^1].X.ShouldBe(7);
        events[^1].Y.ShouldBe(9);
        window.SendKey(MikoKey.A, true);
        events[^1].Modifiers.ShouldBe(MikoKeyModifiers.None);
    }

    [Fact]
    public void Text_commit_preserves_supplementary_characters_and_filters_control_keys()
    {
        using var window = new TestWindow();
        List<SilkInputMessage> events = [];
        window.Input += events.Add;
        window.SendText("\b");
        window.SendText("\r");
        window.SendText("输入🎉");
        events.Single().Text.ShouldBe("输入🎉");
    }

    [Theory]
    [InlineData(0x7b, 0, 0xffc9, 111, MikoKey.F12)]
    [InlineData(0x10, 0x36, 0xffe2, 60, MikoKey.ShiftRight)]
    [InlineData(0x11, 0x11d, 0xffe4, 62, MikoKey.ControlRight)]
    [InlineData(0x41, 0, 0x61, 0, MikoKey.A)]
    [InlineData(0x0d, 0x11c, 0xff8d, 76, MikoKey.Enter)]
    [InlineData(0x60, 0, 0xff9e, 82, MikoKey.Keypad0)]
    [InlineData(0x25, 0, 0xff51, 123, MikoKey.Left)]
    public void Native_keys_agree(int vk, int scan, int symbol, int code, MikoKey expected)
    {
        KeyMap.Windows(vk, scan).ShouldBe(expected);
        KeyMap.X11(symbol).ShouldBe(expected);
        KeyMap.Mac(code).ShouldBe(expected);
    }

    [Fact]
    public void Cursor_requires_complete_rgba_pixels_and_premultiplies_alpha()
    {
        Should.Throw<ArgumentException>(() => new CursorImage(2, 1, new byte[4], 0, 0));
        Should.Throw<ArgumentOutOfRangeException>(() => new CursorImage(1, 1, new byte[4], 1, 0));
        var image = new CursorImage(2, 1, [255, 0, 0, 128, 0, 0, 255, 255], 0, 0);
        var output = new uint[2];
        image.CopyPremultiplied(output);
        output.ShouldBe(new[] { 0x80800000u, 0xff0000ffu });
    }

    [Fact]
    public void Glx_must_not_expose_Egl_dispatch_stubs()
    {
        X11Window.IsGlEntryPoint("eglQueryString").ShouldBeFalse();
        X11Window.IsGlEntryPoint("eglGetCurrentDisplay").ShouldBeFalse();
        X11Window.IsGlEntryPoint("glGetStringi").ShouldBeTrue();
    }

    [Fact]
    public void Desktop_dependencies_exclude_external_window_and_input_packages()
    {
        var deps = File.ReadAllText(Path.ChangeExtension(typeof(DesktopWindowTests).Assembly.Location, ".deps.json"));
        deps.ShouldNotContain("Silk.NET", Case.Insensitive);
        deps.ShouldNotContain("Ultz.Native.GLFW", Case.Insensitive);
    }
}
