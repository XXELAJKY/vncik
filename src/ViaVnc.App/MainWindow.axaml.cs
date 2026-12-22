using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ViaVnc.Core;

namespace ViaVnc.App;

public partial class MainWindow : Window
{
    private sealed record Group(string Title, Func<Computer, bool> Filter)
    {
        public int Count { get; init; }
    }

    private readonly Database _db;
    private readonly Dictionary<long, bool> _online = [];
    private List<Computer> _computers = [];
    private List<HistoryEntry> _history = [];
    private bool _loading;

    public MainWindow() : this(new Database(Database.DefaultPath)) { }

    public MainWindow(Database db)
    {
        _db = db;
        InitializeComponent();

        Groups.ItemTemplate = new FuncDataTemplate<Group>((g, _) => g is null ? new Panel() : GroupRow(g));
        List.ItemTemplate = new FuncDataTemplate<Computer>((c, _) => c is null ? new Panel() : ComputerRow(c));

        Groups.SelectionChanged += (_, _) => { if (!_loading) ShowList(); };
        List.SelectionChanged += (_, _) => { if (!_loading) ShowDetails(); };
        List.DoubleTapped += (_, _) => Connect(viewOnly: false);
        List.KeyDown += (_, e) => { if (e.Key == Key.Enter) Connect(viewOnly: false); };
        Search.TextChanged += (_, _) => ShowList();

        AddButton.Click += async (_, _) => await Edit(new Computer());
        EditButton.Click += async (_, _) => { if (Selected is { } c) await Edit(c); };
        DeleteButton.Click += async (_, _) => await Guard(DeleteSelected);
        FavoriteButton.Click += async (_, _) => await Guard(() =>
        {
            if (Selected is { } c) { _db.Save(c with { Favorite = !c.Favorite }); Reload(c.Id); }
            return Task.CompletedTask;
        });
        ConnectButton.Click += (_, _) => Connect(viewOnly: false);
        WatchButton.Click += (_, _) => Connect(viewOnly: true);
        ImportButton.Click += async (_, _) => await Guard(Import);
        ExportButton.Click += async (_, _) => await Guard(Export);
        RefreshButton.Click += async (_, _) => await Guard(Probe);
        ViewerButton.Content = OperatingSystem.IsMacOS() ? "Nastaviť TigerVNC…" : "Nastaviť TightVNC…";
        ViewerButton.Click += async (_, _) => await ChooseViewer();
        ExternalButton.Click += (_, _) => ConnectExternal();
        HistoryButton.Click += async (_, _) => await Guard(async () =>
        {
            if (await Dialogs.History(this, _db.History()) is { } entry)
                await AddToList(this, new Computer { Name = entry.Computer, Address = entry.Address, Port = entry.Port });
        });
        QuickButton.Click += (_, _) => QuickConnect();
        Quick.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; QuickConnect(); } };

        Reload();
    }

    private Computer? Selected => List.SelectedItem as Computer;

    private void Reload(long? select = null)
    {
        _computers = _db.Computers();
        _history = _db.History();
        var recent = _history.Select(h => h.Address).Distinct().Take(10).ToHashSet();

        var groups = new List<Group>
        {
            new("Všetky", _ => true),
            new("Obľúbené", c => c.Favorite),
            new("Nedávne", c => recent.Contains(c.Address)),
        };
        groups.AddRange(_computers.Select(c => c.Department).Where(d => d.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)
            .Select(d => new Group(d, c => string.Equals(c.Department, d, StringComparison.CurrentCultureIgnoreCase))));

        var current = (Groups.SelectedItem as Group)?.Title ?? "Všetky";
        var items = groups.Select(g => g with { Count = _computers.Count(g.Filter) }).ToList();
        _loading = true;
        Groups.ItemsSource = items;
        Groups.SelectedItem = items.FirstOrDefault(g => g.Title == current) ?? items[0];
        _loading = false;
        ShowList(select);
    }

    private void ShowList(long? select = null)
    {
        var id = select ?? Selected?.Id;
        var group = Groups.SelectedItem as Group;
        var query = Search.Text?.Trim() ?? "";
        var shown = _computers.Where(c => group?.Filter(c) ?? true)
            .Where(c => query.Length == 0 || new[] { c.Name, c.Address, c.Room, c.Note }
                .Any(v => v.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            .ToList();
        _loading = true;
        List.ItemsSource = shown;
        List.SelectedItem = shown.FirstOrDefault(c => c.Id == id) ?? shown.FirstOrDefault();
        _loading = false;
        Empty.IsVisible = _computers.Count == 0;
        Status.Text = $"{shown.Count} z {_computers.Count} počítačov";
        ShowDetails();
    }

    private void ShowDetails()
    {
        var c = Selected;
        Details.IsVisible = c is not null;
        if (c is null) return;
        DetailName.Text = c.Name;
        DetailPlace.Text = string.Join(" · ", new[] { c.Department, c.Room }.Where(v => v.Length > 0));
        DetailInfo.Text = $"Adresa: {c.Address}\nPort: {c.Port}\nSystém: {c.System}\nŠifrovanie: nie" +
                          (c.Note.Length > 0 ? $"\nPoznámka: {c.Note}" : "");
        ExternalButton.IsVisible = ViewerPath().Length > 0;
        ExternalButton.Content = $"Otvoriť cez {ViewerName}";
        FavoriteButton.Content = c.Favorite ? "Odobrať z obľúbených" : "Pridať medzi obľúbené";
    }

    private static Control GroupRow(Group g)
    {
        var row = new DockPanel();
        var count = new TextBlock { Text = g.Count.ToString(), Foreground = Brush.Parse("#5B6B7D") };
        DockPanel.SetDock(count, Dock.Right);
        row.Children.Add(count);
        row.Children.Add(new TextBlock { Text = g.Title, TextTrimming = TextTrimming.CharacterEllipsis });
        return row;
    }

    private Control ComputerRow(Computer c)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,3*,2*,2*,2*") };
        var (state, color) = !_online.TryGetValue(c.Id, out var up) ? ("neoverené", "#5B6B7D")
            : up ? ("● Online", "#107C10") : ("○ Nedostupný", "#8A5A00");
        var cells = new[] { c.Name, c.Address, c.System, c.Room, state };
        for (var i = 0; i < cells.Length; i++)
        {
            var text = new TextBlock { Text = cells[i], TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 0, 8, 0) };
            if (i == 0) text.FontWeight = FontWeight.SemiBold;
            if (i == 4) text.Foreground = Brush.Parse(color);
            Grid.SetColumn(text, i);
            grid.Children.Add(text);
        }
        return grid;
    }

    // Stav = či odpovedá port VNC. Overí sa len na požiadanie, najviac 32 naraz.
    private async Task Probe()
    {
        RefreshButton.IsEnabled = false;
        Status.Text = "Overujem dostupnosť…";
        try
        {
            using var limit = new SemaphoreSlim(32);
            var results = await Task.WhenAll((List.ItemsSource as IEnumerable<Computer> ?? []).Select(async c =>
            {
                await limit.WaitAsync();
                try { return (c.Id, Up: await Reachability.IsReachableAsync(c, TimeSpan.FromSeconds(2))); }
                finally { limit.Release(); }
            }));
            foreach (var (id, up) in results) _online[id] = up;
            ShowList();
        }
        finally { RefreshButton.IsEnabled = true; }
    }

    private static string ViewerName => OperatingSystem.IsMacOS() ? "TigerVNC Viewer" : "TightVNC Viewer";

    private string ViewerPath()
    {
        var saved = _db.GetSetting("viewer");
        return saved.Length > 0 && File.Exists(saved) ? saved : Viewer.Detect();
    }

    private async Task ChooseViewer() => await Guard(async () =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Vyberte spustiteľný súbor ({(OperatingSystem.IsMacOS() ? "vncviewer v TigerVNC.app" : "tvnviewer.exe")})",
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        _db.SetSetting("viewer", path);
        ShowDetails();
        Status.Text = $"Vlastný prehliadač: {path}";
    });

    private async void ConnectExternal() => await Guard(() =>
    {
        var path = ViewerPath();
        if (Selected is not { } c || path.Length == 0) return Task.CompletedTask;
        using var process = Process.Start(Viewer.StartInfo(path, c, viewOnly: false));
        _db.AddHistory(new HistoryEntry(DateTime.UtcNow, c.Name, c.Address, Reason.Text?.Trim() ?? "", false, c.Port));
        Reason.Text = "";
        Reload(c.Id);
        Status.Text = $"Spustený {ViewerName} pre {c.Name}.";
        return Task.CompletedTask;
    });

    // Heslá sú len v pamäti, do zatvorenia programu. Na disk sa nezapisujú.
    private readonly Dictionary<(string, int), string> _passwords = [];
    private bool _connecting;

    private async void Connect(bool viewOnly) => await Guard(async () =>
    {
        if (Selected is not { } c) return;
        if (await ConnectTo(c, viewOnly, Reason.Text?.Trim() ?? "")) Reason.Text = "";
    });

    private async void QuickConnect() => await Guard(async () =>
    {
        if (Computer.ParseTarget(Quick.Text ?? "") is not { } target)
        {
            await Dialogs.Message(this, "Zadajte IP adresu alebo názov počítača, prípadne s portom (napríklad 192.0.2.10:5901).");
            return;
        }
        // Ak už v zozname je, použije sa uložený záznam s jeho názvom.
        await ConnectTo(Find(target) ?? target, viewOnly: false, reason: "");
    });

    private Computer? Find(Computer target) => _computers.FirstOrDefault(c =>
        c.Port == target.Port && string.Equals(c.Address, target.Address, StringComparison.OrdinalIgnoreCase));

    private async Task<bool> ConnectTo(Computer c, bool viewOnly, string reason)
    {
        if (_connecting) return false;
        _connecting = true;
        ConnectButton.IsEnabled = WatchButton.IsEnabled = QuickButton.IsEnabled = false;
        var key = (c.Address.ToLowerInvariant(), c.Port);
        Status.Text = $"Pripájam sa na {c.Name}…";
        try
        {
            string? entered = null;
            var remember = false;
            var client = await RfbClient.ConnectAsync(c.Address, c.Port, async () =>
            {
                if (_passwords.TryGetValue(key, out var known)) return known;
                if (await Dialogs.Password(this, c.Name) is not { } answer) return null;
                (entered, remember) = answer;
                return entered;
            });
            if (remember && entered is not null) _passwords[key] = entered;
            _db.AddHistory(new HistoryEntry(DateTime.UtcNow, c.Name, c.Address, reason, viewOnly, c.Port));
            Reload(c.Id == 0 ? null : c.Id);
            new SessionWindow(client, c, viewOnly, c.Id == 0 ? owner => AddToList(owner, c) : null).Show();
            return true;
        }
        catch (VncAuthException)
        {
            _passwords.Remove(key);
            throw;
        }
        catch (OperationCanceledException) { return false; }
        finally
        {
            _connecting = false;
            ConnectButton.IsEnabled = WatchButton.IsEnabled = QuickButton.IsEnabled = true;
            Status.Text = "";
        }
    }

    /// <summary>Uloží adresu z rýchleho pripojenia alebo z histórie do zoznamu. Vráti true, ak v ňom potom je.</summary>
    private async Task<bool> AddToList(Window owner, Computer draft)
    {
        if (Find(draft) is { } existing)
        {
            await Dialogs.Message(owner, $"Táto adresa už v zozname je ({existing.Name}).");
            return true;
        }
        var added = false;
        await Guard(async () =>
        {
            if (await Dialogs.Edit(owner, draft) is not { } edited) return;
            Reload(_db.Save(edited));
            added = true;
        });
        return added;
    }

    private async Task Edit(Computer computer) => await Guard(async () =>
    {
        if (await Dialogs.Edit(this, computer) is not { } edited) return;
        Reload(_db.Save(edited));
    });

    private async Task DeleteSelected()
    {
        if (Selected is not { } c) return;
        if (!await Dialogs.Confirm(this, $"Naozaj odstrániť počítač {c.Name}?", "Odstrániť")) return;
        _db.Delete(c.Id);
        Reload();
    }

    private async Task Import()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import zoznamu počítačov",
            FileTypeFilter = [new FilePickerFileType("Export (zip, vnc, csv, json)") { Patterns = ["*.zip", "*.vnc", "*.csv", "*.json"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        var result = Transfer.FromFile(path);
        var (added, updated) = _db.Import(result.Computers);
        Reload();
        var message = $"Pridané: {added}\nAktualizované: {updated}\nPreskočené: {result.Skipped.Count}";
        if (result.Skipped.Count > 0) message += "\n\n" + string.Join("\n", result.Skipped.Take(8));
        await Dialogs.Message(this, message);
    }

    private async Task Export()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export zoznamu počítačov (bez hesiel)",
            SuggestedFileName = "via-vnc-pocitace.csv",
            FileTypeChoices =
            [
                new FilePickerFileType("CSV") { Patterns = ["*.csv"] },
                new FilePickerFileType("JSON") { Patterns = ["*.json"] },
            ],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        var json = Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase);
        await File.WriteAllTextAsync(path, json ? Transfer.ToJson(_computers) : Transfer.ToCsv(_computers),
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: !json));
        Status.Text = $"Exportované: {_computers.Count} počítačov.";
    }

    private async Task Guard(Func<Task> action)
    {
        try { await action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentException
                                       or InvalidOperationException or InvalidDataException or SocketException or Win32Exception
                                       or System.Text.Json.JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            await Dialogs.Message(this, e.Message);
        }
    }
}
