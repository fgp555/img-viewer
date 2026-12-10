using System.Collections;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IMGViewer;
using Microsoft.Win32;

internal static partial class Program
{
    private sealed class CompositionApp : App
    {
        protected override void OnStartup(StartupEventArgs e) { }
    }

    private static void WaitForCondition(Func<bool> ready, string message)
    {
        if (ready()) return;
        var frame = new DispatcherFrame();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            if (ready() || DateTime.UtcNow >= deadline) frame.Continue = false;
        };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Check(ready(), message);
    }

    private static void CheckGalleryAndReopen(App app, MainWindow window, string folder, string original,
        object olderCapture, object newerCapture)
    {
        folder = Path.Combine(folder, "gallery");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.Copy(original, Path.Combine(folder, "base.png"));
        File.Copy(original, Path.Combine(folder, "sub", "busqueda-unica.png"));
        var settings = Registry.CurrentUser.CreateSubKey(@"Software\IMGViewer");
        using (settings)
        {
            string[] keys = ["GalleryFolders", "LastSelectedImage"];
            var backups = keys.Select(key => (Key: key, Value: settings.GetValue(key))).ToArray();
            try
            {
                Call(window, "OpenImage", original, true, false);
                window.WindowState = WindowState.Normal;
                window.Activate();
                Set(window, "toolsOpen", false);
                Set(window, "galleryOpen", true);
                Call(window, "ApplyWorkspaceLayout");
                Call(window, "SelectGalleryFolder", folder);

                var gallery = (ListBox)Field(window, "GalleryList")!;
                var search = (TextBox)Field(window, "GallerySearch")!;
                string[] Names() => gallery.Items.Cast<object>()
                    .Select(item => (string)item.GetType().GetProperty("Name")!.GetValue(item)!).ToArray();
                WaitForCondition(() => Names().SequenceEqual(["base.png"]), "Folder view did not populate with the root image");
                Keyboard.Focus(search);
                byte[] SearchPixels()
                {
                    window.UpdateLayout();
                    int width = (int)Math.Ceiling(search.ActualWidth);
                    int height = (int)Math.Ceiling(search.ActualHeight);
                    var render = new RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    render.Render(search);
                    var pixels = new byte[width * height * 4];
                    render.CopyPixels(pixels, width * 4, 0);
                    return pixels;
                }

                byte[] emptySearch = SearchPixels();
                search.Text = "BUSQUEDA-UNICA";
                WaitForCondition(() => Names().SequenceEqual(["busqueda-unica.png"]),
                    "Search did not find a matching image in a subfolder");
                byte[] typedSearch = SearchPixels();
                Check(typedSearch.Where((value, index) => index % 4 == 0 && value > 130 && emptySearch[index] < 95).Count() > 50,
                    "Search text was present but did not render visibly");
                var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, Key.Escape)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                search.RaiseEvent(escape);
                Check(escape.Handled && search.Text.Length == 0, "Escape did not clear the focused search field");
                WaitForCondition(() => Names().SequenceEqual(["base.png"]), "Clearing search did not restore the root list");

                var favorites = (ComboBox)Field(window, "GalleryFolderPicker")!;
                string[] FavoritePaths() => favorites.Items.Cast<object>()
                    .Select(item => (string)item.GetType().GetProperty("Path")!.GetValue(item)!).ToArray();
                var star = (Button)Field(window, "GalleryFavoriteButton")!;
                star.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(FavoritePaths().Contains(folder), "Adding a favorite did not update the dropdown");
                Check((settings.GetValue("GalleryFolders") as string[])?.Contains(folder) == true, "Favorite was not persisted");
                var freshWindow = new MainWindow();
                try
                {
                    Call(freshWindow, "UpdateGalleryFolderPicker", folder);
                    var reloaded = (ComboBox)Field(freshWindow, "GalleryFolderPicker")!;
                    Check(reloaded.SelectedValue as string == folder, "New window did not load the saved favorite");
                }
                finally { Set(freshWindow, "restoredStartupPlacement", false); freshWindow.Close(); }
                star.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!FavoritePaths().Contains(folder), "Removed favorite stayed in the dropdown");
                Check((settings.GetValue("GalleryFolders") as string[])?.Contains(folder) == false, "Favorite removal was not persisted");
                Check((string?)Field(window, "displayedGalleryFolder") == folder, "Removing a favorite changed the open folder");

                Call(window, "InsertCaptureInHistory", olderCapture);
                Call(window, "InsertCaptureInHistory", newerCapture);
                var history = (ListBox)Field(window, "CaptureHistoryList")!;
                history.ItemsSource = (IList)Field(window, "captureHistory")!;
                Check(ReferenceEquals(history.Items[0], newerCapture), "Latest capture did not stay at the top");

                void Reopen(string method, params object?[] arguments)
                {
                    window.Hide();
                    typeof(App).GetMethod(method, Flags)!.Invoke(app, arguments);
                    Check(window.IsVisible, method + " did not reopen the viewer");
                }
                var active = Type.GetProperty("activeCapture", Flags)!;
                Call(window, "ShowSessionCapture", olderCapture, true);
                Call(window, "OpenImage", original, true, false);
                Reopen("OnLaunchRequest", "");
                Check(ReferenceEquals(active.GetValue(window), olderCapture) &&
                      ReferenceEquals(history.SelectedItem, olderCapture), "Shortcut did not restore the selected older draft");
                Call(window, "OpenImage", original, true, false);
                Reopen("OnNotificationAreaOpen", null, EventArgs.Empty);
                Check(ReferenceEquals(active.GetValue(window), olderCapture) &&
                      ReferenceEquals(history.SelectedItem, olderCapture), "Notification did not restore the same older draft");

                Call(null, "RememberStartupCapture", newerCapture);
                Reopen("OnNotificationAreaOpen", null, EventArgs.Empty);
                Check(ReferenceEquals(history.SelectedItem, newerCapture), "Newest capture was not selected when last used");
                Call(window, "OpenImage", original, true, true);
                Call(window, "ShowSessionCapture", olderCapture, false);
                Reopen("OnLaunchRequest", "");
                Check(active.GetValue(window) is null && (string?)Type.GetProperty("CurrentGridImage", Flags)!.GetValue(window) == original,
                    "Shortcut replaced the last selected file with a capture");
                Call(window, "ShowSessionCapture", olderCapture, false);
                Reopen("OnNotificationAreaOpen", null, EventArgs.Empty);
                Check(active.GetValue(window) is null && (string?)Type.GetProperty("CurrentGridImage", Flags)!.GetValue(window) == original,
                    "Notification replaced the last selected file with a capture");
            }
            finally
            {
                foreach (var (key, value) in backups)
                {
                    if (value is string[] strings) settings.SetValue(key, strings, RegistryValueKind.MultiString);
                    else if (value is null) settings.DeleteValue(key, throwOnMissingValue: false);
                    else settings.SetValue(key, value);
                }
                Set(window, "selectedGalleryFolder", null);
            }
        }
    }

    private static void CheckImageFormats(MainWindow window, string folder)
    {
        string formatsFolder = Path.Combine(folder, "formats");
        Directory.CreateDirectory(formatsFolder);
        var image = Bitmap(64, 48, 32, 96, 224);
        var preferences = typeof(MainWindow).Assembly.GetType("IMGViewer.ViewerPreferences")!;
        var available = (string[])preferences.GetField("AvailableExtensions", Flags)!.GetValue(null)!;
        var enabledField = preferences.GetField("enabledExtensions", Flags)!;
        var enabled = enabledField.GetValue(null);
        enabledField.SetValue(null, new HashSet<string>(available, StringComparer.OrdinalIgnoreCase));
        try
        {
            foreach (string extension in available)
            {
                string path = Path.Combine(formatsFolder, "sample" + extension);
                if (extension == ".svg")
                    File.WriteAllText(path, "<svg xmlns='http://www.w3.org/2000/svg' width='64' height='48'><rect width='64' height='48' fill='#e06020'/></svg>");
                else
                    Call(null, "WritePhoto", image, path, true, false);

                Call(window, "OpenImage", path, true, false);
                var source = ((Image)Field(window, "Photo")!).Source as BitmapSource;
                Check((string?)Type.GetProperty("CurrentGridImage", Flags)!.GetValue(window) == path &&
                      source is { PixelWidth: 64, PixelHeight: 48 }, "IMGViewer did not open a real " + extension + " file");
            }
        }
        finally { enabledField.SetValue(null, enabled); }
    }
}
