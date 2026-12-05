using Android.Runtime;
using Uno.UI.Hosting;

namespace TaskFlow.Uno.Droid;

/// <summary>Provides platform entry behavior for the Uno application target.</summary>
[global::Android.App.ApplicationAttribute(
    Label = "@string/ApplicationName",
    LargeHeap = true,
    HardwareAccelerated = true,
    Theme = "@style/AppTheme"
)]
public class Application : global::Uno.UI.Runtime.Android.NativeApplication
{
    /// <summary>Initializes application with required dependencies and default state.</summary>
    public Application(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    /// <summary>Builds the Uno host that runs the application on Android.</summary>
    protected override UnoPlatformHost CreateHost() =>
        UnoPlatformHostBuilder.Create()
            .App(() => new App())
            .UseAndroid()
            .Build();
}
