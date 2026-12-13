// Loaded by the .NET runtime before the app's Main when DOTNET_STARTUP_HOOKS points to this assembly.
// The runtime looks for exactly this: a class named StartupHook, in no namespace, with
// public static void Initialize(). Nothing here touches Avalonia, so the app starts normally.
internal class StartupHook
{
    public static void Initialize()
    {
        // DOTNET_STARTUP_HOOKS applies to every .NET process started from the same environment
        // (e.g. a child process). Only act inside the TapHome client.
        var name = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
        if (!name.StartsWith("TapHome.Client.Desktop", StringComparison.OrdinalIgnoreCase))
            return;

        var t = new Thread(TapHomeClaude.Injector.WaitForMainWindow)
        {
            IsBackground = true,
            Name = "TapHomeClaude",
        };
        t.Start();
    }
}
