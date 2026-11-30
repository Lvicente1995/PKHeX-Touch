using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Avalonia.Android;
using PKHeX.Touch;

namespace PKHeX.Android;

[Activity(Label = "PKHeX Touch", MainLauncher = true, Exported = true,
    Theme = "@style/Theme.AppCompat.Light.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity { }

[Application]
public sealed class AndroidApp : AvaloniaAndroidApplication<App>
{
    public AndroidApp(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { }
}
