using Xunit;
using System.Reflection;
using System.Text.Json.Nodes;
using DrawnUi.Draw;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkiaSharp;
using System.Numerics;
using System.Text;
namespace DrawnUi.Add3d;

[Collection("Post GL")]
public class FinishTests
{
    const string Fixture = """{"asset":{"version":"2.0"},"extensionsUsed":["KHR_materials_variants","KHR_texture_transform"],"extensionsRequired":["KHR_materials_variants","KHR_texture_transform"],"extensions":{"KHR_materials_variants":{"variants":[{"name":"Cobalt"},{"name":"Gold"}]}},"buffers":[{"uri":"data:application/octet-stream;base64,AAAAAAAAAAAAAAAAAACAPwAAAAAAAAAAAAAAAAAAgD8AAAAAAAAAAAAAAAAAAIA/AAAAAAAAAAAAAIA/","byteLength":60}],"bufferViews":[{"buffer":0,"byteLength":36},{"buffer":0,"byteOffset":36,"byteLength":24}],"accessors":[{"bufferView":0,"componentType":5126,"type":"VEC3","count":3,"min":[0,0,0],"max":[1,1,0]},{"bufferView":1,"componentType":5126,"type":"VEC2","count":3}],"nodes":[{"mesh":0}],"scenes":[{"nodes":[0]}],"scene":0,"images":[{"uri":"data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFgAI/ScL6WQAAAABJRU5ErkJggg=="}],"textures":[{"source":0}],"materials":[{"name":"Original"},{"name":"Blue","pbrMetallicRoughness":{"baseColorTexture":{"index":0,"extensions":{"KHR_texture_transform":{"texCoord":1,"rotation":1.5707963,"offset":[0.2,0.3],"scale":[0.5,0.25]}}}}}],"meshes":[{"primitives":[{"attributes":{"POSITION":0,"TEXCOORD_1":1},"material":0,"extensions":{"KHR_materials_variants":{"mappings":[{"material":1,"variants":[0]}]}}},{"attributes":{"POSITION":0},"material":0}]}]}""";
    /// <summary>A file may say it cannot be shown without an extension (Khronos ClearCoatCarPaint does): the ones drawn here are read then too.</summary>
    [Fact]
    public void Extensions_the_engine_draws_are_accepted_as_required()
    {
        string[] drawn =
        [
            "KHR_materials_clearcoat", "KHR_materials_anisotropy", "KHR_materials_transmission", "KHR_materials_ior",
            "KHR_materials_volume", "KHR_materials_emissive_strength", "KHR_materials_unlit", "KHR_materials_variants",
            "KHR_texture_transform", "KHR_mesh_quantization",
        ];
        var doc = JsonNode.Parse(StrapAsset("strap.gltf"));
        doc["materials"][0]["extensions"] = new JsonObject
        {
            ["KHR_materials_clearcoat"] = new JsonObject { ["clearcoatFactor"] = 0.8, ["clearcoatRoughnessFactor"] = 0.1 },
            ["KHR_materials_anisotropy"] = new JsonObject { ["anisotropyStrength"] = 0.6, ["anisotropyRotation"] = 1.5 },
            ["KHR_materials_transmission"] = new JsonObject { ["transmissionFactor"] = 0.4 },
        };
        doc["extensionsUsed"] = new JsonArray(drawn.Select(e => (JsonNode)e).ToArray());
        doc["extensionsRequired"] = new JsonArray(drawn.Select(e => (JsonNode)e).ToArray());

        var material = Scene3D.Load(Encoding.UTF8.GetBytes(doc.ToJsonString()), null, StrapAsset).Materials[0];

        Assert.Equal(new Vector2(0.8f, 0.1f), material.Clearcoat);
        Assert.Equal(new Vector2(0.6f, 1.5f), material.Anisotropy);
        Assert.Equal(0.4f, material.Transmission.X);
    }

    static byte[] StrapAsset(string uri) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", uri));

