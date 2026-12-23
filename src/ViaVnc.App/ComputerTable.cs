using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using ViaVnc.Core;

namespace ViaVnc.App;

/// <summary>Riadok tabuľky počítačov.</summary>
internal sealed record ComputerRow(Computer Computer, string State, string StateColor);

/// <summary>
/// Tabuľka počítačov: šírku stĺpcov meníte ťahaním okraja hlavičky, poradie ťahaním hlavičky,
/// zoraďujete kliknutím na hlavičku a pravým klikom na hlavičku skryjete alebo zobrazíte stĺpce.
/// Nastavenie sa ukladá do databázy.
/// </summary>
internal sealed class ComputerTable
{
    private sealed record Column(string Key, string Title, double Width, Func<Computer, string> Value, bool Visible = true);

    private sealed class Layout
    {
        public List<string> Order { get; set; } = [];
        public Dictionary<string, double> Widths { get; set; } = [];
        public List<string> Hidden { get; set; } = [];
        public string Sort { get; set; } = "";
        public bool Descending { get; set; }
    }

    private const string StateKey = "state";

    private static readonly Column[] Columns =
    [
        new("name", "Počítač", 0, c => c.Name),
        new("address", "Adresa", 140, c => c.Port == 5900 ? c.Address : $"{c.Address}:{c.Port}"),
        new("system", "Systém", 110, c => c.System),
        new("department", "Oddelenie", 120, c => c.Department),
        new("room", "Miestnosť", 110, c => c.Room),
        new("note", "Poznámka", 160, c => c.Note, Visible: false),
        new(StateKey, "Stav", 110, _ => ""),
    ];

    // Abecedne po slovensky, bez ohľadu na veľkosť písmen, čísla podľa hodnoty (PC-2 pred PC-10, 192.0.2.9 pred 192.0.2.10).
    private static readonly StringComparer Order = CreateComparer();

    private readonly DataGrid _grid;
    private readonly Database _db;
    private readonly Dictionary<string, DataGridColumn> _columns = [];
    private Layout _layout = new();

