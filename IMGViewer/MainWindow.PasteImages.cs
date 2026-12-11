using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace IMGViewer;
public partial class MainWindow
{
    private readonly Dictionary<int,Thumb> pastedImageBodies=[];
    private readonly Dictionary<string,Thumb> pastedImageCorners=[];
    private Border? pastedImageFrame;
    private System.Windows.Shapes.Line? pastedGuideX,pastedGuideY;
    private int selectedPastedImage=-1;
    private BitmapSource? pastedAdornerBase;
    private sealed record ImageFootprint(Rect Bounds);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, ImageFootprint> imageFootprints = new();
    private Vector pastedMoveDelta;
    private Point pastedMovePointer;
    private bool croppingPastedImage;
    private (int Index,StyledMarker Before,Thumb Thumb)? pastedImageGesture;
    private sealed record PastedTransformUndo(int Index,int Count,StyledMarker Before,StyledMarker After, BitmapSource? CanvasBefore=null, StyledMarker[]? MarksBefore=null, bool PixelEdit=false);
    private readonly Stack<PastedTransformUndo> pastedTransformUndo=[];
    private bool CanUndoPastedTransform=>pastedTransformUndo.TryPeek(out var state)&&markers.Count==state.Count&&state.Index<markers.Count&&ReferenceEquals(markers[state.Index],state.After);
    private sealed record PastedDeleteUndo(BitmapSource Photo,int Index,StyledMarker Removed,StyledMarker[] Remaining);
    private readonly Stack<PastedDeleteUndo> pastedDeleteUndo=[];
    private bool CanUndoPastedDelete=>pastedDeleteUndo.TryPeek(out var state)&&ReferenceEquals(Photo.Source,state.Photo)&&
        markers.Count==state.Remaining.Length&&markers.Select((mark,index)=>ReferenceEquals(mark,state.Remaining[index])).All(same=>same);
    private bool HasSelectedEditableMarker=>!IsFolderGridOpen&&selectedPastedImage>=0&&selectedPastedImage<markers.Count&&CanSelectMarker(markers[selectedPastedImage]);
    private bool DeleteSelectedPastedImage()
    {
        int index=selectedPastedImage;
        if(IsFolderGridOpen||pastedImageGesture is not null||index<0||index>=markers.Count||!CanSelectMarker(markers[index])||Photo.Source is not BitmapSource bitmap)return false;
        var removed=markers[index];markers.RemoveAt(index);
        if(pastedDeleteUndo.Count>=100)pastedDeleteUndo.Clear();
        pastedDeleteUndo.Push(new(bitmap,index,removed,markers.ToArray()));selectedPastedImage=-1;
        RefreshMarkerOverlay();UpdatePendingSaveIndicator();
        StatusText.Text="Elemento eliminado · Ctrl + Z para recuperarlo.";return true;
    }
    private void UndoPastedDelete()
    {
        if(!CanUndoPastedDelete)return;
        var state=pastedDeleteUndo.Pop();markers.Insert(state.Index,state.Removed);selectedPastedImage=state.Index;
        RefreshMarkerOverlay();UpdatePendingSaveIndicator();
        StatusText.Text="Elemento recuperado.";
    }
    private void PasteClipboardImage()
    {
        if(IsFolderGridOpen||Mouse.Captured is not null)return;
        try
        {
            var image=Clipboard.GetImage();
            if(image is null){StatusText.Text="El portapapeles no contiene una imagen.";return;}
            AddPastedImage(FrozenDraftBitmap(image));
        }
        catch(Exception ex) when(ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException or NotSupportedException)
        {StatusText.Text="No se pudo pegar la imagen. Inténtalo de nuevo.";}
    }
    private bool CanEditBaseImage => !IsFolderGridOpen && Photo.Source is BitmapSource bitmap &&
        (!imageFootprints.TryGetValue(bitmap, out var footprint) || footprint.Bounds.Width > 0);

