using System.IO;
using System.Text.Json;
using GNN.Core;

namespace GNN.App.Services;

/// <summary>
/// 资源库版本下拉的数据源：优先在线拉 Modrinth 正式版清单并缓存 30 天，
/// 断网或接口异常时退回本地缓存，最后退回内置清单。
/// </summary>
public sealed class GameVersionService
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromDays(30);

    private readonly string _cachePath;
    private readonly ModrinthClient _client;
    private IReadOnlyList<string> _cached;

    public GameVersionService(string? cachePath = null, ModrinthClient? client = null)
    {
        _cachePath = cachePath ?? Path.Combine(AppPaths.CacheDir, "game-versions.json");
        _client = client ?? ModrinthClient.Default;
        _cached = LoadCache(_cachePath) ?? GameVersionCatalog.Fallback;
    }

    public static GameVersionService Default { get; } = new();

    /// <summary>同步可用的最新清单：缓存 > 内置。</summary>
    public IReadOnlyList<string> Cached => _cached;

    /// <summary>尽力刷新；失败不抛异常，返回当前可用清单。</summary>
    public async Task<IReadOnlyList<string>> EnsureAsync(CancellationToken cancellationToken = default)
    {
        if (IsFresh(_cachePath))
        {
            return _cached;
        }

        try
        {
            var versions = await _client.GetGameVersionsAsync(cancellationToken).ConfigureAwait(false);
            if (versions.Count > 0)
            {
                _cached = versions;
                SaveCache(_cachePath, versions);
            }
        }
        catch (Exception)
        {
            // 在线失败就用缓存/内置清单，不阻断界面。
        }

        return _cached;
    }

    private static bool IsFresh(string path)
    {
        try
        {
            return File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < CacheTtl;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static IReadOnlyList<string>? LoadCache(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var versions = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path));
            return versions is { Count: > 0 } ? versions : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void SaveCache(string path, IReadOnlyList<string> versions)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(versions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 缓存写不进去只影响下次启动要重新拉，不算错误。
        }
    }
}