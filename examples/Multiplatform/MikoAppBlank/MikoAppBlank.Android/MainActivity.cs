using Android.App;
using Android.Content.PM;
using Android.Content;
using Android.OS;
using Miko.Android;
using Miko.Android.Native;

namespace MikoAppBlank.Android;

// Theme.Material.Light.NoActionBar hides Android's native title/action bar so the Ionic
// layout's own IonHeader is the only header on screen (it would otherwise stack a second
// bar above it). It's a built-in platform theme, so no Resources/values/styles.xml is needed.
[Activity(
    Label = "MikoAppBlank",
    MainLauncher = true,
    Icon = "@mipmap/appicon",
    RoundIcon = "@mipmap/appicon_round",
    Theme = "@android:style/Theme.Material.Light.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.UiMode
        | ConfigChanges.FontScale | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class MainActivity : Activity
{
    private MikoSurfaceView? _view;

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
        // UseAndroidNative() supplies the Android implementations of the Miko.Native capability
        // interfaces; the view attaches this Activity to them as it is constructed.
        _view = MikoAndroidApp.CreateView(
            this,
            () => MikoAppBlank.App.CreateContext(builder => builder.UseAndroidNative()));

        SetContentView(_view);
    }

    // Capabilities that start a system Intent (documents, camera, gallery, photo editing) get their result
    // here, not as a return value. Without this forwarding they would wait forever.
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (_view is not null && MikoAndroidApp.HandleActivityResult(_view, requestCode, resultCode, data))
            return;

        base.OnActivityResult(requestCode, resultCode, data);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, global::Android.Content.PM.Permission[] grantResults)
    {
        if (_view != null && MikoAndroidApp.HandlePermissionResult(_view, requestCode, grantResults)) return;
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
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