    [Fact]
    public void External_sparse_strap_and_cubic_weights_match_authored_clip()
    {
        var bytes = StrapAsset("strap.gltf");
        Assert.Throws<InvalidDataException>(() => Scene3D.Load(bytes));
        var requests = new List<string>();
        var scene = Scene3D.Load(bytes, null, uri => { requests.Add(uri); return StrapAsset(uri); });
        Assert.Equal(new[] { "strap.bin", "leather.jpg" }, requests);
        var p = scene.Meshes[0][0];
        Assert.Equal(1617, p.Colors.Length);
        Assert.Contains(p.Colors,x => x.X < .99f);
        Assert.Equal(1, p.TargetCount);
        var local = new NodeTransform[2];
        var player = new Player3D(scene);
        void Sample(float t) {
            player.Main = new Track(scene.AnimationNamed("Fit"),t,false);
            player.Locals(scene,local);
        }
        Sample(.02f);
        Assert.True(local[1].S.Z < .35f);
        Sample(.34f);
        Assert.True(local[1].S.Z > 1.10f);
        Sample(.8f);
        Assert.InRange(local[1].S.Z, .999f, 1.001f);
        var resting = new Vector3[p.Positions.Length];
        var pressed = new Vector3[p.Positions.Length];
        Matrix4x4[] pose = [Matrix4x4.Identity, Matrix4x4.Identity];
        scene.PosedPositions(1,p,pose,resting,player.Morph);
        player.Main = new Track(scene.AnimationNamed("Flex"),.96f,false);
        player.Locals(scene,local);
        scene.PosedPositions(1,p,pose,pressed,player.Morph);
        Assert.True(resting.Zip(pressed,Vector3.Distance).Max() > .001f);
        var doc = JsonNode.Parse(bytes);
        var sparse = doc["accessors"].AsArray().First(x=>x["sparse"]!=null)["sparse"];
        sparse["count"]=int.MaxValue;
        Assert.Throws<InvalidDataException>(()=>Scene3D.Load(Encoding.UTF8.GetBytes(doc.ToJsonString()),null,StrapAsset));
    }

#if !CODEC_BRIDGE
    [Fact]
    public void Ktx2_without_its_package_takes_the_plain_picture_or_names_the_package()
    {
        var doc = JsonNode.Parse(StrapAsset("strap.gltf"));
        var texture = doc["textures"][0].AsObject();
        texture["extensions"] = new JsonObject { ["KHR_texture_basisu"] = new JsonObject { ["source"] = doc["images"].AsArray().Count } };
        doc["images"].AsArray().Add(new JsonObject { ["uri"] = "leather.ktx2", ["mimeType"] = "image/ktx2" });
        doc["extensionsUsed"] = new JsonArray("KHR_texture_basisu");
        byte[] Bytes() => Encoding.UTF8.GetBytes(doc.ToJsonString());

        var scene = Scene3D.Load(Bytes(), null, StrapAsset);
        Assert.True(scene.Images[scene.Materials[0].Texture].Width > 1);

        doc["extensionsRequired"] = new JsonArray("KHR_texture_basisu");
        var error = Assert.Throws<NotSupportedException>(() => Scene3D.Load(Bytes(), null, StrapAsset));
        Assert.Contains("DrawnUi.Add3d.Ktx2", error.Message);
    }
#else
    [Theory]
    [InlineData("packed")]
    [InlineData("khr")]
    public void Compressed_inputs_match_original_strap(string asset)
    {
        var seen = new List<string>();
        var scene = Scene3D.Load(StrapAsset(asset+".gltf"),null,uri => {seen.Add(uri);return StrapAsset(uri);});
        var plain = Scene3D.Load(StrapAsset("strap.gltf"),null,StrapAsset);
        var a = scene.Meshes[0][0];
        var b = plain.Meshes[0][0];
        Assert.Equal(b.Positions,a.Positions);
        Assert.Equal(b.Deltas,a.Deltas);
        Assert.Equal(b.Indices.Length,a.Indices.Length);
        Assert.Contains("leather.ktx2",seen);
        Assert.DoesNotContain("leather.jpg",seen);
        var image = scene.Images[scene.Materials[0].Texture];
        Assert.True(image.Width > 1 && image.Height > 1);
        Assert.Equal(image.Width * image.Height * 4,image.Rgba.Length);
        Assert.True(image.Rgba.ToArray().Distinct().Count()>16);
    }
#endif

