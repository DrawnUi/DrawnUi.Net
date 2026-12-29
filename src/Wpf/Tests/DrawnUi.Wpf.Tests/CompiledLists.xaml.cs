using System.Windows;
using DrawnUi.Draw;
using Xunit;
using static DrawnUi.Wpf.Tests.UiThread;

namespace DrawnUi.Wpf.Tests;

/// <summary>A window whose XAML is compiled by the build, with spans, shadows and effects written in it.</summary>
public partial class CompiledLists : Window
{
    public CompiledLists()
    {
        InitializeComponent();
    }
}

public class CompiledXamlTests
{
    [Fact]
    public void Spans_shadows_and_effects_are_read_from_compiled_xaml() => OnUiThread(() =>
    {
        _ = new SkiaLabel();
        var window = new CompiledLists();
        Assert.Equal(["one ", "two"], window.Label.Spans.Select(x => x.Text));
        Assert.Equal(2, window.Card.Shadows.Count);
        var chain = Assert.IsType<ChainDropShadowsEffect>(Assert.Single(window.Card.VisualEffects));
        Assert.Equal(2, chain.Shadows.Count);
        Assert.Same(window.Card, chain.Parent);
    });
}