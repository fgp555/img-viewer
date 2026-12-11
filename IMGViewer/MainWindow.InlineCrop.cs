using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
namespace IMGViewer;
public partial class MainWindow
{
    private sealed record CropUndoState(BitmapSource Result, BitmapSource Before, BitmapSource? RotationBase, int Rotation, bool PixelEdit, StyledMarker[] Marks);
    private readonly Stack<CropUndoState> cropUndo = new();
    private bool preserveCropUndo;
    private bool CanUndoCrop => cropUndo.TryPeek(out var state) && ReferenceEquals(Photo.Source,state.Result);
    private void UndoCrop()
    {
        if (!CanUndoCrop) return;
        var state=cropUndo.Pop(); CancelInlineCrop();
        markers.Clear(); markers.AddRange(state.Marks);
        Photo.Source=state.Before; rotationBasePhoto=state.RotationBase;
        hasPixelEdit=state.PixelEdit; rotationDegrees=state.Rotation;
        ResetPhotoView(); RefreshMarkerOverlay(); UpdateMetadataFooter(); UpdatePendingSaveIndicator(); RememberActiveCapture();
        StatusText.Text="Recorte deshecho.";
    }
    private void PreviewGestureCrop()
    {
        UpdateInlineCropAdorners();
        StatusText.Text = KeepCaptureCropFrame ? "Ajusta el recorte · Enter acepta · Esc descarta los cambios." : "Ajusta el recorte · Enter acepta · Esc cancela.";
        Keyboard.Focus(this);
    }
    private BitmapSource? inlineCropBitmap;
    private Rect inlineCropBounds;
    private bool inlineCropPending;
    private readonly List<Thumb> inlineCropHandles=[];
    private System.Windows.Shapes.Path? inlineCropMask;
    private Rectangle? inlineCropOutline;
    private Border? inlineCropActions;
    private Point? cropActionsPosition;
    private void CropButton_Click(object sender,RoutedEventArgs e)
    {
        if(inlineCropBitmap is null) EnableInlineCrop(); else CancelInlineCrop();
    }
    private void EnableInlineCrop()
    {
        if(Photo.Source is not BitmapSource bitmap || IsFolderGridOpen) return;
        SetSlideShowPlaying(false);
        cropActionsPosition=null;
        inlineCropBitmap=bitmap;
        inlineCropBounds=new Rect(0,0,bitmap.PixelWidth,bitmap.PixelHeight);
        inlineCropPending=false;
        if(inlineCropMask is null)
        {
            inlineCropMask=new System.Windows.Shapes.Path { Fill=new SolidColorBrush(Color.FromArgb(145,0,0,0)), IsHitTestVisible=false };
            inlineCropOutline=new Rectangle { Stroke=Brushes.White, StrokeThickness=1, IsHitTestVisible=false };
            InlineCropCanvas.Children.Add(inlineCropMask); InlineCropCanvas.Children.Add(inlineCropOutline);
            foreach(string edge in new[]{"nw","n","ne","e","se","s","sw","w"})
            {
                var handle=new Thumb { Width=10,Height=10,Tag=edge,Cursor=edge is "n" or "s"?Cursors.SizeNS:edge is "w" or "e"?Cursors.SizeWE:edge is "nw" or "se"?Cursors.SizeNWSE:Cursors.SizeNESW, ToolTip="Arrastra para recortar · Enter acepta", Focusable=true };
                var border=new FrameworkElementFactory(typeof(Border));
                border.SetValue(Border.BackgroundProperty,Brushes.White); border.SetValue(Border.BorderBrushProperty,Brushes.Black); border.SetValue(Border.BorderThicknessProperty,new Thickness(1));
                handle.Template=new ControlTemplate(typeof(Thumb)) { VisualTree=border };
                System.Windows.Automation.AutomationProperties.SetName(handle,"Recortar borde "+edge);
                handle.DragStarted+=(_,_)=>{ EndInlineText(true); Keyboard.Focus(this); };
                handle.DragDelta+=InlineCrop_DragDelta;
                handle.DragCompleted+=InlineCrop_DragCompleted;
                InlineCropCanvas.Children.Add(handle); inlineCropHandles.Add(handle);
                if (edge.Length == 2) CreateCropRotationHandle(edge);
            }
        }
        if(inlineCropActions is null)
        {
            var buttons=new StackPanel {Orientation=Orientation.Horizontal};
            var grip=new Thumb {Width=20,Height=32,Cursor=Cursors.SizeAll,ToolTip="Mover botones de recorte",Focusable=true};
            System.Windows.Automation.AutomationProperties.SetName(grip,"Mover botones de recorte");
            var gripVisual=new FrameworkElementFactory(typeof(TextBlock));
            gripVisual.SetValue(TextBlock.TextProperty,"\uE784");
            gripVisual.SetValue(TextBlock.FontFamilyProperty,new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"));
            gripVisual.SetValue(TextBlock.ForegroundProperty,Brushes.LightGray);
            gripVisual.SetValue(TextBlock.HorizontalAlignmentProperty,HorizontalAlignment.Center);
            gripVisual.SetValue(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center);
            grip.Template=new ControlTemplate(typeof(Thumb)){VisualTree=gripVisual};
            grip.DragDelta+=(_,e)=>{MoveCropActions(e.HorizontalChange,e.VerticalChange);e.Handled=true;};
            grip.DragStarted+=(_,_)=>Keyboard.Focus(this);
            buttons.Children.Add(grip);

            Button Action(string glyph,string label,Action execute)
            {
                var button=new Button {Style=(Style)FindResource("FloatingButton"),Width=32,Height=32,ToolTip=label,
                    Content=new TextBlock {Style=(Style)FindResource("FluentIcon"),Text=glyph,FontSize=16}};
                System.Windows.Automation.AutomationProperties.SetName(button,label);
                button.Click+=(_,_)=>execute();buttons.Children.Add(button);return button;
            }
            Action("\uE73E","Aceptar recorte · Enter",ApplyInlineCrop);
            Action("\uE711","Cancelar recorte",CancelInlineCrop);
            inlineCropActions=new Border {Background=new SolidColorBrush(Color.FromRgb(32,35,36)),BorderBrush=new SolidColorBrush(Color.FromRgb(62,62,62)),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),Padding=new Thickness(3),Child=buttons};
            Panel.SetZIndex(inlineCropActions,10);InlineCropCanvas.Children.Add(inlineCropActions);
        }
        UpdateInlineCropAdorners();
    }
    private void InlineCrop_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if(inlineCropBitmap is not { } bitmap) return;
        if(e.Canceled)
        {
            inlineCropBounds = new Rect(0,0,bitmap.PixelWidth,bitmap.PixelHeight);
            inlineCropPending = false;
            UpdateInlineCropAdorners();
            return;
        }
        if(!inlineCropPending) return;
        UpdateInlineCropAdorners();
        StatusText.Text = KeepCaptureCropFrame ? "Ajusta el recorte · Enter acepta · Esc descarta los cambios." : "Ajusta el recorte · Enter acepta · Esc cancela.";
    }

    private Rect InlineCropViewBounds(Rect pixels)
    {
        var bitmap=inlineCropBitmap!;
        var photoRect=new Rect(pixels.X/bitmap.PixelWidth*Photo.ActualWidth,pixels.Y/bitmap.PixelHeight*Photo.ActualHeight,
            pixels.Width/bitmap.PixelWidth*Photo.ActualWidth,pixels.Height/bitmap.PixelHeight*Photo.ActualHeight);
        return Photo.TransformToAncestor(PhotoViewport).TransformBounds(photoRect);
    }
    private void InlineCrop_DragDelta(object sender,DragDeltaEventArgs e)
    {
        if(inlineCropBitmap is not { } bitmap || sender is not Thumb { Tag:string edge }) return;
        Rect full=InlineCropViewBounds(new Rect(0,0,bitmap.PixelWidth,bitmap.PixelHeight));
        if(full.Width<=0 || full.Height<=0) return;
        double dx=e.HorizontalChange*bitmap.PixelWidth/full.Width, dy=e.VerticalChange*bitmap.PixelHeight/full.Height;
        double left=inlineCropBounds.Left,top=inlineCropBounds.Top,right=inlineCropBounds.Right,bottom=inlineCropBounds.Bottom;
        if(edge.Contains('w')) left=Math.Clamp(left+dx,0,right-1);
        if(edge.Contains('e')) right=Math.Clamp(right+dx,left+1,bitmap.PixelWidth);
        if(edge.Contains('n')) top=Math.Clamp(top+dy,0,bottom-1);
        if(edge.Contains('s')) bottom=Math.Clamp(bottom+dy,top+1,bitmap.PixelHeight);
        inlineCropBounds=new Rect(left,top,right-left,bottom-top);
        inlineCropPending=left>0.01 || top>0.01 || right<bitmap.PixelWidth-0.01 || bottom<bitmap.PixelHeight-0.01;
        UpdateInlineCropAdorners(); e.Handled=true;
    }
    private void UpdateInlineCropAdorners()
    {
        if(InlineCropCanvas is null) return;
        if(inlineCropBitmap is not null && !ReferenceEquals(Photo.Source,inlineCropBitmap)) { CancelInlineCrop(); return; }
        bool visible=inlineCropBitmap is not null && !IsFolderGridOpen && Photo.ActualWidth>0 && Photo.ActualHeight>0;
        InlineCropCanvas.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        CropButton.Background = inlineCropBitmap is null ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(52,54,55));

        if(!visible || inlineCropMask is null || inlineCropOutline is null || activeCropRotationHandle is not null) return;
        Rect rect=InlineCropViewBounds(inlineCropBounds);
        PositionCropRotationHandles(rect);
        Rect full=InlineCropViewBounds(new Rect(0,0,inlineCropBitmap!.PixelWidth,inlineCropBitmap.PixelHeight));
        inlineCropMask.Data=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(full),new RectangleGeometry(rect));
        Canvas.SetLeft(inlineCropOutline,rect.Left); Canvas.SetTop(inlineCropOutline,rect.Top);
        inlineCropOutline.Width=rect.Width; inlineCropOutline.Height=rect.Height;
        if(inlineCropActions is not null)
        {
            const double width=92,height=40;
            var position=cropActionsPosition??new Point(PhotoViewport.ActualWidth-width-12,PhotoViewport.ActualHeight-height-12);
            position=ClampCropActions(position,PhotoViewport.ActualWidth,PhotoViewport.ActualHeight);
            if(cropActionsPosition.HasValue)cropActionsPosition=position;
            Canvas.SetLeft(inlineCropActions,position.X);Canvas.SetTop(inlineCropActions,position.Y);
        }
        foreach(var handle in inlineCropHandles)
        {
            string edge=(string)handle.Tag;
            double x=edge.Contains('w')?rect.Left:edge.Contains('e')?rect.Right:rect.Left+rect.Width/2;
            double y=edge.Contains('n')?rect.Top:edge.Contains('s')?rect.Bottom:rect.Top+rect.Height/2;
            // Keep the entire grip reachable when the image meets the viewport edge.
            Canvas.SetLeft(handle,Math.Clamp(x-5,0,Math.Max(0,PhotoViewport.ActualWidth-10)));
            Canvas.SetTop(handle,Math.Clamp(y-5,0,Math.Max(0,PhotoViewport.ActualHeight-10)));
        }
    }
    private static Point ClampCropActions(Point position,double width,double height)=>new(
        Math.Clamp(position.X,0,Math.Max(0,width-92)),Math.Clamp(position.Y,0,Math.Max(0,height-40)));
    private void MoveCropActions(double dx,double dy)
    {
        if(inlineCropActions is null||inlineCropBitmap is null)return;
        var origin=cropActionsPosition??new Point(Canvas.GetLeft(inlineCropActions),Canvas.GetTop(inlineCropActions));
        cropActionsPosition=ClampCropActions(new Point(origin.X+dx,origin.Y+dy),PhotoViewport.ActualWidth,PhotoViewport.ActualHeight);
        Canvas.SetLeft(inlineCropActions,cropActionsPosition.Value.X);Canvas.SetTop(inlineCropActions,cropActionsPosition.Value.Y);
    }
    private bool KeepCaptureCropFrame => historyView && !cloudView && activeCapture is not null;

    private bool HandleInlineCropKey(KeyEventArgs e)
    {
        if (inlineCropBitmap is null || IsFolderGridOpen || MainMenu.IsKeyboardFocusWithin ||
            Workspace.ContextMenu?.IsOpen == true) return false;

        if (Keyboard.FocusedElement is TextBoxBase or ComboBox) return false;
        if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.None) { e.Handled=true; ApplyInlineCrop(); return true; }
        return false;
    }

    private void CancelInlineCrop()
    {
        var rotationHandle = activeCropRotationHandle;
        activeCropRotationHandle = null;
        if (PhotoCropRotation is not null) PhotoCropRotation.Angle = 0;
        rotationHandle?.CancelDrag();
        inlineCropOutline?.BeginAnimation(OpacityProperty,null);
        inlineCropBitmap=null; inlineCropPending=false;
        if(CropButton is not null) CropButton.ClearValue(BackgroundProperty);
        foreach(var handle in inlineCropHandles) if(handle.IsMouseCaptured) handle.ReleaseMouseCapture();
        if(InlineCropCanvas is not null) InlineCropCanvas.Visibility=Visibility.Collapsed;

    }
    private CroppedBitmap RenderInlineCrop(BitmapSource bitmap)
    {
        int left=Math.Clamp((int)Math.Floor(inlineCropBounds.Left),0,bitmap.PixelWidth-1);
        int top=Math.Clamp((int)Math.Floor(inlineCropBounds.Top),0,bitmap.PixelHeight-1);
        int right=Math.Clamp((int)Math.Ceiling(inlineCropBounds.Right),left+1,bitmap.PixelWidth);
        int bottom=Math.Clamp((int)Math.Ceiling(inlineCropBounds.Bottom),top+1,bitmap.PixelHeight);
        var result = new CroppedBitmap(FlattenMarkers(bitmap), new Int32Rect(left, top, right - left, bottom - top));
        result.Freeze();
        return result;
    }

    private void ApplyInlineCrop()
    {
        if(inlineCropBitmap is not { } bitmap) return;
        if(!inlineCropPending) { if (!KeepCaptureCropFrame) CancelInlineCrop(); return; }
        EndInlineText(true);
        try
        {
            var result = RenderInlineCrop(bitmap);
            var undo=new CropUndoState(result,bitmap,rotationBasePhoto,rotationDegrees,hasPixelEdit,markers.ToArray());
            if(!CanUndoCrop) cropUndo.Clear();
            CancelInlineCrop();
            preserveCropUndo=true;
            try {ApplyPixelEdit(result);} finally {preserveCropUndo=false;}
            // Bound retained image memory while allowing consecutive crops to be undone.
            if(cropUndo.Count>=10) {var recent=cropUndo.Take(9).Reverse().ToArray();cropUndo.Clear();foreach(var entry in recent)cropUndo.Push(entry);}
            cropUndo.Push(undo); UpdatePendingSaveIndicator(); RememberActiveCapture();
            if (KeepCaptureCropFrame) EnableInlineCrop();
            StatusText.Text="Recorte aplicado · Ctrl + C copia · Ctrl + S guarda.";
        }
        catch(Exception ex) when(ex is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        { StatusText.Text="No se pudo aplicar el recorte."; }
    }
}
