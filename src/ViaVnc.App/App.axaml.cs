using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ViaVnc.Core;

namespace ViaVnc.App;

public class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(new Database(Database.DefaultPath));
            desktop.MainWindow = window;
            // Chyba pri obsluhe okna nemá zhodiť celý program.
            Dispatcher.UIThread.UnhandledException += async (_, e) =>
            {
                CrashLog.Write(e.Exception);
                e.Handled = true;
                if (window.IsVisible)
                    await Dialogs.Message(window, $"Nastala chyba: {e.Exception.Message}\n\nPodrobnosti: {CrashLog.FilePath}");
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
