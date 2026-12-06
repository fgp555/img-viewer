using Microsoft.Win32;
using System.IO;
using System.Runtime.InteropServices;

namespace IMGViewer;

internal static class DefaultAppRegistration
{
    private const string CapabilitiesPath = @"Software\IMGViewer\Capabilities";
    private const string LegacyProgId = "IMGViewer.Image";

    internal static void RegisterCurrentExecutable()
    {
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("No se encontró el ejecutable de IMG Viewer.");
        if (!File.Exists(executable) || !Path.GetFileNameWithoutExtension(executable).StartsWith("IMGViewer", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Ejecuta IMGViewer.exe desde la ubicación donde lo conservarás para registrar el visor.");
        string command = "\"" + executable + "\" \"%1\"";
        var formats = ViewerPreferences.AvailableExtensions.ToLookup(FormatName);
        string iconFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IMGViewer", "FileTypeIcons");
        Directory.CreateDirectory(iconFolder);

        foreach (var format in formats)
        {
            string iconPath = InstallFormatIcon(iconFolder, format.Key);
            using var program = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + FormatProgId(format.Key));
            program.SetValue("", "Imagen " + format.Key);
            using var icon = program.CreateSubKey("DefaultIcon");
            icon.SetValue("", "\"" + iconPath + "\",0");
            using var open = program.CreateSubKey(@"shell\open\command");
            open.SetValue("", command);
        }

        // Keep existing default choices working until users select the format-specific associations.
        using (var program = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + LegacyProgId))
        {
            program.SetValue("", "Imagen de IMG Viewer");
            program.SetValue("FriendlyTypeName", "Imagen de IMG Viewer");
            using var icon = program.CreateSubKey("DefaultIcon"); icon.SetValue("", "\"" + executable + "\",0");
            using var open = program.CreateSubKey(@"shell\open\command"); open.SetValue("", command);
        }
        using (var capabilities = Registry.CurrentUser.CreateSubKey(CapabilitiesPath))
        {
            capabilities.SetValue("ApplicationName", "IMG Viewer");
            capabilities.SetValue("ApplicationDescription", "Visor de imágenes, capturas y marcación.");
            capabilities.SetValue("ApplicationIcon", "\"" + executable + "\",0");
            using var associations = capabilities.CreateSubKey("FileAssociations");
            foreach (string extension in ViewerPreferences.AvailableExtensions) associations.SetValue(extension, FormatProgId(FormatName(extension)));
        }
        using (var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            registered.SetValue("IMGViewer", CapabilitiesPath);
        using (var application = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + Path.GetFileName(executable)))
        {
            application.SetValue("FriendlyAppName", "IMG Viewer");
            using var open = application.CreateSubKey(@"shell\open\command"); open.SetValue("", command);
            using var supported = application.CreateSubKey("SupportedTypes");
            foreach (string extension in ViewerPreferences.AvailableExtensions) supported.SetValue(extension, "");
        }
        foreach (string extension in ViewerPreferences.AvailableExtensions)
        {
            using var openWith = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + extension + @"\OpenWithProgids");
            openWith.SetValue(FormatProgId(FormatName(extension)), Array.Empty<byte>(), RegistryValueKind.None);
        }
        // Refresh Shell registration; never modify UserChoice or force default associations.
        SHChangeNotify(0x08000000, 0, 0, 0);
    }

    private static string FormatName(string extension) =>
        extension == ".jpg" ? "JPEG" : extension[1..].ToUpperInvariant();

    private static string FormatProgId(string format) => LegacyProgId + "." + format;

    private static string InstallFormatIcon(string directory, string format)
    {
        using var resource = typeof(DefaultAppRegistration).Assembly.GetManifestResourceStream("IMGViewer.FormatIcons." + format + ".ico")
            ?? throw new InvalidOperationException("No se encontró el icono para " + format + ".");
        string destination = Path.Combine(directory, format + ".ico");
        string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = File.Create(temporary))
                resource.CopyTo(file);
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        return destination;
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint eventId, uint flags, nint item1, nint item2);
}
