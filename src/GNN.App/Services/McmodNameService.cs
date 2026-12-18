using GNN.Core;

namespace GNN.App.Services;

/// <summary>MC 百科中文名匹配：对在线项目标题与本地 mod 文件名查百科页面，结果写本地缓存。</summary>
public sealed class McmodNameService
{
    private readonly McmodNameIndex _index;

    public McmodNameService(McmodNameIndex? index = null) => _index = index ?? McmodNameIndex.Default;

    public int CachedCount => _index.Count;

    public int HitCount => _index.HitCount;

    public McmodEntry? Cached(string query) => _index.Cached(query);

    /// <summary>在线项目：优先用英文标题搜，失败再用 slug。</summary>
    public Task<McmodEntry?> LookupProjectAsync(string title, string slug, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            var cached = _index.Cached(title);
            if (cached is not null)
            {
                return Task.FromResult<McmodEntry?>(cached);
            }
        }

        return LookupCoreAsync(title, slug, cancellationToken);
    }

    private async Task<McmodEntry?> LookupCoreAsync(string title, string slug, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            var byTitle = await _index.LookupAsync(title, cancellationToken).ConfigureAwait(false);
            if (byTitle is not null)
            {
                return byTitle;
            }
        }

        if (!string.IsNullOrWhiteSpace(slug) && !string.Equals(slug, title, StringComparison.OrdinalIgnoreCase))
        {
            return await _index.LookupAsync(slug, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>本地 mod：把文件名压成关键词再搜。</summary>
    public Task<McmodEntry?> LookupFileAsync(string fileName, CancellationToken cancellationToken = default)
    {
        var query = McmodCatalog.QueryFromFileName(fileName);
        return string.IsNullOrWhiteSpace(query)
            ? Task.FromResult<McmodEntry?>(null)
            : _index.LookupAsync(query, cancellationToken);
    }

    public string QueryForFile(string fileName) => McmodCatalog.QueryFromFileName(fileName);

    public void Flush() => _index.Save();
}