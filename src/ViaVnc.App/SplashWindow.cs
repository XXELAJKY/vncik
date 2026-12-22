using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ViaVnc.Core;

namespace ViaVnc.App;

/// <summary>Úvodná obrazovka: raz denne a po aktualizácii, ak nie je vypnutá v nastaveniach.</summary>
internal sealed class SplashWindow : Window
{
    public static void ShowIfDue(Window owner, Database db)
    {
        if (db.GetSetting("splash") == "0") return;
        var stamp = $"{DateTime.Now:yyyy-MM-dd}|{Updates.Current.ToString(3)}";
        if (db.GetSetting("splash_last") == stamp) return;
        db.SetSetting("splash_last", stamp);
        var splash = new SplashWindow();
        splash.Show(owner);
        DispatcherTimer.RunOnce(splash.Close, TimeSpan.FromMilliseconds(1800));
    }

    private SplashWindow()
    {
        Width = 520;
        Height = 280;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse("#0B5563"), 0), new GradientStop(Color.Parse("#0A6C7B"), 0.5), new GradientStop(Color.Parse("#087F91"), 1) },
        };
        PointerPressed += (_, _) => Close();

        // Biela dlaždica so zeleným V, ako v návrhu.
        var v = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M8.5,9.5 L16,23 L23.5,9.5"), Stroke = Brush.Parse("#087F91"), StrokeThickness = 4.2,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        };
        var icon = new Border
        {
            Width = 84, Height = 84, CornerRadius = new CornerRadius(19), Background = Brushes.White,
            Child = new Viewbox { Child = new Canvas { Width = 32, Height = 32, Children = { v } } },
        };
        var light = Brush.Parse("#E3F3F6");
        var title = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Via.VNC", FontSize = 36, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                new TextBlock { Text = "Vzdialená správa počítačov", FontSize = 15, Foreground = light },
            },
        };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20, Margin = new Thickness(36, 0), VerticalAlignment = VerticalAlignment.Center, Children = { icon, title } };

        var status = new DockPanel { Margin = new Thickness(36, 0, 36, 14) };
        var version = new TextBlock { Text = $"Verzia {Updates.Current.ToString(3)}", FontSize = 12, Foreground = light };
        DockPanel.SetDock(version, Dock.Right);
        status.Children.Add(version);
        status.Children.Add(new TextBlock { Text = "Načítavam zoznam počítačov…", FontSize = 12, Foreground = light });

        var bar = new Panel { Height = 5, Background = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)) };
        var fill = new Rectangle { Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        bar.Children.Add(fill);
        var started = DateTime.Now;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) => fill.Width = Math.Min(1, (DateTime.Now - started).TotalMilliseconds / 1600) * Width;
        Opened += (_, _) => timer.Start();
        Closed += (_, _) => timer.Stop();

        var footer = new DockPanel { Background = new SolidColorBrush(Color.FromArgb(51, 0, 0, 0)) };
        var dev = new TextBlock { Text = "Vývoj: Claude AI (Anthropic)", FontSize = 11.5, Foreground = Brushes.White, Margin = new Thickness(0, 8, 36, 8) };
        DockPanel.SetDock(dev, Dock.Right);
        footer.Children.Add(dev);
        footer.Children.Add(new TextBlock { Text = "© VIAIMAGIA.COM", FontSize = 11.5, Foreground = Brushes.White, Margin = new Thickness(36, 8, 0, 8) });

        var root = new DockPanel();
        foreach (var (control, dock) in new (Control, Dock)[] { (footer, Dock.Bottom), (bar, Dock.Bottom), (status, Dock.Bottom) })
        {
            DockPanel.SetDock(control, dock);
            root.Children.Add(control);
        }
        root.Children.Add(top);
        Content = root;
    }
}
