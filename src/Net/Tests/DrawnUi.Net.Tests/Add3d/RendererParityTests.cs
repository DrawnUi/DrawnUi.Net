using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DrawnUi.Add3d;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

/// <summary>
/// What a control hands to a renderer is read by every renderer: OpenGL (WebGL2 is the same code), Vulkan and Metal. The
/// Vulkan and Metal ones build for phones only, so their texts are read here: a field one of them never names is a setting
/// that does nothing on that platform, without a word to the app.
/// </summary>
public class RendererParityTests
{
    static readonly string[] Renderers = ["SharedAdd3d/Renderer3D*.cs", "Maui/Addons/DrawnUi.Maui.Add3d/Platforms/Android/VulkanRenderer3D.cs", "Maui/Addons/DrawnUi.Maui.Add3d/Apple/MetalRenderer3D.cs"];

    /// <summary>Read through a shared helper that every renderer calls.</summary>
    static readonly Dictionary<string, string> Through = new()
    {
        ["RenderStyle.OutlineTarget"] = "Outlines",
        ["MaterialOverride.Clearcoat"] = "Of",
        ["MaterialOverride.Anisotropy"] = "Of",
        ["Material3D.Clearcoat"] = "Of",
        ["Material3D.Anisotropy"] = "Of",
        ["Material3D.Mask"] = "(KeyOf|CutOf)",
    };

    static string Source(string pattern, [CallerFilePath] string here = "")
    {
        var src = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "../../../.."));
        var files = Directory.GetFiles(Path.Combine(src, Path.GetDirectoryName(pattern)!), Path.GetFileName(pattern));
        Assert.NotEmpty(files);
        return string.Join("\n", files.Select(f => Regex.Replace(File.ReadAllText(f), "//.*", "")));
    }

    [Theory]
    [InlineData(typeof(RenderStyle))]
    [InlineData(typeof(RenderItem))]
    [InlineData(typeof(MaterialOverride))]
    [InlineData(typeof(Material3D))]
    [InlineData(typeof(ShaderInputs))]
    [InlineData(typeof(Shadows3D))]
    [InlineData(typeof(Blobs3D))]
    public void Every_setting_is_read_by_every_renderer(Type settings)
    {
        var ignored = new List<string>();
        foreach (var renderer in Renderers)
        {
            var text = Source(renderer);
            foreach (var field in settings.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Where(f => !f.Name.StartsWith('<')))
            {
                var name = Through.GetValueOrDefault($"{settings.Name}.{field.Name}", field.Name);
                if (!Regex.IsMatch(text, $@"\.{name}\b|\{{ {name}: "))
                    ignored.Add($"{settings.Name}.{field.Name}: not read by {renderer}");
            }
        }
        Assert.True(ignored.Count == 0, string.Join("\n", ignored));
    }
}
