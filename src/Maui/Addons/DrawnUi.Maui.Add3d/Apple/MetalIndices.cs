namespace DrawnUi.Add3d;

/// <summary>Index packing at Metal mesh upload. Original triangle order stays available to order-sensitive passes.</summary>
internal static class MetalIndices
{
    // Leave 0xffff unused. A bad index must not silently wrap onto a different vertex.
    internal static bool CanPack(int vertices, ReadOnlySpan<uint> indices)
    {
        if (vertices <= 0 || vertices > ushort.MaxValue)
            return false;
        foreach (var i in indices)
            if (i >= vertices)
                return false;
        return true;
    }

    // Walk connected triangles, finishing the neighbours with few remaining uses first.
    // Each vertex's adjacency is visited at most once. Keep all three corners in their
    // original order, including repeated corners and degenerate triangles.
    internal static bool Reorder(ReadOnlySpan<ushort> source, Span<ushort> output, int vertices)
    {
        if (source.Length < 384 || source.Length % 3 != 0)
            return false;
        var remaining = new int[vertices];
        foreach (var v in source)
            remaining[v]++;
        var starts = new int[vertices + 1];
        int total = 0;
        for (var i = 0; i < vertices; i++)
        {
            total += remaining[i];
            starts[i] = total;
        }
        starts[vertices] = total;
        var faces = new int[source.Length];
        for (var i = source.Length - 1; i >= 0; i--)
            faces[--starts[source[i]]] = i / 3;
        // After filling backwards starts[v] is the start of vertex v's range.
        var emitted = new bool[source.Length / 3];
        var stack = new ushort[source.Length];
        int top = 0, written = 0;
        for (var seed = 0; seed < emitted.Length; seed++)
        {
            if (emitted[seed])
                continue;
            stack[top++] = source[seed * 3];
            while (top != 0)
            {
                var v = stack[--top];
                if (remaining[v] == 0)
                    continue;
                int first = top;
                for (var i = starts[v]; i < starts[v + 1]; i++)
                {
                    int face = faces[i];
                    if (emitted[face])
                        continue;
                    emitted[face] = true;
                    for (var j = 0; j < 3; j++)
                    {
                        var corner = source[face * 3 + j];
                        output[written++] = corner;
                        if (--remaining[corner] > 0 && corner != v)
                            stack[top++] = corner;
                    }
                }
                int best = -1, fewest = int.MaxValue;
                for (int i = first; i < top; i++)
                {
                    int uses = remaining[stack[i]];
                    if (uses > 0 && uses < fewest)
                        (best, fewest) = (i, uses);
                }
                if (best >= 0)
                    (stack[best], stack[top - 1]) = (stack[top - 1], stack[best]);
            }
        }
        // Already cache-friendly meshes keep the original order. Estimate reuse over a
        // short window, without assuming a particular hardware cache implementation.
        return written == source.Length && Misses(output[..written], remaining) < Misses(source, remaining);
    }

    static int Misses(ReadOnlySpan<ushort> indices, int[] last)
    {
        Array.Fill(last, -33);
        int misses = 0;
        foreach (var v in indices)
            if (misses - last[v] > 32)
                last[v] = misses++;
        return misses;
    }
}
