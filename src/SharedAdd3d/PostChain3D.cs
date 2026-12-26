#nullable disable
using System.Collections.Generic;
using System.Linq;

namespace DrawnUi.Add3d;

/// <summary>Focus distance and sharp range in scene units. Aperture and maximum blur as fractions of image height.</summary>
public readonly record struct DepthOfField(float FocusDistance, float FocusRange = .36f, float Aperture = .087f, float MaxBlur = .035f);

/// <summary>Shared SkSL half4 post(float2 uv, half4 color). Input optionally names an earlier output.</summary>
public sealed record PostPass3D(string Name, string Shader, int Divisor = 1, string Input = null);

/// <summary>Immutable routing, the same on OpenGL, WebGL2, Vulkan and Metal. First pass reads scene, later passes read previous via dui_previous,
/// named input via dui_input. Final color includes built-in effects before bloom and tone mapping.</summary>
public sealed class PostChain3D
{
    internal readonly PostPass3D[] Passes;
    internal readonly int[] Slots, Inputs, Scales;
    internal readonly bool Animated;
    public int TargetCount => Scales.Length;

    public PostChain3D(params PostPass3D[] passes)
    {
        ArgumentNullException.ThrowIfNull(passes);
        if (passes.Length is < 1 or > 16)
            throw new ArgumentException("Expected 1 to 16 passes.", nameof(passes));
        Passes = (PostPass3D[])passes.Clone();
        var last = passes.Length - 1;
        var until = Enumerable.Range(1, last).ToArray();
        Slots = new int[last];
        Inputs = Enumerable.Repeat(-1, passes.Length).ToArray();
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i <= last; i++)
        {
            var p = Passes[i];
            if (p == null || string.IsNullOrWhiteSpace(p.Name) || string.IsNullOrWhiteSpace(p.Shader) ||
                p.Divisor is not (1 or 2 or 4) || (i == last && p.Divisor != 1))
                throw new ArgumentException($"Invalid post pass at {i}.");
            if (p.Input != null)
            {
                if (!names.TryGetValue(p.Input, out var from))
                    throw new ArgumentException($"Missing earlier pass {p.Input}.");
                Inputs[i] = from;
                until[from] = i;
            }
            if (!names.TryAdd(p.Name, i))
                throw new ArgumentException($"Duplicate pass {p.Name}.");
            Animated |= p.Shader.Contains("iTime", StringComparison.Ordinal);
        }
        var scales = new List<int>();
        var ends = new List<int>();
        for (int i = 0; i < last; i++)
        {
            var slot = 0;
            while (slot < ends.Count && (scales[slot] != Passes[i].Divisor || ends[slot] >= i))
                slot++;
            if (slot == ends.Count)
            {
                scales.Add(Passes[i].Divisor);
                ends.Add(0);
            }
            ends[slot] = until[i];
            Slots[i] = slot;
        }
        for (int i = 0; i <= last; i++)
            if (Inputs[i] >= 0) Inputs[i] = Slots[Inputs[i]];
        Scales = scales.ToArray();
    }
}
