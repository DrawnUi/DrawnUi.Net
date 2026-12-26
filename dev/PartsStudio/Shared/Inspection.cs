using System.IO;
using DrawnUi.Views;
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;

namespace PartsStudio;

// Read metadata only. World3D still validates and decodes geometry on its render thread.
internal record Inspection(Vector3 Min, Vector3 Max, long TextureBytes)
{
    public const int MaxFile = 32 * 1024 * 1024;
    public static Inspection Read(byte[] data)
    {
        int U(int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset,4));
        if (data.Length < 20 || data.Length > MaxFile || U(0)!=0x46546c67 || U(4)!=2 ||
            U(8)!=data.Length || U(16)!=0x4e4f534a || U(12)<2 || U(12)>data.Length-20)
            throw new InvalidDataException("Choose a self-contained GLB 2.0 file up to 32 MiB.");
        using var doc = JsonDocument.Parse(data.AsMemory(20,U(12)));
        var json = doc.RootElement;
        var nodes = json.GetProperty("nodes");
        Vector3 lo = new(float.PositiveInfinity), hi = new(float.NegativeInfinity);
        var visited = new HashSet<int>();
        Vector3 V(JsonElement a) => new(a[0].GetSingle(),a[1].GetSingle(),a[2].GetSingle());
        void Visit(int id, Matrix4x4 parent, int depth)
        {
            if (depth > 128 || !visited.Add(id)) throw new InvalidDataException("Check model hierarchy for repeated nodes or excessive depth.");
            var n = nodes[id];
            Matrix4x4 local;
            if (n.TryGetProperty("matrix",out var m)) {
                float F(int i) => m[i].GetSingle();
                local = new(F(0),F(1),F(2),F(3),F(4),F(5),F(6),F(7),F(8),F(9),F(10),F(11),F(12),F(13),F(14),F(15));
            } else {
                local = Matrix4x4.CreateScale(n.TryGetProperty("scale",out var s)?V(s):Vector3.One);
                if (n.TryGetProperty("rotation",out var q)) local *= Matrix4x4.CreateFromQuaternion(new Quaternion(V(q),q[3].GetSingle()));
                if (n.TryGetProperty("translation",out var t)) local *= Matrix4x4.CreateTranslation(V(t));
            }
            var pose = local * parent;
            if (n.TryGetProperty("mesh",out var mesh))
                foreach (var p in json.GetProperty("meshes")[mesh.GetInt32()].GetProperty("primitives").EnumerateArray()) {
                    if (p.TryGetProperty("extensions",out var ext) && ext.TryGetProperty("KHR_draco_mesh_compression",out _))
                        throw new InvalidDataException("Export again without Draco compression.");
                    var position=json.GetProperty("accessors")[p.GetProperty("attributes").GetProperty("POSITION").GetInt32()];
                    if (!position.TryGetProperty("min",out var min)|| !position.TryGetProperty("max",out var max))
                        throw new InvalidDataException("Re-export with POSITION min and max bounds.");
                    var a=V(min); var b=V(max);
                    for(int i=0;i<8;i++) {
                        var v=Vector3.Transform(new Vector3((i&1)==0?a.X:b.X,(i&2)==0?a.Y:b.Y,(i&4)==0?a.Z:b.Z),pose);
                        lo=Vector3.Min(lo,v); hi=Vector3.Max(hi,v);
                    }
                }
            if(n.TryGetProperty("children",out var children))
                foreach(var child in children.EnumerateArray()) Visit(child.GetInt32(),pose,depth+1);
        }
        var scene=json.GetProperty("scenes")[json.TryGetProperty("scene",out var si)?si.GetInt32():0];
        foreach(var root in scene.GetProperty("nodes").EnumerateArray()) Visit(root.GetInt32(),Matrix4x4.Identity,0);
        if (!float.IsFinite((hi-lo).Length()) || (hi-lo).Length() < 1e-8f) throw new InvalidDataException("No measurable geometry in default scene.");
        long memory=0;
        if(json.TryGetProperty("images",out var images)) foreach(var image in images.EnumerateArray()) {
            if(!image.TryGetProperty("bufferView",out var idx)) throw new InvalidDataException("Embed textures in binary buffer views.");
            var view=json.GetProperty("bufferViews")[idx.GetInt32()];
            int at=checked(28+U(12)+(view.TryGetProperty("byteOffset",out var off)?off.GetInt32():0));
            int len=view.GetProperty("byteLength").GetInt32();
            if (at<28 || len<1 || at>data.Length-len) throw new InvalidDataException("Texture extends beyond binary data.");
            using var stream=new MemoryStream(data,at,len,false);
            using var codec=SkiaSharp.SKCodec.Create(stream);
            if(codec==null) throw new InvalidDataException("Unreadable image. Export textures as PNG or JPEG.");
            memory=checked(memory+4L*codec.Info.Width*codec.Info.Height);
            if(memory>128L*1024*1024) throw new InvalidDataException("Textures exceed 128 MiB decoded. Reduce image sizes.");
        }
        return new(lo,hi,memory);
    }
}