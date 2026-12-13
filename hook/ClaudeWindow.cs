using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TapHomeClaude;

// The chat window, built in code (no XAML), styled by the app's own Fluent theme.
// The conversation is a list of message controls, each styled by what it is: the intro,
// the user's messages, Claude's text, debug lines (tool calls, refusals) and run summaries.
internal sealed class ClaudeWindow : Window
{
    enum Kind { Intro, User, Claude, Debug, Info }

    static readonly IBrush UserBack = new SolidColorBrush(Color.Parse("#E8F1FB"));
    static readonly IBrush UserEdge = new SolidColorBrush(Color.Parse("#2F7BD8"));
    static readonly IBrush IntroBack = new SolidColorBrush(Color.Parse("#F3F3F3"));
    static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#767676"));
    static readonly FontFamily Mono = new("Cascadia Mono, Consolas, monospace");

    const string IntroText =
        "Napíš úlohu, napr. „prečo sa včera večer nezaplo svetlo v garáži?“\n"
        + "Ctrl+Enter odošle. Zápisy na Core sú vypnuté, kým nezapneš prepínač dole.";

    readonly StackPanel _messages;
    readonly ScrollViewer _scroll;
    readonly TextBox _input;
    readonly Button _send, _stop, _new;
    readonly CheckBox _writes, _debug;
    readonly TextBlock _status;
    readonly List<Control> _debugItems = new();   // shown only with Debug on
    int _steps;
    string _working = "";
    // Busy indicator: an indeterminate bar plus elapsed time and step count in the status line.
    readonly ProgressBar _busy;
    readonly DispatcherTimer _tick;
    DateTime _started;
    readonly ClaudeRunner _runner = new();
    readonly string? _appTitle;
    readonly string _coreWsDir;

    public ClaudeWindow(string? appTitle)
    {
        _appTitle = appTitle;
        _coreWsDir = Environment.GetEnvironmentVariable("TAPHOME_CORE_WS") is { Length: > 0 } d
            ? d
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "GIT", "TapHome-Core-WS");

        Title = "TapHome Claude";
        Width = 660;
        Height = 720;

