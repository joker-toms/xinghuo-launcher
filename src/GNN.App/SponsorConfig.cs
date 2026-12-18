// 星火启动器 · 赞助渠道配置（读取 assets\sponsor.json，允许运营方自行替换链接/收款码而不必改代码）
using System.IO;
using System.Text.Json;
using GNN.Core;

namespace GNN.App;

/// <summary>单个赞助渠道：链接（url）或本地收款码图片（qr，相对程序目录或绝对路径）。</summary>
public sealed class SponsorChannel
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Url { get; set; } = "";
    public string Qr { get; set; } = "";
}

/// <summary>赞助弹窗数据：说明文案、注意事项、渠道列表；缺失/损坏时回退到空渠道安全默认值。</summary>
public sealed class SponsorConfig
{
    public string Intro { get; set; } =
        "星火启动器免费提供全部功能。赞助完全自愿，用于服务器、代码签名证书与持续开发维护；赞助不改变功能，也不提供额外特权。";

    public string Note { get; set; } =
        "赞助前请确认收款方为「星火启动器」作者；未成年人请在监护人同意后进行。";

    public string EmptyHint { get; set; } =
        "作者暂未配置在线赞助渠道。感谢你愿意支持星火启动器！";

    public List<SponsorChannel> Channels { get; set; } = new();

    public static string DefaultPath => Path.Combine(AppPaths.BaseDir, "assets", "sponsor.json");

    public static SponsorConfig Load(string? path = null)
    {
        var file = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        try
        {
            if (!File.Exists(file))
            {
                return new SponsorConfig();
            }

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            var loaded = JsonSerializer.Deserialize<SponsorConfig>(File.ReadAllText(file), options);
            return loaded ?? new SponsorConfig();
        }
        catch
        {
            return new SponsorConfig();
        }
    }

    /// <summary>有效渠道：链接为 http/https 或收款码非空；供设置页、弹窗与自检统一过滤。</summary>
    public List<SponsorChannel> VisibleChannels()
    {
        var list = new List<SponsorChannel>();
        foreach (var ch in Channels ?? new List<SponsorChannel>())
        {
            if (ch is null)
            {
                continue;
            }

            if (TryGetHttpUri(ch.Url, out _) || !string.IsNullOrWhiteSpace(ch.Qr))
            {
                list.Add(ch);
            }
        }

        return list;
    }

    /// <summary>只接受 http/https 绝对地址，避免把 file:// 等本地协议当赞助链接打开。</summary>
    public static bool TryGetHttpUri(string? raw, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>收款码路径解析：支持程序目录下的相对路径与绝对路径。</summary>
    public static string? ResolveQrPath(string? qr)
    {
        if (string.IsNullOrWhiteSpace(qr))
        {
            return null;
        }

        try
        {
            var normalized = qr.Trim().Replace('/', Path.DirectorySeparatorChar);
            var full = Path.IsPathRooted(normalized) ? normalized : Path.Combine(AppPaths.BaseDir, normalized);
            return Path.GetFullPath(full);
        }
        catch
        {
            return null;
        }
    }
}