using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace DrawnUi.Infrastructure;

public static class SkSl
{
#if BROWSER || DRAWNUI_NET
    private static HttpClient _packageHttp;

    /// <summary>
    /// A package file (shaders, textures) on a non-MAUI head: next to the app on the desktop (OpenTK, WPF, plain
    /// .NET: the output folder, where those heads copy their assets), fetched from the site in the browser.
    /// </summary>
    private static string LocalPackagePath(string fileName) =>
        Path.IsPathRooted(fileName)
            ? fileName
            : Path.Combine(AppContext.BaseDirectory, fileName.Replace('/', Path.DirectorySeparatorChar));

    private static Stream OpenLocalPackageFile(string fileName)
    {

#if DRAWNUI_ANDROID

        // files of the app are assets inside the apk, never on disk
        if (!Path.IsPathRooted(fileName) && DrawnUi.Droid.AppPackageServices.ReadAsset(fileName) is { } asset)
            return new MemoryStream(asset);

#endif

        return File.OpenRead(LocalPackagePath(fileName));
    }

    private static HttpClient PackageHttpClient()
    {
        if (Super.Services?.GetService(typeof(HttpClient)) is HttpClient registered)
            return registered; // Blazor registers one with the site's base address
#if DRAWNUI_NET
        return _packageHttp ??= new HttpClient { BaseAddress = SkiaImageManager.HttpBaseAddress };
#else
        return _packageHttp ??= new HttpClient();
#endif
    }
#endif

    /// <summary>
    /// Opens a file that ships with the app, the same way on every head: the MAUI app package, the output folder
    /// on the desktop heads, the site (relative to its base address) in the browser.
    /// </summary>
    public static async Task<Stream> OpenPackageFileAsync(string fileName)
    {
#if BROWSER || DRAWNUI_NET
        if (!OperatingSystem.IsBrowser())
            return OpenLocalPackageFile(fileName);
        return await PackageHttpClient().GetStreamAsync(fileName);
#else
        return await FileSystem.OpenAppPackageFileAsync(fileName);
#endif
    }

    public static async Task<string> LoadFromResourcesAsync(string fileName)
    {
        if (!LoadedCache.TryGetValue(fileName, out var shaderCode))
        {
            using var stream = await OpenPackageFileAsync(fileName);
            using var reader = new StreamReader(stream);
            shaderCode = await reader.ReadToEndAsync();
            LoadedCache[fileName] = shaderCode;
        }
        return shaderCode;
    }

    /// <summary>
    /// Shader code by file, synchronously when the head can read it so: always on MAUI and the desktop heads; in the
    /// browser only once it was loaded (<see cref="LoadFromResourcesAsync"/>, <see cref="PrecompileAsync(string[])"/>).
    /// False means: load it asynchronously first.
    /// </summary>
    public static bool TryLoadFromResources(string fileName, out string shaderCode)
    {
        if (LoadedCache.TryGetValue(fileName, out shaderCode))
            return true;

#if BROWSER || DRAWNUI_NET
        if (OperatingSystem.IsBrowser())
            return false;
        using var stream = OpenLocalPackageFile(fileName);
#else
        using var stream = SyncWait.For(() => FileSystem.OpenAppPackageFileAsync(fileName));
#endif
        using var reader = new StreamReader(stream);
        shaderCode = reader.ReadToEnd();
        LoadedCache[fileName] = shaderCode;
        return true;
    }

    public static string LoadFromResources(string fileName)
    {
        if (TryLoadFromResources(fileName, out var shaderCode))
            return shaderCode;

        throw new NotSupportedException(
            $"In the browser '{fileName}' loads asynchronously: use PrecompileAsync or LoadFromResourcesAsync first.");
    }

    public static void Precompile(string[] filenames, Action<string> onError = null)
    {
        foreach (var filename in filenames)
        {
            if (!CompiledCache.TryGetValue(filename, out _))
            {
                string shaderCode = SkSl.LoadFromResources(filename);
                SkSl.Compile(shaderCode, filename, true, onError);
            }
        }
    }

    public static void Precompile(params string[] filenames)
    {
        foreach (var filename in filenames)
        {
            if (!CompiledCache.TryGetValue(filename, out _))
            {
                string shaderCode = SkSl.LoadFromResources(filename);
                SkSl.Compile(shaderCode, filename, true);
            }
        }
    }

