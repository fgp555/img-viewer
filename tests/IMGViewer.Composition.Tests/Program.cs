using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IMGViewer;
internal static partial class Program
{
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
    private static readonly Type Type=typeof(MainWindow);
    private static int checks;
    private static object? Call(MainWindow? window,string name,params object?[] args)=>Type.GetMethod(name,Flags)!.Invoke(window,args);
    private static object? Field(MainWindow window,string name)=>Type.GetField(name,Flags)!.GetValue(window);
    private static void Set(MainWindow window,string name,object? value)=>Type.GetField(name,Flags)!.SetValue(window,value);
    private static void Check(bool value,string error){if(!value)throw new Exception(error);checks++;}
    private static BitmapSource Bitmap(int width,int height,byte blue,byte green,byte red)
    {
        var pixels=new byte[width*height*4];for(int i=0;i<pixels.Length;i+=4){pixels[i]=blue;pixels[i+1]=green;pixels[i+2]=red;pixels[i+3]=255;}
        var bitmap=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);bitmap.Freeze();return bitmap;
    }
    private static bool Near(Rect a,Rect b)=>Math.Abs(a.X-b.X)<.001&&Math.Abs(a.Y-b.Y)<.001&&Math.Abs(a.Width-b.Width)<.001&&Math.Abs(a.Height-b.Height)<.001;
    private static Rect Bounds(object marker)=>(Rect)marker.GetType().GetProperty("PatchBounds")!.GetValue(marker)!;
    private static byte[] Pixel(BitmapSource bitmap,int x,int y){var bytes=new byte[4];bitmap.CopyPixels(new Int32Rect(x,y,1,1),bytes,4,0);return bytes;}
    private static void CheckCopyAndEscape(MainWindow window, object capture, BitmapSource original, IList markers)
    {
        Call(window, "RestoreCaptureSelection", capture);
        var photo = (Image)Field(window, "Photo")!;
        var cropCanvas = (Canvas)Field(window, "InlineCropCanvas")!;
        var geometry = Call(null, "CreateArrowMark", new Point(30, 40), new Point(240, 40), 10.0);
        var marker = Activator.CreateInstance(Type.GetNestedType("StyledMarker", BindingFlags.NonPublic)!,
            new object?[] { geometry, Brushes.Red, 10.0, false, null, null, new Rect(), 0.0, false, null });
        markers.Add(marker);
        Call(window, "BeginInlineText", new Point(40, 100), (double?)180);
        ((TextBox)Field(window, "inlineText")!).Text = "Fecha de prueba";

        KeyEventArgs KeyPress(Key key) => new(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        var previousClipboard = Clipboard.GetDataObject();
        try
        {
            var copy = KeyPress(Key.C);
            Check((bool)Call(window, "TryCopyWorkspaceImage", copy, ModifierKeys.Control)! && copy.Handled,
                "Ctrl+C did not copy the edited image");
            var image = Clipboard.GetImage() ?? throw new Exception("Clipboard did not contain an image");
            var copied = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            Check(Pixel(copied, 120, 40)[2] > 200, "Copied image lost the arrow");

            var textPixels = new byte[180 * 40 * 4];
            copied.CopyPixels(new Int32Rect(40, 100, 180, 40), textPixels, 180 * 4, 0);
            Check(textPixels.Where((_, index) => index % 4 == 2).Any(red => red > 0),
                "Copied image lost the text being edited");

            var transparent = new WriteableBitmap(original.PixelWidth, original.PixelHeight, 96, 96, PixelFormats.Pbgra32, null);
            photo.Source = transparent;
            try
            {
                Call(window, "CopyWorkspaceImage");
                var whiteCopy = new FormatConvertedBitmap(Clipboard.GetImage()!, PixelFormats.Bgra32, null, 0);
                Check(Pixel(whiteCopy, 0, 0).All(channel => channel == 255),
                    "Transparent clipboard background did not become opaque white");
                Check(Pixel(whiteCopy, 120, 40)[2] > 200 && Pixel(whiteCopy, 120, 40)[0] < 50,
                    "White background obscured the copied arrow");
            }
            finally { photo.Source = original; }
        }
        finally
        {
            if (previousClipboard is null) Clipboard.Clear();
            else Clipboard.SetDataObject(previousClipboard, true);
        }

        window.WindowState = WindowState.Normal;
        window.Activate();
        Call(window, "BeginInlineText", new Point(40, 160), (double?)180);
        ((TextBox)Field(window, "inlineText")!).Text = "Texto sin confirmar";
        Set(window, "inlineCropBounds", new Rect(10, 10, 100, 80));
        Set(window, "inlineCropPending", true);
        var escape = KeyPress(Key.Escape);
        window.RaiseEvent(escape);
        Check(escape.Handled && markers.Count == 0 && Field(window, "inlineText") is null,
            "Escape did not discard pending edits in the current capture");
        Check(ReferenceEquals(photo.Source, original), "Escape did not restore the original capture");
        Check(cropCanvas.Visibility == Visibility.Visible &&
            Near((Rect)Field(window, "inlineCropBounds")!, new Rect(0, 0, original.PixelWidth, original.PixelHeight)),
            "Escape did not keep the crop frame at the capture edges");
    }

    [STAThread] private static int Main()
    {
        string folder=Path.Combine(Path.GetTempPath(),"IMGViewer-composition-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        var app=new CompositionApp {ShutdownMode=ShutdownMode.OnExplicitShutdown};MainWindow? window=null;int result=1;
        try
        {
            string original=Path.Combine(folder,"base.png");var baseBitmap=Bitmap(400,300,255,0,0);
            using(var file=File.Create(original)){var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(baseBitmap));encoder.Save(file);}
            byte[] before=File.ReadAllBytes(original);
            window=new MainWindow {Width=900,Height=650};Set(window,"restoredStartupPlacement",true);Set(window,"galleryOpen",false);Set(window,"toolsOpen",false);
            Call(window,"OpenImage",original,true,false);app.MainWindow=window;
            window.ContentRendered+=(_,_)=>{
                try
                {
                    var initialBrush=(LinearGradientBrush)Field(window,"markerBrush")!;
                    Check(initialBrush.GradientStops[0].Color==(Color)ColorConverter.ConvertFromString("#8B5CF6")&&initialBrush.GradientStops[1].Color==(Color)ColorConverter.ConvertFromString("#F36DAE"),"Default violet gradient incorrect");
                    var swatches=((System.Windows.Controls.WrapPanel)Field(window,"MarkerColors")!).Children.OfType<Button>().ToArray();
                    Check(swatches.Length==8,"Gradient/solid choices missing");
                    foreach(string key in new[]{"coral","ocean","gold","violet"})
                    {
                        var swatch=swatches.Single(button=>(string)button.Tag==key);Call(window,"MarkerColor_Click",swatch,new RoutedEventArgs());
                        Check(Field(window,"markerBrush") is LinearGradientBrush {IsFrozen:true},"Gradient selection failed: "+key);
                        Check(swatch.Content is TextBlock,"Gradient selection check missing: "+key);
                    }
                    Call(window,"MarkerColor_Click",swatches.Single(button=>(string)button.Tag=="#F24F57"),new RoutedEventArgs());
                    Check(Field(window,"markerBrush") is SolidColorBrush,"Solid color option broken");
                    Call(window,"MarkerColor_Click",swatches.Single(button=>(string)button.Tag=="violet"),new RoutedEventArgs());
                    var gradientGeometry=new RectangleGeometry(new Rect(20,20,300,180));gradientGeometry.Freeze();
                    var gradientMarker=Activator.CreateInstance(Type.GetNestedType("StyledMarker",BindingFlags.NonPublic)!,new object?[]{gradientGeometry,Field(window,"markerBrush"),4.0,false,null,null,new Rect(),0.0,false,null})!;
                    var arrowDragType=Nullable.GetUnderlyingType(Type.GetField("markerDrag",Flags)!.FieldType)!;
                    var arrowKind=Enum.Parse(Type.GetNestedType("MarkerKind",BindingFlags.NonPublic)!,"Arrow");
                    Set(window,"markerDrag",Activator.CreateInstance(arrowDragType,arrowKind,new Point(300,40)));Set(window,"markerEnd",new Point(40,180));
                    var directed=(LinearGradientBrush)Call(window,"MarkerPaint",gradientGeometry)!;
                    Check(directed.StartPoint.X>directed.EndPoint.X&&directed.StartPoint.Y<directed.EndPoint.Y,"Arrow gradient did not follow tail to tip");
                    Check(directed.IsFrozen&&directed.MappingMode==BrushMappingMode.RelativeToBoundingBox,"Arrow gradient should remain relative and frozen");
                    Set(window,"markerDrag",null);
                    var gradientDraft=Call(null,"DraftBrushGradient",Field(window,"markerBrush"))!;
                    Check(gradientDraft is not null,"Gradient draft data missing");
                    var arrowTool=(RadioButton)Field(window,"ArrowTool")!;var rectangleTool=(RadioButton)Field(window,"RectangleTool")!;
                    var widthSlider=(Slider)Field(window,"MarkerWidthSlider")!;
                    arrowTool.IsChecked=true;Check(widthSlider.Value==50,"Arrow default width changed");
                    double arrowWidth=(double)Call(window,"MarkerStroke",baseBitmap)!;
                    rectangleTool.IsChecked=true;Check(widthSlider.Value==25,"Rectangle default width incorrect");
                    Check((double)Call(window,"MarkerStroke",baseBitmap)!<arrowWidth,"Rectangle should be thinner than arrow");
                    widthSlider.Value=32;arrowTool.IsChecked=true;Check(widthSlider.Value==50,"Rectangle change modified arrow");
                    widthSlider.Value=72;rectangleTool.IsChecked=true;Check(widthSlider.Value==32,"Rectangle width was not remembered");
                    arrowTool.IsChecked=true;Check(widthSlider.Value==72,"Arrow width was not remembered");
                    var dragType=Nullable.GetUnderlyingType(Type.GetField("markerDrag",Flags)!.FieldType)!;
                    var rectangleKind=Enum.Parse(Type.GetNestedType("MarkerKind",BindingFlags.NonPublic)!,"Rectangle");
                    Set(window,"markerDrag",Activator.CreateInstance(dragType,rectangleKind,new Point(0,0)));
                    double shortcutWidth=(double)Call(window,"MarkerStroke",baseBitmap)!;
                    Set(window,"markerDrag",null);rectangleTool.IsChecked=true;
                    Check(Math.Abs(shortcutWidth-(double)Call(window,"MarkerStroke",baseBitmap)!)<0.00001,"Modifier rectangle did not use independent width");
                    widthSlider.Value=25;arrowTool.IsChecked=true;widthSlider.Value=60;Call(window,"SelectElementMoveTool");
                    var photoElement=(Image)Field(window,"Photo")!;
                    System.Windows.Input.MouseButtonEventArgs Button(System.Windows.Input.MouseButton button)=>new(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,button){RoutedEvent=System.Windows.Input.Mouse.MouseDownEvent,Source=photoElement};
                    Call(window,"SelectElementMoveTool");
                    Call(window,"OnPreviewMouseDown",Button(System.Windows.Input.MouseButton.Left));
                    Check(Field(window,"viewerPressStart") is null,"Left click should not prepare window movement");
                    double originalZoom=((ScaleTransform)Field(window,"PhotoZoom")!).ScaleX;
                    Call(window,"OnPreviewMouseDown",Button(System.Windows.Input.MouseButton.Middle));
                    Check(Field(window,"viewerPressStart") is Point&&Field(window,"photoDragPosition") is null,"Middle click must prepare window movement, not image pan");
                    Call(window,"OnPreviewMouseUp",Button(System.Windows.Input.MouseButton.Middle));
                    Check(((ScaleTransform)Field(window,"PhotoZoom")!).ScaleX==originalZoom,"Middle click changed zoom");
                    ((ScaleTransform)Field(window,"PhotoZoom")!).ScaleX=((ScaleTransform)Field(window,"PhotoZoom")!).ScaleY=2;
                    Call(window,"Photo_MouseLeftButtonDown",photoElement,Button(System.Windows.Input.MouseButton.Left));
                    Check(Field(window,"photoDragPosition") is Point&&Field(window,"windowDragOffset") is null,"Left click with zoom did not start image panning");
                    Call(window,"OnPreviewMouseUp",Button(System.Windows.Input.MouseButton.Left));
                    Check(Field(window,"photoDragPosition") is null,"Left image pan was not released");
                    arrowTool.IsChecked=true;Call(window,"Photo_MouseLeftButtonDown",photoElement,Button(System.Windows.Input.MouseButton.Left));
                    Check(Field(window,"markerDrag") is not null&&Field(window,"photoDragPosition") is null,"Markup tool lost left-button priority");
                    window.ReleaseMouseCapture();Call(window,"SelectElementMoveTool");Call(window,"ResetPhotoView");
                    Call(window,"AddPastedImage",Bitmap(100,80,0,0,255));window.UpdateLayout();
                    var markers=(IList)Field(window,"markers")!;Check(markers.Count==1,"Paste did not add a layer");
                    var actualBase=(BitmapSource)((Image)Field(window,"Photo")!).Source; double sx=actualBase.Width/400,sy=actualBase.Height/300; Rect initial=Bounds(markers[0]!);Check(Near(initial,new Rect(50*sx,50*sy,100*sx,80*sy)),"Initial paste placement incorrect: "+initial);
                    Call(window,"AddPastedImage",Bitmap(400,300,0,255,0));
                    Check(Near(Bounds(markers[1]!),new Rect(50*sx,50*sy,400*sx,300*sy)),"Full-size paste was resized or misplaced");
                    Check(photoElement.Source is BitmapSource { PixelWidth: 450, PixelHeight: 350 },"Full-size paste was clipped");
                    Call(window,"UndoWorkspace");
                    Check(ReferenceEquals(photoElement.Source,actualBase)&&markers.Count==1,"Undo did not restore the canvas after full-size paste");
                    Rect Snap(Rect moving, Rect target) =>
                        ((ValueTuple<Rect, Orientation?>)Call(null,"SnapPastedBounds",moving,new[] { target },8.0,8.0)!).Item1;
                    var fixedImage = new Rect(0,0,100,80);
                    Check(Snap(new Rect(105,10,60,50),fixedImage).Left==100,"Magnetic join left a gap");
                    Check(Snap(new Rect(96,10,60,50),fixedImage).Left==100,"Magnetic join left an overlap");
                    Check(Snap(new Rect(20,85,60,50),fixedImage).Top==80,"Vertical magnetic join failed");
                    Check(Snap(new Rect(105,100,60,50),fixedImage).Left==105,"Unrelated edges snapped");
                    var frame = new Rect(0,0,400,300);
                    Rect Align(Rect joined, Orientation? axis = null) => (Rect)Call(null,"AlignPastedToFrame",joined,axis,frame,fixedImage,8.0,8.0)!;
                    Check(Near(Align(new Rect(3,4,60,50)),new Rect(0,0,60,50)),
                        "Paste stopped snapping to the frame's left and top edges");
                    Check(Near(Align(new Rect(336,246,60,50)),new Rect(340,250,60,50)),
                        "Paste stopped snapping to the frame's right and bottom edges");
                    Check(Near(Align(new Rect(100,4,60,50),Orientation.Horizontal),new Rect(100,0,60,50)),
                        "Frame alignment interfered with joining images");
                    var cropBody = (Thumb)((IDictionary)Field(window,"pastedImageBodies")!)[0]!;
                    var layerView = (Rect)Call(window,"PastedImageViewBounds",initial)!;
                    Call(window,"BeginPastedImageGesture",0,cropBody);
                    Set(window,"pastedMovePointer",new Point(0,0));
                    Call(window,"CropPastedImageAt","nw",new Point(layerView.Width/4,layerView.Height/4));
                    var croppedLayer = markers[0]!;
                    Check(croppedLayer.GetType().GetProperty("Patch")!.GetValue(croppedLayer) is BitmapSource
                        { PixelWidth: 75, PixelHeight: 60 } &&
                        Near(Bounds(croppedLayer),new Rect(75*sx,70*sy,75*sx,60*sy)),
                        "Corner crop scaled the layer or moved the opposite corner");
                    Call(window,"CompletePastedImageGesture",false);
                    Call(window,"UndoWorkspace");
                    Check(Near(Bounds(markers[0]!),initial),"Undo did not restore the cropped layer");
                    var drawingBrushBeforeLayerSelection = Field(window,"markerBrush");
                    Call(window,"EditBaseImage");
                    Check(ReferenceEquals(Field(window,"markerBrush"), drawingBrushBeforeLayerSelection),
                        "Selecting the original image layer made new arrows invisible");
                    Check(markers.Count==2 && (int)Field(window,"selectedPastedImage")! == 0 &&
                          Near(Bounds(markers[0]!),new Rect(0,0,actualBase.Width,actualBase.Height)),
                          "Editing the original did not select its layer at its original size");
                    var baseLayerExport = (BitmapSource)Call(window,"FlattenMarkers",photoElement.Source)!;
                    Check(Pixel(baseLayerExport,10,10)[0]==255 && Pixel(baseLayerExport,75,75)[2]==255,
                        "Editing the original changed its appearance or covered the pasted image");
                    Call(window,"UndoWorkspace");
                    Check(ReferenceEquals(photoElement.Source,actualBase) && markers.Count==1,
                        "Undo did not restore the original base and pasted image");
                    var rotateBody = (Thumb)((IDictionary)Field(window,"layerRotationHandles")!)["se"]!;
                    Call(window,"BeginPastedImageGesture",0,rotateBody);
                    Set(window,"layerRotationCenter",(Point?)new Point(1,1));
                    Set(window,"layerRotationAngle",90.0);
                    Call(window,"CommitLayerRotation");
                    var rotated = markers[0]!;
                    Check(rotated.GetType().GetProperty("Patch")!.GetValue(rotated) is BitmapSource { PixelWidth: 80, PixelHeight: 100 } &&
                          Near(Bounds(rotated),new Rect(60*sx,40*sy,80*sx,100*sy)),
                          "Layer rotation lost the center or did not rotate its pixels");
                    Set(window,"layerRotationCenter",null);
                    Call(window,"CompletePastedImageGesture",false);
                    Call(window,"UndoWorkspace");
                    Check(Near(Bounds(markers[0]!),initial),"Undo did not restore the layer after rotation");
                    var flattened=(BitmapSource)Call(window,"FlattenMarkers",actualBase)!;
                    Check(Pixel(flattened,75,75)[2]==255,"Pasted image absent from export");Check(Pixel(flattened,10,10)[0]==255,"Base image was not preserved");
                    var zoom=(ScaleTransform)Field(window,"PhotoZoom")!;zoom.ScaleX=zoom.ScaleY=2;Call(window,"SetPhotoPan",0.0,0.0);window.UpdateLayout();
                    var full=(Rect)Call(window,"PastedImageViewBounds",new Rect(0,0,actualBase.Width,actualBase.Height))!;
                    var bodies=(IDictionary)Field(window,"pastedImageBodies")!;var body=(Thumb)bodies[0]!;
                    Call(window,"BeginPastedImageGesture",0,body);
                    Set(window,"pastedMovePointer",new Point(200,200));
                    var nearEdge = new Point(200 - 50*full.Width/400 + 3,200);
                    Call(window,"MovePastedImageAt",0,nearEdge);
                    Check(Math.Abs(Bounds(markers[0]!).Left)<0.001,"Drag did not snap to the frame");
                    for (int sample=0; sample<8; sample++)
                        Call(window,"MovePastedImageAt",0,nearEdge);
                    Check(Math.Abs(Bounds(markers[0]!).Left)<0.001,"Stationary pointer detached from the snap");
                    Call(window,"MovePastedImageAt",0,nearEdge+new Vector(12,0));
                    Check(Bounds(markers[0]!).Left>0,"Moving away did not release the snap");
                    Call(window,"CompletePastedImageGesture",true);
                    Call(window,"BeginPastedImageGesture",0,body);Call(window,"ChangePastedImage",0,null,40*full.Width/400,30*full.Height/300);Call(window,"CompletePastedImageGesture",false);
                    Check(Near(Bounds(markers[0]!),new Rect(90*sx,80*sy,100*sx,80*sy)),"Move did not map viewport delta through zoom");
                    Call(window,"BeginPastedImageGesture",0,body);Call(window,"ChangePastedImage",0,"se",40*full.Width/400,32*full.Height/300);Call(window,"CompletePastedImageGesture",false);
                    var enlarged=Bounds(markers[0]!);Check(Math.Abs(enlarged.Width-140*sx)<0.001&&Math.Abs(enlarged.Height-112*sy)<0.001,"Resize did not preserve aspect ratio");
                    Call(window,"UndoWorkspace");Check(Near(Bounds(markers[0]!),new Rect(90*sx,80*sy,100*sx,80*sy)),"Undo resize failed");Call(window,"UndoWorkspace");Check(Near(Bounds(markers[0]!),initial),"Undo move failed");
                    Call(window,"BeginPastedImageGesture",0,body);Call(window,"ChangePastedImage",0,null,5000.0,5000.0);Call(window,"CompletePastedImageGesture",true);Check(Near(Bounds(markers[0]!),initial),"Canceled move changed layer");
                    Call(window,"AddPastedImage",Bitmap(60,60,0,255,0));Check(markers.Count==2,"Second paste missing");
                    flattened=(BitmapSource)Call(window,"FlattenMarkers",actualBase)!;Check(Pixel(flattened,75,75)[1]==255,"Image stacking order incorrect");
                    Call(window,"UndoWorkspace");Check(markers.Count==1,"Undo second paste failed");
                    var model=Activator.CreateInstance(Type.GetNestedType("SessionCapture",BindingFlags.NonPublic)!,true)!;var modelType=model.GetType();
                    modelType.GetProperty("Photo")!.SetValue(model,actualBase);modelType.GetProperty("Preview")!.SetValue(model,Call(window,"FlattenMarkers",actualBase));
                    modelType.GetField("SavedPhoto")!.SetValue(model,actualBase);modelType.GetField("RotationBase")!.SetValue(model,actualBase);
                    var savedMarks=(IList)modelType.GetField("Marks")!.GetValue(model)!;savedMarks.Add(markers[0]);
                    var snapshot=Call(null,"CreateCaptureDraftSnapshot",model)!;Call(null,"WriteCaptureDraft",folder,snapshot);
                    string draft=Directory.GetFiles(folder,"*.draft").Single();var restored=Call(null,"ReadCaptureDraft",draft)!;
                    var restoredMarks=(IList)modelType.GetField("Marks")!.GetValue(restored)!;var restoredMark=restoredMarks[0]!;
                    Check((bool)restoredMark.GetType().GetProperty("IsPastedImage")!.GetValue(restoredMark)!,"Draft lost editable image type");Check(Near(Bounds(restoredMark),initial),"Draft lost layer placement");
                    var restoredPatch=(BitmapSource)restoredMark.GetType().GetProperty("Patch")!.GetValue(restoredMark)!;Check(Pixel(restoredPatch,10,10)[2]==255,"Draft lost pasted pixels");
                    var gradientModel=Activator.CreateInstance(modelType,true)!;
                    modelType.GetProperty("Photo")!.SetValue(gradientModel,actualBase);modelType.GetProperty("Preview")!.SetValue(gradientModel,actualBase);
                    ((IList)modelType.GetField("Marks")!.GetValue(gradientModel)!).Add(gradientMarker);
                    var gradientSnapshot=Call(null,"CreateCaptureDraftSnapshot",gradientModel)!;Call(null,"WriteCaptureDraft",folder,gradientSnapshot);
                    string gradientFile=Directory.GetFiles(folder,"*.draft").Single(path=>path!=draft);
                    var gradientRecovered=Call(null,"ReadCaptureDraft",gradientFile)!;
                    var gradientRecoveredMark=((IList)modelType.GetField("Marks")!.GetValue(gradientRecovered)!)[0]!;
                    var recoveredBrush=(LinearGradientBrush)gradientRecoveredMark.GetType().GetProperty("Color")!.GetValue(gradientRecoveredMark)!;
                    Check(recoveredBrush.IsFrozen&&recoveredBrush.GradientStops.Count==2&&recoveredBrush.GradientStops[1].Color==initialBrush.GradientStops[1].Color,"Gradient lost on draft recovery");
                    Check(recoveredBrush.StartPoint==new Point(0,0)&&recoveredBrush.EndPoint==new Point(1,1),"Recovered gradient direction changed");
                    // Verify the same flattening used by clipboard/save includes both ends of the gradient.
                    markers.Add(gradientMarker);var gradientExport=(BitmapSource)Call(window,"FlattenMarkers",actualBase)!;
                    var gradientStart=Pixel(gradientExport,40,35);var gradientEnd=Pixel(gradientExport,290,180);
                    Check(!gradientStart.SequenceEqual(gradientEnd),"Export flattened gradient to a solid color");
                    markers.RemoveAt(markers.Count-1);
                    // Older drafts have raster blur patches without an editable-image flag.
                    using(var zip=ZipFile.Open(draft,ZipArchiveMode.Update))
                    {
                        var entry=zip.GetEntry("state.json")!;JsonNode state;using(var reader=new StreamReader(entry.Open()))state=JsonNode.Parse(reader.ReadToEnd())!;
                        foreach(var mark in state["Marks"]!.AsArray()){mark!.AsObject().Remove("IsPastedImage");mark.AsObject().Remove("Gradient");}entry.Delete();using var writer=new StreamWriter(zip.CreateEntry("state.json").Open());writer.Write(state.ToJsonString());
                    }
                    restored=Call(null,"ReadCaptureDraft",draft)!;restoredMarks=(IList)modelType.GetField("Marks")!.GetValue(restored)!;restoredMark=restoredMarks[0]!;
                    Check(!(bool)restoredMark.GetType().GetProperty("IsPastedImage")!.GetValue(restoredMark)!,"Older raster patches incorrectly became image layers");
                    Check(restoredMark.GetType().GetProperty("Color")!.GetValue(restoredMark) is SolidColorBrush,"Legacy solid-color draft compatibility broken");
                    foreach(string side in new[]{"right","left","top","bottom"})
                    {
                        Call(window,"PlacePastedImage",0,side);window.UpdateLayout();
                        var expanded=(BitmapSource)((Image)Field(window,"Photo")!).Source;
                        bool horizontal=side is "right" or "left";
                        Check(expanded.PixelWidth==(horizontal?500:400)&&expanded.PixelHeight==(horizontal?300:380),"Incorrect expanded canvas: "+side+" "+expanded.PixelWidth+"x"+expanded.PixelHeight);
                        var composite=(BitmapSource)Call(window,"FlattenMarkers",expanded)!;
                        int redX=side=="left"?50:side=="right"?450:50;
                        int redY=side=="top"?40:side=="bottom"?340:40;
                        Check(Pixel(composite,redX,redY)[2]==255,"Missing placed pixels "+side);
                        int emptyX=side=="left"?5:expanded.PixelWidth-5,emptyY=side=="top"?5:expanded.PixelHeight-5; Check(Pixel(composite,emptyX,emptyY)[3]==0,"Empty area should be transparent "+side);
                        string jpg=Path.Combine(folder,"composition.jpg");Call(null,"WritePhoto",composite,jpg,true,true);
                        var decoded=BitmapFrame.Create(new Uri(jpg),BitmapCreateOptions.IgnoreImageCache,BitmapCacheOption.OnLoad);
                        var converted=new FormatConvertedBitmap(decoded,PixelFormats.Bgra32,null,0);
                        var white=Pixel(converted,emptyX,emptyY);
                        Check(white[0]>245&&white[1]>245&&white[2]>245,"JPEG background not white "+side);
                        Call(window,"UndoWorkspace");window.UpdateLayout();
                        Check(ReferenceEquals(((Image)Field(window,"Photo")!).Source,actualBase)&&Near(Bounds(markers[0]!),initial),"Undo expansion did not restore both canvas and placement "+side);
                    }
                    zoom.ScaleX=zoom.ScaleY=1;Call(window,"SetPhotoPan",0.0,0.0);window.UpdateLayout();
                    full=(Rect)Call(window,"PastedImageViewBounds",new Rect(0,0,actualBase.Width,actualBase.Height))!;
                    Call(window,"BeginPastedImageGesture",0,body);Call(window,"ChangePastedImage",0,null,400*full.Width/400,0.0);Call(window,"CompletePastedImageGesture",false);
                    Check(((BitmapSource)((Image)Field(window,"Photo")!).Source).PixelWidth==550,"Drag outside did not expand on release");
                    var expandedCanvas = (BitmapSource)photoElement.Source;
                    window.UpdateLayout();
                    var expandedView = (Rect)Call(window,"PastedImageViewBounds",new Rect(0,0,expandedCanvas.Width,expandedCanvas.Height))!;
                    Call(window,"BeginPastedImageGesture",0,body);
                    Call(window,"ChangePastedImage",0,null,-400*expandedView.Width/550,0.0);
                    Call(window,"CompletePastedImageGesture",false);
                    Check(photoElement.Source is BitmapSource { PixelWidth: 400, PixelHeight: 300 } &&
                          Near(Bounds(markers[0]!),initial),$"Returning a layer left empty space in the canvas: {((BitmapSource)photoElement.Source).PixelWidth} x {((BitmapSource)photoElement.Source).PixelHeight}, {Bounds(markers[0]!)}, expected {initial}");
                    Call(window,"UndoWorkspace");
                    Check(ReferenceEquals(photoElement.Source,expandedCanvas),"Undo shrink did not restore the expanded canvas");
                    Call(window,"UndoWorkspace");Check(ReferenceEquals(((Image)Field(window,"Photo")!).Source,actualBase),"Undo outside drag failed");
                    Set(window,"selectedPastedImage",0);
                    Check((bool)Call(window,"DeleteSelectedPastedImage")!,"Delete selected image failed");
                    Check(markers.Count==0&&((Canvas)Field(window,"PastedImagesCanvas")!).Visibility==Visibility.Collapsed,"Deleted layer or handles remained");
                    Call(window,"UndoWorkspace");Check(markers.Count==1&&Near(Bounds(markers[0]!),initial),"Undo sole-layer deletion failed");
                    Call(window,"AddPastedImage",Bitmap(60,60,0,255,0));var upper=markers[1];
                    Set(window,"selectedPastedImage",0);Call(window,"DeleteSelectedPastedImage");
                    Check(markers.Count==1&&ReferenceEquals(markers[0],upper),"Deleting lower image removed wrong layer");
                    Set(window,"selectedPastedImage",0);Call(window,"DeleteSelectedPastedImage");Check(markers.Count==0,"Multiple deletion failed");
                    Call(window,"UndoWorkspace");Check(markers.Count==1&&ReferenceEquals(markers[0],upper),"Undo latest deletion failed");
                    Call(window,"UndoWorkspace");Check(markers.Count==2&&ReferenceEquals(markers[1],upper),"Undo previous deletion did not restore order");
                    Call(window,"UndoWorkspace");Check(markers.Count==1,"Undo paste after restoring deletions failed");
                    Set(window,"selectedPastedImage",-1);Check(!(bool)Call(window,"DeleteSelectedPastedImage")!,"Delete without selection should not remove image");
                    Call(window,"UndoWorkspace");Check(markers.Count==0,"Undo first pasted image failed");Check(((Canvas)Field(window,"PastedImagesCanvas")!).Visibility==Visibility.Collapsed,"Selection handles survived undo");
                    // Selection tool moves vector/text elements while keeping images editable.
                    var rectangleGeometry=(Geometry)Call(null,"CreateRectangleMark",new Rect(40,40,160,100),5.0)!;
                    var arrowGeometry=(Geometry)Call(null,"CreateArrowMark",new Point(100,80),new Point(260,130),8.0)!;
                    var textGeometry=new FormattedText("Texto",System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),24,Brushes.White,1).BuildGeometry(new Point(40,100));textGeometry.Freeze();
                    foreach(var elementGeometry in new[]{rectangleGeometry,arrowGeometry,textGeometry})
                    {
                        Call(window,"SelectElementMoveTool");
                        var element=Activator.CreateInstance(Type.GetNestedType("StyledMarker",BindingFlags.NonPublic)!,new object?[]{elementGeometry,initialBrush,5.0,false,null,null,new Rect(),0.0,false,null})!;
                        markers.Add(element);Call(window,"RefreshMarkerOverlay",(object?)null);window.UpdateLayout();
                        var elementBody=(Thumb)((IDictionary)Field(window,"pastedImageBodies")!)[0]!;elementBody.ApplyTemplate();
                        Check(VisualTreeHelper.GetChild(elementBody,0) is System.Windows.Shapes.Path,"Vector element must use a shape hit target");
                        if(ReferenceEquals(elementGeometry,rectangleGeometry))Check(!elementGeometry.FillContains(new Point(120,90)),"Rectangle interior should allow image pan");
                        var initialBounds=elementGeometry.Bounds;
                        var fullView=(Rect)Call(window,"PastedImageViewBounds",new Rect(0,0,actualBase.Width,actualBase.Height))!;
                        Call(window,"BeginPastedImageGesture",0,elementBody);
                        Call(window,"ChangePastedImage",0,null,20*fullView.Width/actualBase.Width,14*fullView.Height/actualBase.Height);
                        Call(window,"CompletePastedImageGesture",false);
                        var moved=markers[0]!;var movedGeometry=(Geometry)moved.GetType().GetProperty("Geometry")!.GetValue(moved)!;
                        Check(Near(movedGeometry.Bounds,new Rect(initialBounds.X+20,initialBounds.Y+14,initialBounds.Width,initialBounds.Height)),"Vector/text movement incorrect");
                        var corners=(IDictionary)Field(window,"pastedImageCorners")!;
                        Check(corners.Values.Cast<Thumb>().All(handle=>handle.Visibility==Visibility.Visible),"Selected markers should show resize handles");
                        var movedModel=Activator.CreateInstance(modelType,true)!;
                        modelType.GetProperty("Photo")!.SetValue(movedModel,actualBase);modelType.GetProperty("Preview")!.SetValue(movedModel,actualBase);
                        ((IList)modelType.GetField("Marks")!.GetValue(movedModel)!).Add(moved);
                        var movedSnapshot=Call(null,"CreateCaptureDraftSnapshot",movedModel)!;Call(null,"WriteCaptureDraft",folder,movedSnapshot);
                        string movedFile=Path.Combine(folder,((Guid)modelType.GetProperty("DraftId")!.GetValue(movedModel)!).ToString("N")+".draft");
                        var recoveredModel=Call(null,"ReadCaptureDraft",movedFile)!;
                        var recoveredElement=((IList)modelType.GetField("Marks")!.GetValue(recoveredModel)!)[0]!;
                        Check(Near(((Geometry)recoveredElement.GetType().GetProperty("Geometry")!.GetValue(recoveredElement)!).Bounds,movedGeometry.Bounds),"Moved element position lost on draft recovery");
                        Check((bool)Call(window,"DeleteSelectedPastedImage")!&&markers.Count==0,"Delete selected vector/text failed");
                        Call(window,"UndoWorkspace");Check(markers.Count==1&&ReferenceEquals(markers[0],moved),"Undo vector/text delete failed");
                        Call(window,"UndoWorkspace");Check(ReferenceEquals(markers[0],element),"Undo vector/text move failed");
                        Call(window,"BeginPastedImageGesture",0,elementBody);Call(window,"ChangePastedImage",0,null,12.0,12.0);Call(window,"CompletePastedImageGesture",true);
                        Check(ReferenceEquals(markers[0],element),"Cancel vector/text move failed");
                        Call(window,"UndoWorkspace");Check(markers.Count==0,"Undo original vector/text insertion failed");
                    }
                    // New editable element operations: metadata, properties, redo and duplication.
                    Call(window,"ClearMarkers");Call(window,"SelectElementMoveTool");
                    Call(window,"BeginInlineText",new Point(40,80),(double?)180);
                    ((TextBox)Field(window,"inlineText")!).Text="Texto inicial";
                    Call(window,"EndInlineText",true);
                    Check(markers.Count==1,"Text insertion failed");
                    object DefinitionOf(object mark)=>mark.GetType().GetProperty("Definition")!.GetValue(mark)!;
                    string Content(object mark)=>(string)DefinitionOf(mark).GetType().GetProperty("Text")!.GetValue(DefinitionOf(mark))!;
                    Check(Content(markers[0]!)=="Texto inicial","Text metadata missing");
                    Set(window,"selectedPastedImage",0);Call(window,"EditSelectedText");
                    Check(((TextBox)Field(window,"inlineText")!).Text=="Texto inicial","Reediting did not restore content");
                    ((TextBox)Field(window,"inlineText")!).Text="Texto corregido";Call(window,"EndInlineText",true);
                    Check(markers.Count==1&&Content(markers[0]!)=="Texto corregido","Text reedit duplicated or lost content");
                    Call(window,"UndoWorkspace");Check(Content(markers[0]!)=="Texto inicial","Text undo failed");
                    Call(window,"RedoWorkspace");Check(Content(markers[0]!)=="Texto corregido","Text redo failed");
                    Set(window,"selectedPastedImage",0);Call(window,"EditSelectedElement","shadow",40.0);
                    Check((double)markers[0]!.GetType().GetProperty("ShadowIntensity")!.GetValue(markers[0])! == .4,"Selected property failed");
                    Call(window,"UndoWorkspace");Check((bool)Type.GetProperty("CanRedoEdit",Flags)!.GetValue(window)!,"Property redo unavailable");
                    Call(window,"RedoWorkspace");Set(window,"selectedPastedImage",0);
                    Call(window,"DuplicateSelectedElement");Check(markers.Count==2&&Content(markers[1]!)=="Texto corregido","Duplicate lost editable metadata");
                    Call(window,"UndoWorkspace");Check(markers.Count==1,"Duplicate undo failed");
                    Call(window,"RedoWorkspace");Check(markers.Count==2,"Duplicate redo failed");
                    Set(window,"selectedPastedImage",0);Call(window,"EditSelectedElement","shadow",20.0);
                    Check(!(bool)Type.GetProperty("CanRedoEdit",Flags)!.GetValue(window)!,"New edit retained redo branch");
                    var textModel=Activator.CreateInstance(modelType,true)!;
                    modelType.GetProperty("Photo")!.SetValue(textModel,actualBase);modelType.GetProperty("Preview")!.SetValue(textModel,actualBase);
                    ((IList)modelType.GetField("Marks")!.GetValue(textModel)!).Add(markers[0]);
                    Call(null,"WriteCaptureDraft",folder,Call(null,"CreateCaptureDraftSnapshot",textModel)!);
                    string textFile=Path.Combine(folder,((Guid)modelType.GetProperty("DraftId")!.GetValue(textModel)!).ToString("N")+".draft");
                    var textRecovered=Call(null,"ReadCaptureDraft",textFile)!;
                    Check(Content(((IList)modelType.GetField("Marks")!.GetValue(textRecovered)!)[0]!)=="Texto corregido","Draft lost editable text");
                    Set(window,"selectedPastedImage",0);Call(window,"RefreshMarkerOverlay",(object?)null);window.UpdateLayout();
                    var resizeBody=(Thumb)((IDictionary)Field(window,"pastedImageBodies")!)[0]!;
                    var resizeBefore=(Geometry)markers[0]!.GetType().GetProperty("Geometry")!.GetValue(markers[0])!;
                    Call(window,"BeginPastedImageGesture",0,resizeBody);
                    Call(window,"ResizeMarker",0,"se",20.0,15.0);Call(window,"CompletePastedImageGesture",false);
                    Check(((Geometry)markers[0]!.GetType().GetProperty("Geometry")!.GetValue(markers[0])!).Bounds.Width>resizeBefore.Bounds.Width,"Marker resize failed");
                    Call(window,"UndoWorkspace");Check(Near(((Geometry)markers[0]!.GetType().GetProperty("Geometry")!.GetValue(markers[0])!).Bounds,resizeBefore.Bounds),"Marker resize undo failed");
                    var ellipse=(Geometry)Call(null,"CreateEllipseMark",new Rect(30,30,100,70),4.0)!;
                    Check(!ellipse.FillContains(new Point(80,65))&&ellipse.Bounds.Width>100,"Ellipse must be a hollow outline");
                    Check((Point)Call(null,"ConstrainCircle",new Point(100,100),new Point(40,70))! == new Point(70,70),"Shift circle constraint failed");
                    Call(window,"ClearMarkers");
                    // Arrow endpoint editing must rebuild, never anisotropically stretch its head.
                    var arrowDef=System.Text.Json.JsonSerializer.Deserialize(
                        System.Text.Json.JsonSerializer.Serialize(new {Kind=0,Bounds=new Rect(70,70,160,80),Start=new Point(70,70),End=new Point(230,150),Control=new Point(150,110),Form=0,ScaleX=1.0,ScaleY=1.0}),
                        Type.GetNestedType("ElementDefinition",BindingFlags.NonPublic)!)!;
                    var arrowElement=Activator.CreateInstance(Type.GetNestedType("StyledMarker",BindingFlags.NonPublic)!,new object?[]{arrowGeometry,initialBrush,8.0,false,null,null,new Rect(),.2,false,arrowDef})!;
                    markers.Add(arrowElement);Set(window,"selectedPastedImage",0);Call(window,"RefreshMarkerOverlay",(object?)null);window.UpdateLayout();
                    var arrowBody=(Thumb)((IDictionary)Field(window,"pastedImageBodies")!)[0]!;
                    Call(window,"BeginPastedImageGesture",0,arrowBody);
                    var arrowHandles=(IDictionary)Field(window,"pastedImageCorners")!;
                    Check(((Thumb)arrowHandles["nw"]!).Visibility==Visibility.Visible&&((Thumb)arrowHandles["se"]!).Visibility==Visibility.Visible&&((Thumb)arrowHandles["ne"]!).Visibility==Visibility.Collapsed,"Arrow must show only endpoint handles");
                    Call(window,"ResizeArrowEndpoint",0,false,40.0,-30.0);Call(window,"CompletePastedImageGesture",false);
                    var arrowAfter=markers[0]!;var editedDef=DefinitionOf(arrowAfter);
                    Check((Point)editedDef.GetType().GetProperty("End")!.GetValue(editedDef)! ==new Point(270,120),"Arrow tip endpoint incorrect");
                    Check((double)arrowAfter.GetType().GetProperty("Width")!.GetValue(arrowAfter)! ==8.0,"Endpoint edit changed stroke width");
                    var expectedArrow=(Geometry)Call(null,"CreateArrowMark",new Point(70,70),new Point(270,120),8.0)!;
                    Check(Near(((Geometry)arrowAfter.GetType().GetProperty("Geometry")!.GetValue(arrowAfter)!).Bounds,expectedArrow.Bounds),"Arrow silhouette was stretched instead of rebuilt");
                    Call(window,"UndoWorkspace");Check(ReferenceEquals(markers[0],arrowElement),"Arrow endpoint undo failed");
                    Call(window,"RedoWorkspace");Check(ReferenceEquals(markers[0],arrowAfter),"Arrow endpoint redo failed");
                    Call(window,"BeginPastedImageGesture",0,arrowBody);Call(window,"ResizeArrowEndpoint",0,true,10.0,10.0);Call(window,"CompletePastedImageGesture",true);
                    Check(ReferenceEquals(markers[0],arrowAfter),"Arrow endpoint cancellation failed");
                    Call(window,"ClearMarkers");
                    // Crop stays pending after dragging; explicit accept/Enter commits, cancel is non-destructive.
                    var cropBase=((Image)Field(window,"Photo")!).Source;
                    Call(window,"EnableInlineCrop");
                    var cropActions=(Border)Field(window,"inlineCropActions")!;
                    Check(cropActions.IsVisible&&((StackPanel)cropActions.Child).Children.Count==3,"Crop confirm/cancel actions missing");
                    Call(window,"MoveCropActions",-50.0,50.0);
                    var movedActions=(Point)Field(window,"cropActionsPosition")!;
                    Call(window,"UpdateInlineCropAdorners");
                    Check(Canvas.GetLeft(cropActions)==movedActions.X&&Canvas.GetTop(cropActions)==movedActions.Y,"Crop actions moved back after layout");
                    Check((Point)Call(null,"ClampCropActions",new Point(-10,9999),500.0,300.0)! ==new Point(0,260),"Crop actions can leave viewport");
                    Set(window,"inlineCropBounds",new Rect(10,20,120,90));Set(window,"inlineCropPending",true);
                    Call(window,"PreviewGestureCrop");
                    Check(ReferenceEquals(((Image)Field(window,"Photo")!).Source,cropBase)&&(bool)Field(window,"inlineCropPending")!,"Gesture selection must wait for confirmation");
                    Call(window,"InlineCrop_DragCompleted",new Thumb(),new DragCompletedEventArgs(0,0,false));
                    Check(ReferenceEquals(((Image)Field(window,"Photo")!).Source,cropBase),"Crop committed before confirmation");
                    ((Button)((StackPanel)cropActions.Child).Children[2]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    Check(ReferenceEquals(((Image)Field(window,"Photo")!).Source,cropBase)&&Field(window,"inlineCropBitmap") is null,"Cancel modified image");
                    Call(window,"EnableInlineCrop");Set(window,"inlineCropBounds",new Rect(10,20,120,90));Set(window,"inlineCropPending",true);
                    System.Windows.Input.Keyboard.Focus(window);
                    var enter=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,System.Windows.Input.Key.Enter) {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                    Check((bool)Call(window,"HandleInlineCropKey",enter)!&&enter.Handled,"Enter did not accept crop");
                    var cropped=(BitmapSource)((Image)Field(window,"Photo")!).Source;
                    Check(cropped.PixelWidth==120&&cropped.PixelHeight==90&&Field(window,"inlineCropBitmap") is null,"Accepted crop failed");
                    Call(window,"UndoWorkspace");Check(ReferenceEquals(((Image)Field(window,"Photo")!).Source,cropBase),"Confirmed crop undo failed");
                    window.Topmost=true;Call(window,"UpdateTopmostIndicator");
                    Check(((Button)Field(window,"TopmostPin")!).Visibility==Visibility.Visible,"Pinned window indicator missing");
                    Set(window,"zenMode",true);Call(window,"UpdateTopmostIndicator");
                    Check(((Border)Field(window,"ZenTopmostZone")!).Visibility==Visibility.Visible,"Zen pin hover target missing");
                    window.Topmost=false;Call(window,"UpdateTopmostIndicator");
                    Check(((Button)Field(window,"TopmostPin")!).Visibility==Visibility.Collapsed&&((Border)Field(window,"ZenTopmostZone")!).Visibility==Visibility.Collapsed,"Unpinned indicators remain visible");
                    Set(window,"zenMode",false);
                    // Overlay lifecycle uses a disposable synthetic window, never another user's app.
                    var pinsType=typeof(MainWindow).Assembly.GetType("IMGViewer.ExternalTopmostPins")!;
                    var targetWindow=new Window {Width=500,Height=300,Topmost=true,ShowInTaskbar=false};targetWindow.Show();targetWindow.Activate();
                    nint targetHandle=new System.Windows.Interop.WindowInteropHelper(targetWindow).Handle;
                    pinsType.GetMethod("Track",Flags)!.Invoke(null,new object[]{targetHandle,true});
                    var pinWindows=(IDictionary)pinsType.GetField("pins",Flags)!.GetValue(null)!;
                    Check(pinWindows.Count==1,"External pin was not created");
                    var pinWindow=(Window)pinWindows[targetHandle]!;
                    Check(!pinWindow.ShowActivated&&!pinWindow.ShowInTaskbar&&pinWindow.Topmost,"External pin must not steal activation or enter taskbar");
                    pinsType.GetMethod("Track",Flags)!.Invoke(null,new object[]{targetHandle,true});
                    Check(pinWindows.Count==1,"Repeated pin created duplicate overlay");
                    pinsType.GetMethod("Track",Flags)!.Invoke(null,new object[]{targetHandle,false});
                    Check(pinWindows.Count==0&&((IList)pinsType.GetField("hooks",Flags)!.GetValue(null)!).Count==0,"External pin removal leaked overlay/hooks");
                    targetWindow.Topmost=false;targetWindow.Topmost=true;
                    pinsType.GetMethod("Track",Flags)!.Invoke(null,new object[]{targetHandle,true});
                    targetWindow.Hide();pinsType.GetMethod("Refresh",Flags)!.Invoke(null,null);
                    Check(pinWindows.Count==0,"Hidden external window retained pin");
                    targetWindow.Show();
                    var nativePinned=(bool)Type.GetMethod("IsWindowTopmost",Flags)!.Invoke(null,new object[]{targetHandle})!;
                    Check(!nativePinned,"Reopened external window remained topmost");
                    targetWindow.Topmost=false;targetWindow.Topmost=true;
                    pinsType.GetMethod("Track",Flags)!.Invoke(null,new object[]{targetHandle,true});
                    var overlay=(Window)pinWindows[targetHandle]!;
                    var overlayHandle=new System.Windows.Interop.WindowInteropHelper(overlay).Handle;
                    Check((nint)pinsType.GetMethod("ResolveTarget",Flags)!.Invoke(null,new object[]{overlayHandle})! == targetHandle,"Hotkey targeted overlay instead of external window");
                    Check((bool)pinsType.GetMethod("Disable",Flags)!.Invoke(null,new object[]{targetHandle})!,"Explicit unpin failed");
                    Check(!(bool)Type.GetMethod("IsWindowTopmost",Flags)!.Invoke(null,new object[]{targetHandle})!&&pinWindows.Count==0,"Unpin left native state or indicator active");
                    Check((bool)pinsType.GetMethod("Disable",Flags)!.Invoke(null,new object[]{targetHandle})!&&!(bool)Type.GetMethod("IsWindowTopmost",Flags)!.Invoke(null,new object[]{targetHandle})!,"Repeated disable reactivated external window");
                    targetWindow.Close();window.Activate();
                    Check((bool)Call(null,"ShouldConstrainPhotoResize",true,false)!,"Zen default must preserve ratio");
                    Check(!(bool)Call(null,"ShouldConstrainPhotoResize",true,true)!,"Ctrl in zen must resize freely");
                    Check(!(bool)Call(null,"ShouldConstrainPhotoResize",false,false)!&&(bool)Call(null,"ShouldConstrainPhotoResize",false,true)!,"Normal resize behavior changed");
                    Set(window,"zenMode",false);window.UpdateLayout();
                    var normalWidth=window.ActualWidth;var normalHeight=window.ActualHeight;
                    Call(window,"SetZenMode",true);window.UpdateLayout();
                    var zenPhoto=(BitmapSource)((Image)Field(window,"Photo")!).Source;
                    var zenViewport=(FrameworkElement)Field(window,"PhotoViewport")!;
                    Check(Math.Abs(zenViewport.ActualWidth/zenViewport.ActualHeight-(double)zenPhoto.PixelWidth/zenPhoto.PixelHeight)<.015,"Entering zen did not fit image ratio");
                    Call(window,"SetZenMode",false);window.UpdateLayout();
                    Check(Math.Abs(window.ActualWidth-normalWidth)<2&&Math.Abs(window.ActualHeight-normalHeight)<2,"Zen resize changed normal window dimensions");
                    window.Topmost=true;Call(window,"ResetViewerTopmost");
                    Check(!window.Topmost&&!(bool)Type.GetProperty("ViewerPinned",Flags)!.GetValue(window)!,"Close reset retained topmost state");
                    Call(window,"ResetViewerTopmost");
                    Check(!window.Topmost,"Repeated close reset reactivated topmost");
                    double ArrowStroke(double w,double h,double length,double percent)=>(double)Call(null,"AdaptiveArrowStroke",w,h,length,percent)!;
                    double baseline=ArrowStroke(1000,2000,500,60);
                    Check(ArrowStroke(1000,2000,900,60)>baseline,"Long arrows need more initial presence");
                    Check(Math.Abs(ArrowStroke(2000,4000,1000,60)-baseline*2)<.001,"Arrow thickness must scale with image dimensions");
                    Check(Math.Abs(ArrowStroke(1000,2000,500,30)-baseline*.5)<.001,"Arrow slider must remain proportional");
                    Check(ArrowStroke(1000,2000,100000,60)<=45,"Long-arrow width cap failed");
                    var newColor=(SolidColorBrush)Call(null,"SaveStatusBrush",true,false)!;
                    var modifiedColor=(SolidColorBrush)Call(null,"SaveStatusBrush",true,true)!;
                    Check(newColor.Color==Color.FromRgb(115,201,145),"New unsaved image must be green");
                    Check(modifiedColor.Color==Color.FromRgb(226,192,141)&&ReferenceEquals(Call(null,"SaveStatusBrush",false,true),modifiedColor),"Edited images must be yellow regardless of saved path");
                    Check(ReferenceEquals(Call(null,"SaveStatusBrush",false,false),Brushes.LightGray),"Saved unchanged image must be neutral");
                    // Explorer routing keeps zen workspaces intact and reuses an existing normal window.
                    var route=typeof(App).GetMethod("FindExternalImageTarget",Flags)!;
                    Set(window,"zenMode",false);
                    Check(ReferenceEquals(route.Invoke(null,new object[]{new[]{window},window}),window),"Normal viewer should be reused");
                    Set(window,"zenMode",true);
                    Check(route.Invoke(null,new object[]{new[]{window},window}) is null,"Zen viewer must not receive external images");
                    var auxiliary=new MainWindow();Set(auxiliary,"restoredStartupPlacement",false);
                    Check(ReferenceEquals(route.Invoke(null,new object[]{new[]{window,auxiliary},window}),auxiliary),"Existing normal viewer should receive external image");
                    Set(auxiliary,"zenMode",true);
                    Check(route.Invoke(null,new object[]{new[]{window,auxiliary},window}) is null,"All zen viewers must be preserved");
                    auxiliary.Close();Set(window,"zenMode",false);
                    // History navigation must preserve editable layers and never write user drafts.
                    var removedDrafts=(HashSet<Guid>)Field(window,"removedDrafts")!;
                    Guid Id(object capture)=>(Guid)modelType.GetProperty("DraftId")!.GetValue(capture)!;
                    removedDrafts.Add(Id(model));
                    var other=Activator.CreateInstance(modelType,true)!;removedDrafts.Add(Id(other));
                    modelType.GetProperty("Photo")!.SetValue(other,baseBitmap);modelType.GetProperty("Preview")!.SetValue(other,baseBitmap);
                    modelType.GetField("SavedPhoto")!.SetValue(other,baseBitmap);modelType.GetField("RotationBase")!.SetValue(other,baseBitmap);
                    Call(window,"ShowSessionCapture",model,false);window.UpdateLayout();
                    Check(markers.Count==1&&(bool)markers[0]!.GetType().GetProperty("IsPastedImage")!.GetValue(markers[0])!,"History did not restore editable layer");
                    Call(window,"ShowSessionCapture",other,false);Call(window,"ShowSessionCapture",model,false);window.UpdateLayout();
                    Check(markers.Count==1&&Near(Bounds(markers[0]!),initial),"Switching captures lost layer placement");
                    bodies=(IDictionary)Field(window,"pastedImageBodies")!;Check(bodies.Count==1,"History did not rebuild layer handles");
                    Call(window,"PlacePastedImage",0,"right");var historyCanvas=((Image)Field(window,"Photo")!).Source;
                    Call(window,"ShowSessionCapture",other,false);Call(window,"ShowSessionCapture",model,false);window.UpdateLayout();
                    Check(ReferenceEquals(((Image)Field(window,"Photo")!).Source,historyCanvas)&&markers.Count==1,"History lost expanded editable canvas");
                    Call(window,"ClearWorkspaceImage");
                    Check(((Image)Field(window,"Photo")!).Source is null&&!((bool)modelType.GetProperty("IsActive")!.GetValue(model)!),"Close left capture active");
                    Call(window,"ShowSessionCapture",model,false);window.UpdateLayout();
                    Check(ReferenceEquals(((Image)Field(window,"Photo")!).Source,historyCanvas)&&markers.Count==1,"Cannot reopen composition after closing workspace");
                    Set(window,"selectedPastedImage",0);Check((bool)Call(window,"DeleteSelectedPastedImage")!,"Recovered image is not editable");Call(window,"UndoWorkspace");
                    Check(markers.Count==1,"Undo editing recovered image failed");
                    var historyWindow=new MainWindow();Set(historyWindow,"restoredStartupPlacement",false);
                    Call(historyWindow,"ImportCaptureHistory",(object)new[]{window});
                    var originalHistory=(IList)Field(window,"captureHistory")!;
                    var importedHistory=(IList)Field(historyWindow,"captureHistory")!;
                    Check(importedHistory.Count==originalHistory.Count,"New window lost capture history");
                    Check(((Image)Field(historyWindow,"Photo")!).Source is null,"New window must remain empty after history import");
                    Call(historyWindow,"ImportCaptureHistory",(object)new[]{window});
                    Check(importedHistory.Count==originalHistory.Count,"History import duplicated captures");
                    historyWindow.Close();
                    var latestHistory=(IList)Field(window,"captureHistory")!;
                    bool addedModel=!latestHistory.Contains(model),addedOther=!latestHistory.Contains(other);
                    if(addedModel)Call(window,"InsertCaptureInHistory",model);if(addedOther)Call(window,"InsertCaptureInHistory",other);
                    var expectedLatest=latestHistory.Cast<object>().OrderByDescending(item=>(DateTime)modelType.GetProperty("Created")!.GetValue(item)!).First();
                    ((ListBox)Field(window,"CaptureHistoryList")!).ItemsSource = latestHistory;
                    Check(ReferenceEquals(latestHistory[0], expectedLatest), "Newest capture must be first");
                    Call(window,"RestoreCaptureSelection",expectedLatest);
                    Check(ReferenceEquals(Type.GetProperty("activeCapture",Flags)!.GetValue(window),expectedLatest),"Startup did not select newest capture");
                    Check((bool)Field(window,"historyView")!&&(bool)Field(window,"galleryOpen")!,"Startup capture tab must be visible");
                    Check(ReferenceEquals(((ListBox)Field(window,"CaptureHistoryList")!).SelectedItem,expectedLatest),"Startup capture selection not highlighted");
                    if(addedModel)latestHistory.Remove(model);if(addedOther)latestHistory.Remove(other);
                    Call(window,"ShowSessionCapture",model,false);
                    // Regression: old code could leave an active capture with an empty workspace.
                    ((Image)Field(window,"Photo")!).Source=null;((FrameworkElement)Field(window,"EmptyState")!).Visibility=Visibility.Visible;
                    Call(window,"ShowSessionCapture",model,false);Check(((Image)Field(window,"Photo")!).Source is not null&&markers.Count==1,"Stale active capture prevented recovery");
                    var workerRecovered = Task.Run(() => Call(null, "ReadCaptureDraft", draft)!).GetAwaiter().GetResult();
                    removedDrafts.Add(Id(workerRecovered));
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        Call(window, "ShowSessionCapture", other, false);
                        Call(window, "ShowSessionCapture", workerRecovered, false);
                        Check(markers.Count > 0 && ((Image)Field(window, "MarkerOverlay")!).Source is not null,
                            "Switching captures lost the overlay recovered on a worker thread");
                    }
                    var thumbnailType = Type.Assembly.GetType("IMGViewer.CaptureThumbnailWindow")!;
                    var thumbnail = (Window)Activator.CreateInstance(thumbnailType, Flags, null,
                        new object?[] { baseBitmap, (Func<string>)(() => throw new Exception("Close tried to save")),
                            (Action)(() => throw new Exception("Close tried to open the capture")), null, new Point() }, null)!;
                    bool thumbnailClosed = false;
                    thumbnail.Closed += (_, _) => thumbnailClosed = true;
                    try
                    {
                        var toolbar = (Border)((Grid)thumbnail.Content).Children[0];
                        var close = ((StackPanel)toolbar.Child).Children.OfType<Button>()
                            .Single(button => Equals(button.ToolTip, "Cerrar miniatura (conservar historial)"));
                        close.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                        Check(thumbnailClosed, "Capture thumbnail close button waited for the timer");
                    }
                    finally { if (!thumbnailClosed) thumbnail.Close(); }
                    CheckCopyAndEscape(window, other, baseBitmap, markers);
                    var cropPhoto = (Image)Field(window,"Photo")!;
                    var cropOriginal = cropPhoto.Source;
                    Call(window,"ApplyCropRotation",90.0);
                    Check(cropPhoto.Source is BitmapSource { PixelWidth: 300, PixelHeight: 400 },
                        "Rotation from crop frame did not rotate the full image");
                    Check(((Canvas)Field(window,"InlineCropCanvas")!).Visibility == Visibility.Visible,
                        "Rotation closed the crop tool");
                    Call(window,"UndoWorkspace");
                    Check(ReferenceEquals(cropPhoto.Source,cropOriginal),"Undo did not restore the picture before crop rotation");
                    CheckGalleryAndReopen(app, window, folder, original, model, other);
                    CheckImageFormats(window, folder);
                    Type.GetProperty("activeCapture",Flags)!.SetValue(window,null);
                    Check(File.ReadAllBytes(original).SequenceEqual(before),"Composition modified original file");
                    result=0;Console.WriteLine($"PASS: {checks} composition checks — placement, export pixels, zoom-aware move, proportional resize, transform/paste undo, cancel, stacking and editable draft recovery. Includes copy, Escape, search, favorites, reopen handlers and image formats.");
                }
                catch(Exception error){Console.Error.WriteLine(error);}
                finally{Set(window,"restoredStartupPlacement",false);window.Close();app.Shutdown();}
            };
            app.Run(window);
        }
        catch(Exception error){Console.Error.WriteLine(error);if(window is not null){Set(window,"restoredStartupPlacement",false);window.Close();}}
        finally
        {
            foreach (string name in new[] { Path.Combine("gallery", "sub"), "gallery", "formats" })
            {
                string fixtureFolder = Path.Combine(folder, name);
                if (!Directory.Exists(fixtureFolder)) continue;
                foreach (string file in Directory.GetFiles(fixtureFolder)) File.Delete(file);
                Directory.Delete(fixtureFolder);
            }
            foreach(string file in Directory.GetFiles(folder))File.Delete(file);Directory.Delete(folder);
        }
        return result;
    }
}