    [Fact]
    public void Vulkan_and_Metal_finish_program_has_the_finish_and_the_plain_one_does_not()
    {
        var plain = Slots.Empty.Variant(false, 1);
        var finish = plain.WithFinish();
        Assert.NotEqual(plain, finish);
        Assert.Same(finish, plain.WithFinish());
        Assert.True(plain.WithCut(true).WithFinish().Cut);
        var text = Programs3D.SlotTexts(finish).Fs;
        Assert.Contains("uniform vec2 u_clearcoat;", text);
        Assert.Contains("uniform vec3 u_anisotropy;", text);
        // what those renderers do not give a surface
        Assert.DoesNotContain("v_color;", text);
        Assert.DoesNotContain("sampler2D u_transmit_map", text);
        Assert.DoesNotContain("u_clearcoat", Programs3D.SlotTexts(plain).Fs);
        Assert.Contains("u_clearcoat", Programs3D.MetalTexts(finish).Fs);
    }

    [Fact]
    public void Hermite_scales_tangents_by_segment_duration()
    {
        var c = new Channel3D { Cubic=true, Path=ChannelPath.Weights, Times=[0,2], Values=[0,0,2, 0,1,0] };
        Span<float> v = stackalloc float[1];
        Scene3D.Sample(c,1,1,v);
        Assert.Equal(1f,v[0]);
        Scene3D.Sample(c,-1,1,v);
        Assert.Equal(0f,v[0]);
        Scene3D.Sample(c,3,1,v);
        Assert.Equal(1f,v[0]);
    }

    [Fact]
    public void Dome_normals_join_without_changing_profile()
    {
        (float,float)[] profile = [(1,0),(.5f,.3f),(0,.4f)];
        var flat = Mesh3D.Lathe(profile,8);
        var smooth = Mesh3D.LatheSmooth(profile,8);
        Assert.True(flat.Positions.SequenceEqual(smooth.Positions));
        Assert.True(flat.Uvs.SequenceEqual(smooth.Uvs));
        Assert.Equal(smooth.Positions.Count, smooth.Tangents.Count);
        Assert.True(Vector4.Distance(smooth.Tangents[0],smooth.Tangents[16]) < 1e-5f);
        for (var i=0;i<smooth.Tangents.Count;i++)
        {
            var t=smooth.Tangents[i];
            Assert.Equal(-1f,t.W);
            Assert.InRange(MathF.Abs(Vector3.Dot(smooth.Normals[i],new Vector3(t.X,t.Y,t.Z))),0f,1e-5f);
        }
        for(int j=0; j<18; j+=2)
        {
            Assert.Equal(smooth.Normals[j+1],smooth.Normals[18+j]);
            Assert.Equal(Vector3.UnitY,smooth.Normals[19+j]);
        }
    }

