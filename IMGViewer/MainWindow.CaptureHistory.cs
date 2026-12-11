using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
namespace IMGViewer;
public partial class MainWindow
{
    private sealed class SessionCapture : INotifyPropertyChanged
    {
        public Guid DraftId {get;init;}=Guid.NewGuid();
        public DateTime Created {get;init;}=DateTime.Now;
        public string Name { get; init; } = "";
        private BitmapSource preview = null!;
        public BitmapSource Preview
        {
            get => preview;
            set
            {
                if(ReferenceEquals(preview,value))return;
                preview=value;
                PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Preview)));
            }
        }
        private bool isActive;
        public bool IsActive
        {
            get => isActive;
            set
            {
                if(isActive==value)return;
                isActive=value;
                PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(IsActive)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        public BitmapSource Photo { get; set; } = null!;
        public BitmapSource? SavedPhoto;
        public BitmapSource? RotationBase;
        public int Rotation;
        public bool PixelEdit;
        public List<StyledMarker> Marks = [];
        public string? FilePath;
    }
    private readonly ObservableCollection<SessionCapture> captureHistory = [];
    private SessionCapture? currentCapture;
    private SessionCapture? lastViewedCapture;
    private SessionCapture? activeCapture
    {
        get => currentCapture;
        set
        {
            if(ReferenceEquals(currentCapture,value))return;
            if(currentCapture is not null)currentCapture.IsActive=false;
            currentCapture=value;
            if(currentCapture is not null)currentCapture.IsActive=true;
        }
    }
    internal void ImportCaptureHistory(IEnumerable<MainWindow> sources)
    {
        var existing=captureHistory.Select(c=>c.DraftId).ToHashSet();
        foreach(var source in sources)
        {
            source.RememberActiveCapture();
            foreach(var capture in source.captureHistory)
            {
                if(!existing.Add(capture.DraftId))continue;
                // Independent editor state; immutable bitmaps and marker records are shared.
                InsertCaptureInHistory(new SessionCapture {DraftId=capture.DraftId,Created=capture.Created,Name=capture.Name,
                    Photo=capture.Photo,Preview=capture.Preview,SavedPhoto=capture.SavedPhoto,RotationBase=capture.RotationBase,
                    Rotation=capture.Rotation,PixelEdit=capture.PixelEdit,Marks=capture.Marks.ToList(),FilePath=capture.FilePath});
            }
        }
        CaptureHistoryList.ItemsSource=captureHistory;
    }
    private void InsertCaptureInHistory(SessionCapture capture)
    {
        int index = 0;
        while (index < captureHistory.Count && captureHistory[index].Created > capture.Created) index++;
        captureHistory.Insert(index, capture);
    }

    private void RestoreCaptureSelection(SessionCapture capture)
    {
        ShowSessionCapture(capture, rememberSelection: false);
        cloudView = false;
        historyView = true;
        galleryOpen = true;
        UpdateHistoryView();
        ApplyWorkspaceLayout();
        CaptureHistoryList.SelectedItem = capture;
        CaptureHistoryList.ScrollIntoView(capture);
    }

    private bool switchingCapture;
    private bool historyView;

    private void RememberActiveCapture()
    {
        if (activeCapture is null || Photo.Source is not BitmapSource bitmap) return;
        activeCapture.Photo = bitmap;
        activeCapture.SavedPhoto = lastSavedPhoto;
        activeCapture.RotationBase = rotationBasePhoto;
        activeCapture.Rotation = rotationDegrees;
        activeCapture.PixelEdit = hasPixelEdit;
        activeCapture.Marks = markers.ToList();
        activeCapture.Preview = FlattenMarkers(bitmap);
        activeCapture.FilePath = CurrentGridImage;
        PersistCaptureDraft(activeCapture);
    }
    private void AddCaptureToHistory(DateTime timestamp)
    {
        if (Photo.Source is not BitmapSource bitmap) return;
        activeCapture = new SessionCapture { Name = "Captura " + timestamp.ToString("HH:mm:ss"), Created=timestamp, Photo = bitmap, Preview = bitmap };
        InsertCaptureInHistory(activeCapture);
        RememberStartupCapture(activeCapture);
        RememberActiveCapture();
        CaptureHistoryList.ItemsSource = captureHistory;
        cloudView=false;
        historyView = true;
        galleryOpen = true;
        UpdateHistoryView();
        EnableInlineCrop();
    }
    private void ShowSessionCapture(SessionCapture capture, bool rememberSelection = true)
    {
        lastViewedCapture = capture;
        if (rememberSelection) RememberStartupCapture(capture);
        imageOpenVersion++;
        deferImageDetails = false;
        EndInlineText(true);
        bool same=ReferenceEquals(activeCapture,capture);
        if(same && Photo.Source is BitmapSource && EmptyState.Visibility==Visibility.Collapsed && !IsFolderGridOpen)
        {
            if (inlineCropBitmap is null) EnableInlineCrop();
            RefreshMarkerOverlay();UpdateMetadataFooter();UpdatePendingSaveIndicator();return;
        }
        if(!same)RememberActiveCapture();
        // Copy before resetting the outgoing editor; the history model owns editable layers.
        var restoredMarks=capture.Marks.ToArray();
        draftSaveTimer.Stop();
        switchingCapture = true;
        try
        {
            CancelInlineCrop();
            if(pastedImageGesture is {} gesture)gesture.Thumb.CancelDrag();
            CloseFolderGrid(); StopGridPhotoAnimation(); HideCaptureFrame();
            ClearMarkers();
            PastedImagesCanvas.Children.Clear();pastedImageBodies.Clear();pastedImageCorners.Clear();
            activeCapture = capture;
            captureExportPath = null;
            Photo.Source = capture.Photo;
            lastSavedPhoto = capture.SavedPhoto;
            rotationBasePhoto = capture.RotationBase;
            rotationDegrees = capture.Rotation;
            hasPixelEdit = capture.PixelEdit;
            folderImages = capture.FilePath is null ? [] : [capture.FilePath];
            currentIndex = capture.FilePath is null ? -1 : 0;
            markers.AddRange(restoredMarks);
            RefreshMarkerOverlay(); ResetPhotoView();
            EmptyState.Visibility = Visibility.Collapsed;
            CropButton.Visibility = Visibility.Visible;
            Title = "IMG Viewer — " + capture.Name;
            UpdatePendingSaveIndicator(); UpdateMetadataFooter(); UpdateSlideShowAvailability();
        }
        finally { switchingCapture = false; }
        EnableInlineCrop();
    }
    private void CaptureHistory_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SessionCapture capture }) ShowSessionCapture(capture);
    }
    private void RemoveCapture_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SessionCapture capture }) return;
        RemoveSessionCapture(capture);e.Handled=true;
    }
    private bool RemoveActiveSessionCapture()
    {
        if(activeCapture is not {} capture||IsFolderGridOpen)return false;
        RemoveSessionCapture(capture);return true;
    }
    private void RemoveSessionCapture(SessionCapture capture)
    {
        bool current = ReferenceEquals(activeCapture,capture);
        if(ReferenceEquals(widgetCapture,capture))captureWidget?.Close();
        DeleteCaptureDraft(capture);
        captureHistory.Remove(capture);
        if (current)
        {
            activeCapture = null;
            if (captureHistory.Count > 0) ShowSessionCapture(captureHistory[0]);
            else ClearHistoryCanvas();
        }
        if(captureHistory.Count==0)historyView=false;
        UpdateHistoryView();
        if(captureHistory.Count==0)RefreshGallery();
    }
    private void ClearCaptureHistory_Click(object sender, RoutedEventArgs e)
    {
        if(captureHistory.Count==0)return;
        if(ViewerDialog.Show(this,"¿Eliminar todos los borradores y vaciar el historial de capturas? Los archivos que guardaste se conservarán.","Limpiar capturas",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        discardRecoveredDrafts=true;
        captureWidget?.Close();
        foreach(var capture in captureHistory)DeleteCaptureDraft(capture);
        QueueDraftOperation(()=> {
            if(System.IO.Directory.Exists(CaptureDraftFolder))
                foreach(string draft in System.IO.Directory.EnumerateFiles(CaptureDraftFolder,"*.draft"))System.IO.File.Delete(draft);
        });
        bool clearCanvas = activeCapture is not null;
        activeCapture = null; captureHistory.Clear();
        if (clearCanvas) ClearHistoryCanvas();
        historyView=false;UpdateHistoryView();RefreshGallery();
    }
    private void ClearHistoryCanvas()
    {
        captureExportPath = null;
        ClearMarkers(); Photo.Source = null; lastSavedPhoto = rotationBasePhoto = null;
        folderImages = []; currentIndex = -1; rotationDegrees = 0; hasPixelEdit = false;
        EmptyState.Visibility = Visibility.Visible;
        CropButton.Visibility = Visibility.Collapsed;
        UpdatePendingSaveIndicator(); UpdateMetadataFooter(); UpdateSlideShowAvailability();
    }
    private void GalleryMode_Click(object sender, RoutedEventArgs e)
    {
        cloudView=false;
        historyView = ReferenceEquals(sender, GalleryCapturesTab);
        ViewerPreferences.LastGalleryTab = historyView ? "captures" : "folder";
        UpdateHistoryView();
        UpdateViewerToolbar();
        if(historyView)
        {
            if (IsFolderGridOpen) CloseFolderGrid();
            SessionCapture? capture = lastViewedCapture is { } last && captureHistory.Contains(last) ? last : captureHistory.FirstOrDefault();
            if (capture is not null) RestoreCaptureSelection(capture);
        }
        else
        {
            if (folderContextBeforeCapture.Length > 0)
            {
                folderImages = folderContextBeforeCapture.Where(File.Exists).ToArray();
                currentIndex = folderSelectionBeforeCapture is null
                    ? -1
                    : Array.FindIndex(folderImages, path => StringComparer.OrdinalIgnoreCase.Equals(path, folderSelectionBeforeCapture));
                folderContextBeforeCapture = [];
                folderSelectionBeforeCapture = null;
                selectedGalleryFolder = folderContextPathBeforeCapture;
                folderContextPathBeforeCapture = null;
                gallerySignature = null;
                RefreshGallery(true);
                if (currentIndex >= 0) GalleryList.SelectedIndex = currentIndex;
            }
            else RefreshGallery();
            if (ViewerPreferences.LastGalleryImage is { } lastImage && File.Exists(lastImage) &&
                !StringComparer.OrdinalIgnoreCase.Equals(CurrentGridImage, lastImage))
            {
                OpenImage(lastImage, rememberSelection: false);
            }
        }
    }
    private void UpdateHistoryView()
    {
        if (CaptureHistoryPanel is null) return;
        GalleryCloudTab.Tag=cloudView?"active":null;
        CloudPanel.Visibility=cloudView?Visibility.Visible:Visibility.Collapsed;
        GalleryFolderTab.Tag = historyView || cloudView ? null : "active";
        GalleryCapturesTab.Tag = historyView && !cloudView ? "active" : null;
        CaptureHistoryPanel.Visibility = historyView && !cloudView ? Visibility.Visible : Visibility.Collapsed;
        GalleryList.Visibility = historyView || cloudView ? Visibility.Collapsed : Visibility.Visible;
        GalleryFolderControls.Visibility = historyView || cloudView ? Visibility.Collapsed : Visibility.Visible;
        GalleryMessage.Visibility = historyView || cloudView ? Visibility.Collapsed : Visibility.Visible;
    }
}
