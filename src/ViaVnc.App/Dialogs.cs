using Avalonia.Controls;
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
        WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush.Parse("#F4F6F9"),
        Content = new StackPanel { Margin = new(20), Spacing = 16, Children = { content, buttons } },
    };
}