    [Fact]
    public void Mixed_uv_and_finish_reset_on_gpu()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(128, 128),
            API = ContextAPI.OpenGL, APIVersion = new Version(3, 3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        byte[] Pixels(SkiaScene3D layer, int size=96)
        {
            var render = typeof(SkiaScene3D).GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var image = (SKImage)render.Invoke(layer,new object[]{gr,size,size,1f})!;
            Assert.NotNull(image);
            gr.ResetContext();
            using var bitmap = new SKBitmap(size,size,SKColorType.Rgba8888,SKAlphaType.Premul);
            Assert.True(image.ReadPixels(bitmap.Info,bitmap.GetPixels(),bitmap.RowBytes,0,0));
            return bitmap.Bytes;
        }
        var camera = new Camera3D(new Vector3(0,0,3),Vector3.Zero,40,.1f,100);
        var batchLayer = new SkiaScene3D().Model("link", new Model3D().Part("metal", Mesh3D.Cuboid(.4f,.2f,.2f), Colors.Gold));
        batchLayer.Camera = camera;
        Matrix4x4 left = Matrix4x4.CreateTranslation(-.45f,0,0), right = Matrix4x4.CreateTranslation(.45f,0,0);
        var copies = batchLayer.AddInstances("links","link",[MeshInstance3D.World(left),MeshInstance3D.World(right)]);
        Pixels(batchLayer);
        var pair = Pixels(batchLayer);
        var stream = copies.Stream;
        var turn = Matrix4x4.CreateScale(1.5f,1,.5f)*Matrix4x4.CreateRotationZ(.9f)*Matrix4x4.CreateTranslation(.4f,.2f,.6f);
        copies.SetTransforms([left,turn]);
        Assert.False(pair.SequenceEqual(Pixels(batchLayer)));
        Assert.Same(stream,copies.Stream);
        Assert.Throws<ArgumentException>(()=>copies.SetTransforms([right,default]));
        Assert.Equal(left,copies[0].WorldMatrix);
        copies.SetTransforms([left,right]);
        Assert.True(pair.SequenceEqual(Pixels(batchLayer)));
        var strap = new SkiaScene3D().ModelFromGltf("strap",StrapAsset("strap.gltf"),StrapAsset);
        strap.Camera = new Camera3D(new Vector3(.45f,2.25f,1.8f),new Vector3(0,1.823f,-.112f),38,.05f,100);
        Assert.True(strap.AddXyz("band","strap",Vector3.Zero));
        Assert.False(strap.PoseAt("band","Fit",float.NaN));
        Assert.True(strap.PoseAt("band","Flex",.42f));
        Pixels(strap);
        var unpressed = Pixels(strap);
        Assert.True(strap.PoseAt("band","Flex",.96f));
        Assert.False(unpressed.SequenceEqual(Pixels(strap)));
        Assert.True(strap.PoseAt("band","Flex",.42f));
        Assert.True(unpressed.SequenceEqual(Pixels(strap)));
        var watch = new SkiaScene3D().Model("case",new Model3D().Part("gold",Mesh3D.Sphere(.8f),Colors.Gold).Surface(.75f,.3f));
        // Keep asynchronously generated index levels fixed across pixel comparisons.
        watch.PrepareLevelsAsync("case").GetAwaiter().GetResult();
        watch.Camera=camera;
        Assert.True(watch.AddXyz("watch","case",Vector3.Zero));
        var first=Pixels(watch);
        var start=Pixels(watch);
        var stable=Pixels(watch);
        static int Diff(byte[] l,byte[] r) => l.Zip(r,(a,b)=>Math.Abs(a-b)).Sum();
        Assert.True(start.SequenceEqual(stable), $"unstable {Diff(first,start)} {Diff(start,stable)} sums {first.Sum(x=>(int)x)} {start.Sum(x=>(int)x)} {stable.Sum(x=>(int)x)}");
        Assert.True(watch.SetMaterialClearcoat("watch","gold",(1,.12f)));
        var lacquer=Pixels(watch);
        Assert.False(start.SequenceEqual(lacquer));
        Assert.True(watch.SetMaterialAnisotropy("watch","gold",(.8f,.6f)));
        Assert.False(lacquer.SequenceEqual(Pixels(watch)));
        Assert.True(watch.SetMaterialClearcoat("watch","gold",null));
        Assert.True(watch.SetMaterialAnisotropy("watch","gold",null));
        var reset=Pixels(watch);
        Assert.True(start.SequenceEqual(reset), $"first {Diff(first,start)} coat {Diff(start,lacquer)} reset {Diff(start,reset)}");
        Assert.True(watch.SetMaterialTransmission("watch","gold",(.9f,1.77f,.036f)));
        Assert.False(start.SequenceEqual(Pixels(watch)));
        Pixels(watch,120);
        Assert.True(watch.SetMaterialTransmission("watch","gold",null));
        Assert.True(start.SequenceEqual(Pixels(watch)));

        // Black base. Only emissive UV changes, sampling different halves of same image.
        using var stripes = new SKBitmap(16,16);
        stripes.Erase(SKColors.Red);
        for(int y=0;y<16;y++) for(int x=8;x<16;x++) stripes.SetPixel(x,y,SKColors.Blue);
        using var imageBytes = stripes.Encode(SKEncodedImageFormat.Png,100);
        var doc=JsonNode.Parse(Fixture)!;
        doc["images"]![0]!["uri"]="data:image/png;base64,"+Convert.ToBase64String(imageBytes.ToArray());
        doc["meshes"]![0]!["primitives"]!.AsArray().RemoveAt(1);
        var mat=doc["materials"]![1]!;
        mat["pbrMetallicRoughness"]!["baseColorFactor"]=new JsonArray(0,0,0,1);
        mat["emissiveFactor"]=new JsonArray(1,1,1);
        int Channel(float offset)
        {
            mat["emissiveTexture"]=new JsonObject { ["index"]=0, ["extensions"]=new JsonObject {
                ["KHR_texture_transform"]=new JsonObject { ["texCoord"]=1,["scale"]=new JsonArray(0,0),["offset"]=new JsonArray(offset,.5) }
            }};
            var layer=new SkiaScene3D().Model("sample",Encoding.UTF8.GetBytes(doc.ToJsonString()),"Cobalt");
            layer.Camera=camera;
            Assert.True(layer.AddXyz("part","sample",new Vector3(-.5f,-.5f,0)));
            var px=Pixels(layer);
            int channel=0;
            for(int i=0;i<px.Length;i+=4) channel+=px[i]-px[i+2];
            return channel;
        }
        Assert.True(Channel(.25f)>10000);
        Assert.True(Channel(.75f)<-10000);
    }

