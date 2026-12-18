using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Encodings.Web;
using System.Text.Json;
using GNN.Core;

namespace GNN.App.Services;

/// <summary>一次翻译的结果：键（命名空间+键）→ 中文，以及命中缓存 / 失败条数。</summary>
public sealed record TranslationOutcome(
    IReadOnlyDictionary<string, string> Values,
    int Translated,
    int Reused,
    int Failed)
{
    public static TranslationOutcome Empty { get; } =
        new(new Dictionary<string, string>(), 0, 0, 0);
}

/// <summary>
/// Mod 语言条目翻译：走 MyMemory 免费接口（无需 Key），结果落本地缓存，重复条目不再请求。
/// 只负责「英文 → 中文」，写资源包由 <c>ModLanguage.WriteResourcePack</c> 完成。
/// </summary>
public sealed class ModTranslationService
{
    private const int MaxBatchLines = 10;
    private const int MaxBatchChars = 420;
    private static readonly TimeSpan RequestGap = TimeSpan.FromMilliseconds(260);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly HttpClient _http;
    private readonly string _cachePath;
    private readonly Dictionary<string, string> _cache;
    private int _pendingWrites;

    public ModTranslationService(HttpClient? http = null, string? cachePath = null)
    {
        _http = http ?? CreateHttpClient();
        _cachePath = cachePath ?? Path.Combine(AppPaths.EnsureConfigDir(), "cache", "translations.json");
        _cache = Load(_cachePath);
    }

    public string Provider => "MyMemory（免费整句）+ 内置术语表（离线机械翻译）";

    public int GlossaryCount => ModGlossary.Count;

    public int CachedCount => _cache.Count;

    /// <summary>逐条翻译；同文不同键只翻一次，命中缓存不发请求。</summary>
    public async Task<TranslationOutcome> TranslateAsync(
        IReadOnlyList<ModLangEntry> entries,
        IProgress<(int Done, int Total)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var reused = 0;
        var failed = 0;

        var unique = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (TranslationText.NeedsTranslation(entry.Value) && seen.Add(entry.Value))
            {
                unique.Add(entry.Value);
            }
        }

        var total = unique.Count;
        var done = 0;
        var localTerms = 0;

        var pendingTexts = new List<string>();
        foreach (var text in unique)
        {
            if (_cache.TryGetValue(text, out var cached) && !string.IsNullOrWhiteSpace(cached))
            {
                reused++;
                done++;
                progress?.Report((done, total));
                continue;
            }

            pendingTexts.Add(text);
        }

        while (pendingTexts.Count > 0 && !cancellationToken.IsCancellationRequested)
        {
            // 机械翻译第一层：整条就是术语表里的词，本地直出，不耗网络配额。
            var pendingLocal = pendingTexts.ToList();
            for (var i = pendingTexts.Count - 1; i >= 0; i--)
            {
                if (ModGlossary.TryTranslateWhole(pendingTexts[i], out var localZh))
                {
                    _cache[pendingTexts[i]] = localZh;
                    pendingTexts.RemoveAt(i);
                }
            }

            foreach (var text in pendingLocal)
            {
                if (_cache.ContainsKey(text))
                {
                    done++;
                    localTerms++;
                    progress?.Report((done, total));
                }
            }

            if (pendingTexts.Count == 0)
            {
                break;
            }

            var batch = TakeBatch(pendingTexts);
            var results = await TranslateBatchAsync(batch, cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < batch.Count; i++)
            {
                done++;
                var zh = results[i];
                if (string.IsNullOrWhiteSpace(zh))
                {
                    failed++;
                }
                else
                {
                    _cache[batch[i]] = zh;
                }

                progress?.Report((done, total));
            }

            if (++_pendingWrites >= 20)
            {
                _pendingWrites = 0;
                Save();
            }

            if (pendingTexts.Count > 0)
            {
                try
                {
                    await Task.Delay(RequestGap, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        Save();

        foreach (var entry in entries)
        {
            if (TranslationText.NeedsTranslation(entry.Value) && _cache.TryGetValue(entry.Value, out var zh))
            {
                values[$"{entry.Namespace}\u0001{entry.Key}"] = zh;
            }
        }

        return new TranslationOutcome(values, values.Count, reused, failed);
    }

    private List<string> TakeBatch(List<string> source)
    {
        var batch = new List<string>();
        var chars = 0;
        while (source.Count > 0 && batch.Count < MaxBatchLines)
        {
            var text = source[0];
            if (batch.Count > 0 && chars + text.Length + 1 > MaxBatchChars)
            {
                break;
            }

            batch.Add(text);
            chars += text.Length + 1;
            source.RemoveAt(0);
        }

        return batch;
    }

    /// <summary>把一批条目按换行拼成一次请求；行数对不上时退回逐条请求，宁可慢也不串行错位。</summary>
    private async Task<IReadOnlyList<string>> TranslateBatchAsync(List<string> batch, CancellationToken cancellationToken)
    {
        var masked = new string[batch.Count];
        var tokens = new IReadOnlyList<string>[batch.Count];
        var terms = new IReadOnlyList<string>[batch.Count];
        for (var i = 0; i < batch.Count; i++)
        {
            // 第二层机械翻译：句内术语先占位，译文回来再换回统一中文。
            var guarded = ModGlossary.Protect(batch[i], out var termSlots);
            terms[i] = termSlots;
            masked[i] = TranslationText.MaskPlaceholders(guarded, out var list);
            tokens[i] = list;
        }

        if (batch.Count > 1)
        {
            var joined = string.Join("\n", masked);
            var translated = await RequestAsync(joined, cancellationToken).ConfigureAwait(false);
            if (translated is not null)
            {
                var lines = translated.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                if (lines.Length == batch.Count)
                {
                    return batch.Select((_, i) => TranslationText.RestorePlaceholders(
                        ModGlossary.Restore(lines[i].Trim(), terms[i]), tokens[i])).ToArray();
                }
            }

            await DelayAsync(cancellationToken).ConfigureAwait(false);
        }

        var single = new string[batch.Count];
        for (var i = 0; i < batch.Count; i++)
        {
            var translated = await RequestAsync(masked[i], cancellationToken).ConfigureAwait(false);
            single[i] = translated is null
                ? string.Empty
                : TranslationText.RestorePlaceholders(ModGlossary.Restore(translated.Trim(), terms[i]), tokens[i]);
            if (i < batch.Count - 1)
            {
                await DelayAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        return single;
    }

    private async Task<string?> RequestAsync(string text, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var url = "https://api.mymemory.translated.net/get?q="
                          + Uri.EscapeDataString(text)
                          + "&langpair=en|zh-CN";
                using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
                if ((int)response.StatusCode == 429)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                var root = doc.RootElement;
                if (!root.TryGetProperty("responseData", out var data)
                    || !data.TryGetProperty("translatedText", out var node))
                {
                    return null;
                }

                var value = WebUtility.HtmlDecode(node.GetString() ?? string.Empty).Trim();
                if (value.Length == 0 || value.Contains("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                return value;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return null;
                }
            }
        }

        return null;
    }

    private static Task DelayAsync(CancellationToken cancellationToken) => Task.Delay(RequestGap, cancellationToken);

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            var temp = _cachePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_cache, JsonOptions));
            File.Move(temp, _cachePath, overwrite: true);
        }
        catch (IOException)
        {
            // 缓存写失败不影响本次结果。
        }
    }

    private static Dictionary<string, string> Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }

            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path), JsonOptions);
            return loaded is null ? new Dictionary<string, string>(StringComparer.Ordinal) : loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GNNLauncher/0.0.7 (+mod-translation)");
        return client;
    }
}