using Android.App;
using Android.Content.PM;
using Android.OS;
using Miko.Android;
using Miko.Android.Native;

namespace IonicDemo.Android;

// Theme.Material.Light.NoActionBar hides Android's native title/action bar so the Ionic
// layout's own IonHeader is the only header on screen (it would otherwise stack a second
// bar above it). It's a built-in platform theme, so no Resources/values/styles.xml is needed.
[Activity(
    Label = "IonicDemo",
    MainLauncher = true,
    Theme = "@android:style/Theme.Material.Light.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.UiMode
        | ConfigChanges.FontScale | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class MainActivity : Activity
{
    private MikoSurfaceView? _view;

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, global::Android.Content.PM.Permission[] grantResults)
    {
        if (_view != null && MikoAndroidApp.HandlePermissionResult(_view, requestCode, grantResults)) return;
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, global::Android.Content.Intent? data)
    {
        if (_view != null && MikoAndroidApp.HandleActivityResult(_view, requestCode, resultCode, data)) return;
        base.OnActivityResult(requestCode, resultCode, data);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Draw edge-to-edge so Miko owns the full surface; the engine reserves a safe area
        // from the system-bar insets (see MikoSurfaceView.OnApplyWindowInsets) so content is
        // not occluded. Default on Android 15 (API 35); set explicitly for API 30+.
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            Window?.SetDecorFitsSystemWindows(false);
        }

        // Reuse the shared app configuration; Miko.Android drives rendering and touch input.
        // UseAndroidNative() also supplies the component-facing platform services, e.g. the
        // picker / reorder haptics (ISSUE-149); without it those stay silent.
        _view = MikoAndroidApp.CreateView(this, () => IonicDemo.App.CreateContext(builder => builder.UseAndroidNative()));
        SetContentView(_view);
    }

    // Give an open overlay (menu / modal / action sheet) first refusal on the hardware back
    // button (ISSUE-138). Without this the system default runs and the app exits with the
    // modal still open.
    public override void OnBackPressed()
    {
        if (_view is not null && _view.HandleBackPressed()) return;

        base.OnBackPressed();
    }
}
