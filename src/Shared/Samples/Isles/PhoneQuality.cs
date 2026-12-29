namespace Isles;

public sealed partial class IslesPage
{
    /// <summary>Phones and tablets draw a lighter version of the same scene, computers and browsers the full one.</summary>
    static readonly bool Phone = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() && !OperatingSystem.IsMacCatalyst();

    /// <summary>
    /// Phone settings: at least half of the screen's own resolution, SMAA in place of MSAA, reflections with fewer and
    /// shorter rays. Far and mirrored islands use lighter models (Scene). Bloom, volumetric fog and most of the rain drops are left out in Conditions.
    /// </summary>
    void SetPhoneQuality()
    {
        // The scene sizes itself between the two scales below, so the app-wide share for 3D stays out of it.
        Add3dSettings.RenderScale = 1;
        view.MinimumScale = .5f;
        view.MaximumScale = .8f;
        view.AdaptiveTiming = new(250, 2500);

        // Cheap Android phones hold 38 frames per second at a sharper picture; iPhones follow their display.
        if (OperatingSystem.IsAndroid())
            view.TargetFps = 38;

        view.Msaa = false;
        view.Smaa = true;
        view.ScreenReflectionSettings = new(4, 12);
        view.SpecializedShaders = true;
        bloom = false;
    }
}
