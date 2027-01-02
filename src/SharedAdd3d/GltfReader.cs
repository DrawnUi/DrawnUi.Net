#nullable disable
using System.Numerics;
using System.Text.Json;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace DrawnUi.Add3d;

internal sealed partial class Scene3D
{
    /// <summary>Reads a .glb (or a .gltf with its buffers embedded as data: URIs).</summary>
    public static Scene3D Load(byte[] bytes, string variant = null, Func<string, byte[]> resolve = null)
    {
        var (json, bin) = SplitGlb(bytes);
        using var doc = JsonDocument.Parse(json);
        return new GltfReader(doc.RootElement, bin, variant, resolve).Read();
    }

    static (ReadOnlyMemory<byte> Json, byte[] Bin) SplitGlb(byte[] bytes)
    {
        if (bytes.Length >= 20 && bytes[0] == (byte)'g' && bytes[1] == (byte)'l' && bytes[2] == (byte)'T' && bytes[3] == (byte)'F')
        {
            var length = Math.Min(BitConverter.ToInt32(bytes, 8), bytes.Length);
            ReadOnlyMemory<byte> json = default;
            byte[] bin = null;
            var at = 12;
            while (at + 8 <= length)
            {
                var chunkLength = BitConverter.ToInt32(bytes, at);
                var chunkType = BitConverter.ToUInt32(bytes, at + 4);
                var start = at + 8;
                if (chunkLength < 0 || start + chunkLength > length)
                    throw new InvalidDataException("broken GLB chunk");
                if (chunkType == 0x4E4F534A) // JSON
                    json = new ReadOnlyMemory<byte>(bytes, start, chunkLength);
                else if (chunkType == 0x004E4942) // BIN
                    bin = bytes.AsSpan(start, chunkLength).ToArray();
                at = start + chunkLength;
            }
            if (json.IsEmpty)
                throw new InvalidDataException("GLB without a JSON chunk");
            return (json, bin);
        }
        var first = Array.FindIndex(bytes, b => b is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0xEF or 0xBB or 0xBF));
        if (first < 0 || bytes[first] != (byte)'{')
            throw new InvalidDataException("not a glTF or GLB file");
        return (bytes, null);
    }

    const string Variants = "KHR_materials_variants";
    internal static string[] VariantNames(byte[] bytes)
    {
        using var doc = JsonDocument.Parse(SplitGlb(bytes).Json);
        return Names(doc.RootElement);
    }
    static bool Extension(JsonElement obj, string key, out JsonElement value)
    {
        value = default;
        return obj.TryGetProperty("extensions", out var extensions) && extensions.TryGetProperty(key, out value);
    }
    static string[] Names(JsonElement root)
    {
        if (!Extension(root, Variants, out var ext)) return System.Array.Empty<string>();
        var names = ext.GetProperty("variants").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray();
        if (names.Any(x => x == null) || names.Distinct().Count() != names.Length)
            throw new InvalidDataException("Missing or ambiguous variant name");
        return names;
    }

    sealed class GltfReader
    {
        const string Ext = "EXT_meshopt_compression", Khr = "KHR_meshopt_compression", Basis = "KHR_texture_basisu", WebP = "EXT_texture_webp";
        const int Budget = 256 * 1024 * 1024;
        readonly Dictionary<int,byte[]> _expanded = new();
        readonly HashSet<int> _basisImages = new(), _unused = new();
        int _remaining = Budget;
        readonly JsonElement _root;
        Scene3D _scene;
        readonly byte[] _bin;
        readonly List<byte[]> _buffers = new();

        readonly JsonElement[] _accessors, _views, _textures;

        readonly int _selected, _count;
        readonly JsonElement[] _materials;
        readonly Func<string, byte[]> _resolve;
        readonly Dictionary<string, byte[]> _resources = new(StringComparer.Ordinal);
        byte[] Resource(string uri)
        {
            if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return DataUri(uri) ?? throw new InvalidDataException("Invalid base64 URI");
            if (!_resources.TryGetValue(uri, out var data))
                _resources[uri] = data = _resolve?.Invoke(uri) ?? throw new InvalidDataException($"Unresolved glTF resource {uri}");
            return data;
        }

        public GltfReader(JsonElement root, byte[] bin, string variant, Func<string, byte[]> resolve)
        {
            _resolve = resolve;
            _root = root;
            var names = Names(root);
            _count = names.Length;
            _selected = variant == null ? -1 : System.Array.IndexOf(names, variant);
            if (variant != null && _selected < 0) throw new InvalidDataException($"Unknown variant {variant}");
            _materials = Array("materials");
            _bin = bin;
            _accessors = Array("accessors");
            _views = Array("bufferViews");
            _textures = Array("textures");
        }

        JsonElement[] Array(string name) =>
            _root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Array
                ? e.EnumerateArray().ToArray()
                : System.Array.Empty<JsonElement>();

        static int Int(JsonElement e, string name, int fallback = -1) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : fallback;

        static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        static float[] Floats(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array)
                return null;
            return v.EnumerateArray().Select(x => x.GetSingle()).ToArray();
        }

        bool Required(string key) => _root.TryGetProperty("extensionsRequired", out var list)
            && list.EnumerateArray().Any(v=>v.GetString()==key);

        byte[] Expand(int kind, ReadOnlySpan<byte> source, int size, int stride = 0, int filter = 0, bool khr = false)
        {
            Spend(size);
            var result = new byte[size];
            Expand(kind, source, result, stride, filter, khr);
            return result;
        }

        void Spend(int size)
        {
            if (size <= 0 || size > _remaining) throw new InvalidDataException("Decoded asset budget exceeded");
            _remaining -= size;
        }

        unsafe void Expand(int kind, ReadOnlySpan<byte> source, Span<byte> target, int stride = 0, int filter = 0, bool khr = false)
        {
            fixed (byte* src = source, dst = target)
                if (NativeCodecs.Decode(kind, src, source.Length, dst, target.Length, stride, filter, khr) != 1)
                    throw new InvalidDataException("Unsupported or malformed compressed asset");
        }

        void ExpandViews(JsonElement[] buffers)
        {
            bool needMesh = Required(Khr) || Required(Ext);
            for (int i = 0; i < _views.Length; i++)
            {
                var view = _views[i];
                bool khr = Extension(view,Khr,out var options);
                if (khr && Extension(view,Ext,out _)) throw new InvalidDataException("Ambiguous Meshopt view");
                if (!khr && !Extension(view,Ext,out options)) continue;
                int dst = Int(view,"buffer"), src = Int(options,"buffer");
                int start = Int(options,"byteOffset",0), length = Int(options,"byteLength");
                int count = Int(options,"count"), stride = Int(options,"byteStride");
                int offset = Int(view,"byteOffset",0), size = Int(view,"byteLength");
                if ((uint)src >= _buffers.Count || (uint)dst >= buffers.Length || start < 0 || length <= 0 ||
                    length > _buffers[src].Length - start || count <= 0 || stride is < 1 or > 256 ||
                    (long)stride * count != size || Int(view,"byteStride",stride) != stride ||
                    offset < 0 || offset + (long)size > Int(buffers[dst],"byteLength"))
                    throw new InvalidDataException("Invalid Meshopt range");
                if (!needMesh && _buffers[dst].Length >= (long)offset+size) continue;
                int mode = Str(options,"mode") switch { "ATTRIBUTES"=>1, "TRIANGLES"=>2, "INDICES"=>3,
                    _=>throw new InvalidDataException("Invalid Meshopt mode") };
                int filter = Str(options,"filter") switch { null or "NONE"=>0, "OCTAHEDRAL"=>1, "QUATERNION"=>2,
                    "EXPONENTIAL"=>3,"COLOR" when khr=>4, _=>throw new InvalidDataException("Invalid Meshopt filter") };
                if (!NativeCodecs.Meshopt) throw new NotSupportedException(NativeCodecs.NoMeshopt);
                _expanded[i] = Expand(mode,_buffers[src].AsSpan(start,length),size,stride,filter,khr);
            }
        }

        int ImageIndex(JsonElement texture) => Extension(texture,Basis,out var ext) && NativeCodecs.Ktx2 || Extension(texture,WebP,out ext)
            ? Int(ext,"source") : Int(texture,"source");

        void SelectImages(int count)
        {
            foreach (var texture in _textures)
            {
                bool basis = Extension(texture,Basis,out var ktx2), webp = Extension(texture,WebP,out var ext);
                if (!basis && !webp) continue;
                if (basis && (uint)Int(ktx2,"source") >= count) throw new InvalidDataException("Invalid Basis image");
                if (webp && (uint)Int(ext,"source") >= count) throw new InvalidDataException("Invalid WebP image");
                int image = ImageIndex(texture);
                if (basis && NativeCodecs.Ktx2)
                    _basisImages.Add(image);
                else if (basis && Required(Basis) || (uint)image >= count)
                    throw new NotSupportedException(NativeCodecs.NoKtx2);
                _unused.Add(Int(texture,"source"));
                if (basis) _unused.Add(Int(ktx2,"source"));
                if (webp) _unused.Add(Int(ext,"source"));
            }
            foreach (var texture in _textures) _unused.Remove(ImageIndex(texture));
        }

        public Scene3D Read()
        {
            var buffers = Array("buffers");
            foreach (var b in buffers)
            {
                var uri = Str(b, "uri");
                if (uri == null)
                    _buffers.Add(_buffers.Count == 0 && _bin != null ? _bin :
                        _views.Any(v=>Int(v,"buffer")==_buffers.Count && (Extension(v,Ext,out _) || Extension(v,Khr,out _)))
                        ? System.Array.Empty<byte>() : throw new InvalidDataException("no binary chunk"));
                else
                    _buffers.Add(Resource(uri));
            }

            ExpandViews(buffers);
            var images = Array("images");
            SelectImages(images.Length);
            var scene = new Scene3D
            {
                Name = Array("scenes").Select(s => Str(s, "name")).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "a glTF model",
                Images = ReadImages(images),
                Materials = Array("materials").Select(ReadMaterial).ToArray(),
                Meshes = Array("meshes").Select(ReadMesh).ToArray(),
                Skins = Array("skins").Select(ReadSkin).ToArray(),
            };

            var nodes = Array("nodes");
            scene.Nodes = nodes.Select(ReadNode).ToArray();
            for (var i = 0; i < nodes.Length; i++)
            {
                if (!nodes[i].TryGetProperty("children", out var children))
                    continue;
                foreach (var child in children.EnumerateArray())
                {
                    var c = child.GetInt32();
                    if (c >= 0 && c < scene.Nodes.Length && c != i)
                        scene.Nodes[c].Parent = i;
                }
            }

            var meshes = Array("meshes");
            for (int i = 0; i < nodes.Length; i++)
            {
                var node = scene.Nodes[i];
                if (node.Mesh < 0 || node.Mesh >= meshes.Length) continue;
                var surfaces = scene.Meshes[node.Mesh];
                int width = surfaces.FirstOrDefault()?.TargetCount ?? 0;
                if (surfaces.Any(p => p.TargetCount != width)) throw new InvalidDataException("Inconsistent target counts");
                if (width == 0) continue;
                scene.HasMorphs = true;
                var weights = Floats(nodes[i], "weights") ?? Floats(meshes[node.Mesh], "weights");
                if (weights == null) continue;
                if (weights.Length != width) throw new InvalidDataException("Invalid morph defaults");
                weights.AsSpan().CopyTo(node.Rest.Morph);
            }
            _scene = scene;
            scene.Animations = Array("animations").Select(ReadAnimation).ToArray();
            scene.Finish();
            scene.PrepareOutlines();
            // The first frame asks whether a texel can cut a surface away: known here, on the thread that reads the file.
            if (!OperatingSystem.IsBrowser())
                foreach (var material in scene.Materials)
                    if (material.Texture >= 0 && material.Texture < scene.Images.Length)
                        _ = scene.Images[material.Texture].MinAlpha;

            return scene;
        }

        /// <summary>The images, decoded side by side (most of a big file's read time); in order in the browser, which has one thread.</summary>
        Image3D[] ReadImages(JsonElement[] images)
        {
            var read = new Image3D[images.Length];
            if (_resolve != null || _basisImages.Count != 0 || OperatingSystem.IsBrowser() || images.Length < 2)
                for (var i = 0; i < images.Length; i++)
                    read[i] = ReadImage(images[i], i);
            else
                Parallel.For(0, images.Length, i => read[i] = ReadImage(images[i], i));
            return read;
        }

        Image3D ReadImage(JsonElement image, int index)
        {
            if (_unused.Contains(index)) return new Image3D(1, 1, [255,255,255,255]);
            byte[] encoded = null;
            var view = Int(image, "bufferView");
            if (view >= 0)
            {
                var (bytes, offset, length, _) = View(view);
                encoded = bytes.AsSpan(offset, length).ToArray();
            }
            else if (Str(image, "uri") is { } uri)
                encoded = _resolve != null ? Resource(uri) : DataUri(uri);
            if (_basisImages.Contains(index))
            {
                if (encoded == null || encoded.Length < 104) throw new InvalidDataException("Invalid KTX2 image");
                int width=BitConverter.ToInt32(encoded,20), height=BitConverter.ToInt32(encoded,24);
                if (width is < 4 or > 8192 || height is < 4 or > 8192) throw new InvalidDataException("Invalid KTX2 size");
                Spend(width * height * 4);
                var picture = new Image3D(width, height);
                Expand(0, encoded, picture.Rgba);
                GC.KeepAlive(picture);
                return picture;
            }
            return DecodeImage(encoded) ?? new Image3D(1, 1, [255, 255, 255, 255]);
        }

        Material3D ReadMaterial(JsonElement m)
        {
            var material = new Material3D
            {
                Name = Str(m, "name") ?? "",
                DoubleSided = m.TryGetProperty("doubleSided", out var ds) && ds.ValueKind == JsonValueKind.True,
                Blend = Str(m, "alphaMode") == "BLEND",
                Mask = Str(m, "alphaMode") == "MASK" ? (m.TryGetProperty("alphaCutoff", out var cutoff) && cutoff.ValueKind == JsonValueKind.Number ? cutoff.GetSingle() : 0.5f) : -1,
            };
            if (m.TryGetProperty("pbrMetallicRoughness", out var pbr))
            {
                if (Floats(pbr, "baseColorFactor") is { Length: 4 } c)
                    material.Color = new Vector4(c[0], c[1], c[2], c[3]);
                if (pbr.TryGetProperty("roughnessFactor", out var rough) && rough.ValueKind == JsonValueKind.Number)
                    material.Roughness = Math.Clamp(rough.GetSingle(), 0, 1);
                if (pbr.TryGetProperty("baseColorTexture", out var bct))
                    material.Texture = Source(bct);
                material.Metallic = pbr.TryGetProperty("metallicFactor", out var metal) && metal.ValueKind == JsonValueKind.Number ? Math.Clamp(metal.GetSingle(), 0, 1) : 1;
                if (pbr.TryGetProperty("metallicRoughnessTexture", out var mrt))
                    material.MetalRoughMap = Source(mrt);
            }
            else
                material.Metallic = 1;
            if (m.TryGetProperty("normalTexture", out var nt))
            {
                material.NormalMap = Source(nt);
                material.NormalScale = nt.TryGetProperty("scale", out var scale) && scale.ValueKind == JsonValueKind.Number ? scale.GetSingle() : 1;
            }
            if (m.TryGetProperty("occlusionTexture", out var ot))
            {
                material.OcclusionMap = Source(ot);
                material.OcclusionStrength = ot.TryGetProperty("strength", out var strength) && strength.ValueKind == JsonValueKind.Number ? strength.GetSingle() : 1;
            }
            if (m.TryGetProperty("emissiveTexture", out var et))
                material.EmissiveMap = Source(et);
            if (Extension(m, "KHR_materials_clearcoat", out var coat))
                material.Clearcoat = Finish3D.Clamp(new Vector2(Factor(coat,"clearcoatFactor"), Factor(coat,"clearcoatRoughnessFactor")), true);
            if (Extension(m, "KHR_materials_anisotropy", out var brush))
                material.Anisotropy = Finish3D.Clamp(new Vector2(Factor(brush,"anisotropyStrength"), Factor(brush,"anisotropyRotation")), false);
            static float Factor(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetSingle() : 0;
            if (Extension(m, "KHR_materials_transmission", out var glass))
            {
                float ior = Extension(m, "KHR_materials_ior", out var optics) && optics.TryGetProperty("ior", out var index) ? index.GetSingle() : 1.5f;
                float depth = Extension(m, "KHR_materials_volume", out var volume) ? Factor(volume,"thicknessFactor") : 0;
                material.Transmission = Finish3D.Glass(Factor(glass,"transmissionFactor"), ior, depth);
            }
            material.Unlit = m.TryGetProperty("extensions", out var exts) && exts.ValueKind == JsonValueKind.Object && exts.TryGetProperty("KHR_materials_unlit", out _);
            if (Floats(m, "emissiveFactor") is { Length: 3 } e)
            {
                var k = m.TryGetProperty("extensions", out var ext) && ext.TryGetProperty("KHR_materials_emissive_strength", out var es)
                    && es.TryGetProperty("emissiveStrength", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : 1;
                material.Emissive = new Vector3(e[0], e[1], e[2]) * k;
            }
            return material;
        }

        /// <summary>The image a texture reference ({"index": n}) shows, -1 = none.</summary>
        int Source(JsonElement reference)
        {
            var texture = Int(reference, "index");
            return texture >= 0 && texture < _textures.Length ? ImageIndex(_textures[texture]) : -1;
        }

        int MaterialIndex(JsonElement p)
        {
            int index = Int(p, "material");
            if (!Extension(p, Variants, out var ext)) return index;
            var seen = new HashSet<int>();
            foreach (var mapping in ext.GetProperty("mappings").EnumerateArray())
            {
                int m = Int(mapping, "material");
                if ((uint)m >= (uint)_materials.Length) throw new InvalidDataException("Invalid variant material");
                foreach (var v in mapping.GetProperty("variants").EnumerateArray())
                {
                    int id = v.GetInt32();
                    if ((uint)id >= (uint)_count || !seen.Add(id)) throw new InvalidDataException("Invalid or repeated variant");
                    if (id == _selected) index = m;
                }
            }
            return index;
        }

        (int Set, Matrix3x2 Map)[] Mapping(int index)
        {
            var result = new (int, Matrix3x2)?[5];
            if (index >= 0)
            {
                var m = _materials[index];
                if (m.TryGetProperty("pbrMetallicRoughness", out var pbr))
                {
                    Read(pbr, "baseColorTexture", 0);
                    Read(pbr, "metallicRoughnessTexture", 2);
                }
                Read(m, "normalTexture", 1);
                Read(m, "occlusionTexture", 4);
                Read(m, "emissiveTexture", 3);
            }
            var first = result[0] ?? (0, Matrix3x2.Identity);
            return result.Select(x => x ?? first).ToArray();

            void Read(JsonElement owner, string key, int slot)
            {
                if (!owner.TryGetProperty(key, out var info)) return;
                int set = Int(info, "texCoord", 0);
                var map = Matrix3x2.Identity;
                if (Extension(info, "KHR_texture_transform", out var tr))
                {
                    set = Int(tr, "texCoord", set);
                    Vector2 Pair(string name, Vector2 fallback)
                    {
                        if (!tr.TryGetProperty(name, out var pair)) return fallback;
                        if (pair.GetArrayLength() != 2) throw new InvalidDataException("Expected UV pair");
                        return new Vector2(Number(pair[0]), Number(pair[1]));
                    }
                    static float Number(JsonElement v) => float.IsFinite(v.GetSingle()) ? v.GetSingle() : throw new InvalidDataException("Invalid UV component");
                    float angle = tr.TryGetProperty("rotation", out var r) ? Number(r) : 0;
                    map = Matrix3x2.CreateScale(Pair("scale", Vector2.One)) * Matrix3x2.CreateRotation(angle)
                        * Matrix3x2.CreateTranslation(Pair("offset", Vector2.Zero));
                }
                if (set < 0) throw new InvalidDataException("Invalid texture coordinate index");
                result[slot] = (set, map);
            }
        }

        Primitive3D[] ReadMesh(JsonElement mesh)
        {
            var result = new List<Primitive3D>();
            if (!mesh.TryGetProperty("primitives", out var primitives))
                return result.ToArray();
            foreach (var p in primitives.EnumerateArray())
            {
                if (Int(p, "mode", 4) != 4 || !p.TryGetProperty("attributes", out var attributes))
                    continue;
                var position = Int(attributes, "POSITION");
                if (position < 0)
                    continue;
                var positions = Vectors3(position);
                var n = positions.Length;
                var normal = Int(attributes, "NORMAL");
                int selected = MaterialIndex(p);
                var mappings = Mapping(selected);
                var (set, map) = mappings[0];
                var uv = Int(attributes, $"TEXCOORD_{set}");
                if (uv < 0 && set != 0) throw new InvalidDataException($"Missing TEXCOORD_{set}");
                var joints = Int(attributes, "JOINTS_0");
                var weights = Int(attributes, "WEIGHTS_0");
                var tangent = Int(attributes, "TANGENT");
                var indices = Int(p, "indices");
                var primitive = new Primitive3D
                {
                    Positions = positions,
                    Colors = Colors(Int(attributes, "COLOR_0"), n),
                    Normals = normal >= 0 ? Vectors3(normal) : Enumerable.Repeat(Vector3.UnitY, n).ToArray(),
                    Uvs = uv >= 0 ? Vectors2(uv) : new Vector2[n],
                    Joints = joints >= 0 ? Vectors4(joints) : System.Array.Empty<Vector4>(),
                    Weights = weights >= 0 ? Vectors4(weights) : System.Array.Empty<Vector4>(),
                    Indices = indices >= 0 ? Accessor(indices, 1).Select(x => (uint)x).ToArray() : Enumerable.Range(0, n).Select(x => (uint)x).ToArray(),
                    Material = selected,
                    Tangents = tangent >= 0 ? Vectors4(tangent) : System.Array.Empty<Vector4>(),
                };
                if (!map.IsIdentity)
                    for (int j = 0; j < primitive.Uvs.Length; j++)
                        primitive.Uvs[j] = Math3D.Transform(primitive.Uvs[j], map);
                if (mappings.Any(t => t != mappings[0]))
                {
                    Vector2[] Stream(int slot)
                    {
                        if (mappings[slot] == mappings[0]) return primitive.Uvs;
                        var (index, tr) = mappings[slot];
                        int source = Int(attributes, $"TEXCOORD_{index}");
                        if (source < 0) throw new InvalidDataException($"Missing TEXCOORD_{index}");
                        var values = Vectors2(source);
                        if (values.Length != n) throw new InvalidDataException("Invalid UV count");
                        for (int j=0; j<n; j++) values[j] = Math3D.Transform(values[j], tr);
                        return values;
                    }
                    Vector4[] Pair(int slot)
                    {
                        var a = Stream(slot);
                        var b = Stream(slot + 1);
                        var packed = new Vector4[n];
                        for (int j=0; j<n; j++) packed[j] = new(a[j], b[j].X, b[j].Y);
                        return packed;
                    }
                    if (primitive.Uvs.Length != n) throw new InvalidDataException("Invalid base UV count");
                    primitive.NormalMetalUvs = Pair(1);
                    primitive.EmissionOcclusionUvs = Pair(3);
                }
                if (primitive.Tangents.Length != n)
                    primitive.Tangents = System.Array.Empty<Vector4>();
                if (primitive.Normals.Length != n)
                    primitive.Normals = Enumerable.Repeat(Vector3.UnitY, n).ToArray();
                if (primitive.Uvs.Length != n)
                    primitive.Uvs = new Vector2[n];
                if (primitive.Joints.Length != n || primitive.Weights.Length != n)
                {
                    primitive.Joints = System.Array.Empty<Vector4>();
                    primitive.Weights = System.Array.Empty<Vector4>();
                }
                if (p.TryGetProperty("targets", out var targets) && targets.GetArrayLength() > 0)
                {
                    int count = targets.GetArrayLength();
                    if (count > 8) throw new NotSupportedException("GL morphs support up to 8 targets.");
                    int texels = checked(n * count * 3);
                    if (texels > 2048 * 2048) throw new InvalidDataException("Morph texture exceeds 2048 rows");
                    primitive.TargetCount = count;
                    primitive.Deltas = new Vector4[((texels + 2047) / 2048) * 2048];
                    for (int j = 0; j < count; j++)
                    {
                        void Delta(string key, int slot)
                        {
                            int id = Int(targets[j], key);
                            if (id < 0) return;
                            if (id >= _accessors.Length || Str(_accessors[id], "type") != "VEC3" ||
                                Int(_accessors[id],"componentType") != 5126 || Int(_accessors[id],"count") != n)
                                throw new InvalidDataException("Invalid morph delta");
                            var values = Vectors3(id);
                            for (int v = 0; v < n; v++)
                                primitive.Deltas[(v * count + j) * 3 + slot] = new Vector4(values[v], 0);
                        }
                        Delta("POSITION", 0); Delta("NORMAL", 1); Delta("TANGENT", 2);
                    }
                }
                result.Add(primitive);
            }
            return result.ToArray();
        }

        Skin3D ReadSkin(JsonElement skin)
        {
            var joints = skin.TryGetProperty("joints", out var j) ? j.EnumerateArray().Select(x => x.GetInt32()).ToArray() : System.Array.Empty<int>();
            var ibm = Int(skin, "inverseBindMatrices");
            var inverse = Enumerable.Repeat(Matrix4x4.Identity, joints.Length).ToArray();
            if (ibm >= 0)
            {
                var values = Accessor(ibm, 16);
                for (var i = 0; i < joints.Length && (i + 1) * 16 <= values.Length; i++)
                    inverse[i] = ColumnMajor(values.AsSpan(i * 16, 16));
            }
            return new Skin3D { Joints = joints, InverseBind = inverse };
        }

        Node3D ReadNode(JsonElement n)
        {
            var node = new Node3D
            {
                Name = Str(n, "name") ?? "",
                Mesh = Int(n, "mesh"),
                Skin = Int(n, "skin"),
                Rest = new NodeTransform(Vector3.Zero, Quaternion.Identity, Vector3.One),
            };
            if (Floats(n, "matrix") is { Length: 16 } m)
            {
                Matrix4x4.Decompose(ColumnMajor(m), out var s, out var r, out var t);
                node.Rest = new NodeTransform(t, r, s);
            }
            else
            {
                if (Floats(n, "translation") is { Length: 3 } t)
                    node.Rest.T = new Vector3(t[0], t[1], t[2]);
                if (Floats(n, "rotation") is { Length: 4 } r)
                    node.Rest.R = new Quaternion(r[0], r[1], r[2], r[3]);
                if (Floats(n, "scale") is { Length: 3 } s)
                    node.Rest.S = new Vector3(s[0], s[1], s[2]);
            }
            return node;
        }

        int _animationIndex;

        Animation3D ReadAnimation(JsonElement a)
        {
            var index = ++_animationIndex;
            var samplers = a.TryGetProperty("samplers", out var s) ? s.EnumerateArray().ToArray() : System.Array.Empty<JsonElement>();
            var duration = 0f;
            var channels = new List<Channel3D>();
            if (a.TryGetProperty("channels", out var cs))
            {
                foreach (var c in cs.EnumerateArray())
                {
                    var sampler = Int(c, "sampler");
                    if (sampler < 0 || sampler >= samplers.Length || !c.TryGetProperty("target", out var target))
                        continue;
                    var node = Int(target, "node");
                    var path = Str(target, "path");
                    if (node < 0)
                        continue;
                    ChannelPath kind;
                    int width;
                    switch (path)
                    {
                        case "translation": kind = ChannelPath.Translation; width = 3; break;
                        case "rotation": kind = ChannelPath.Rotation; width = 4; break;
                        case "scale": kind = ChannelPath.Scale; width = 3; break;
                        case "weights":
                            kind = ChannelPath.Weights;
                            if (node >= _scene.Nodes.Length || _scene.Nodes[node].Mesh < 0 ||
                                _scene.Nodes[node].Mesh >= _scene.Meshes.Length)
                                throw new InvalidDataException("Missing morph mesh");
                            width = _scene.Meshes[_scene.Nodes[node].Mesh].FirstOrDefault()?.TargetCount ?? 0;
                            if (width == 0) throw new InvalidDataException("Missing morph targets");
                            break;
                        default: continue;
                    }
                    var input = Int(samplers[sampler], "input");
                    var output = Int(samplers[sampler], "output");
                    if (input < 0 || output < 0)
                        continue;
                    var interpolation = Str(samplers[sampler], "interpolation") ?? "LINEAR";
                    var times = Accessor(input, 1);
                    if (times.Length > 0)
                        duration = MathF.Max(duration, times[^1]);
                    var values = Accessor(output, kind == ChannelPath.Weights ? 1 : width);
                    bool cubic = interpolation == "CUBICSPLINE";
                    if (values.Length != (long)times.Length * width * (cubic ? 3 : 1))
                        throw new InvalidDataException("Invalid animation output count");
                    for (int k = 0; k < times.Length; k++)
                        if (!float.IsFinite(times[k]) || times[k] < 0 || (k > 0 && times[k] <= times[k-1]))
                            throw new InvalidDataException("Invalid key times");
                    channels.Add(new Channel3D { Node = node, Path = kind, Width = width, Cubic = cubic, Step = interpolation == "STEP", Times = times, Values = values });
                }
            }
            return new Animation3D { Name = Str(a, "name") ?? $"Animation {index}", Duration = duration, Channels = channels.ToArray() };
        }

        (byte[] Bytes, int Offset, int Length, int Stride) View(int index)
        {
            if (index < 0 || index >= _views.Length)
                throw new InvalidDataException($"no buffer view {index}");
            var v = _views[index];
            if (_expanded.TryGetValue(index,out var decoded)) return (decoded,0,decoded.Length,Int(v,"byteStride",0));
            var buffer = Int(v, "buffer", 0);
            if (buffer < 0 || buffer >= _buffers.Count)
                throw new InvalidDataException($"no buffer {buffer}");
            var bytes = _buffers[buffer];
            var offset = Int(v, "byteOffset", 0);
            var length = Int(v, "byteLength", 0);
            if (offset < 0 || length < 0 || length > bytes.Length - offset)
                throw new InvalidDataException($"buffer view {index} out of its buffer");
            return (bytes, offset, length, Int(v, "byteStride", 0));
        }

        static int Components(string type) => type switch
        {
            "SCALAR" => 1,
            "VEC2" => 2,
            "VEC3" => 3,
            "VEC4" => 4,
            "MAT2" => 4,
            "MAT3" => 9,
            "MAT4" => 16,
            _ => 1
        };

        /// <summary>An accessor as floats, <paramref name="width"/> per element (normalized integers mapped to 0..1 / -1..1).</summary>
        float[] Accessor(int index, int width)
        {
            if (index < 0 || index >= _accessors.Length)
                throw new InvalidDataException($"no accessor {index}");
            var a = _accessors[index];
            var count = Int(a, "count", 0);
            var components = Components(Str(a, "type"));
            var kind = Int(a, "componentType", 5126);
            var normalized = a.TryGetProperty("normalized", out var nz) && nz.ValueKind == JsonValueKind.True;
            if (count < 0 || count > int.MaxValue / width) throw new InvalidDataException("Invalid accessor count");
            var result = new float[count * width];
            int size = kind switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4,
                _ => throw new InvalidDataException("Invalid component type") };
            int take = Math.Min(width, components);
            (byte[] data, int start, int stride) Range(JsonElement src, int n, int unit, bool packed)
            {
                var (bytes, offset, length, stride) = View(Int(src, "bufferView"));
                int skip = Int(src, "byteOffset", 0);
                if (stride == 0) stride = unit;
                if (skip < 0 || stride < unit || (packed && stride != unit) ||
                    (n > 0 && skip + (n - 1L) * stride + unit > length))
                    throw new InvalidDataException($"Accessor {index} exceeds buffer view");
                return (bytes, offset + skip, stride);
            }
            void Copy(byte[] bytes, int at, int row)
            {
                for (int c = 0; c < take; c++)
                    result[row * width + c] = Read(bytes, at + size * c, kind, normalized);
            }
            if (Int(a, "bufferView") >= 0)
            {
                var (bytes, start, stride) = Range(a, count, size * components, false);
                for (int i = 0; i < count; i++) Copy(bytes, start + i * stride, i);
            }
            if (a.TryGetProperty("sparse", out var sparse))
            {
                int n = Int(sparse, "count");
                if (n <= 0 || n > count || !sparse.TryGetProperty("indices", out var indices) ||
                    !sparse.TryGetProperty("values", out var values)) throw new InvalidDataException("Invalid sparse accessor");
                int step = Int(indices, "componentType") switch { 5121 => 1, 5123 => 2, 5125 => 4,
                    _ => throw new InvalidDataException("Invalid sparse index type") };
                var (ib, start, _) = Range(indices, n, step, true);
                var (vb, offset, stride) = Range(values, n, size * components, true);
                long last = -1;
                for (int i = 0; i < n; i++)
                {
                    int at = start + i * step;
                    uint row = step switch { 1 => ib[at], 2 => BitConverter.ToUInt16(ib, at), _ => BitConverter.ToUInt32(ib, at) };
                    if (row >= count || row <= last) throw new InvalidDataException("Invalid sparse index order or range");
                    Copy(vb, offset + i * stride, (int)row);
                    last = row;
                }
            }
            return result;
        }

        static float Read(byte[] b, int at, int kind, bool normalized) => kind switch
        {
            5120 => normalized ? MathF.Max((sbyte)b[at] / 127f, -1f) : (sbyte)b[at],
            5121 => normalized ? b[at] / 255f : b[at],
            5122 => normalized ? MathF.Max(BitConverter.ToInt16(b, at) / 32767f, -1f) : BitConverter.ToInt16(b, at),
            5123 => normalized ? BitConverter.ToUInt16(b, at) / 65535f : BitConverter.ToUInt16(b, at),
            5125 => BitConverter.ToUInt32(b, at),
            _ => BitConverter.ToSingle(b, at)
        };

        Vector4[] Colors(int id, int count)
        {
            if (id < 0) return null;
            if (id >= _accessors.Length || Int(_accessors[id], "count") != count ||
                Str(_accessors[id], "type") is not ("VEC3" or "VEC4"))
                throw new InvalidDataException("Invalid COLOR_0");
            var colors = Vectors4(id);
            if (Str(_accessors[id], "type") == "VEC3")
                for (int i = 0; i < count; i++) colors[i].W = 1;
            return colors;
        }

        Vector2[] Vectors2(int accessor)
        {
            var f = Accessor(accessor, 2);
            var v = new Vector2[f.Length / 2];
            for (var i = 0; i < v.Length; i++)
                v[i] = new Vector2(f[i * 2], f[i * 2 + 1]);
            return v;
        }

        Vector3[] Vectors3(int accessor)
        {
            var f = Accessor(accessor, 3);
            var v = new Vector3[f.Length / 3];
            for (var i = 0; i < v.Length; i++)
                v[i] = new Vector3(f[i * 3], f[i * 3 + 1], f[i * 3 + 2]);
            return v;
        }

        Vector4[] Vectors4(int accessor)
        {
            var f = Accessor(accessor, 4);
            var v = new Vector4[f.Length / 4];
            for (var i = 0; i < v.Length; i++)
                v[i] = new Vector4(f[i * 4], f[i * 4 + 1], f[i * 4 + 2], f[i * 4 + 3]);
            return v;
        }

        /// <summary>A glTF (column-major, column vectors) matrix as a System.Numerics one (row vectors): the same 16 floats.</summary>
        static Matrix4x4 ColumnMajor(ReadOnlySpan<float> m) => new(
            m[0], m[1], m[2], m[3],
            m[4], m[5], m[6], m[7],
            m[8], m[9], m[10], m[11],
            m[12], m[13], m[14], m[15]);
    }

    /// <summary>data:...;base64, contents; null when not a base64 data URI.</summary>
    internal static byte[] DataUri(string uri)
    {
        if (!uri.StartsWith("data:", StringComparison.Ordinal))
            return null;
        var at = uri.IndexOf(";base64,", StringComparison.Ordinal);
        if (at < 0)
            return null;
        try
        {
            return Convert.FromBase64String(uri.Substring(at + 8));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>PNG / JPEG / WebP through Skia's codecs, as unpremultiplied RGBA.</summary>
    internal static unsafe Image3D DecodeImage(byte[] encoded)
    {
        if (encoded == null || encoded.Length == 0)
            return null;
        fixed (byte* file = encoded)
        {
            var size = stackalloc uint[2];
            if (!DecodeImage(file, encoded.Length, null, 0, size))
                return null;
            var pixels = new Image3D((int)size[0], (int)size[1]);
            bool read;
            fixed (byte* p = pixels.Rgba)
                read = DecodeImage(file, encoded.Length, p, size[0] * size[1] * 4, size);
            GC.KeepAlive(pixels);
            return read ? pixels : null;
        }
    }

    /// <summary>
    /// PNG, JPEG, WebP and what else Skia reads, as unpremultiplied RGBA into <paramref name="target"/>; with none, its
    /// width and height only. False = not a picture. Any thread.
    /// </summary>
    internal static unsafe bool DecodeImage(byte* file, int length, byte* target, uint capacity, uint* size)
    {
        if (length <= 0)
            return false;
        // The file stays where it is for the whole call: no copy.
        using var data = SKData.Create((IntPtr)file, length);
        using var codec = SKCodec.Create(data);
        if (codec == null)
            return false;
        // A camera that was turned: its picture is shown turned.
        var turned = codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var (w, h) = turned ? (codec.Info.Height, codec.Info.Width) : (codec.Info.Width, codec.Info.Height);
        if (w <= 0 || h <= 0)
            return false;
        (size[0], size[1]) = ((uint)w, (uint)h);
        if (target == null)
            return true;
        if (capacity < (ulong)w * (ulong)h * 4)
            return false;
        var info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        // Transparency: the colors as the file holds them. Read through an image, a fully transparent pixel turns black
        // and darkens the edge next to it. Only the image turns a picture, so a turned one is read through it.
        if (codec.Info.AlphaType != SKAlphaType.Opaque && codec.EncodedOrigin == SKEncodedOrigin.TopLeft)
            // A cut-off file shows what it has, as the image does.
            return codec.GetPixels(info, (IntPtr)target) is SKCodecResult.Success or SKCodecResult.IncompleteInput or SKCodecResult.ErrorInInput;
        using var image = SKImage.FromEncodedData(data);
        return image != null && image.Width == w && image.Height == h && image.ReadPixels(info, (IntPtr)target, info.RowBytes);
    }

    /// <summary>An image's pixels as unpremultiplied RGBA; null when it has none on the CPU (a GPU-only image).</summary>
    internal static Image3D ImagePixels(SKImage image)
    {
        if (image == null || image.IsTextureBacked)
            return null;
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var pixels = new Image3D(image.Width, image.Height);
        bool read;
        unsafe
        {
            fixed (byte* p = pixels.Rgba)
                read = image.ReadPixels(info, (IntPtr)p, info.RowBytes);
        }
        GC.KeepAlive(pixels);
        return read ? pixels : null;
    }
}
