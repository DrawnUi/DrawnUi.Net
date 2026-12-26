using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace PartsStudio;

public sealed partial class StudioWindow : Window
{
    Product? active, accepted;
    bool syncing;

    int fileRequest;

    public StudioWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1120, 790));
        Stage.SizeChanged += (_, e) => active?.Resize((float)(e.NewSize.Width / e.NewSize.Height));
        Stage.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(PointerDown), true);
        Closed += (_, _) =>
        {
            ++fileRequest;
            var old = active;
            active = accepted = null;
            Stage.Content = null;
            old?.View.Dispose();
        };
    }

    internal void Start(bool check)
    {
        checking = check;
        Mount(Samples.Open(true));
        if (check) StartCheck();
    }

    void PointerDown(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Stage);
        if (point.Properties.IsLeftButtonPressed) Pick(point.Position.X, point.Position.Y);
    }

    void Pick(double x, double y)
    {
        if (Stage.ActualWidth <= 0 || Stage.ActualHeight <= 0) return;
        active?.Pick((float)(x / Stage.ActualWidth), (float)(y / Stage.ActualHeight),
                     (float)(Stage.ActualWidth / Stage.ActualHeight));
    }

    void Mount(Product next, string message = "")
    {
        ++fileRequest;
        var previous = active;
        active = next;
        var queue = DispatcherQueue;
        next.Resize((float)(Stage.ActualWidth / Stage.ActualHeight));
        next.Changed = () => queue.TryEnqueue(() =>
        {
            if (active != next) return;
            if (accepted != next)
            {
                accepted = next;
                Parts.ItemsSource = next.Parts.Select(p => $"{p.Material}  ·  {p.Name}").ToArray();
                Notice.Text = string.Join("\n", next.Warnings.Prepend(message)).Trim();
            }
            Sync(next);
        });
        next.Error = reason => queue.TryEnqueue(() =>
        {
            if (active != next) return;
            if (accepted is not { } prior || prior == next) { Notice.Text = reason; return; }
            var restored = new Product(prior.Name, prior.Data, prior.Catalog);
            restored.Turn(prior.Angle);
            restored.Magnify(prior.Zoom);
            restored.Finish(prior.Warm);
            restored.Select(prior.Selected);
            Mount(restored, reason);
        });
        if (checking) MonitorFrames(next);
        syncing = true;
        Parts.ItemsSource = null;
        syncing = false;
        Notice.Text = message;
        Sync(next);
        Stage.Content = next.View;
        previous?.View.Dispose();
    }

    void Sync(Product item)
    {
        syncing = true;
        ProductName.Text = item.Name;
        Details.Text = item.Summary + "\n" + item.Size;
        Parts.SelectedIndex = Array.FindIndex(item.Parts, p => p.Index == item.Selected);
        if (Parts.SelectedItem != null) Parts.ScrollIntoView(Parts.SelectedItem);
        Finish.IsChecked = item.Warm;
        Finish.Content = item.Catalog ? "Warm finish   + $25" : "Warm tint";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Finish, (string)Finish.Content);
        Price.Text = item.Catalog ? item.Price : "";
        Orbit.Value = item.Angle;
        Zoom.Value = item.Zoom * 100;
        syncing = false;
    }

    void SelectPart(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || active is not { } item) return;
        var index = Parts.SelectedIndex;
        item.Select(index >= 0 && index < item.Parts.Length ? item.Parts[index].Index : -1);
    }

    void ChangeFinish(object sender, RoutedEventArgs e)
    {
        if (active is not { } item) return;
        item.Finish(Finish.IsChecked == true);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Finish, (string)Finish.Content);
        Price.Text = item.Catalog ? item.Price : "";
    }

    void Rotate(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!syncing) active?.Turn((float)e.NewValue);
    }

    void Magnify(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!syncing) active?.Magnify((float)e.NewValue / 100);
    }

    void CameraClicked(object sender, RoutedEventArgs e) => Mount(Samples.Open(true));
    void VaseClicked(object sender, RoutedEventArgs e) => Mount(Samples.Open(false));

    async void OpenClicked(object sender, RoutedEventArgs e)
    {
        var request = ++fileRequest;
        try
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add(".glb");
            if (await picker.PickSingleFileAsync() is { } file) await Import(file, request);
        }
        catch (Exception ex) { if (request == fileRequest) Notice.Text = ex.Message; }
    }

    void DragOverFile(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems)) e.AcceptedOperation = DataPackageOperation.Copy;
    }

    async void DropFile(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var request = ++fileRequest;
        var deferral = e.GetDeferral();
        try
        {
            var files = await e.DataView.GetStorageItemsAsync();
            if (files.Count != 1 || files[0] is not StorageFile file)
                throw new InvalidDataException("Drop 1 GLB file.");
            await Import(file, request);
        }
        catch (Exception ex) { if (request == fileRequest) Notice.Text = ex.Message; }
        finally { deferral.Complete(); }
    }

    async Task Import(StorageFile file, int request)
    {
        using var input = await file.OpenStreamForReadAsync();
        if (input.Length > Inspection.MaxFile) throw new InvalidDataException("Choose GLB up to 32 MiB.");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes);
        if (request == fileRequest) Mount(new Product(file.Name, bytes));
    }
}
