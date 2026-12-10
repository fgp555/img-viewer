using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
namespace IMGViewer;
public partial class MainWindow
{
    private bool TryResetImageWithEscape(KeyEventArgs e)
    {
        if (e.Key != Key.Escape || Keyboard.Modifiers != ModifierKeys.None || IsFolderGridOpen ||
            markerDrag.HasValue || (inlineText is null && Keyboard.FocusedElement is TextBoxBase) ||
            Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true } ||
            MainMenu.IsKeyboardFocusWithin || MainMenu.Items.OfType<MenuItem>().Any(item => item.IsSubmenuOpen) ||
            Workspace.ContextMenu?.IsOpen == true ||
            (!HasPendingChanges && inlineText is null && inlineCropBitmap is null)) return false;

        e.Handled = true;
        if (e.IsRepeat) return true;

        EndInlineText(false);
        if (HasPendingChanges)
        {
            DiscardPendingChanges();
        }
        else if (inlineCropBitmap is not null)
        {
            CancelInlineCrop();
            if (KeepCaptureCropFrame) EnableInlineCrop();
            StatusText.Text = string.Empty;
        }
        return true;
    }

    private bool TryExitZenWithEscape(KeyEventArgs e)
    {
        if (!zenMode || e.Key != Key.Escape || Keyboard.Modifiers != ModifierKeys.None ||
            Keyboard.FocusedElement is TextBoxBase or ComboBox || markerDrag.HasValue ||
            inlineCropHandles.Any(handle => handle.IsMouseCaptured) ||
            MainMenu.Items.OfType<MenuItem>().Any(item => item.IsSubmenuOpen) || Workspace.ContextMenu?.IsOpen == true) return false;
        e.Handled = true;
        if (!e.IsRepeat) SetZenMode(false);
        return true;
    }
}
