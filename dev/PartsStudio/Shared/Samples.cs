using System.IO;
using DrawnUi.Views;
namespace PartsStudio;
internal static class Samples
{
    public static Product Open(bool camera)
    {
        using var file=typeof(Samples).Assembly.GetManifestResourceStream(camera?"product.glb":"brass_vase.glb")!;
        using var bytes=new MemoryStream();
        file.CopyTo(bytes);
        return new Product(camera?"Coast 35":"Brass vase",bytes.ToArray(),camera);
    }
}