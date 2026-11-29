using System.IO;
using System.Windows;
using WinFlow.App.Drag;
using WinFlow.App.Engine;
using WinFlow.Core.Files;
using WinFlow.Core.Formats;

namespace WinFlow.App.Menu;

/// <summary>Builds the radial menu for the dropped files and the active mode.</summary>
internal static class MenuBuilder
{
    public static IReadOnlyList<RadialItem> Build(InteractionMode mode, IReadOnlyList<ClassifiedFile> files) => mode switch
    {
        InteractionMode.Convert => ConvertItems(files),
        InteractionMode.Actions => ActionItems(files),
        _ => [],
    };

    private static List<RadialItem> ConvertItems(IReadOnlyList<ClassifiedFile> files)
    {
        // Image conversions through WIC, when every file is a decodable image.
        if (files.Count == 0 || !files.All(f => f.Format is { } fmt && WicImageEngine.Inputs.Contains(fmt.Id))) return [];
        var sources = files.Select(f => f.Format!.Id).ToHashSet();
        return WicImageEngine.Targets
            .Where(t => !(sources.Count == 1 && sources.Contains(t)))
            .Select(t => new RadialItem("convert." + t, FormatRegistry.Require(t).Label, "", SupportStatus.Verified,
                async (list, ct) =>
                {
                    var outputs = new List<string>();
                    foreach (var file in list) outputs.Add(await WicImageEngine.ConvertAsync(file, t, ct));
                    return ActionResult.Ok(list.Count == 1 ? $"Converted to {FormatRegistry.Require(t).Label}" : $"Converted {list.Count} files",
                                           Path.GetFileName(outputs[0]), [.. outputs]);
                }))
            .ToList();
    }

    private static List<RadialItem> ActionItems(IReadOnlyList<ClassifiedFile> files)
    {
        if (files.Count == 0) return [];
        return
        [
            new RadialItem("action.copyPath", "Copy Path", "", SupportStatus.Verified, (list, _) =>
            {
                var text = string.Join(Environment.NewLine, list.Select(f => f.Path));
                Application.Current.Dispatcher.Invoke(() => Clipboard.SetText(text));
                return Task.FromResult(ActionResult.Ok(list.Count == 1 ? "Path copied" : $"{list.Count} paths copied", text));
            }),
        ];
    }
}
