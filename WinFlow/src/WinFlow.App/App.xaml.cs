using System.Threading;
using System.Windows;
using WinFlow.App.Diagnostics;
using WinFlow.App.Drag;
using WinFlow.App.Menu;

namespace WinFlow.App;

public partial class App : Application
{
    private Mutex? instance;
    private DragCoordinator? coordinator;

    private UI.TrayIcon? tray;
    private EventWaitHandle? showSettings;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A bug in one interaction must never take WinFlow down: log it, reset, carry on.
        DispatcherUnhandledException += (_, args) =>
        {
            TestLog.Write($"error {args.Exception.GetType().Name}: {args.Exception.Message}");
            System.Diagnostics.Trace.TraceError(args.Exception.ToString());
            args.Handled = true;
        };
        var background = e.Args.Contains("--background");
        instance = new Mutex(true, @"Local\WinFlow.SingleInstance", out var first);
        showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\WinFlow.ShowSettings");
        if (!first)
        {
            // Starting WinFlow again opens the settings of the running WinFlow.
            if (!background) showSettings.Set();
            Shutdown();
            return;
        }
        var firstRun = !System.IO.File.Exists(WinFlow.Core.Settings.WinFlowSettings.DefaultPath);
        if (firstRun) AppState.Settings.Save();
        AppState.Apply();
        tray = new UI.TrayIcon();
        new Thread(() =>
        {
            while (showSettings.WaitOne())
                Dispatcher.BeginInvoke(UI.SettingsWindow.ShowShared);
        }) { IsBackground = true, Name = "WinFlow settings signal" }.Start();

        var radial = new RadialController();
        radial.ItemChosen += (item, files) => _ = RunAsync(item, files);
        coordinator = new DragCoordinator(radial, key =>
        {
            var settings = AppState.Settings;
            if (settings.Paused) return null;
            return settings.MenuFor(key.ToString()) switch
            {
                "Convert" => InteractionMode.Convert,
                "Tools" => InteractionMode.Tools,
                "Actions" => InteractionMode.Actions,
                _ => null,
            };
        });
        UI.ShelfWindow.Shared.ShowIfNotEmpty();
        if (firstRun && !background) UI.SettingsWindow.ShowShared();
        TestLog.Write("ready");
    }

    private static async Task RunAsync(RadialItem item, IReadOnlyList<WinFlow.Core.Files.ClassifiedFile> files)
    {
        try
        {
            var result = await item.Run(files, CancellationToken.None);
            TestLog.Write($"result success={result.Success} cancelled={result.Cancelled} title={result.Title} outputs={string.Join('|', result.Outputs)}");
            if (result.Cancelled) return;
            if (result.Success)
            {
                UI.StatusToast.Shared.ShowSuccess(result.Title, item.Note ?? result.Detail, result.Outputs);
                if (AppState.Settings.OpenResultInExplorer && result.Outputs.Count > 0 && item.Id.StartsWith("convert.", StringComparison.Ordinal))
                    Actions.Shell.Reveal(result.Outputs);
            }
            else UI.StatusToast.Shared.ShowFailure(result.Title, result.Detail);
        }
        catch (Exception ex)
        {
            TestLog.Write($"result success=False error={ex.GetType().Name}: {ex.Message}");
            UI.StatusToast.Shared.ShowFailure($"{item.Label} failed", ex.Message);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        coordinator?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }
}
