using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IMGViewer;

public partial class MainWindow
{
    private readonly Dictionary<string, Thumb> cropRotationHandles = [];
    private Thumb? activeCropRotationHandle;
    private Vector cropRotationStart;
    private Point cropRotationCenter;

    private void CreateCropRotationHandle(string corner)
    {
        var handle = NewPastedThumb(GetLayerRotationCursor(), "Girar imagen · Arrastra alrededor del centro");
        handle.Width = handle.Height = 14;
        handle.DragStarted += (_, _) =>
        {
            EndInlineText(true);
            Keyboard.Focus(this);
            cropRotationCenter = CenterOfLayer(InlineCropViewBounds(inlineCropBounds));
            cropRotationStart = Mouse.GetPosition(PhotoViewport) - cropRotationCenter;
            if (cropRotationStart.LengthSquared > 0) activeCropRotationHandle = handle;
        };
        handle.DragDelta += (_, _) =>
        {
            if (activeCropRotationHandle != handle) return;
            Vector direction = Mouse.GetPosition(PhotoViewport) - cropRotationCenter;
            if (direction.LengthSquared > 0)
                PhotoCropRotation.Angle = Vector.AngleBetween(cropRotationStart, direction);
        };
        handle.DragCompleted += (_, args) =>
        {
            if (activeCropRotationHandle != handle) return;
            activeCropRotationHandle = null;
            double angle = PhotoCropRotation.Angle;
            PhotoCropRotation.Angle = 0;
            if (!args.Canceled) ApplyCropRotation(angle);
        };
        cropRotationHandles.Add(corner, handle);
        InlineCropCanvas.Children.Add(handle);
    }

    private void PositionCropRotationHandles(Rect frame)
    {
        foreach (var (corner, handle) in cropRotationHandles)
        {
            bool west = corner.Contains('w'), north = corner.Contains('n');
            double x = west ? frame.Left - 20 : frame.Right + 6;
            double y = north ? frame.Top - 20 : frame.Bottom + 6;
            handle.Visibility = !inlineCropPending && x >= 0 && y >= 0 &&
                x + handle.Width <= PhotoViewport.ActualWidth && y + handle.Height <= PhotoViewport.ActualHeight
                ? Visibility.Visible : Visibility.Collapsed;
            Canvas.SetLeft(handle, x);
            Canvas.SetTop(handle, y);
        }
    }

    private void ApplyCropRotation(double angle)
    {
        if (inlineCropPending || Math.Abs(angle) < 0.01 ||
            Photo.Source is not BitmapSource bitmap || !ReferenceEquals(inlineCropBitmap, bitmap)) return;

        var bounds = new Rect(0, 0, bitmap.Width, bitmap.Height);
        Point center = CenterOfLayer(bounds);
        var rotation = new RotateTransform(angle, center.X, center.Y);
        Rect rotated = rotation.TransformBounds(bounds);
        int width = (int)Math.Ceiling(rotated.Width * bitmap.PixelWidth / bitmap.Width - 0.0001);
        int height = (int)Math.Ceiling(rotated.Height * bitmap.PixelHeight / bitmap.Height - 0.0001);
        if (width > 16384 || height > 16384 || (long)width * height > 64000000)
        {
            StatusText.Text = "La imagen girada supera el tamaño máximo.";
            return;
        }

        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.PushTransform(new TranslateTransform(-rotated.X, -rotated.Y));
            drawing.PushTransform(rotation);
            drawing.DrawImage(FlattenMarkers(bitmap), bounds);
            drawing.Pop();
            drawing.Pop();
        }

        var result = new RenderTargetBitmap(width, height, bitmap.DpiX, bitmap.DpiY, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        var undo = new CropUndoState(result, bitmap, rotationBasePhoto, rotationDegrees, hasPixelEdit, markers.ToArray());
        if (!CanUndoCrop) cropUndo.Clear();
        CancelInlineCrop();
        preserveCropUndo = true;
        try { ApplyPixelEdit(result); }
        finally { preserveCropUndo = false; }
        cropUndo.Push(undo);
        EnableInlineCrop();
        UpdatePendingSaveIndicator();
        RememberActiveCapture();
        StatusText.Text = "Imagen girada · Ctrl + Z deshace el giro.";
    }
}
