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
        instance = new Mutex(true, @"Local\WinFlow.SingleInstance", out var first);
        if (!first)
        {
            Shutdown();
            return;
        }
        var radial = new RadialController();
        radial.ItemChosen += (item, files) => _ = RunAsync(item, files);
        coordinator = new DragCoordinator(radial, key => key switch
        {
            ModifierKey.Shift => InteractionMode.Convert,
            ModifierKey.Ctrl => InteractionMode.Tools,
            _ => InteractionMode.Actions,
        });
        UI.ShelfWindow.Shared.ShowIfNotEmpty();
        TestLog.Write("ready");
    }

    private static async Task RunAsync(RadialItem item, IReadOnlyList<WinFlow.Core.Files.ClassifiedFile> files)
    {
        try
        {
            var result = await item.Run(files, CancellationToken.None);
            TestLog.Write($"result success={result.Success} cancelled={result.Cancelled} title={result.Title} outputs={string.Join('|', result.Outputs)}");
            if (result.Cancelled) return;
            if (result.Success) UI.StatusToast.Shared.ShowSuccess(result.Title, item.Note ?? result.Detail, result.Outputs);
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
        coordinator?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }
}