    public static async Task<bool> PrecompileAsync(string[] filenames, Action<string> onError = null)
    {
        foreach (var filename in filenames)
        {
            if (!CompiledCache.TryGetValue(filename, out _))
            {
                string shaderCode = await SkSl.LoadFromResourcesAsync(filename);
                var effect = SkSl.Compile(shaderCode, filename, true, onError);
                if (effect == null)
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static async Task PrecompileAsync(params string[] filenames)
    {
        foreach (var filename in filenames)
        {
            if (!CompiledCache.TryGetValue(filename, out _))
            {
                string shaderCode = await SkSl.LoadFromResourcesAsync(filename);
                SkSl.Compile(shaderCode, filename, true);
            }
        }
    }

    /// <summary>
    /// Sources from app resources
    /// </summary>
    public static ConcurrentDictionary<string, string> LoadedCache = new();

    /// <summary>
    /// Provides a thread-safe cache of compiled runtime effects, indexed by their string identifiers.
    /// </summary>
    /// <remarks>This static field enables efficient reuse of compiled SKRuntimeEffect instances by storing
    /// them for quick retrieval. Access to the cache is thread-safe, allowing concurrent read and write operations from
    /// multiple threads without additional synchronization.</remarks>
    public static ConcurrentDictionary<string, SKRuntimeEffect> CompiledCache = new();

    /// <summary>
    /// Will compile your SKSL shader code into SKRuntimeEffect.
    /// </summary>
    /// <param name="shaderCode"></param>
    /// <returns></returns>
    public static SKRuntimeEffect Compile(string shaderCode)
    {
        return Compile(shaderCode, null, false);
    }

    /// <summary>
    /// Will compile your SKSL shader code into SKRuntimeEffect.
    /// The filename parameter is used for debugging and caching. Do not forget to disable caching if you edit/change shader code at runtime.
    /// </summary>
    /// <param name="shaderCode"></param>
    /// <param name="filename"></param>
    /// <returns></returns>
    public static SKRuntimeEffect Compile(string shaderCode, string filename, bool useCache = true,
        Action<string> onError = null)
    {
        SKRuntimeEffect compiled = null;

        if (useCache)
        {
            if (string.IsNullOrEmpty(filename))
            {
                throw new Exception("SKSL needs a filename to be able to cache shader code.");
            }

            if (CompiledCache.TryGetValue(filename, out compiled))
            {
                Debug.WriteLine($"[SKSL] Using cached shader {filename}!");

                return compiled;
            }
        }
        else
        {
            Debug.WriteLine($"[SKSL] Warning: not using cache! {filename}");
        }

        string errors;
        compiled = SKRuntimeEffect.CreateShader(shaderCode, out errors);
        if (!string.IsNullOrEmpty(errors))
        {
            if (onError != null)
            {
                onError?.Invoke(errors);
                return null;
            }
            else
            {
                ThrowCompilationError(shaderCode, errors);
            }
        }

        Debug.WriteLine($"[SKSL] Compiled shader {filename}!");

        if (useCache)
        {
            CompiledCache[filename] = compiled;
        }

        return compiled;
    }

    public static void ThrowCompilationError(string shaderCode, string errors, string filename = null)
    {
        // Regular expression to find the line number in the error message
        var regex = new Regex(@"error (\d+):");
        var match = regex.Match(errors);

        var error = string.Empty;
        if (match.Success && int.TryParse(match.Groups[1].Value, out int lineNumber))
        {
            var lines = shaderCode.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            if (lineNumber - 1 < lines.Length)
            {
                error = ($"Error occurred at line {lineNumber}: {lines[lineNumber - 1]}");
            }
            else
            {
                error = ($"Error line number {lineNumber} exceeds shader code line count.");
            }
        }
        else
        {
            error = errors;
        }

        if (!string.IsNullOrEmpty(error))
        {
            if (!string.IsNullOrEmpty(filename))
            {
                throw new ApplicationException(
                    $"Shader compilation of '{filename}' failed:{Environment.NewLine}{errors}{Environment.NewLine}" +
                    error);
            }

            throw new ApplicationException(
                $"Shader compilation failed:{Environment.NewLine}{errors}{Environment.NewLine}" + error);
        }
    }


    public static SKShader CreateShader(SKRuntimeEffect compiled, SKRuntimeEffectUniforms uniforms,
        Dictionary<string, SKShader> textures)
    {
        var children = new SKRuntimeEffectChildren(compiled);
        foreach (var texture in textures)
        {
            children.Add(texture.Key, texture.Value);
        }

        return compiled.ToShader(uniforms, children);
        ;
    }
}
