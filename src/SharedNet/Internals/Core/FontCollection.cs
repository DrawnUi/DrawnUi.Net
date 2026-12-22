namespace DrawnUi.Draw
{
    public class FontCollection : IFontCollection
    {
        private readonly Uri? _baseUri;

        public FontCollection(string? baseUrl = null)
        {
            if (!string.IsNullOrWhiteSpace(baseUrl))
                _baseUri = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + '/');
        }

        private string Resolve(string source)
        {
            if (_baseUri == null || source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return source;
            return new Uri(_baseUri, source).ToString();
        }

        public IFontCollection AddFont(string source, string alias)
        {
            SkiaFontManager.Instance.RegisterFont(alias, Resolve(source));
            // the face with no weight given is the family's regular one: a SemiBold face added to the same family
            // is then picked for weights near 600 only, never for plain text
            SkiaFontManager.RegisterWeight(alias, FontWeight.Regular);
            return this;
        }

        public IFontCollection AddFont(string source, string alias, FontWeight weight)
        {
            SkiaFontManager.Instance.RegisterFont(alias, weight, Resolve(source));
            return this;
        }
    }
}