    private void EditBaseImage()
    {
        if (!CanEditBaseImage || Photo.Source is not BitmapSource bitmap) return;
        EndInlineText(true);
        CancelInlineCrop();

        var bounds = new Rect(0, 0, bitmap.Width, bitmap.Height);
        BitmapSource layer = bitmap;
        if (imageFootprints.TryGetValue(bitmap, out var footprint))
        {
            bounds = footprint.Bounds;
            double sx = bitmap.PixelWidth / bitmap.Width, sy = bitmap.PixelHeight / bitmap.Height;
            int x = Math.Clamp((int)Math.Round(bounds.X * sx), 0, bitmap.PixelWidth - 1);
            int y = Math.Clamp((int)Math.Round(bounds.Y * sy), 0, bitmap.PixelHeight - 1);
            int width = Math.Clamp((int)Math.Round(bounds.Width * sx), 1, bitmap.PixelWidth - x);
            int height = Math.Clamp((int)Math.Round(bounds.Height * sy), 1, bitmap.PixelHeight - y);
            layer = new CroppedBitmap(bitmap, new Int32Rect(x, y, width, height));
            layer.Freeze();
        }

        var backing = new RenderTargetBitmap(bitmap.PixelWidth, bitmap.PixelHeight,
            bitmap.DpiX, bitmap.DpiY, PixelFormats.Pbgra32);
        backing.Freeze();
        imageFootprints.Add(backing, new ImageFootprint(new Rect(0, 0, 0, 0)));

        var previous = markers.ToArray();
        var geometry = new RectangleGeometry(bounds);
        geometry.Freeze();
        var baseLayer = new StyledMarker(geometry, Brushes.Transparent, 1, false,
            Patch: layer, PatchBounds: bounds, IsPastedImage: true);
        markers.Insert(0, baseLayer);
        pastedAdornerBase = backing;
        Photo.Source = backing;
        pastedTransformUndo.Push(new(0, markers.Count, baseLayer, baseLayer, bitmap, previous, hasPixelEdit));
        hasPixelEdit = true;
        SelectElementMoveTool();
        selectedPastedImage = 0;
        RefreshMarkerOverlay();
        UpdateMetadataFooter();
        UpdatePendingSaveIndicator();
        StatusText.Text = "Imagen original seleccionada · Arrastra para mover · Ctrl + esquina para recortar.";
    }

