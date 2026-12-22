using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Layout;
using Avalonia.Media;
using ViaVnc.Core;

namespace ViaVnc.App;

internal static class Dialogs
{
    public static Task Message(Window owner, string text)
    {
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, MinWidth = 90 };
        var window = Create("Via.VNC", 420, Body(text), Buttons(ok));
        ok.Click += (_, _) => window.Close();
        return window.ShowDialog(owner);
    }

    public static Task<bool> Confirm(Window owner, string text, string action)
    {
        var yes = new Button { Content = action };
        var no = new Button { Content = "Zrušiť", IsCancel = true, IsDefault = true };
        var window = Create("Via.VNC", 420, Body(text), Buttons(no, yes));
        yes.Click += (_, _) => window.Close(true);
        no.Click += (_, _) => window.Close(false);
        return window.ShowDialog<bool>(owner);
    }

    public static Task<(string, bool)?> Password(Window owner, string computer)
    {
        var box = new TextBox { PasswordChar = '●', MaxLength = 64 };
        var remember = new CheckBox { Content = "Zapamätať do zatvorenia programu" };
        var ok = new Button { Content = "Pripojiť", IsDefault = true, Classes = { "primary" } };
        var cancel = new Button { Content = "Zrušiť", IsCancel = true };
        var form = new StackPanel { Spacing = 8, Children = { Body($"VNC heslo pre {computer}"), box, remember } };
        var window = Create("Prihlásenie", 380, form, Buttons(cancel, ok));
        window.Opened += (_, _) => box.Focus();
        cancel.Click += (_, _) => window.Close(null);
        ok.Click += (_, _) => window.Close(((string, bool)?)(box.Text ?? "", remember.IsChecked == true));
        return window.ShowDialog<(string, bool)?>(owner);
    }

    /// <summary>Zobrazí históriu. Vráti záznam, ktorý sa má pridať do zoznamu, alebo null.</summary>
    public static Task<HistoryEntry?> History(Window owner, List<HistoryEntry> history)
    {
        var lines = history.Select(h => $"{h.TimeUtc.ToLocalTime():dd.MM.yyyy HH:mm}  {h.Computer} " +
                                        $"({h.Address}{(h.Port == 5900 ? "" : $", port {h.Port}")})" +
                                        $"{(h.ViewOnly ? " · sledovanie" : "")}{(h.Reason.Length > 0 ? " · " + h.Reason : "")}");
        var list = new ListBox { ItemsSource = lines.ToList(), Height = 360 };
        var add = new Button { Content = "+ Pridať do zoznamu", IsEnabled = false };
        var close = new Button { Content = "Zavrieť", IsCancel = true };
        var window = Create("História pripojení", 640, list, Buttons(add, close));
        list.SelectionChanged += (_, _) => add.IsEnabled = list.SelectedIndex >= 0;
        add.Click += (_, _) => window.Close(list.SelectedIndex >= 0 ? history[list.SelectedIndex] : null);
        close.Click += (_, _) => window.Close(null);
        return window.ShowDialog<HistoryEntry?>(owner);
    }

    public static Task<Computer?> Edit(Window owner, Computer c)
    {
        TextBox Box(string value) => new() { Text = value, MaxLength = 250 };
        var name = Box(c.Name);
        var address = Box(c.Address);
        var port = Box(c.Port.ToString());
        var system = new ComboBox
        {
            ItemsSource = new[] { "Windows", "macOS", "Linux" }.Append(c.System).Distinct().ToList(),
            SelectedItem = c.System, HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var department = Box(c.Department);
        var room = Box(c.Room);
        var note = Box(c.Note);
        var error = new TextBlock { Foreground = Brush.Parse("#A4262C"), TextWrapping = TextWrapping.Wrap };

        var form = new StackPanel { Spacing = 4 };
        foreach (var (label, control) in new (string, Control)[]
                 {
                     ("Názov", name), ("Adresa (názov v sieti alebo IP)", address), ("Port", port), ("Systém", system),
                     ("Oddelenie", department), ("Miestnosť", room), ("Poznámka", note),
                 })
        {
            form.Children.Add(new TextBlock { Text = label, Classes = { "label" } });
            form.Children.Add(control);
        }
        form.Children.Add(error);

        var save = new Button { Content = "Uložiť", IsDefault = true, Classes = { "primary" } };
        var cancel = new Button { Content = "Zrušiť", IsCancel = true };
        var window = Create(c.Id == 0 ? "Nový počítač" : "Upraviť počítač", 440, form, Buttons(cancel, save));
        cancel.Click += (_, _) => window.Close(null);
        save.Click += (_, _) =>
        {
            var edited = c with
            {
                Name = name.Text?.Trim() ?? "", Address = address.Text?.Trim() ?? "",
                Port = int.TryParse(port.Text, out var p) ? p : 0, System = system.SelectedItem as string ?? "Windows",
                Department = department.Text?.Trim() ?? "", Room = room.Text?.Trim() ?? "", Note = note.Text?.Trim() ?? "",
            };
            if (edited.Validate() is { } problem) error.Text = problem;
            else window.Close(edited);
        };
        return window.ShowDialog<Computer?>(owner);
    }

    public static async Task OpenUrl(Window owner, string url)
    {
        if (TopLevel.GetTopLevel(owner)?.Launcher is { } launcher) await launcher.LaunchUriAsync(new Uri(url));
    }

    private static WindowIcon AppIcon()
    {
        using var stream = AssetLoader.Open(new Uri("avares://Via.VNC/Assets/icon.png"));
        return new WindowIcon(stream);
    }

    private static Bitmap Asset(string name)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://Via.VNC/Assets/{name}"));
        return new Bitmap(stream);
    }

    private static Border Card(Control content) => new()
    {
        Background = Brushes.White, BorderBrush = AppTheme.Brush("Line"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12), Child = content,
    };

    private static TextBlock Label(string text) => new() { Text = text, Classes = { "label" } };

    private static Button Link(Window owner, string text, string url)
    {
        var b = new Button
        {
            Content = text, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            MinHeight = 0, Foreground = AppTheme.Brush("Accent"), Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        b.Click += async (_, _) => await OpenUrl(owner, url);
        return b;
    }

    public static Task<AppSettings?> Settings(Window owner, AppSettings current, Func<Task<string>> checkNow)
    {
        var via = new RadioButton { Content = "Via", GroupName = "theme", IsChecked = current.Theme == AppTheme.Via };
        var m365 = new RadioButton { Content = "Microsoft 365", GroupName = "theme", IsChecked = current.Theme == AppTheme.M365 };
        var look = Card(new StackPanel { Spacing = 8, Children = { Label("VZHĽAD"), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20, Children = { via, m365 } } } });

        var viewerPath = current.ViewerPath;
        var viewerName = OperatingSystem.IsMacOS() ? "TigerVNC Viewer" : "TightVNC Viewer";
        var viewerState = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        void ShowViewer()
        {
            var found = viewerPath.Length > 0;
            viewerState.Text = found ? $"● Nájdený: {viewerPath}" : "○ Nenájdený";
            viewerState.Foreground = found ? Brush.Parse("#107C10") : AppTheme.Brush("Muted");
        }
        ShowViewer();
        var change = new Button { Content = "Zmeniť…", VerticalAlignment = VerticalAlignment.Top };
        var viewerRow = new DockPanel();
        DockPanel.SetDock(change, Dock.Right);
        viewerRow.Children.Add(change);
        viewerRow.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 12, 0), Children = { new TextBlock { Text = viewerName, FontWeight = FontWeight.SemiBold }, viewerState } });
        var viewer = Card(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Label("VLASTNÝ PREHLIADAČ (NEPOVINNÉ)"), viewerRow,
                new TextBlock { Text = $"Tlačidlo „Otvoriť cez {viewerName}“ sa zobrazí, len keď je prehliadač nájdený.", FontSize = 12, Foreground = AppTheme.Brush("Muted"), TextWrapping = TextWrapping.Wrap },
            },
        });

        var updates = new CheckBox { Content = "Kontrolovať nové verzie na GitHube pri spustení", IsChecked = current.Updates };
        var updateState = new TextBlock { Text = $"Nainštalovaná verzia {Updates.Current.ToString(3)}", FontSize = 12, Foreground = AppTheme.Brush("Muted"), VerticalAlignment = VerticalAlignment.Center };
        var check = new Button { Content = "Skontrolovať teraz", MinHeight = 30, FontSize = 13 };
        var updateRow = new DockPanel();
        DockPanel.SetDock(check, Dock.Right);
        updateRow.Children.Add(check);
        updateRow.Children.Add(updateState);
        var update = Card(new StackPanel { Spacing = 8, Children = { Label("AKTUALIZÁCIE"), updates, updateRow } });

        var splash = new CheckBox { Content = "Zobraziť raz denne a po aktualizácii", IsChecked = current.Splash };
        var start = Card(new StackPanel { Spacing = 8, Children = { Label("ÚVODNÁ OBRAZOVKA"), splash } });

        var save = new Button { Content = "Uložiť", IsDefault = true, Classes = { "primary" } };
        var cancel = new Button { Content = "Zrušiť", IsCancel = true };
        var window = Create("Nastavenia", 520, new StackPanel { Spacing = 12, Children = { look, viewer, update, start } }, Buttons(cancel, save));

        change.Click += async (_, _) =>
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"Vyberte {(OperatingSystem.IsMacOS() ? "vncviewer v TigerVNC.app" : "tvnviewer.exe")}",
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            {
                viewerPath = path;
                ShowViewer();
            }
        };
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            updateState.Text = "Zisťujem…";
            updateState.Text = await checkNow();
            check.IsEnabled = true;
        };
        cancel.Click += (_, _) => window.Close(null);
        save.Click += (_, _) => window.Close(new AppSettings(m365.IsChecked == true ? AppTheme.M365 : AppTheme.Via, viewerPath,
            updates.IsChecked == true, splash.IsChecked == true));
        return window.ShowDialog<AppSettings?>(owner);
    }

    public static Task About(Window owner)
    {
        const string coffee = "https://buymeacoffee.com/viaimagia.com";
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 14,
            Children =
            {
                new Image { Source = Asset("icon.png"), Width = 56, Height = 56 },
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = "Via.VNC", FontSize = 24, FontWeight = FontWeight.Bold },
                        new TextBlock { Text = $"Verzia {Updates.Current.ToString(3)} · vzdialená správa počítačov", Foreground = AppTheme.Brush("Muted") },
                    },
                },
            },
        };
        Grid Pairs(params (string, Control)[] rows)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 14, RowSpacing = 6 };
            for (var i = 0; i < rows.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var label = new TextBlock { Text = rows[i].Item1, Foreground = AppTheme.Brush("Muted") };
                Grid.SetRow(label, i);
                Grid.SetRow(rows[i].Item2, i);
                Grid.SetColumn(rows[i].Item2, 1);
                grid.Children.Add(label);
                grid.Children.Add(rows[i].Item2);
            }
            return grid;
        }
        var window = new Window();
        var authors = Card(Pairs(
            ("Autor", Link(window, "VIAIMAGIA.COM", "https://viaimagia.com")),
            ("Vývoj", new TextBlock { Text = "Claude AI (Anthropic)" }),
            ("Zdrojový kód", Link(window, "github.com/" + ViaVnc.Core.Updates.Repository, "https://github.com/" + ViaVnc.Core.Updates.Repository))));
        var tech = new StackPanel { Spacing = 6, Children = { Label("POUŽITÉ TECHNOLÓGIE") } };
        foreach (var (name, what) in new[]
                 {
                     ("C# a .NET 10", "jeden kód pre Windows (x64, ARM) a macOS"),
                     ("Avalonia 12", "používateľské rozhranie"),
                     ("SQLite", "lokálna databáza počítačov a histórie"),
                     ("Protokol VNC (RFB)", "vlastný prehliadač, kompatibilný s TightVNC"),
                     ("GitHub Actions", "zostavenie a aktualizácie"),
                 })
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*") };
            var value = new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(value, 1);
            row.Children.Add(new TextBlock { Text = name, FontWeight = FontWeight.SemiBold });
            row.Children.Add(value);
            tech.Children.Add(row);
        }
        var left = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                header, authors, Card(tech),
                new TextBlock { Text = "Bez telemetrie. Heslá sa neukladajú na disk.", FontSize = 12, Foreground = AppTheme.Brush("Muted") },
            },
        };

        var cup = new Button
        {
            Content = "Buy me a coffee", HorizontalAlignment = HorizontalAlignment.Stretch, FontWeight = FontWeight.Bold,
            Background = Brush.Parse("#FFDD00"), Foreground = Brush.Parse("#14202E"), BorderBrush = Brush.Parse("#14202E"),
        };
        cup.Click += async (_, _) => await OpenUrl(window, coffee);
        var support = new Border
        {
            Width = 200, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.White, BorderBrush = AppTheme.Brush("Line"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14),
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "Páči sa vám program?", FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                    new Image { Source = Asset("qr-buymeacoffee.png"), Width = 150, Height = 150 },
                    cup,
                    new TextBlock { Text = "alebo naskenujte QR kód", FontSize = 12, Foreground = AppTheme.Brush("Muted"), HorizontalAlignment = HorizontalAlignment.Center },
                },
            },
        };
        var body = new DockPanel();
        DockPanel.SetDock(support, Dock.Right);
        support.Margin = new Thickness(20, 0, 0, 0);
        body.Children.Add(support);
        body.Children.Add(left);

        var close = new Button { Content = "Zavrieť", IsDefault = true, IsCancel = true, Classes = { "primary" } };
        close.Click += (_, _) => window.Close();
        window.Title = "O programe Via.VNC";
        window.Width = 700;
        window.SizeToContent = SizeToContent.Height;
        window.CanResize = false;
        window.Icon = AppIcon();
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        window.Content = new StackPanel { Margin = new Thickness(24, 20), Spacing = 16, Children = { body, Buttons(close) } };
        return window.ShowDialog(owner);
    }

    private static TextBlock Body(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static StackPanel Buttons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.AddRange(buttons);
        return panel;
    }

    private static Window Create(string title, double width, Control content, Control buttons) => new()
    {
        Title = title, Width = width, SizeToContent = SizeToContent.Height, CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, Icon = AppIcon(),
        Content = new StackPanel { Margin = new(20), Spacing = 16, Children = { content, buttons } },
    };
}
