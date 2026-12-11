using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IMGViewer;

public partial class MainWindow
{
    private readonly Dictionary<string, Thumb> layerRotationHandles = [];
    private Cursor? layerRotationCursor;
    private Point? layerRotationCenter;
    private double layerRotationAngle;

    private Cursor GetLayerRotationCursor()
    {
        if (layerRotationCursor is not null) return layerRotationCursor;
        var resource = Application.GetResourceStream(new Uri("/IMGViewer;component/RotateLayer.cur", UriKind.Relative));
        if (resource is null) return Cursors.Cross;
        using var stream = resource.Stream;
        return layerRotationCursor = new Cursor(stream);
    }

    private void CreateLayerRotationHandle(string corner)
    {
        var handle = NewPastedThumb(GetLayerRotationCursor(), "Girar capa · Arrastra alrededor de su centro");
        handle.Width = handle.Height = 14;
        handle.Visibility = Visibility.Collapsed;
        handle.DragStarted += (_, _) =>
        {
            if (!HasSelectedEditableMarker || !markers[selectedPastedImage].IsPastedImage) return;
            BeginPastedImageGesture(selectedPastedImage, handle);
            Rect bounds = PastedImageViewBounds(markers[selectedPastedImage].PatchBounds);
            layerRotationCenter = CenterOfLayer(bounds);
            layerRotationAngle = 0;
        };
        handle.DragDelta += (_, _) =>
        {
            if (layerRotationCenter is not Point center) return;
            Vector start = pastedMovePointer - center;
            Vector end = Mouse.GetPosition(PhotoViewport) - center;
            if (start.LengthSquared == 0 || end.LengthSquared == 0) return;
            layerRotationAngle = Vector.AngleBetween(start, end);
            RefreshMarkerOverlay();
        };
        handle.DragCompleted += (_, args) =>
        {
            try
            {
                if (!args.Canceled) CommitLayerRotation();
            }
            finally
            {
                layerRotationCenter = null;
                layerRotationAngle = 0;
                CompletePastedImageGesture(args.Canceled);
            }
        };
        layerRotationHandles.Add(corner, handle);
        PastedImagesCanvas.Children.Add(handle);
    }

    private static Point CenterOfLayer(Rect bounds) =>
        new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

    private void DrawLayerRotationPreview(DrawingContext drawing, StyledMarker marker)
    {
        Point center = CenterOfLayer(marker.PatchBounds);
        drawing.PushTransform(new RotateTransform(layerRotationAngle, center.X, center.Y));
        DrawStyledMark(drawing, marker);
        drawing.Pop();
    }

    private void CommitLayerRotation()
    {
        if (layerRotationCenter is null || pastedImageGesture is not { } gesture ||
            gesture.Before.Patch is not { } source || Photo.Source is not BitmapSource canvas ||
            Math.Abs(layerRotationAngle) < 0.01) return;

        Rect bounds = gesture.Before.PatchBounds;
        Point center = CenterOfLayer(bounds);
        var rotation = new RotateTransform(layerRotationAngle, center.X, center.Y);
        Rect rotated = rotation.TransformBounds(bounds);
        double sx = canvas.PixelWidth / canvas.Width, sy = canvas.PixelHeight / canvas.Height;
        int width = Math.Max(1, (int)Math.Ceiling(rotated.Width * sx - 0.0001));
        int height = Math.Max(1, (int)Math.Ceiling(rotated.Height * sy - 0.0001));
        if (width > 16384 || height > 16384 || (long)width * height > 64000000)
        {
            StatusText.Text = "La capa girada supera el tamaño máximo.";
            return;
        }

        rotated = new Rect(center.X - width / sx / 2, center.Y - height / sy / 2, width / sx, height / sy);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.PushTransform(new TranslateTransform(-rotated.X, -rotated.Y));
            drawing.PushTransform(rotation);
            drawing.DrawImage(source, bounds);
            drawing.Pop();
            drawing.Pop();
        }

        var image = new RenderTargetBitmap(width, height, canvas.DpiX, canvas.DpiY, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        var geometry = new RectangleGeometry(rotated);
        geometry.Freeze();
        markers[gesture.Index] = gesture.Before with { Patch = image, PatchBounds = rotated, Geometry = geometry };
    }
}
