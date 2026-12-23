using Avalonia.Controls.Primitives;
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
    private sealed record Group(string Title, Func<Computer, bool> Filter, bool WithUnsaved = false)
    {
        public int Count { get; init; }
    }

    private readonly Database _db;
    private readonly Dictionary<long, bool> _online = [];
    private List<Computer> _computers = [];
    private List<HistoryEntry> _history = [];
    // Adresy z rýchleho pripojenia, ktoré nie sú v zozname (záporné Id), pre skupinu Nedávne.
    private List<Computer> _unsaved = [];
    private readonly Dictionary<long, DateTime> _lastUsed = [];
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
        var importFiles = new MenuItem { Header = "Súbory… (.vnc, .zip, .csv, .json)" };
        var importFolder = new MenuItem { Header = "Priečinok so súbormi .vnc…" };
        importFiles.Click += async (_, _) => await Guard(ImportFiles);
        importFolder.Click += async (_, _) => await Guard(ImportFolder);
        ImportButton.Flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Items = { importFiles, importFolder } };
        ExportButton.Click += async (_, _) => await Guard(Export);
        RefreshButton.Click += async (_, _) => await Guard(Probe);
        SettingsButton.Click += async (_, _) => await Guard(OpenSettings);
        AboutButton.Click += async (_, _) => await Guard(() => Dialogs.About(this));
        AddRecentButton.Click += async (_, _) => await Guard(async () =>
        {
            if (Selected is { Id: < 0 } c) await AddToList(this, c with { Id = 0 });
        });
        UpdateButton.Click += async (_, _) => await Guard(InstallUpdate);
        VersionText.Text = $"Verzia {Updates.Current.ToString(3)}";
        ApplyTheme(_db.GetSetting("theme"));
        Opened += async (_, _) =>
        {
            Updater.CleanUp();
            SplashWindow.ShowIfDue(this, _db);
            if (_db.GetSetting("updates") != "0") await CheckUpdates(quiet: true);
        };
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
        var known = _computers.Select(AddressKey).ToHashSet();
        var recentEntries = _history.DistinctBy(h => (h.Address.ToLowerInvariant(), h.Port)).Take(15).ToList();
        var recent = recentEntries.Select(h => (h.Address.ToLowerInvariant(), h.Port)).ToHashSet();
        _lastUsed.Clear();
        _unsaved = [];
        foreach (var h in recentEntries)
        {
            var key = (h.Address.ToLowerInvariant(), h.Port);
            var c = _computers.FirstOrDefault(x => AddressKey(x) == key);
            if (c is null)
            {
                c = new Computer { Id = -(_unsaved.Count + 1), Name = h.Computer, Address = h.Address, Port = h.Port, System = "" };
                _unsaved.Add(c);
            }
            _lastUsed[c.Id] = h.TimeUtc;
        }

        var groups = new List<Group>
        {
            new("Všetky", _ => true),
            new("Obľúbené", c => c.Favorite),
            new("Nedávne", c => recent.Contains(AddressKey(c)), WithUnsaved: true),
        };
        groups.AddRange(_computers.Select(c => c.Department).Where(d => d.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)
            .Select(d => new Group(d, c => string.Equals(c.Department, d, StringComparison.CurrentCultureIgnoreCase))));

        var current = (Groups.SelectedItem as Group)?.Title ?? "Všetky";
        var items = groups.Select(g => g with { Count = Source(g).Count(g.Filter) }).ToList();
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
        var shown = Source(group).Where(c => group?.Filter(c) ?? true)
            .Where(c => query.Length == 0 || new[] { c.Name, c.Address, c.Room, c.Note }
                .Any(v => v.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            .ToList();
        _loading = true;
        List.ItemsSource = shown;
        List.SelectedItem = shown.FirstOrDefault(c => c.Id == id) ?? shown.FirstOrDefault();
        _loading = false;
        Empty.IsVisible = _computers.Count == 0;
        Status.Text = $"Zobrazené: {shown.Count} · v zozname: {_computers.Count}";
        ShowDetails();
    }

    private static (string, int) AddressKey(Computer c) => (c.Address.ToLowerInvariant(), c.Port);

    private IEnumerable<Computer> Source(Group? g) =>
        g?.WithUnsaved == true ? _computers.Concat(_unsaved).OrderByDescending(c => _lastUsed.GetValueOrDefault(c.Id)) : _computers;

    private void ShowDetails()
    {
        var c = Selected;
        Details.IsVisible = c is not null;
        if (c is null) return;
        var unsaved = c.Id < 0;
        DetailName.Text = c.Name;
        DetailPlace.Text = unsaved
            ? $"Rýchle pripojenie · {_lastUsed.GetValueOrDefault(c.Id).ToLocalTime():dd.MM.yyyy HH:mm}"
            : string.Join(" · ", new[] { c.Department, c.Room }.Where(v => v.Length > 0));
        DetailInfo.Text = $"Adresa: {c.Address}\nPort: {c.Port}" + (unsaved ? "\nV zozname: nie" : $"\nSystém: {c.System}") +
                          "\nŠifrovanie: nie" + (c.Note.Length > 0 ? $"\nPoznámka: {c.Note}" : "");
        AddRecentButton.IsVisible = unsaved;
        FavoriteButton.IsVisible = EditButton.IsVisible = DeleteButton.IsVisible = !unsaved;
        ExternalButton.IsVisible = ViewerPath().Length > 0;
        ExternalButton.Content = $"Otvoriť cez {ViewerName}";
        FavoriteButton.Content = c.Favorite ? "Odobrať z obľúbených" : "Pridať medzi obľúbené";
    }

    private static Control GroupRow(Group g)
    {
        var row = new DockPanel();
        var count = new TextBlock { Text = g.Count.ToString(), Foreground = AppTheme.Brush("Muted") };
        DockPanel.SetDock(count, Dock.Right);
        row.Children.Add(count);
        row.Children.Add(new TextBlock { Text = g.Title, TextTrimming = TextTrimming.CharacterEllipsis });
        return row;
    }

    private Control ComputerRow(Computer c)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,3*,2*,2*,2*") };
        var (state, color) = c.Id < 0 && !_online.ContainsKey(c.Id) ? ("mimo zoznamu", "#8A5A00")
            : !_online.TryGetValue(c.Id, out var up) ? ("neoverené", "#5B6B7D")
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

    private void ApplyTheme(string name)
    {
        AppTheme.Apply(name);
        ViaLogo.IsVisible = AppTheme.Current == AppTheme.Via;
        IconLogo.IsVisible = !ViaLogo.IsVisible;
    }

    private async Task OpenSettings()
    {
        var current = new AppSettings(AppTheme.Current, ViewerPath(), _db.GetSetting("updates") != "0", _db.GetSetting("splash") != "0");
        if (await Dialogs.Settings(this, current, () => CheckUpdates(quiet: false)) is not { } s) return;
        _db.SetSetting("theme", s.Theme);
        if (s.ViewerPath != current.ViewerPath) _db.SetSetting("viewer", s.ViewerPath);
        _db.SetSetting("updates", s.Updates ? "1" : "0");
        _db.SetSetting("splash", s.Splash ? "1" : "0");
        ApplyTheme(s.Theme);
        Reload(Selected?.Id);
    }

    private Release? _release;

    /// <summary>Zistí novú verziu. Vráti text pre okno nastavení.</summary>
    private async Task<string> CheckUpdates(bool quiet)
    {
        try
        {
            var latest = await Updater.CheckAsync();
            if (latest is null || latest.Version <= Updates.Current)
            {
                UpdateButton.IsVisible = false;
                return $"Verzia {Updates.Current.ToString(3)} je najnovšia.";
            }
            _release = latest;
            UpdateButton.Content = $"Nová verzia {latest.Version.ToString(3)}";
            UpdateButton.IsVisible = true;
            return $"K dispozícii je verzia {latest.Version.ToString(3)}.";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
                                       or KeyNotFoundException or InvalidOperationException)
        {
            if (!quiet) CrashLog.Write(e);
            return "Nepodarilo sa spojiť s GitHubom.";
        }
    }

    private async Task InstallUpdate()
    {
        if (_release is not { } r) return;
        if (!Updater.CanInstall(r))
        {
            await Dialogs.OpenUrl(this, r.PageUrl);
            return;
        }
        if (!await Dialogs.Confirm(this, $"Stiahnuť a nainštalovať verziu {r.Version.ToString(3)}? Program sa potom reštartuje.", "Aktualizovať"))
            return;
        UpdateButton.IsEnabled = false;
        Status.Text = "Sťahujem aktualizáciu…";
        try
        {
            await Updater.InstallAsync(r);
            Close();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException
                                       or UnauthorizedAccessException or InvalidDataException)
        {
            CrashLog.Write(e);
            await Dialogs.Message(this, $"Aktualizácia sa nepodarila: {e.Message}\n\nNovú verziu si môžete stiahnuť ručne.");
            await Dialogs.OpenUrl(this, r.PageUrl);
        }
        finally
        {
            UpdateButton.IsEnabled = true;
            Status.Text = "";
        }
    }

    private async void ConnectExternal() => await Guard(() =>
    {
        var path = ViewerPath();
        if (Selected is not { } c || path.Length == 0) return Task.CompletedTask;
        using var process = Process.Start(Viewer.StartInfo(path, c, viewOnly: false));
        _db.AddHistory(new HistoryEntry(DateTime.UtcNow, c.Name, c.Address, Reason.Text?.Trim() ?? "", false, c.Port));
        Reason.Text = "";
        Reload(c.Id > 0 ? c.Id : null);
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
            Reload(c.Id > 0 ? c.Id : null);
            new SessionWindow(client, c, viewOnly, c.Id <= 0 ? owner => AddToList(owner, c with { Id = 0 }) : null).Show();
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

    private async Task ImportFiles()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import zoznamu počítačov (môžete vybrať viac súborov)",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Export (vnc, zip, csv, json)") { Patterns = ["*.vnc", "*.zip", "*.csv", "*.json"] }],
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count == 0) return;
        await FinishImport(await Task.Run(() => Transfer.FromFiles(paths)), paths.Count == 1 ? Path.GetFileName(paths[0]) : $"{paths.Count} súborov");
    }

    private async Task ImportFolder()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Priečinok so súbormi .vnc (prehľadajú sa aj podpriečinky)",
        });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } path) return;
        Status.Text = "Načítavam súbory .vnc…";
        var result = await Task.Run(() => Transfer.FromFolder(path));
        Status.Text = "";
        if (result.Computers.Count == 0 && result.Skipped.Count == 0)
        {
            await Dialogs.Message(this, "V priečinku ani v podpriečinkoch nie sú žiadne súbory .vnc.");
            return;
        }
        await FinishImport(result, Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
    }

    private async Task FinishImport(ImportResult result, string source)
    {
        var (added, updated) = _db.Import(result.Computers);
        Reload();
        var message = $"Import: {source}\n\nPridané: {added}\nAktualizované: {updated}\nPreskočené: {result.Skipped.Count}";
        if (result.Skipped.Count > 0)
            message += "\n\n" + string.Join("\n", result.Skipped.Take(10)) + (result.Skipped.Count > 10 ? $"\n… a ďalšie ({result.Skipped.Count - 10})" : "");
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
