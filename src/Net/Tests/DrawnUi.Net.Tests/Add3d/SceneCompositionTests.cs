using System.Numerics;
using DrawnUi.Add3d;
using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d
{
    // Objects placed in 3D on SkiaScene3D: transforms, attachments to objects and nodes (as DrawnUI for Rust).
    public class SceneCompositionTests
    {
        static SkiaScene3D Layer() => new SkiaScene3D()
            .Model("watch", new Model3D()
                .Part("case", Mesh3D.Sphere(1), Colors.White)
                .Part("lug", Mesh3D.Sphere(0.2f), Colors.White).Inside("case").At(0, 2, 0))
            .Model("strap", new Model3D().Part("band", Mesh3D.Sphere(0.5f), Colors.White));

        static void Near(Vector3 expected, Vector3 actual) =>
            Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"{expected} vs {actual}");

        [Fact]
        public void A_child_follows_its_parent_node()
        {
            var layer = Layer();
            Assert.True(layer.AddXyz("w", "watch", new Vector3(10, 0, 0)));
            Assert.True(layer.AddXyz("s", "strap", new Vector3(1, 0, 0)));
            Assert.True(layer.Attach("s", "w", "lug"));
            Near(new Vector3(11, 2, 0), layer.WorldTransform("s")!.Value.Translation);
            Near(new Vector3(10, 2, 0), layer.NodeWorldTransform("w", "lug")!.Value.Translation);
            // Turning the parent turns the child with it: 90 degrees about Y takes +x to -z.
            Assert.True(layer.SetTransform("w", new Vector3(10, 0, 0), new Vector3(0, 90, 0), Vector3.One));
            Near(new Vector3(10, 2, -1), layer.WorldTransform("s")!.Value.Translation);
        }

        [Fact]
        public void Loops_unknown_nodes_and_bad_values_are_refused()
        {
            var layer = Layer();
            layer.AddXyz("a", "strap", Vector3.Zero);
            layer.AddXyz("b", "strap", Vector3.Zero);
            Assert.True(layer.Attach("b", "a"));
            Assert.False(layer.Attach("a", "b"));
            Assert.False(layer.Attach("a", "a"));
            Assert.False(layer.Attach("b", "a", "nothing"));
            Assert.False(layer.SetTransform("a", Vector3.Zero, Vector3.Zero, new Vector3(1, 0, 1)));
            Assert.False(layer.SetTransform("a", new Vector3(float.NaN, 0, 0), Vector3.Zero, Vector3.One));
            // A field object needs a transform before it can be attached.
            layer.Add("field", "strap", 0, 0, 10);
            Assert.False(layer.Attach("field", "a"));
        }

        [Fact]
        public void Detaching_or_removing_the_parent_keeps_the_child_in_place()
        {
            var layer = Layer();
            layer.AddXyz("w", "watch", new Vector3(5, 0, 0));
            layer.AddXyz("s", "strap", new Vector3(1, 0, 0));
            layer.Attach("s", "w", "lug");
            var before = layer.WorldTransform("s")!.Value.Translation;
            Assert.True(layer.Detach("s"));
            Assert.False(layer.Detach("s"));
            Near(before, layer.WorldTransform("s")!.Value.Translation);
            layer.Attach("s", "w");
            layer.SetTransform("s", new Vector3(1, 0, 0), Vector3.Zero, Vector3.One);
            before = layer.WorldTransform("s")!.Value.Translation;
            Assert.True(layer.Remove("w"));
            Near(before, layer.WorldTransform("s")!.Value.Translation);
        }

        [Fact]
        public void A_posed_node_carries_what_hangs_from_it()
        {
            var layer = Layer();
            layer.AddXyz("w", "watch", Vector3.Zero);
            layer.AddXyz("s", "strap", Vector3.Zero);
            layer.Attach("s", "w", "lug");
            Assert.True(layer.SetNodePose("w", "lug", new Vector3(0, 3, 0), null));
            Near(new Vector3(0, 3, 0), layer.WorldTransform("s")!.Value.Translation);
            // Turning the case 90 degrees about Z takes the lug from +y to -x.
            Assert.True(layer.SetNodePose("w", "case", null, new Vector3(0, 0, 90)));
            Near(new Vector3(-3, 0, 0), layer.NodeWorldTransform("w", "lug")!.Value.Translation);
            Assert.True(layer.SetNodePose("w", "lug", null, null));
            Near(new Vector3(-2, 0, 0), layer.WorldTransform("s")!.Value.Translation);
            Assert.False(layer.SetNodePose("w", "nothing", Vector3.One, null));
            Assert.False(layer.SetNodePose("w", "lug", new Vector3(float.NaN, 0, 0), null));
        }

        [Fact]
        public void Camera_is_set_and_cleared()
        {
            var layer = Layer();
            Assert.Null(layer.Camera);
            var camera = new Camera3D(new Vector3(0, 2, 8), Vector3.Zero, 40, 0.1f, 100);
            layer.Camera = camera;
            Assert.Equal(camera, layer.Camera);
            layer.Camera = null;
            Assert.Null(layer.Camera);
        }
    }
}
