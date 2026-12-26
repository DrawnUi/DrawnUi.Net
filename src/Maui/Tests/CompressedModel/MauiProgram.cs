using DrawnUi.Draw;

namespace CompressedModel;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>().UseDrawnUi(new());
        return builder.Build();
    }
}
