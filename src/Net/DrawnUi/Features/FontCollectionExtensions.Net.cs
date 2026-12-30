namespace DrawnUi.Draw;

/// <summary>
/// Registers the font subsets that sit inside the library, the same calls and aliases as in the browser heads.
/// Opt-in: a font is loaded only when its call is made. See <c>src/Shared/Fonts/BundledFonts.projitems</c>.
/// </summary>
public static class FontCollectionExtensions
{
    /// <summary>
    /// Registers text symbols most text fonts lack: arrows, math operators, geometric shapes, technical symbols
    /// (Noto Sans Math subset, alias <c>FontSymbols</c>), misc symbols and dingbats (Noto Sans Symbols 2 subset,
    /// alias <c>FontSymbols2</c>). Use them with <c>FontFamilyFallback = "FontSymbols, FontSymbols2"</c>.
    /// </summary>
    public static IFontCollection AddSymbols(this IFontCollection fonts)
    {
        return fonts
            .AddFont(SkiaFontManager.BundledPrefix + "NotoSansMathSymbols-Subset.ttf", "FontSymbols")
            .AddFont(SkiaFontManager.BundledPrefix + "NotoSansSymbols2-Subset.ttf", "FontSymbols2");
    }

    /// <summary>
    /// Registers a color emoji subset: faces, hands and common symbols (Noto Color Emoji, alias <c>FontEmoji</c>),
    /// the same emoji as in the browser heads.
    /// </summary>
    public static IFontCollection AddEmojis(this IFontCollection fonts)
    {
        return fonts.AddFont(SkiaFontManager.BundledPrefix + "NotoColorEmoji-Subset-COLRv0.ttf", "FontEmoji");
    }

}