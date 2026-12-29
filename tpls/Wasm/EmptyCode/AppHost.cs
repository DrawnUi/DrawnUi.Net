using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;

[assembly: SupportedOSPlatform("browser")]

namespace EmptyCode;

/// <summary>
/// Browser services every web app needs from its first version: settings storage that survives a
/// reload, and the two kinds of version reload.
/// <list type="bullet">
/// <item>A, deployed version changed: <see cref="ReloadIfVersionChanged"/> runs first at startup.
/// When this build's version differs from the one stored at the previous start, it stores the new
/// one and reloads the page once, so files the browser kept under fixed names (fonts, images, data)
/// come fresh with the new build. No prompt.</item>
/// <item>B, newer version published: <see cref="WatchForUpdatesAsync"/> reads the latest version
/// from the server (version.json written at publish, or a GitHub release) at startup and every
/// 30 minutes, and raises <see cref="UpdateAvailable"/>; the app asks the user, and
/// <see cref="ApplyUpdate"/> reloads.</item>
/// </list>
/// A and B share one session flag, so an accepted update reloads once, never twice, and a version
/// the server announces before its files arrive is offered only once per session.
/// The JavaScript side is the <c>drawnApp</c> object in wwwroot/index.html.
/// </summary>
public static partial class AppHost
{
    const string StoredVersionKey = "app.version";
    const string ReloadedForKey = "app.reloadedFor";

    /// <summary>This build's version: the project's Version property.</summary>
    public static readonly string Version = ReadVersion();

    /// <summary>Raised with the newer version when the server has one; show a "Reload / Later" prompt.</summary>
    public static event Action<string> UpdateAvailable;

    /// <summary>The newer version announced so far, null when none: for a prompt created after the event.</summary>
    public static string PendingUpdate { get; private set; }

    /// <summary>Reads a stored setting, null when missing or when storage is unavailable (private mode).</summary>
    public static string Get(string key) => JsGet(key);

    /// <summary>Stores a setting (null removes it). Silently skipped when storage is unavailable.</summary>
    public static void Set(string key, string value) => JsSet(key, value);

    /// <summary>
    /// Reload A. Call first in Main. Returns true when the page is reloading: stop starting the app.
    /// </summary>
    public static bool ReloadIfVersionChanged()
    {
        var stored = Get(StoredVersionKey);
        Set(StoredVersionKey, Version);
        if (stored == null || stored == Version)
            return false;
        if (JsSessionGet(ReloadedForKey) == Version)
            return false; // already reloaded for this version (by A or by an accepted B)
        JsSessionSet(ReloadedForKey, Version);
        JsReload();
        return true;
    }

    /// <summary>
    /// Reload B. Checks <paramref name="url"/> now and every 30 minutes. The url returns JSON with
    /// "version" (version.json) or "tag_name" (https://api.github.com/repos/OWNER/REPO/releases/latest).
    /// A missing file (dev server) means no check.
    /// </summary>
    public static async Task WatchForUpdatesAsync(string url = "version.json")
    {
        var offered = JsSessionGet(ReloadedForKey);
        while (true)
        {
            var remote = await ReadRemoteVersionAsync(url);
            if (remote != null && remote != Version && remote != offered)
            {
                offered = remote;
                PendingUpdate = remote;
                UpdateAvailable?.Invoke(remote);
            }
            await Task.Delay(TimeSpan.FromMinutes(30));
        }
    }

    /// <summary>The user accepted the update: reload into <paramref name="version"/>.</summary>
    public static void ApplyUpdate(string version)
    {
        // A sees this flag after the reload and does not reload again; B does not offer it again this session
        JsSessionSet(ReloadedForKey, version);
        JsReload();
    }

    static async Task<string> ReadRemoteVersionAsync(string url)
    {
        var sep = url.Contains('?') ? '&' : '?';
        var json = await JsFetchText($"{url}{sep}t={DateTime.UtcNow.Ticks}");
        if (string.IsNullOrEmpty(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var value = root.TryGetProperty("version", out var v) ? v.GetString()
                : root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            return value?.TrimStart('v', 'V');
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static string ReadVersion()
    {
        var info = typeof(AppHost).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";
        var plus = info.IndexOf('+');
        return plus < 0 ? info : info[..plus];
    }

    [JSImport("globalThis.drawnApp.get")] private static partial string JsGet(string key);
    [JSImport("globalThis.drawnApp.set")] private static partial void JsSet(string key, string value);
    [JSImport("globalThis.drawnApp.sessionGet")] private static partial string JsSessionGet(string key);
    [JSImport("globalThis.drawnApp.sessionSet")] private static partial void JsSessionSet(string key, string value);
    [JSImport("globalThis.drawnApp.reload")] private static partial void JsReload();
    [JSImport("globalThis.drawnApp.fetchText")] private static partial Task<string> JsFetchText(string url);
}