    public ComputerTable(DataGrid grid, Database db)
    {
        _grid = grid;
        _db = db;
        grid.AutoGenerateColumns = false;
        grid.CanUserResizeColumns = true;
        grid.CanUserReorderColumns = true;
        grid.CanUserSortColumns = true;
        grid.IsReadOnly = true;
        grid.SelectionMode = DataGridSelectionMode.Single;
        grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        grid.HeadersVisibility = DataGridHeadersVisibility.Column;
        grid.RowHeight = 40;

        foreach (var c in Columns)
        {
            var column = new DataGridTemplateColumn
            {
                Header = c.Title, Tag = c.Key, Width = Length(c, null), MinWidth = c.Key == "name" ? 140 : 70,
                CanUserSort = true, CanUserResize = true, CanUserReorder = true,
                CellTemplate = new FuncDataTemplate<ComputerRow>((row, _) => row is null ? new Panel() : Cell(c, row), supportsRecycling: false),
            };
            _columns[c.Key] = column;
            grid.Columns.Add(column);
        }

        grid.Sorting += (_, e) =>
        {
            e.Handled = true;
            if (e.Column.Tag is not string key) return;
            // Prvé kliknutie A→Z, druhé Z→A, tretie zruší zoradenie.
            if (_layout.Sort != key) (_layout.Sort, _layout.Descending) = (key, false);
            else if (!_layout.Descending) _layout.Descending = true;
            else (_layout.Sort, _layout.Descending) = ("", false);
            ShowSortArrows();
            Save();
            SortChanged?.Invoke();
        };
        grid.ColumnReordered += (_, _) => Save();

        var menu = new MenuFlyout();
        // Pravý klik na hlavičku stĺpca otvorí ponuku stĺpcov.
        grid.AddHandler(Control.ContextRequestedEvent, (_, e) =>
        {
            if (e.Source is not Visual source || source.FindAncestorOfType<DataGridColumnHeader>(includeSelf: true) is not { } header) return;
            FillMenu(menu);
            menu.ShowAt(header, showAtPointer: true);
            e.Handled = true;
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        Load();
    }

    public event Action? SortChanged;

    public IEnumerable<Computer> Sort(IEnumerable<Computer> computers, Func<Computer, ComputerRow> row)
    {
        if (_layout.Sort.Length == 0) return computers;
        var column = Columns.FirstOrDefault(c => c.Key == _layout.Sort);
        if (column is null) return computers;
        Func<Computer, string> key = column.Key == StateKey ? c => row(c).State : column.Value;
        return _layout.Descending ? computers.OrderByDescending(key, Order) : computers.OrderBy(key, Order);
    }

    /// <summary>Uloží šírky stĺpcov (volá sa pri zatvorení okna).</summary>
    public void Save()
    {
        _layout.Order = _columns.OrderBy(p => p.Value.DisplayIndex).Select(p => p.Key).ToList();
        _layout.Widths = _columns.Where(p => p.Key != "name" && p.Value.ActualWidth > 0)
            .ToDictionary(p => p.Key, p => Math.Round(p.Value.ActualWidth));
        _layout.Hidden = _columns.Where(p => !p.Value.IsVisible).Select(p => p.Key).ToList();
        _db.SetSetting("columns", JsonSerializer.Serialize(_layout));
    }

    private void Load()
    {
        try
        {
            var text = _db.GetSetting("columns");
            _layout = text.Length > 0 ? JsonSerializer.Deserialize<Layout>(text) ?? new Layout() : new Layout();
        }
        catch (JsonException)
        {
            _layout = new Layout();
        }
        Apply();
    }

    private void Apply()
    {
        foreach (var c in Columns)
        {
            var column = _columns[c.Key];
            column.IsVisible = _layout.Hidden.Count == 0 && _layout.Order.Count == 0 ? c.Visible : !_layout.Hidden.Contains(c.Key);
            column.Width = Length(c, _layout.Widths.TryGetValue(c.Key, out var w) ? w : null);
        }
        // Kľúče z uloženého poradia, ktoré program už nepozná, sa vynechajú; nové stĺpce idú na koniec.
        var order = _layout.Order.Where(_columns.ContainsKey).Concat(Columns.Select(c => c.Key)).Distinct().ToList();
        for (var i = 0; i < order.Count; i++) _columns[order[i]].DisplayIndex = i;
        if (Columns.All(c => c.Key != _layout.Sort)) _layout.Sort = "";
        ShowSortArrows();
    }

    private void ShowSortArrows()
    {
        foreach (var c in Columns)
            _columns[c.Key].Header = c.Key != _layout.Sort ? c.Title : $"{c.Title} {(_layout.Descending ? "▼" : "▲")}";
    }

    private void FillMenu(MenuFlyout menu)
    {
        menu.Items.Clear();
        foreach (var c in Columns)
        {
            var column = _columns[c.Key];
            var item = new MenuItem
            {
                Header = c.Title, ToggleType = MenuItemToggleType.CheckBox, IsChecked = column.IsVisible,
                // Stĺpec Počítač sa skryť nedá.
                IsEnabled = c.Key != "name",
            };
            item.Click += (_, _) =>
            {
                column.IsVisible = !column.IsVisible;
                Save();
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var reset = new MenuItem { Header = "Obnoviť pôvodné stĺpce" };
        reset.Click += (_, _) =>
        {
            _layout = new Layout();
            Apply();
            Save();
            SortChanged?.Invoke();
        };
        menu.Items.Add(reset);
    }

    // Stĺpec Počítač berie zvyšnú šírku okna, ostatné majú pevnú (uloženú) šírku.
    private static DataGridLength Length(Column c, double? saved) =>
        c.Key == "name" ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(Math.Clamp(saved ?? c.Width, 70, 1000));

    private static Control Cell(Column c, ComputerRow row)
    {
        var text = new TextBlock
        {
            Text = c.Key == StateKey ? row.State : c.Value(row.Computer),
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 8, 0),
        };
        if (c.Key == "name") text.FontWeight = FontWeight.SemiBold;
        if (c.Key == StateKey) text.Foreground = Brush.Parse(row.StateColor);
        ToolTip.SetTip(text, text.Text is { Length: > 24 } t ? t : null);
        return text;
    }

    private static StringComparer CreateComparer()
    {
        CultureInfo culture;
        try { culture = CultureInfo.GetCultureInfo("sk-SK"); }
        catch (CultureNotFoundException) { culture = CultureInfo.InvariantCulture; }
        try
        {
            return StringComparer.Create(culture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
        }
        catch (ArgumentException)
        {
            return StringComparer.Create(culture, CompareOptions.IgnoreCase);
        }
    }
}
