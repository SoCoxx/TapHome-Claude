using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;

namespace TapHomeClaude;

internal static class Injector
{
    static Window? _hooked;
    static ClaudeWindow? _window;

    // Runs on a background thread: waits until Avalonia is up and the app has a main window,
    // then hands over to the UI thread. Re-checks, because the app may swap its main window
    // (login -> main) after we first hook it.
    public static void WaitForMainWindow()
    {
        Log.Write("hook loaded, waiting for the main window");
        try
        {
            while (true)
            {
                Thread.Sleep(1000);
                if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime l
                    && l.MainWindow is { } w && !ReferenceEquals(w, _hooked))
                {
                    _hooked = w;
                    Dispatcher.UIThread.Post(() => Install(w));
                }
            }
        }
        catch (Exception ex) { Log.Write("wait loop failed: " + ex); }
    }

    static void Install(Window w)
    {
        try
        {
            // Ctrl+Shift+K anywhere in the app opens the assistant.
            w.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            {
                if (e.Key == Key.K && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
                {
                    Open(w);
                    e.Handled = true;
                }
            }, RoutingStrategies.Tunnel, handledEventsToo: true);

            AddFloatingButton(w, attempt: 0);
            Log.Write($"installed into '{w.GetType().FullName}' title='{w.Title}'");
        }
        catch (Exception ex) { Log.Write("install failed: " + ex); }
    }

    // A small "Claude" button in the bottom-right corner, floating above the app's own content.
    // TapHome's windows use their own template (Border > Grid > ContentPresenter) without an
    // overlay layer, so the button goes into that template's root panel, the first panel that
    // fills the window, as its topmost child. The overlay layer is used when a window has one.
    static void AddFloatingButton(Window w, int attempt)
    {
        var btn = new Button
        {
            Content = "✦ Claude",
            Padding = new Thickness(14, 6),
            Margin = new Thickness(0, 0, 16, 16),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            ZIndex = 10000,
        };
        ToolTip.SetTip(btn, "TapHome Claude (Ctrl+Shift+K)");
        btn.Click += (_, _) => Open(w);

        if (OverlayLayer.GetOverlayLayer(w) is { } layer)
        {
            btn.Margin = default;
            Canvas.SetRight(btn, 16);
            Canvas.SetBottom(btn, 16);
            layer.Children.Add(btn);
            Log.Write("button added to the overlay layer");
            return;
        }

        if (FindHostPanel(w) is { } host)
        {
            Grid.SetRowSpan(btn, 1000);     // ignored unless the host is a Grid; clamped to its rows
            Grid.SetColumnSpan(btn, 1000);
            host.Children.Add(btn);
            Log.Write($"button added to {host.GetType().Name} {host.Bounds.Width:F0}x{host.Bounds.Height:F0}");
            return;
        }

        if (attempt < 20)
            DispatcherTimer.RunOnce(() => AddFloatingButton(w, attempt + 1), TimeSpan.FromMilliseconds(500));
        else
        {
            Log.Write("no place for the button (Ctrl+Shift+K still works); visual tree:");
            DumpTree(w, 0);
        }
    }

    static Panel? FindHostPanel(Window w)
    {
        if (w.Bounds.Width < 1) return null; // not laid out yet
        foreach (var v in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w))
            if (v is Panel p && p.Bounds.Width >= w.Bounds.Width - 2 && p.Bounds.Height >= w.Bounds.Height - 2)
                return p;
        return null;
    }

    static void DumpTree(Avalonia.Visual v, int depth)
    {
        if (depth > 7) return;
        Log.Write(new string(' ', depth * 2) + v.GetType().FullName
            + (v is Control { Name: { Length: > 0 } n } ? $" #{n}" : "")
            + $" {v.Bounds.Width:F0}x{v.Bounds.Height:F0}");
        foreach (var c in Avalonia.VisualTree.VisualExtensions.GetVisualChildren(v))
            DumpTree(c, depth + 1);
    }

    static void Open(Window owner)
    {
        if (_window is { IsVisible: true })
        {
            _window.Activate();
            return;
        }
        _window = new ClaudeWindow(owner.Title);
        _window.Show(owner);
    }
}

internal static class Log
{
    static readonly string Path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TapHomeClaude", "hook.log");

    public static void Write(string msg)
    {
        try { File.AppendAllText(Path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}"); }
        catch { }
    }
}
