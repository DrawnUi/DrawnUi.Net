using System.Numerics;
using Xunit;

namespace DrawnUi.Add3d;

/// <summary>Which programs a frame asks for on Vulkan and Metal, and what stays on screen while one is built.</summary>
public class Ready3DTests
{
    static Scene3D Scene(Material3D material) => Scene3D.Assemble(
        [new Node3D { Name = "n", Mesh = 0, Skin = -1 }],
        [[new Primitive3D { Material = 0, Positions = new Vector3[3], Normals = new Vector3[3], Uvs = new Vector2[3], Joints = [], Weights = [], Indices = [0, 1, 2] }]],
        [material]);

    static RenderItem Item(Scene3D scene) => new() { Scene = scene, Seen = new Ready3D.Seen(), Hidden = new bool[1] };

    static List<Slots> Asked(Material3D material, RenderStyle style, bool shadowed)
    {
        var asked = new List<Slots>();
        new Ready3D().Surfaces([Item(Scene(material)), Item(Scene(material))], 2, style, Slots.Empty, shadowed, (s, _) =>
        {
            asked.Add(s);
            return true;
        });
        return asked.Distinct().ToList();
    }

    [Fact]
    public void Only_the_programs_a_surface_is_drawn_with_are_asked_for()
    {
        Assert.Equal([Slots.Empty], Asked(new Material3D(), default, true));
        var coated = new Material3D { Clearcoat = new Vector2(1, .1f) };
        Assert.Equal([Slots.Empty.WithFinish()], Asked(coated, default, false));
        // the shadow map draws it without its coat
        Assert.Equal([Slots.Empty.WithFinish(), Slots.Empty], Asked(coated, default, true));
        var glass = new Material3D { Transmission = new Vector3(.9f, 1.5f, .1f) };
        Assert.Equal([Slots.Empty.WithFinish(glass: true)], Asked(glass, default, true));
        // the outline shows it as a usual surface
        Assert.Equal([Slots.Empty.WithFinish(glass: true), Slots.Empty], Asked(glass, new RenderStyle { Outline = 1 }, false));
    }

    [Fact]
    public void A_surface_asks_for_what_it_is_drawn_into()
    {
        static List<(bool Own, Ready3D.Draws Draws)> Draws(Material3D material, RenderStyle style, bool shadowed)
        {
            var asked = new List<(bool, Ready3D.Draws)>();
            new Ready3D().Surfaces([Item(Scene(material)), Item(Scene(material))], 2, style, Slots.Empty, shadowed, (s, d) =>
            {
                asked.Add((!s.Equals(Slots.Empty), d));
                return true;
            });
            return asked.Distinct().ToList();
        }

        Assert.Equal([(false, Ready3D.Draws.Opaque)], Draws(new Material3D(), default, false));
        Assert.Equal([(false, Ready3D.Draws.Opaque | Ready3D.Draws.Shadow)], Draws(new Material3D(), default, true));
        // a blended surface (its program skips what is fully clear) casts no shadow
        Assert.Equal([(true, Ready3D.Draws.Blended)], Draws(new Material3D { Blend = true }, default, true));
        // the shadow map draws a coated surface without its coat
        Assert.Equal([(true, Ready3D.Draws.Opaque), (false, Ready3D.Draws.Shadow)], Draws(new Material3D { Clearcoat = new Vector2(1, .1f) }, default, true));
    }

