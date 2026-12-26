using System.IO;
using Microsoft.UI.Xaml;
using Windows.Storage;

namespace PartsStudio;

public sealed partial class StudioWindow
{
    bool checking;
    int frames;
    long triangles => (long)(active?.View.World?.Stats.Triangles ?? 0);

    void MonitorFrames(Product product)
    {
        frames = 0;
        var render = product.View.Frame!;
        product.View.Frame = (view, time) =>
        {
            render(view, time);
            if (product == active)
                frames++;
        };
    }

    async void StartCheck()
    {
        const string log = "studio-check.txt";
        File.WriteAllText(log, "");
        void Report(string value) => File.AppendAllText(log, value + Environment.NewLine);
        async Task Wait(string label, Func<bool> condition)
        {
            for (int i = 0; i < 160; i++)
            {
                if (active == null) throw new OperationCanceledException();
                if (condition()) { Report($"{label} ({frames} frames, {triangles} triangles)"); return; }
                await Task.Delay(60);
            }
            throw new TimeoutException($"{label}: {ProductName.Text}, {Notice.Text}, {triangles} triangles, view {active?.View.DrawingRect}, world {active?.View.World != null}, list {Parts.Items.Count}");
        }
        bool Ready(int parts) => active == accepted && Parts.Items.Count == parts && frames > 0 && triangles > 0;
        async Task SelectCenter()
        {
            Pick(Stage.ActualWidth / 2, Stage.ActualHeight / 2);
            await Wait("Picked center", () => Parts.SelectedIndex >= 0 && active!.Selected >= 0);
            Report($"{Parts.SelectedItem}, {triangles} triangles, view {active?.View.DrawingRect}, world {active?.View.World != null}, list {Parts.Items.Count}");
        }
        try
        {
            await Wait("Camera loaded", () => Ready(9) && Price.Text == "$325");
            await SelectCenter();
            Parts.SelectedIndex = Parts.SelectedIndex == 0 ? 1 : 0;
            await Wait("List selection", () => active!.Selected == active.Parts[Parts.SelectedIndex].Index);
            Finish.IsChecked = true;
            ChangeFinish(Finish, new RoutedEventArgs());
            Orbit.Value = 22;
            Zoom.Value = 110;
            await Wait("Finish $350, orbit and zoom", () => Price.Text == "$350" && active!.Warm &&
                active.Angle == 22 && Math.Abs(active.Zoom - 1.1) < .001);
            var width = Stage.ActualWidth;
            AppWindow.Resize(new Windows.Graphics.SizeInt32(940, 680));
            await Wait("Resized", () => Stage.ActualWidth != width && Stage.ActualWidth > 0);
            Mount(Samples.Open(false));
            await Wait("Vase loaded", () => Ready(1));
            await SelectCenter();
            var previous = active;
            var bad = await StorageFile.GetFileFromPathAsync(Path.GetFullPath("../Checks/rejected.glb"));
            await Import(bad, ++fileRequest);
            await Wait("Rejected transparent model and restored selected vase", () =>
                Ready(1) && active != previous && Notice.Text.Contains("opaque") && Parts.SelectedIndex == 0);
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath("../Shared/product.glb"));
            await Import(file, ++fileRequest);
            await Wait("Custom GLB loaded", () => Ready(9) && ProductName.Text == file.Name && Price.Text == "");
            await SelectCenter();
            for (int i = 0; i < 6; i++)
            {
                bool camera = i % 2 == 1;
                Mount(Samples.Open(camera));
                await Wait($"Swap {i+1}", () => Ready(camera ? 9 : 1));
            }
            await SelectCenter();
            if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
            {
                presenter.Minimize();
                await Task.Delay(300);
                presenter.Restore();
                await Task.Delay(300);
                Mount(Samples.Open(false));
                await Wait("Restored window", () => Ready(1));
                await SelectCenter();
            }
            await CacheCheck.Run(Report);
            await CacheCheck.Run(Report, 1);
            Report("Reopened secondary window");
            Report("PASS");
        }
        catch (Exception ex) { Report("FAIL " + ex); Environment.ExitCode = 1; }
        finally { if (active != null) Close(); }
    }
}
