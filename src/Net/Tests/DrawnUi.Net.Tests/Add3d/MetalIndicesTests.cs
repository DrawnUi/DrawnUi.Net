using DrawnUi.Add3d;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

public class MetalIndicesTests
{
    [Fact]
    public void Only_in_range_indices_that_fit_are_packed()
    {
        Assert.True(MetalIndices.CanPack(65535, [0, 1, 65534]));
        Assert.False(MetalIndices.CanPack(65536, [0, 1, 65535]));
        Assert.False(MetalIndices.CanPack(3, [0, 1, 3]));
        Assert.False(MetalIndices.CanPack(3, [0, 1, uint.MaxValue]));
    }

    [Fact]
    public void Reordering_preserves_each_oriented_triangle_and_leaves_the_source_untouched()
    {
        var source = new List<ushort>();
        // Interleaved, disconnected strips with duplicate and degenerate faces.
        for (int j = 0; j < 12; j++)
            for (int i = 0; i < 36; i++)
            {
                var v = (ushort)(i * 16 + j);
                source.AddRange([v, (ushort)(v + 1), (ushort)(v + 2)]);
            }
        source.AddRange([0, 1, 2, 0, 1, 2, 4, 4, 4]);
        var input = source.ToArray();
        var output = new ushort[input.Length];
        Assert.True(MetalIndices.Reorder(input, output, 36 * 16));
        Assert.Equal(source, input);
        static (ushort, ushort, ushort)[] Faces(ushort[] a) =>
            a.Chunk(3).Select(f => (f[0], f[1], f[2])).Order().ToArray();
        Assert.Equal(Faces(input), Faces(output));
    }

    [Fact]
    public void A_working_set_of_exactly_32_vertices_fits_the_reuse_window()
    {
        var input = Enumerable.Range(0, 384).Select(i => (ushort)(i % 32)).ToArray();
        Assert.False(MetalIndices.Reorder(input, new ushort[input.Length], 32));
    }

    [Fact]
    public void A_mesh_with_no_reuse_keeps_the_original_order()
    {
        var input = Enumerable.Range(0, 600).Select(i => (ushort)i).ToArray();
        Assert.False(MetalIndices.Reorder(input, new ushort[input.Length], input.Length));
    }
}
