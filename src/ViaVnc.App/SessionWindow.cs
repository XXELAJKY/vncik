using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ViaVnc.Core;

namespace ViaVnc.App;

internal sealed class SessionWindow : Window
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly RfbClient _client;

    public SessionWindow(RfbClient client, Computer computer, bool viewOnly, Func<Window, Task<bool>>? addToList = null)
    {
        _client = client;
        Title = $"{computer.Name} ({computer.Address}) – Via.VNC{(viewOnly ? " – iba sledovanie" : "")}";
        Width = 1280;
        Height = 800;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Via.VNC/Assets/icon.png")));

        var view = new RemoteView(client, viewOnly);
        var scroll = new ScrollViewer
        {
            Content = view,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        var actual = new ToggleButton { Content = "Skutočná veľkosť", Focusable = false };
        actual.IsCheckedChanged += (_, _) =>
        {
            var on = actual.IsChecked == true;
            var bars = on ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            scroll.HorizontalScrollBarVisibility = bars;
            scroll.VerticalScrollBarVisibility = bars;
            view.ActualSize = on;
        };
        var cad = new Button { Content = "Ctrl+Alt+Del", IsEnabled = !viewOnly, Focusable = false };
        cad.Click += (_, _) => view.SendCtrlAltDel();
        var disconnect = new Button
        {
            Content = "Odpojiť", Focusable = false, Background = Brush.Parse("#A4262C"), BorderBrush = Brush.Parse("#A4262C"), Foreground = Brushes.White,
        };
        disconnect.Click += (_, _) => Close();

        var bar = new DockPanel { Margin = new(12, 8) };
        DockPanel.SetDock(disconnect, Dock.Right);
        bar.Children.Add(disconnect);
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        left.Children.AddRange([actual, cad]);
        if (addToList is not null)
        {
            var add = new Button { Content = "+ Pridať do zoznamu", Focusable = false };
            add.Click += async (_, _) =>
            {
                if (await addToList(this)) add.IsVisible = false;
                view.Focus();
            };
            left.Children.Add(add);
        }
        left.Children.Add(new TextBlock
        {
            Text = "Spojenie nie je šifrované", Foreground = Brush.Parse("#8A5A00"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0),
        });
        bar.Children.Add(left);

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(scroll);
        Content = root;

        Deactivated += (_, _) => view.ReleaseKeys();
        Opened += async (_, _) =>
        {
            view.Focus();
            try { await Task.Run(() => _client.RunAsync(_cancel.Token)); }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException
                                           or ObjectDisposedException or InvalidDataException)
            {
                if (_cancel.IsCancellationRequested) return;
                await Dialogs.Message(this, e is EndOfStreamException ? "Vzdialený počítač ukončil spojenie." : e.Message);
                Close();
            }
        };
        Closed += (_, _) =>
        {
            _cancel.Cancel();
            _client.Dispose();
        };
    }
}