        _messages = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 14, 0) };
        _scroll = new ScrollViewer
        {
            Content = _messages,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };

        _input = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 70,
            MaxHeight = 160,
        };
        // Tunnel: the TextBox handles Enter itself (it inserts a new line) before a bubbling
        // KeyDown handler would ever see it.
        _input.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                e.Handled = true;
                Send();
            }
        }, RoutingStrategies.Tunnel);

        _send = new Button { Content = "Odoslať" };
        _send.Click += (_, _) => Send();
        _stop = new Button { Content = "Zastaviť", IsEnabled = false };
        _stop.Click += (_, _) => _runner.Stop();
        _new = new Button { Content = "Nová konverzácia" };
        _new.Click += (_, _) =>
        {
            _runner.Reset();
            _messages.Children.Clear();
            _debugItems.Clear();
            Add(Kind.Intro, IntroText);
            SetStatus("nová konverzácia");
        };
        _writes = new CheckBox { Content = "Povoliť zápisy na Core" };
        _debug = new CheckBox { Content = "Debug" };
        ToolTip.SetTip(_debug, "Zobraziť príkazy, ktoré Claude spúšťa, aj tie zamietnuté");
        _debug.IsCheckedChanged += (_, _) =>
        {
            foreach (var c in _debugItems) c.IsVisible = _debug.IsChecked == true;
            ScrollToEnd();
        };
        _status = new TextBlock { Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
        _busy = new ProgressBar { IsIndeterminate = true, IsVisible = false, MinHeight = 4, Height = 4 };
        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => ShowProgress();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { _send, _stop, _new, _writes, _debug },
        };

        var bottom = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 0, 0), Children = { _busy, _input, buttons, _status } };
        DockPanel.SetDock(bottom, Dock.Bottom);

        Content = new DockPanel
        {
            Margin = new Thickness(10),
            Children = { bottom, _scroll },
        };

        _runner.Output += text => Dispatcher.UIThread.Post(() => Add(Kind.Claude, text));
        _runner.Info += text => Dispatcher.UIThread.Post(() => Add(Kind.Info, text));
        _runner.Denied += text => Dispatcher.UIThread.Post(() => Add(Kind.Debug, text));
        _runner.Tool += text => Dispatcher.UIThread.Post(() =>
        {
            Add(Kind.Debug, text);
            _steps++;
            ShowProgress();
        });
        _runner.Finished += () => Dispatcher.UIThread.Post(() =>
        {
            SetBusy(false);
            _send.IsEnabled = true;
            _stop.IsEnabled = false;
            SetStatus(_runner.SessionId is null ? "" : "pokračuje v tej istej konverzácii");
            _input.Focus();
        });

        Closing += (_, _) => _runner.Stop();
        Opened += (_, _) => _input.Focus();
        Add(Kind.Intro, IntroText);
        SetStatus($"TapHome-Core-WS: {_coreWsDir}");
    }

    void Send()
    {
        var text = _input.Text?.Trim();
        if (string.IsNullOrEmpty(text) || _runner.Running) return;

        Add(Kind.User, text);
        _input.Text = "";
        _send.IsEnabled = false;
        _stop.IsEnabled = true;
        _steps = 0;
        _working = _writes.IsChecked == true ? "pracujem (zápisy povolené)…" : "pracujem (len čítanie)…";
        SetBusy(true);
        try
        {
            _runner.Start(text, _writes.IsChecked == true, _appTitle, _coreWsDir);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            Add(Kind.Info, "✗ " + ex.Message);
            Log.Write("start failed: " + ex);
            _send.IsEnabled = true;
            _stop.IsEnabled = false;
            SetStatus("");
        }
    }

    void Add(Kind kind, string text)
    {
        text = text.Trim();
        if (text.Length == 0) return;

        // SelectableTextBlock: the text can still be marked and copied.
        var tb = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        Control item = tb;
        switch (kind)
        {
            case Kind.Intro:
                tb.FontStyle = FontStyle.Italic;
                tb.Foreground = Muted;
                item = new Border { Background = IntroBack, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Child = tb };
                break;
            case Kind.User:
                tb.FontWeight = FontWeight.SemiBold;
                item = new Border
                {
                    Background = UserBack,
                    BorderBrush = UserEdge,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 8),
                    Margin = new Thickness(0, 10, 0, 0),
                    Child = tb,
                };
                break;
            case Kind.Claude:
                tb.Margin = new Thickness(4, 0, 0, 0);
                break;
            case Kind.Debug:
                tb.FontFamily = Mono;
                tb.FontSize = 11;
                tb.Foreground = Muted;
                tb.Margin = new Thickness(4, 0, 0, 0);
                item.IsVisible = _debug.IsChecked == true;
                _debugItems.Add(item);
                break;
            case Kind.Info:
                tb.FontSize = 11;
                tb.Foreground = Muted;
                tb.Margin = new Thickness(4, 0, 0, 0);
                break;
        }
        _messages.Children.Add(item);
        ScrollToEnd();
    }

    // After layout, so the new message's height is known.
    void ScrollToEnd() => Dispatcher.UIThread.Post(() => _scroll.ScrollToEnd(), DispatcherPriority.Background);

    void SetStatus(string s) => _status.Text = s;

    void SetBusy(bool busy)
    {
        _busy.IsVisible = busy;
        if (busy)
        {
            _started = DateTime.Now;
            _tick.Start();
            ShowProgress();
        }
        else
            _tick.Stop();
    }

    void ShowProgress()
    {
        if (!_busy.IsVisible) return;
        var secs = (int)(DateTime.Now - _started).TotalSeconds;
        SetStatus($"{_working} {secs} s" + (_steps > 0 ? $" · krok {_steps}" : ""));
    }
}