    private void AddPastedImage(BitmapSource image)
    {
        EndInlineText(true);CancelInlineCrop();SetSlideShowPlaying(false);
        if(Photo.Source is not BitmapSource bitmap)
        {
            RememberActiveCapture();activeCapture=null;
            OpenCapture(image);AddCaptureToHistory(DateTime.Now);
            SelectElementMoveTool();
            StatusText.Text="Imagen pegada como base · Ctrl + V añade otra imagen.";
            return;
        }
        double sx = bitmap.Width / bitmap.PixelWidth, sy = bitmap.Height / bitmap.PixelHeight;
        var bounds = new Rect(50 * sx, 50 * sy, image.PixelWidth * sx, image.PixelHeight * sy);
        var geometry=new RectangleGeometry(bounds);geometry.Freeze();
        markers.Add(new StyledMarker(geometry,Brushes.Transparent,1,false,Patch:image,PatchBounds:bounds,IsPastedImage:true));
        pastedAdornerBase=bitmap;selectedPastedImage=markers.Count-1;
        if (!CommitPastedPlacement(selectedPastedImage, before: null)) return;
        SelectElementMoveTool();RefreshMarkerOverlay();UpdatePendingSaveIndicator();
        StatusText.Text="Imagen pegada · Arrastra para mover · Esquinas para redimensionar · Ctrl + Z deshace.";
    }
    private bool HandlePastedImageDragKey(KeyEventArgs e)
    {
        if(pastedImageGesture is not { } gesture)return false;
        if(e.Key==Key.Escape)gesture.Thumb.CancelDrag();
        e.Handled=true;return true;
    }
    private bool IsPastedImageThumb(DependencyObject? source)=>GalleryAncestor<Thumb>(source) is { } thumb && PastedImagesCanvas.Children.Contains(thumb);
    private void UpdatePastedHitTesting()
    {
        if (PastedImagesCanvas is null || pastedImageGesture is not null) return;
        bool control = Keyboard.Modifiers == ModifierKeys.Control;
        bool crop = control && HasSelectedEditableMarker && markers[selectedPastedImage].IsPastedImage;
        PastedImagesCanvas.IsHitTestVisible = inlineText is null && activeMarkerTool is null && !panTool &&
            (Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift || crop);
        foreach (var body in pastedImageBodies.Values)
            body.IsHitTestVisible = !control;
    }
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);UpdatePastedHitTesting();
    }
    private void UpdatePastedImageAdorners()
    {
        if(PastedImagesCanvas is null)return;
        if(!ReferenceEquals(pastedAdornerBase,Photo.Source)){pastedAdornerBase=Photo.Source as BitmapSource;selectedPastedImage=-1;pastedTransformUndo.Clear();}
        int[] indices=markers.Select((mark,index)=>(mark,index)).Where(x=>CanSelectMarker(x.mark)).Select(x=>x.index).ToArray();
        bool visible=Photo.Source is BitmapSource && indices.Length>0 && !IsFolderGridOpen && !zenMode && !windowedMode.HasValue && Photo.ActualWidth>0 && Photo.ActualHeight>0;
        PastedImagesCanvas.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        if(!visible)return;
        if(!pastedImageBodies.Keys.SequenceEqual(indices))
        {
            PastedImagesCanvas.Children.Clear();pastedImageBodies.Clear();pastedImageCorners.Clear();layerRotationHandles.Clear();
            foreach(int index in indices)
            {
                int imageIndex=index;var body=NewPastedThumb(Cursors.SizeAll,"Seleccionar y mover elemento · Supr elimina");
                body.PreviewMouseLeftButtonDown+=(_,e)=>{
                    if(e.ClickCount==2&&imageIndex<markers.Count&&markers[imageIndex].Definition?.Kind==MarkerKind.Text)
                    {e.Handled=true;selectedPastedImage=imageIndex;EditSelectedText();}
                };
                body.DragStarted+=(_,_)=>BeginPastedImageGesture(imageIndex,body);
                body.DragDelta+=(_,_)=>MovePastedImageAt(imageIndex, Mouse.GetPosition(PhotoViewport));
                body.DragCompleted+=(_,args)=>CompletePastedImageGesture(args.Canceled);
                if(markers[imageIndex].IsPastedImage)AddPastedPlacementMenu(body,imageIndex);
                pastedImageBodies.Add(index,body);PastedImagesCanvas.Children.Add(body);
            }
            pastedGuideX=new System.Windows.Shapes.Line {Stroke=Brushes.DeepSkyBlue,StrokeThickness=1,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
            pastedGuideY=new System.Windows.Shapes.Line {Stroke=Brushes.DeepSkyBlue,StrokeThickness=1,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
            PastedImagesCanvas.Children.Add(pastedGuideX);PastedImagesCanvas.Children.Add(pastedGuideY);
            pastedImageFrame=new Border {BorderBrush=new SolidColorBrush(Color.FromRgb(66,165,255)),BorderThickness=new Thickness(1),IsHitTestVisible=false};PastedImagesCanvas.Children.Add(pastedImageFrame);
            foreach(string corner in new[]{"nw","ne","se","sw"})
            {
                string edge=corner;var handle=NewPastedThumb(edge is "nw" or "se"?Cursors.SizeNWSE:Cursors.SizeNESW,"Redimensionar elemento · Shift conserva proporciones");handle.Width=handle.Height=10;
                var visual=new FrameworkElementFactory(typeof(Border));visual.SetValue(Border.BackgroundProperty,Brushes.White);visual.SetValue(Border.BorderBrushProperty,Brushes.Black);visual.SetValue(Border.BorderThicknessProperty,new Thickness(1));handle.Template=new ControlTemplate(typeof(Thumb)){VisualTree=visual};
                handle.DragStarted+=(_,_)=> {
                    BeginPastedImageGesture(selectedPastedImage,handle);
                    croppingPastedImage = Keyboard.Modifiers == ModifierKeys.Control &&
                        pastedImageGesture?.Before.IsPastedImage == true;
                };
                handle.DragDelta+=(_,args)=> {
                    if (croppingPastedImage) CropPastedImageAt(edge, Mouse.GetPosition(PhotoViewport));
                    else ChangePastedImage(selectedPastedImage,edge,args.HorizontalChange,args.VerticalChange);
                };
                handle.DragCompleted+=(_,args)=>CompletePastedImageGesture(args.Canceled);
                pastedImageCorners.Add(corner,handle);PastedImagesCanvas.Children.Add(handle);
                CreateLayerRotationHandle(corner);
            }
        }
        if(!indices.Contains(selectedPastedImage)||activeMarkerTool is not null||panTool)selectedPastedImage=-1;
        foreach(var entry in pastedImageBodies)
        {
            ConfigureMarkerBody(entry.Value,markers[entry.Key]);
            PositionPastedControl(entry.Value,PastedImageViewBounds(EditableMarkerBounds(markers[entry.Key])));
        }
        bool selected=selectedPastedImage>=0;
        bool arrow=selected&&markers[selectedPastedImage].Definition?.Kind==MarkerKind.Arrow;
        pastedImageFrame!.Visibility=selected&&!arrow?Visibility.Visible:Visibility.Collapsed;
        foreach(var entry in pastedImageCorners)
        {
            entry.Value.Visibility=selected&&(!arrow||entry.Key is "nw" or "se")?Visibility.Visible:Visibility.Collapsed;
            entry.Value.Cursor=arrow?Cursors.Cross:entry.Key is "nw" or "se"?Cursors.SizeNWSE:Cursors.SizeNESW;
            string label=arrow?(entry.Key=="nw"?"Mover cola de la flecha":"Mover punta de la flecha"):selected&&markers[selectedPastedImage].IsPastedImage?"Redimensionar imagen · Ctrl + arrastrar recorta":"Redimensionar elemento · Shift conserva proporciones";
            entry.Value.ToolTip=label;System.Windows.Automation.AutomationProperties.SetName(entry.Value,label);
        }
        foreach (var handle in layerRotationHandles.Values)
            handle.Visibility = selected && markers[selectedPastedImage].IsPastedImage ? Visibility.Visible : Visibility.Collapsed;
        if(selected)
        {
            var bounds=PastedImageViewBounds(EditableMarkerBounds(markers[selectedPastedImage]));PositionPastedControl(pastedImageFrame,bounds);
            foreach(var entry in pastedImageCorners)
            {
                double x=entry.Key.Contains('w')?bounds.Left:bounds.Right,y=entry.Key.Contains('n')?bounds.Top:bounds.Bottom;
                if(arrow)
                {
                    var def=markers[selectedPastedImage].Definition!;
                    var point=ElementPoint(def,entry.Key=="nw"?def.Start:def.End);
                    var screen=Photo.TranslatePoint(new Point(point.X/((BitmapSource)Photo.Source).Width*Photo.ActualWidth,point.Y/((BitmapSource)Photo.Source).Height*Photo.ActualHeight),PhotoViewport);
                    x=screen.X;y=screen.Y;
                }
                Canvas.SetLeft(entry.Value,Math.Clamp(x-5,0,Math.Max(0,PhotoViewport.ActualWidth-10)));Canvas.SetTop(entry.Value,Math.Clamp(y-5,0,Math.Max(0,PhotoViewport.ActualHeight-10)));
                var rotationHandle = layerRotationHandles[entry.Key];
                double left = x + (entry.Key.Contains('w') ? -21 : 7);
                double top = y + (entry.Key.Contains('n') ? -21 : 7);
                Canvas.SetLeft(rotationHandle, left);
                Canvas.SetTop(rotationHandle, top);
            }
        }
        UpdatePastedGuides();UpdatePastedHitTesting();
    }
    private static bool CanSelectMarker(StyledMarker mark)=>mark.IsPastedImage||mark.Patch is null;
    private static Rect EditableMarkerBounds(StyledMarker mark)=>mark.IsPastedImage?mark.PatchBounds:mark.Geometry.Bounds;
    private static void ConfigureMarkerBody(Thumb body,StyledMarker mark)
    {
        bool image=mark.IsPastedImage;
        if(body.Resources["ElementImage"] is not bool current || current!=image)
        {
            FrameworkElementFactory visual;
            if(image)
            {
                visual=new FrameworkElementFactory(typeof(Border));
                visual.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
            }
            else
            {
                visual=new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
                visual.SetBinding(System.Windows.Shapes.Path.DataProperty,new System.Windows.Data.Binding("Tag"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});
                visual.SetValue(System.Windows.Shapes.Path.FillProperty,Brushes.Transparent);
                visual.SetValue(System.Windows.Shapes.Path.StrokeProperty,Brushes.Transparent);
                visual.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty,6.0);
                visual.SetValue(System.Windows.Shapes.Path.StretchProperty,Stretch.Fill);
            }
            body.Template=new ControlTemplate(typeof(Thumb)){VisualTree=visual};body.Resources["ElementImage"]=image;
        }
        body.Tag=image?null:mark.Geometry;
    }
    private static Thumb NewPastedThumb(Cursor cursor,string label)
    {
        var body=new Thumb {Cursor=cursor,ToolTip=label,Focusable=true};
        var visual=new FrameworkElementFactory(typeof(Border));visual.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background") {RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)});body.Background=Brushes.Transparent;body.Template=new ControlTemplate(typeof(Thumb)){VisualTree=visual};
        System.Windows.Automation.AutomationProperties.SetName(body,label);return body;
    }
    private static void PositionPastedControl(FrameworkElement control,Rect rect)
    {
        Canvas.SetLeft(control,rect.Left);Canvas.SetTop(control,rect.Top);control.Width=Math.Max(0,rect.Width);control.Height=Math.Max(0,rect.Height);
    }
    private Rect PastedImageViewBounds(Rect bounds)
    {
        var bitmap=(BitmapSource)Photo.Source;
        return Photo.TransformToAncestor(PhotoViewport).TransformBounds(new Rect(bounds.X/bitmap.Width*Photo.ActualWidth,bounds.Y/bitmap.Height*Photo.ActualHeight,bounds.Width/bitmap.Width*Photo.ActualWidth,bounds.Height/bitmap.Height*Photo.ActualHeight));
    }
    private void BeginPastedImageGesture(int index,Thumb thumb)
    {
        if(index<0||index>=markers.Count)return;
        pastedMoveDelta = default;
        croppingPastedImage = false;
        pastedMovePointer = Mouse.GetPosition(PhotoViewport);
        selectedPastedImage=index;pastedImageBodies[index].Background=ReferenceEquals(thumb,pastedImageBodies[index])&&markers[index].Patch is {} patch?new ImageBrush(patch) {Stretch=Stretch.Fill}:Brushes.Transparent;pastedImageGesture=(index,markers[index],thumb);Keyboard.Focus(this);UpdatePastedImageAdorners();UpdateCurveHandle();UpdateToolbarActions();SyncSelectedElementProperties();
    }
    private void MovePastedImageAt(int index, Point pointer)
    {
        // The thumb moves when it snaps. Measure pointer motion in the fixed viewport.
        Vector movement = pointer - pastedMovePointer;
        pastedMovePointer = pointer;
        if (movement.LengthSquared > 0)
            ChangePastedImage(index, null, movement.X, movement.Y);
    }

    private void CropPastedImageAt(string corner, Point pointer)
    {
        if (pastedImageGesture is not { } gesture || gesture.Index >= markers.Count ||
            gesture.Before.Patch is not { } source) return;

        Rect original = gesture.Before.PatchBounds;
        Rect screen = PastedImageViewBounds(original);
        if (screen.Width <= 0 || screen.Height <= 0) return;
        Vector delta = pointer - pastedMovePointer;
        int dx = (int)Math.Round(delta.X * source.PixelWidth / screen.Width);
        int dy = (int)Math.Round(delta.Y * source.PixelHeight / screen.Height);
        bool west = corner.Contains('w'), north = corner.Contains('n');
        int left = west ? Math.Clamp(dx, 0, source.PixelWidth - 1) : 0;
        int top = north ? Math.Clamp(dy, 0, source.PixelHeight - 1) : 0;
        int right = west ? source.PixelWidth : Math.Clamp(source.PixelWidth + dx, 1, source.PixelWidth);
        int bottom = north ? source.PixelHeight : Math.Clamp(source.PixelHeight + dy, 1, source.PixelHeight);

        if (left == 0 && top == 0 && right == source.PixelWidth && bottom == source.PixelHeight)
        {
            markers[gesture.Index] = gesture.Before;
        }
        else
        {
            double sx = original.Width / source.PixelWidth, sy = original.Height / source.PixelHeight;
            var bounds = new Rect(original.X + left * sx, original.Y + top * sy, (right - left) * sx, (bottom - top) * sy);
            var cropped = new CroppedBitmap(source, new Int32Rect(left, top, right - left, bottom - top));
            cropped.Freeze();
            var geometry = new RectangleGeometry(bounds);
            geometry.Freeze();
            markers[gesture.Index] = gesture.Before with { Patch = cropped, PatchBounds = bounds, Geometry = geometry };
        }
        RefreshMarkerOverlay();
    }

    private void ChangePastedImage(int index,string? corner,double horizontal,double vertical)
    {
        if(index<0||index>=markers.Count||Photo.Source is not BitmapSource bitmap)return;
        var view=PastedImageViewBounds(new Rect(0,0,bitmap.Width,bitmap.Height));if(view.Width<=0||view.Height<=0)return;
        double dx=horizontal*bitmap.Width/view.Width,dy=vertical*bitmap.Height/view.Height;
        var mark=markers[index];
        if(!mark.IsPastedImage)
        {
            var rect=EditableMarkerBounds(mark);
            if(corner is not null)
            {
                if(mark.Definition?.Kind==MarkerKind.Arrow)ResizeArrowEndpoint(index,corner=="nw",dx,dy);
                else ResizeMarker(index,corner,dx,dy);return;
            }
            dx=Math.Clamp(rect.X+dx,0,Math.Max(0,bitmap.Width-rect.Width))-rect.X;
            dy=Math.Clamp(rect.Y+dy,0,Math.Max(0,bitmap.Height-rect.Height))-rect.Y;
            if(Math.Abs(dx)+Math.Abs(dy)<0.000001)return;
            var origin=pastedImageGesture?.Before??mark;var originalBounds=EditableMarkerBounds(origin);
            double tx=rect.X+dx-originalBounds.X,ty=rect.Y+dy-originalBounds.Y;
            var movedGeometry=PreviewElementTransform(origin.Geometry,new TranslateTransform(tx,ty));
            var offset=new Vector(tx,ty);
            var curve=origin.Curve is {} c?new ArrowShape(c.Start+offset,c.End+offset,c.Control+offset):null;
            markers[index]=origin with {Geometry=movedGeometry,Curve=curve,Definition=origin.Definition is {} def?TransformDefinition(def,1,1,tx,ty):null};RefreshMarkerOverlay();return;
        }
        Rect bounds=mark.PatchBounds;
        if(corner is null)
        {
            if (pastedImageGesture is { } gesture && gesture.Index == index)
            {
                pastedMoveDelta += new Vector(dx, dy);
                bounds = gesture.Before.PatchBounds;
                bounds.Offset(pastedMoveDelta);
            }
            else bounds.Offset(dx, dy);

            Rect baseBounds = imageFootprints.TryGetValue(bitmap, out var footprint)
                ? footprint.Bounds : new Rect(0, 0, bitmap.Width, bitmap.Height);
            var targets = markers.Where((item, i) => i != index && item.IsPastedImage)
                .Select(item => item.PatchBounds).Prepend(baseBounds);
            double toleranceX = 8 * bitmap.Width / view.Width, toleranceY = 8 * bitmap.Height / view.Height;
            var joined = SnapPastedBounds(bounds, targets, toleranceX, toleranceY);
            bounds = AlignPastedToFrame(joined.Bounds, joined.Axis, new Rect(0, 0, bitmap.Width, bitmap.Height), baseBounds,
                toleranceX, toleranceY);
        }
        else
        {
            bool west=corner.Contains('w'),north=corner.Contains('n');double ratio=bounds.Width/bounds.Height;
            double anchorX=west?bounds.Right:bounds.Left,anchorY=north?bounds.Bottom:bounds.Top;
            double changeX=west?-dx:dx,changeY=(north?-dy:dy)*ratio;
            double change=Math.Abs(changeX)>=Math.Abs(changeY)?changeX:changeY;
            double maxWidth=16384*bitmap.Width/bitmap.PixelWidth;
            double width=Math.Clamp(bounds.Width+change,Math.Min(8*bitmap.Width/bitmap.PixelWidth,maxWidth),maxWidth),height=width/ratio;
            bounds=new Rect(west?anchorX-width:anchorX,north?anchorY-height:anchorY,width,height);
        }
        var geometry=new RectangleGeometry(bounds);geometry.Freeze();markers[index]=mark with {Geometry=geometry,PatchBounds=bounds};RefreshMarkerOverlay();
    }
    private static (Rect Bounds, Orientation? Axis) SnapPastedBounds(Rect bounds, IEnumerable<Rect> targets, double toleranceX, double toleranceY)
    {
        double? snapX = null, snapY = null;
        foreach (Rect target in targets)
        {
            if (bounds.Top < target.Bottom && bounds.Bottom > target.Top)
            {
                Consider(target.Right - bounds.Left, ref snapX, toleranceX);
                Consider(target.Left - bounds.Right, ref snapX, toleranceX);
            }

            if (bounds.Left < target.Right && bounds.Right > target.Left)
            {
                Consider(target.Bottom - bounds.Top, ref snapY, toleranceY);
                Consider(target.Top - bounds.Bottom, ref snapY, toleranceY);
            }
        }
        // Use one shared edge. A diagonal snap could pull the layer away from that edge.
        if (snapX is double x && (snapY is null || Math.Abs(x) / toleranceX <= Math.Abs(snapY.Value) / toleranceY))
            return (new Rect(bounds.X + x, bounds.Y, bounds.Width, bounds.Height), Orientation.Horizontal);
        if (snapY is double y)
            return (new Rect(bounds.X, bounds.Y + y, bounds.Width, bounds.Height), Orientation.Vertical);
        return (bounds, null);

        static void Consider(double delta, ref double? best, double tolerance)
        {
            if (Math.Abs(delta) <= tolerance && (best is null || Math.Abs(delta) < Math.Abs(best.Value)))
                best = delta;
        }
    }

    private static Rect AlignPastedToFrame(Rect joined, Orientation? axis, Rect frame, Rect photo, double toleranceX, double toleranceY)
    {
        // A join takes priority on its axis. The other axis can still align to the frame.
        double Align(double a, double b, double first, double last, double innerFirst, double innerLast, double tolerance)
        {
            double delta = new[] { first - a, last - b, innerFirst - a, innerLast - b }.MinBy(Math.Abs);
            return Math.Abs(delta) <= tolerance ? delta : 0;
        }

        double x = axis != Orientation.Horizontal
            ? Align(joined.Left, joined.Right, frame.Left, frame.Right, photo.Left, photo.Right, toleranceX) : 0;
        double y = axis != Orientation.Vertical
            ? Align(joined.Top, joined.Bottom, frame.Top, frame.Bottom, photo.Top, photo.Bottom, toleranceY) : 0;
        joined.Offset(x, y);
        return joined;
    }

    private void CompletePastedImageGesture(bool canceled)
    {
        if(pastedImageGesture is not { } gesture)return;pastedImageGesture=null;croppingPastedImage=false;
        if(gesture.Index>=markers.Count)return;
        pastedImageBodies[gesture.Index].Background=Brushes.Transparent;
        var after=markers[gesture.Index];
        if(!canceled&&!after.IsPastedImage&&!ReferenceEquals(after,gesture.Before))
        {
            var baked=Geometry.Combine(after.Geometry,Geometry.Empty,GeometryCombineMode.Union,null);baked.Freeze();
            after=after with {Geometry=baked};markers[gesture.Index]=after;
        }
        if(canceled)markers[gesture.Index]=gesture.Before;
        else if(!ReferenceEquals(after,gesture.Before))
        {
            if(pastedTransformUndo.Count>=100)pastedTransformUndo.Clear();
            if(after.IsPastedImage)CommitPastedPlacement(gesture.Index,gesture.Before);
            else pastedTransformUndo.Push(new(gesture.Index,markers.Count,gesture.Before,after));
        }
        RefreshMarkerOverlay();SyncSelectedElementProperties();UpdatePendingSaveIndicator();
    }
    private void UndoPastedTransform()
    {
        if(!CanUndoPastedTransform)return;
        var state=pastedTransformUndo.Pop();
        if(state.CanvasBefore is not null && state.MarksBefore is not null)
        {
            Photo.Source=state.CanvasBefore;pastedAdornerBase=state.CanvasBefore;
            markers.Clear();markers.AddRange(state.MarksBefore);hasPixelEdit=state.PixelEdit;
            ResetPhotoView();UpdateMetadataFooter();
        }
        else markers[state.Index]=state.Before;
        selectedPastedImage=state.Index;
        RefreshMarkerOverlay();UpdatePendingSaveIndicator();
    }
    private void UpdatePastedGuides()
    {
        if(pastedGuideX is null||pastedGuideY is null)return;
        pastedGuideX.Visibility=pastedGuideY.Visibility=Visibility.Collapsed;
        if(pastedImageGesture is not {} gesture||Photo.Source is not BitmapSource bitmap)return;
        var bounds = EditableMarkerBounds(markers[gesture.Index]);
        var frame = new Rect(0, 0, bitmap.Width, bitmap.Height);
        var targets = markers.Where((item, index) => index != gesture.Index && item.IsPastedImage)
            .Select(item => item.PatchBounds).Prepend(frame);
        if (imageFootprints.TryGetValue(bitmap, out var footprint))
            targets = targets.Prepend(footprint.Bounds);

        foreach (Rect target in targets)
        {
            Rect view = PastedImageViewBounds(target);
            if (pastedGuideX.Visibility != Visibility.Visible)
            {
                double? x = Touches(bounds.Left, bounds.Right, target.Left) ? view.Left :
                    Touches(bounds.Left, bounds.Right, target.Right) ? view.Right : null;
                if (x is double guideX)
                {
                    pastedGuideX.X1 = pastedGuideX.X2 = guideX;
                    pastedGuideX.Y1 = 0;
                    pastedGuideX.Y2 = PhotoViewport.ActualHeight;
                    pastedGuideX.Visibility = Visibility.Visible;
                }
            }
            if (pastedGuideY.Visibility != Visibility.Visible)
            {
                double? y = Touches(bounds.Top, bounds.Bottom, target.Top) ? view.Top :
                    Touches(bounds.Top, bounds.Bottom, target.Bottom) ? view.Bottom : null;
                if (y is double guideY)
                {
                    pastedGuideY.Y1 = pastedGuideY.Y2 = guideY;
                    pastedGuideY.X1 = 0;
                    pastedGuideY.X2 = PhotoViewport.ActualWidth;
                    pastedGuideY.Visibility = Visibility.Visible;
                }
            }
        }

        static bool Touches(double first, double last, double edge) =>
            Math.Abs(first - edge) < 0.001 || Math.Abs(last - edge) < 0.001;
    }
    private void AddPastedPlacementMenu(Thumb body,int index)
    {
        var menu=new ContextMenu();
        foreach(var pair in new[]{("Colocar a la derecha","right"),("Colocar a la izquierda","left"),("Colocar arriba","top"),("Colocar abajo","bottom")})
        {
            var item=new MenuItem {Header=pair.Item1};string side=pair.Item2;
            item.Click+=(_,_)=>PlacePastedImage(index,side);menu.Items.Add(item);
        }
        body.ContextMenu=menu;
    }
    private void PlacePastedImage(int index,string side)
    {
        if(Photo.Source is not BitmapSource bitmap||index<0||index>=markers.Count)return;
        CancelInlineCrop();var before=markers[index];var bounds=before.PatchBounds;
        bounds.Location=side switch {
            "left"=>new Point(-bounds.Width,0),"top"=>new Point(0,-bounds.Height),
            "bottom"=>new Point(0,bitmap.Height),_=>new Point(bitmap.Width,0)};
        var geometry=new RectangleGeometry(bounds);geometry.Freeze();
        markers[index]=before with {Geometry=geometry,PatchBounds=bounds};selectedPastedImage=index;
        CommitPastedPlacement(index,before);RefreshMarkerOverlay();UpdatePendingSaveIndicator();
    }
    private bool CommitPastedPlacement(int index,StyledMarker? before)
    {
        var bitmap=(BitmapSource)Photo.Source;
        bool hasFootprint = imageFootprints.TryGetValue(bitmap, out var footprint);
        Rect baseBounds = footprint?.Bounds ?? new Rect(0, 0, bitmap.Width, bitmap.Height);
        Rect union = baseBounds.Width == 0 ? Rect.Empty : baseBounds;
        foreach (var mark in markers)
        {
            if (mark.IsPastedImage)
                union.Union(mark.PatchBounds);
            else if (hasFootprint)
            {
                // Include the actual drawing bounds so trimming preserves outlines and shadows.
                var annotation = new DrawingVisual();
                using (var drawing = annotation.RenderOpen()) DrawStyledMark(drawing, mark);
                union.Union(annotation.ContentBounds);
            }
        }

        double sx=bitmap.PixelWidth/bitmap.Width,sy=bitmap.PixelHeight/bitmap.Height;
        double left=Math.Floor(union.Left*sx+0.0001)/sx,top=Math.Floor(union.Top*sy+0.0001)/sy;
        int width=(int)Math.Ceiling((union.Right-left)*sx-0.0001),height=(int)Math.Ceiling((union.Bottom-top)*sy-0.0001);
        if(width>16384||height>16384||(long)width*height>64000000)
        {
            if (before is null) { markers.RemoveAt(index); selectedPastedImage = -1; }
            else markers[index] = before;
            StatusText.Text="El lienzo supera el límite de 64 megapíxeles o 16384 píxeles por lado.";return false;
        }
        if(left==0&&top==0&&width==bitmap.PixelWidth&&height==bitmap.PixelHeight)
        {if (before is not null) pastedTransformUndo.Push(new(index,markers.Count,before,markers[index]));return true;}
        var previous = before is null ? markers.Take(index).ToArray() : markers.ToArray();
        if (before is not null) previous[index] = before;
        bool oldEdit = hasPixelEdit;
        var visual=new DrawingVisual();
        using(var drawing=visual.RenderOpen())drawing.DrawImage(bitmap,new Rect(-left,-top,bitmap.Width,bitmap.Height));
        var resized=new RenderTargetBitmap(width,height,bitmap.DpiX,bitmap.DpiY,PixelFormats.Pbgra32);resized.Render(visual);resized.Freeze();
        var offset=new Vector(-left,-top);
        for(int i=0;i<markers.Count;i++)
        {
            var mark=markers[i];var geometry=PathGeometry.CreateFromGeometry(mark.Geometry).Clone();
            var transforms=new TransformGroup();transforms.Children.Add(geometry.Transform);transforms.Children.Add(new TranslateTransform(offset.X,offset.Y));geometry.Transform=transforms;geometry.Freeze();
            var bounds=mark.PatchBounds;if(mark.Patch is not null)bounds.Offset(offset);
            var curve=mark.Curve is {} c?new ArrowShape(c.Start+offset,c.End+offset,c.Control+offset):null;
            markers[i]=mark with {Geometry=geometry,PatchBounds=bounds,Curve=curve,Definition=mark.Definition is {} def?TransformDefinition(def,1,1,offset.X,offset.Y):null};
        }
        baseBounds.Offset(offset);
        imageFootprints.Add(resized, new ImageFootprint(baseBounds));
        bool restoreCropFrame = inlineCropBitmap is not null && !inlineCropPending;
        Photo.Source=resized;pastedAdornerBase=resized;hasPixelEdit=true;
        pastedTransformUndo.Push(new(index,markers.Count,before ?? markers[index],markers[index],bitmap,previous,oldEdit));
        ResetPhotoView();UpdateMetadataFooter();
        if (restoreCropFrame) EnableInlineCrop();
        StatusText.Text="Lienzo ajustado · Ctrl + Z deshace la colocación y el tamaño.";
        return true;
    }
}
