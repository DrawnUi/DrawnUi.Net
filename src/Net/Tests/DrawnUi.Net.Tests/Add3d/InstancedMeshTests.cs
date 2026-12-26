using DrawnUi.Add3d;
using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Add3d
{
    public partial class SkiaScene3D
    {
        // Run preparation and shadow bounds through the headless renderer.
        internal void RenderBatchForTest() => Render(null, 1000, 520, 1);
    }
}

namespace DrawnUi.Net.Tests.Add3d
{
    public class InstancedMeshTests
    {
        static SkiaScene3D Layer() => new SkiaScene3D { Shadows = true }
            .Model("ball", new Model3D().Part("one", Mesh3D.Sphere(1), Colors.White));

        [Fact]
        public void Pan_reuses_the_upload_and_edits_and_tilt_refresh_it_in_place()
        {
            var layer = Layer();
            MeshInstance3D[] copies = [new(30, 20, 10, 90, Colors.Red), new(50, 80, 15)];
            var batch = layer.AddInstances("yard", "ball", copies);
            copies[0] = default;
            Assert.Equal(2, batch.Count);
            Assert.Single(layer.ObjectNames);
            layer.RenderBatchForTest();
            var initial = batch.Stream;
            var rows = initial.Rows;
            var version = initial.UploadedVersion;
            Assert.Equal(72, initial.Rows.Length);
            Assert.Equal(30f, initial.Rows[20]);
            Assert.Equal(50f, initial.Rows[56]);
            Assert.Equal(1f, initial.Rows[12]);
            Assert.Equal(0f, initial.Rows[13]);
            var bounds = batch.Bounds();
            batch.PanX(17);
            layer.RenderBatchForTest();
            Assert.Same(initial, batch.Stream);
            Assert.Equal(version, batch.Stream.UploadedVersion);
            Assert.Equal(bounds.Lo.X + 17, batch.Bounds().Lo.X, 4);
            batch.PanX(-103, -10, 100);
            layer.RenderBatchForTest();
            Assert.Same(initial, batch.Stream);
            Assert.Equal(version, batch.Stream.UploadedVersion);
            Assert.Equal(-3f, batch.Parameters.M41);
            Assert.True(batch.Bounds().Lo.X < -10 && batch.Bounds().Hi.X > 90);
            batch[1] = batch[1] with { X = 90 };
            layer.RenderBatchForTest();
            Assert.Same(initial, batch.Stream);
            Assert.Same(rows, batch.Stream.Rows);
            Assert.Equal(version + 1, batch.Stream.UploadedVersion);
            Assert.Equal(90f, batch.Stream.Rows[56]);
            var edited = (float[])rows.Clone();
            layer.Tilt += 10;
            layer.RenderBatchForTest();
            Assert.Same(initial, batch.Stream);
            Assert.Same(rows, batch.Stream.Rows);
            Assert.Equal(version + 2, batch.Stream.UploadedVersion);
            Assert.NotEqual(edited, batch.Stream.Rows);
            Assert.True(layer.Remove("yard"));
            Assert.Empty(layer.ObjectNames);
        }

        [Fact]
        public async Task Preparing_levels_reuses_the_same_task_until_the_model_changes()
        {
            var layer = Layer();
            var first = layer.PrepareLevelsAsync("ball");
            Assert.Same(first, layer.PrepareLevelsAsync("ball"));
            await first;
            Assert.Throws<ArgumentException>(() => { _ = layer.PrepareLevelsAsync("missing"); });
        }

        [Fact]
        public void Invalid_input_does_not_replace_existing_batch()
        {
            var layer = Layer();
            MeshInstance3D[] copies = [new(1, 2, 3)];
            var batch = layer.AddInstances("yard", "ball", copies);
            Assert.Throws<ArgumentException>(() => layer.AddInstances("yard", "missing", copies));
            Assert.Throws<ArgumentException>(() => layer.AddInstances("yard", "ball", Array.Empty<MeshInstance3D>()));
            Assert.Throws<ArgumentOutOfRangeException>(() => batch[0] = default);
            Assert.Throws<ArgumentOutOfRangeException>(() => batch.PanX(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => batch.PanX(0, 0, -1));
            layer.Model("two", new Model3D().Part("a", Mesh3D.Sphere(1), Colors.White)
                .Part("b", Mesh3D.Sphere(1), Colors.Blue));
            Assert.Throws<NotSupportedException>(() => layer.AddInstances("yard", "two", copies));
            layer.RenderBatchForTest();
            Assert.NotNull(batch.Stream);
        }
    }
}