    [Fact]
    public void A_new_object_waits_and_one_on_screen_stays()
    {
        var ready = new Ready3D();
        RenderItem first = Item(Scene(new Material3D())), second = Item(Scene(new Material3D { Clearcoat = new Vector2(1, .1f) }));
        bool Frame(bool built, params RenderItem[] items)
        {
            ready.Begin();
            ready.Surfaces(items, items.Length, default, Slots.Empty, false, (s, _) => built || s.Equals(Slots.Empty));
            return ready.End(items, items.Length);
        }

        Assert.True(Frame(false, first));
        Assert.False(ready.Waiting);
        // the new one is left out, the rest is drawn
        RenderItem[] both = [first, second];
        Assert.True(Frame(false, both));
        Assert.True(ready.Waiting && both[1].Hidden[0] && !both[0].Hidden[0]);
        both = [first, second];
        Assert.True(Frame(true, both));
        Assert.True(!ready.Waiting && !both[1].Hidden[0]);
        // on screen already: the last picture stays until its program is there
        Assert.False(Frame(false, first, second));
        Assert.True(ready.Waiting);
    }

    [Fact]
    public void An_object_keeps_its_look_until_the_new_one_is_there()
    {
        var ready = new Ready3D();
        var scene = Scene(new Material3D());
        var seen = new Ready3D.Seen();
        var look = new MaterialOverride[1];
        var image = new Image3D(1, 1, [1, 2, 3, 255]);
        bool coatBuilt = false, imageThere = false, plainBuilt = true;
        RenderItem[] items = null;
        bool Frame()
        {
            items = [Item(scene) with { Seen = seen, Materials = look }, Item(scene)];
            bool Soon(Slots s, Ready3D.Draws _) => s.Equals(Slots.Empty) ? plainBuilt : coatBuilt;
            bool Picture(Image3D i) => imageThere;
            ready.Begin();
            ready.Surfaces(items, 2, default, Slots.Empty, false, Soon);
            ready.Uploads(items, 2, default, _ => true, Picture);
            ready.KeepLooks(items, default, Slots.Empty, false, Soon, _ => true, Picture);
            return ready.End(items, 2);
        }

        Assert.True(Frame() && !ready.Waiting);
        var first = look;

        // its program is not built: the frame goes on with the look it had
        seen.Change(ref look, 0).Clearcoat = new Vector2(1, .1f);
        Assert.NotSame(first, look);
        Assert.True(Frame() && ready.Waiting);
        Assert.Same(first, items[0].Materials);
        Assert.False(items[0].Hidden[0]);
        Assert.Null(items[0].Materials[0].Clearcoat);

        // one more change before it is there goes into the same new look
        var wanted = look;
        seen.Change(ref look, 0).Roughness = .5f;
        Assert.Same(wanted, look);
        coatBuilt = true;
        Assert.True(Frame() && !ready.Waiting);
        Assert.Same(wanted, items[0].Materials);

        // the next look is written into the array of the first one: no garbage while a color moves
        seen.Change(ref look, 0).Image = new Texture3D(image);
        Assert.Same(first, look);
        Assert.NotNull(look[0].Clearcoat);
        Assert.True(Frame() && ready.Waiting);
        Assert.Same(wanted, items[0].Materials);

        // the old look cannot be drawn either: the last picture stays
        coatBuilt = false;
        Assert.False(Frame());
        Assert.Same(look, items[0].Materials);
        coatBuilt = imageThere = true;
        Assert.True(Frame() && !ready.Waiting);
        Assert.Same(look, items[0].Materials);

        // everything gone (another GPU context): it appears anew, in its new look only
        seen.Change(ref look, 0).Clearcoat = null;
        ready.Forget();
        plainBuilt = false;
        Assert.True(Frame());
        Assert.True(items[0].Hidden[0]);
    }

    [Fact]
    public void A_refused_shader_is_told_for_the_slots_it_was_set_on()
    {
        var slots = new Slots();
        slots.Texts[0] = "half4 main(float2 p) { return nonsense; }";
        var refused = new Refused3D();
        Assert.Null(refused.Of(slots));
        // built for a skinned surface with a clear coat that reads a shadow map
        refused.Add(slots.Variant(true, 1, 2).WithFinish(), "unknown identifier");
        Assert.Equal("unknown identifier", refused.Of(slots));
        Assert.Null(refused.Of(Slots.Empty));
    }
}