    [Fact]
    public void Named_finish_with_uv_override()
    {
        var mixed = Fixture.Replace("\"name\":\"Blue\"", "\"name\":\"Blue\",\"normalTexture\":{\"index\":0,\"texCoord\":1}");
        var multi = Scene3D.Load(Encoding.UTF8.GetBytes(mixed),"Cobalt").Meshes[0][0];
        Assert.Equal(new Vector4(1,0,multi.Uvs[1].X,multi.Uvs[1].Y),multi.NormalMetalUvs[1]);
        var bytes = Encoding.UTF8.GetBytes(Fixture);
        Assert.Equal(new[] { "Cobalt", "Gold" }, SkiaModel3D.VariantNames(bytes));
        var scene = Scene3D.Load(bytes,"Cobalt");
        var p = scene.Meshes[0][0];
        Assert.Equal(1, p.Material);
        Assert.Equal(0, scene.Meshes[0][1].Material);
        Assert.Equal(0, Scene3D.Load(bytes,"Gold").Meshes[0][0].Material);
        Assert.Equal(0, Scene3D.Load(bytes).Meshes[0][0].Material);
        Assert.True(Vector2.Distance(p.Uvs[1],new(.2f,.8f)) < .00001f);
        Assert.True(Vector2.Distance(p.Uvs[2],new(-.05f,.3f)) < .00001f);
        Assert.Throws<InvalidDataException>(()=>Scene3D.Load(bytes,"Missing"));
        Assert.Throws<InvalidDataException>(()=>Scene3D.Load(Encoding.UTF8.GetBytes(Fixture.Replace("[0]}]}}","[5]}]}}")),"Cobalt"));
    }
}
