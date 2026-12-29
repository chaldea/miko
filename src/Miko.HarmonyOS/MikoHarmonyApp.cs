using Miko.Hosting;
using Miko.Platform;
using OpenHarmony.Hosting;
using OpenHarmony.Views;

namespace Miko.HarmonyOS;

/// <summary>C# adapter from the reusable OpenHarmony SurfaceView host to Miko.</summary>
public static class MikoHarmonyApp
{
    public static nint Initialize(Func<MikoAppContext> contextFactory)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        return SurfaceApplication.Initialize(() =>
        {
            // Stage has no Unix home directory. Give .NET's LocalApplicationData
            // the same app-private directory as the native filesystem service
            // before the app constructs its stores.
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("XDG_DATA_HOME")))
            {
                var files = Native.HarmonyFilesystemService.Resolve(".", Miko.Native.Filesystem.Directory.Data);
                Environment.SetEnvironmentVariable("XDG_DATA_HOME", files);
            }
            return new MikoSurfaceView(contextFactory());
        });
    }

    private sealed class MikoSurfaceView(MikoAppContext app) : SurfaceView
    {
        private readonly HarmonyHost _host = new(app);
        private string? _renderedRoute;
        private readonly HarmonyAccessibility _accessibility = new(app.Controller);
        public override OpenHarmony.Accessibility.AccessibilityNodeProvider AccessibilityNodeProvider => _accessibility;

        public override void OnCreated() => _host.CreateGraphics(GraphicsContext.GetProcAddress);
        public override bool OnFrame(SurfaceFrame frame)
        {
            _accessibility.Density = frame.Density;
            if (!_host.Render(frame.Width, frame.Height, frame.Density, frame.Seconds)) return false;
            if (_renderedRoute != _host.CurrentRoute)
            {
                _renderedRoute = _host.CurrentRoute;
                SurfaceApplication.Log($"MIKO_HARMONY rendered route={_renderedRoute} pixels={frame.Width}x{frame.Height} density={frame.Density}");
            }
            return true;
        }
        public override void OnDestroyed()
        {
            _accessibility.Dispose();
            _host.Dispose();
        }
        public override void OnTouch(int action, int id, float x, float y) => _host.Touch(action, id, x, y);
        public override bool OnBack() => _host.Back();
        public override void OnActiveChanged(bool active) => _host.SetActive(active);
        public override void OnText(string text) => _host.Text(text);
        public override void OnKey(EditingKey key) => _host.Key(key switch
        {
            EditingKey.Backspace => MikoKey.Backspace, EditingKey.Delete => MikoKey.Delete,
            EditingKey.Left => MikoKey.Left, EditingKey.Right => MikoKey.Right,
            EditingKey.Home => MikoKey.Home, EditingKey.End => MikoKey.End,
            EditingKey.Enter => MikoKey.Enter, _ => MikoKey.Unknown
        });
        public override TextEditorState GetTextEditorState() => _host.GetTextEditorState();
        public override void OnNavigate(string path) => _host.Navigate(path);
    }
}
