using Microsoft.Win32;
using System.Globalization;
using System.IO;

namespace IMGViewer;

public partial class MainWindow
{
    private const string StartupSelectionSetting = "LastSelectedImage";

    private static void RememberStartupImage(string path) =>
        WriteStartupSelection([path, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)]);

    private static void RememberStartupCapture(SessionCapture capture) =>
        WriteStartupSelection([capture.DraftId.ToString("N")]);

    private static void WriteStartupSelection(string[] selection)
    {
        try
        {
            using var settings = Registry.CurrentUser.CreateSubKey(@"Software\IMGViewer");
            settings.SetValue(StartupSelectionSetting, selection, RegistryValueKind.MultiString);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    internal void RestoreStartupSelection()
    {
        string[]? selection = null;
        try
        {
            using var settings = Registry.CurrentUser.OpenSubKey(@"Software\IMGViewer");
            selection = settings?.GetValue(StartupSelectionSetting) as string[];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }

        var latest = captureHistory.FirstOrDefault();
        if (ViewerPreferences.LastGalleryTab == "captures" && selection is [string captureId] && Guid.TryParseExact(captureId, "N", out var id))
        {
            var selected = captureHistory.FirstOrDefault(capture => capture.DraftId == id) ?? latest;
            if (selected is not null && CanRestoreCaptureSelection())
                RestoreCaptureSelection(selected);
            return;
        }

        // Preserve startup behavior for the image selection saved by earlier builds.
        if (selection is [string path, string timestamp] && File.Exists(path) && IsSupportedImage(path) &&
            (latest is null || !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long selectedAt) ||
             latest.Created.ToUniversalTime().Ticks <= selectedAt))
        {
            if (activeCapture is null && StringComparer.OrdinalIgnoreCase.Equals(CurrentGridImage, path)) return;
            if (activeCapture is null && !ConfirmWorkspaceNavigation()) return;
            OpenImage(path, rememberSelection: false);
            if (StringComparer.OrdinalIgnoreCase.Equals(CurrentGridImage, path)) return;
        }

        if (ViewerPreferences.LastGalleryTab == "folder" && ViewerPreferences.LastGalleryImage is { } lastImage &&
            File.Exists(lastImage) && IsSupportedImage(lastImage))
        {
            OpenImage(lastImage, rememberSelection: false);
            return;
        }

        if (ViewerPreferences.LastGalleryTab == "captures" && latest is not null && CanRestoreCaptureSelection())
            RestoreCaptureSelection(latest);
    }

    private bool CanRestoreCaptureSelection() => activeCapture is not null || ConfirmWorkspaceNavigation();
}
