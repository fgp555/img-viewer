using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace IMGViewer;
public partial class MainWindow
{
    private void ZoomFooter_MouseLeftButtonDown(object sender,MouseButtonEventArgs e)
    {
        if(Photo.Source is not BitmapSource bitmap||Photo.ActualWidth<=0)return;
        var menu=new ContextMenu {PlacementTarget=ZoomFooterText,Placement=PlacementMode.Top};
        bool fitted=Math.Abs(photoZoomMultiplier-1)<.0001;
        void Option(string label,bool selected,Action action)
        {
            var item=new MenuItem {Header=label,IsCheckable=true,IsChecked=selected};
            item.Click+=(_,_)=>action();menu.Items.Add(item);
        }
        void Fit(bool cover){coverPhoto=cover;ResetPhotoView();}
        Option("Ajustar al visor",fitted&&!coverPhoto,()=>Fit(false));
        Option("Rellenar visor",fitted&&coverPhoto,()=>Fit(true));
        menu.Items.Add(new Separator());
        double actual=Photo.ActualWidth*PhotoZoom.ScaleX*VisualTreeHelper.GetDpi(Photo).DpiScaleX/bitmap.PixelWidth*100;
        foreach(int percent in new[]{25,50,75,100,150,200})
        {
            int value=percent;
            Option($"{value}%",!fitted&&Math.Abs(actual-value)<.1,()=>SetFooterPixelScale(value/100.0));
        }
        ZoomFooterText.ContextMenu=menu;menu.IsOpen=true;e.Handled=true;
    }
    // Footer zoom never resizes the window, including in zen.
    private void SetFooterPixelScale(double factor)
    {
        if(Photo.Source is not BitmapSource bitmap||Photo.ActualWidth<=0)return;
        StopGridPhotoAnimation();coverPhoto=false;
        photoZoomMultiplier=bitmap.PixelWidth*factor/(Photo.ActualWidth*VisualTreeHelper.GetDpi(Photo).DpiScaleX);
        UpdatePhotoZoom();SetPhotoPan(0,0);
    }
    private void UpdateZoomFooter()
    {
        if (ZoomFooterText is null) return;
        if (Photo.Source is not BitmapSource { PixelWidth: > 0 } bitmap || Photo.ActualWidth <= 0)
        { ZoomFooterText.Visibility = Visibility.Collapsed; return; }
        double percent = Photo.ActualWidth * PhotoZoom.ScaleX * VisualTreeHelper.GetDpi(Photo).DpiScaleX / bitmap.PixelWidth * 100;
        ZoomFooterText.Text = $"Zoom {percent:0.#}%";
        ZoomFooterText.Visibility = Visibility.Visible;
    }
}
