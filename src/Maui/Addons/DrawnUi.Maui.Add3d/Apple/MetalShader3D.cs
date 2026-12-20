using System;
using Metal;

namespace DrawnUi.Add3d;

internal static class MetalShader3D
{
    internal static IMTLFunction Function(IMTLDevice device, string source, string entry)
    {
        using var options = new MTLCompileOptions { PreserveInvariance = true };
        using var library = device.CreateLibrary(source, options, out var error);
        if (library == null)
            throw new InvalidOperationException(error?.LocalizedDescription ?? "the shader does not compile");
        return library.CreateFunction(entry) ?? throw new InvalidOperationException($"no function {entry}");
    }

    // The renderer owns the returned functions for the lifetime of its Metal device.
    // World uniforms and instance matrices are already declared in the supplied GLSL.
    internal static (Glsl3D.Program Layout, IMTLFunction Vertex, IMTLFunction Fragment)
        CompileWorld(IMTLDevice device, string vertex, string fragment, string cacheDir)
    {
        var t = Glsl3D.TranslateMsl(vertex, fragment, cacheDir);
        var vs = Function(device, t.VsMsl, t.VsEntry);
        try
        {
            return (t, vs, Function(device, t.FsMsl, t.FsEntry));
        }
        catch
        {
            vs.Dispose();
            throw;
        }
    }

    // Mirrors drawnui-add3d/src/render/metal/world.rs. The caller owns this descriptor.
    internal static MTLVertexDescriptor WorldLayout()
    {
        var descriptor = new MTLVertexDescriptor();
        ReadOnlySpan<int> offsets = [0, 12, 24, 32, 48, 64, 80, 96, 0, 16, 32, 48, 64, 80];
        for (var i = 0; i < offsets.Length; i++)
        {
            var a = descriptor.Attributes[i];
            a.BufferIndex = i < 8 ? 0u : 1u;
            a.Offset = (nuint)offsets[i];
            a.Format = i switch
            {
                0 or 1 => MTLVertexFormat.Float3,
                2 => MTLVertexFormat.Float2,
                _ => MTLVertexFormat.Float4
            };
        }
        descriptor.Layouts[0].Stride = 112;
        descriptor.Layouts[1].Stride = 96;
        descriptor.Layouts[1].StepFunction = MTLVertexStepFunction.PerInstance;
        descriptor.Layouts[1].StepRate = 1;
        return descriptor;
    }
}
