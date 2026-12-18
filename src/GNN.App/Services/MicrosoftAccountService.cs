using System.Net.Http;
using System.Text;
using System.Text.Json;
using GNN.Core;

namespace GNN.App.Services;

public sealed record MicrosoftLoginProgress(
    string Message,
    string? VerificationUri,
    string? UserCode,
    string? VerificationUriComplete = null);

/// <summary>正版登录结果：启动参数所需身份，以及需要本机持久化的 Microsoft 刷新令牌。</summary>
public sealed record MicrosoftAuthResult(GameAccount Account, string RefreshToken);

/// <summary>微软正版登录端口：UI 不直接依赖 HTTP 细节，便于离线测试替换。</summary>
public interface IMicrosoftAccountService
{
    Task<MicrosoftAuthResult> LoginAsync(
        string clientId,
        IProgress<MicrosoftLoginProgress>? progress,
        CancellationToken cancellationToken);

    Task<MicrosoftAuthResult> RefreshAsync(
        string clientId,
        string refreshToken,
        string? expectedUuid,
        CancellationToken cancellationToken);
}

/// <summary>
/// 公开设备码流程：Microsoft OAuth → Xbox Live → XSTS → Minecraft 服务 → Minecraft 资料。
/// 真实联网登录需要已批准的 Azure 公共客户端 ID；未配置客户端 ID 时不发起外部请求。
/// </summary>
public sealed class MicrosoftAccountService : IMicrosoftAccountService
{
    private const string DeviceCodeUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";
    private const string TokenUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
    private const string XboxAuthUrl = "https://user.auth.xboxlive.com/user/authenticate";
    private const string XstsUrl = "https://xsts.auth.xboxlive.com/xsts/authorize";
    private const string MinecraftAuthUrl = "https://api.minecraftservices.com/authentication/login_with_xbox";
    private const string MinecraftProfileUrl = "https://api.minecraftservices.com/minecraft/profile";    private const string MinecraftEntitlementUrl = "https://api.minecraftservices.com/entitlements/mcstore";
    private const string MinecraftLicenseUrl = "https://api.minecraftservices.com/entitlements/license";
    private const string XboxProfileSettingsUrl = "https://profile.xboxlive.com/users/me/profile/settings?settings=Gamertag";

    /// <summary>Minecraft 服务对未获 Mojang 批准的客户端 ID 返回的固定错误标识。</summary>
    private const string AppRegistrationRejectedMarker = "Invalid app registration";

    private const int MaxDetailLength = 200;

    private static readonly JsonSerializerOptions ResponseJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static readonly JsonSerializerOptions XboxJsonOptions = new()
    {
        PropertyNamingPolicy = null,
    };

    private static readonly JsonSerializerOptions MinecraftJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly HttpClient _http;

    public MicrosoftAccountService(HttpClient? http = null)
    {
        _http = http ?? new HttpClient();
    }

    public async Task<MicrosoftAuthResult> LoginAsync(
        string clientId,
        IProgress<MicrosoftLoginProgress>? progress,
        CancellationToken cancellationToken)
    {
        var normalizedClientId = NormalizeClientId(clientId, "；本轮未联网执行正版登录。");
        var microsoft = await DeviceCodeSignInAsync(normalizedClientId, progress, cancellationToken).ConfigureAwait(false);
        var account = await ExchangeMicrosoftTokenAsync(microsoft.AccessToken, null, cancellationToken).ConfigureAwait(false);
        return new MicrosoftAuthResult(account, microsoft.RefreshToken);
    }

    public async Task<MicrosoftAuthResult> RefreshAsync(
        string clientId,
        string refreshToken,
        string? expectedUuid,
        CancellationToken cancellationToken)
    {
        var normalizedClientId = NormalizeClientId(clientId, "，无法刷新正版登录。");

        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            throw new InvalidOperationException("缺少 Microsoft 刷新令牌；请重新登录正版账户。");
        }

        var microsoft = await RefreshMicrosoftTokenAsync(normalizedClientId, refreshToken, cancellationToken).ConfigureAwait(false);
        var account = await ExchangeMicrosoftTokenAsync(microsoft.AccessToken, expectedUuid, cancellationToken).ConfigureAwait(false);
        var rotatedRefreshToken = string.IsNullOrWhiteSpace(microsoft.RefreshToken)
            ? refreshToken
            : microsoft.RefreshToken;
        return new MicrosoftAuthResult(account, rotatedRefreshToken);
    }

    private async Task<GameAccount> ExchangeMicrosoftTokenAsync(
        string microsoftAccessToken,
        string? expectedUuid,
        CancellationToken cancellationToken)
    {
        var (xblToken, uhs, xblXuid) = await AuthenticateXboxLiveAsync(microsoftAccessToken, cancellationToken).ConfigureAwait(false);
        var (xstsToken, xstsUhs, xstsXuid) = await AuthenticateXstsAsync(xblToken, uhs, cancellationToken).ConfigureAwait(false);

        // XSTS 换 Minecraft 的令牌通常只带 uhs，不带 xid；先退回 Xbox Live 那一步的 xui，再退到 Xbox 档案服务。
        var xuid = string.IsNullOrWhiteSpace(xstsXuid) ? xblXuid : xstsXuid;
        if (string.IsNullOrWhiteSpace(xuid))
        {
            xuid = await TryFetchXuidAsync(xblToken, uhs, cancellationToken).ConfigureAwait(false);
        }

        var minecraft = await LoginMinecraftAsync(xstsUhs, xstsToken, cancellationToken).ConfigureAwait(false);
        await CheckOwnershipAsync(minecraft.AccessToken, cancellationToken).ConfigureAwait(false);
        var profile = await GetMinecraftProfileAsync(minecraft.AccessToken, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(expectedUuid)
            && !string.Equals(NormalizeUuid(profile.Id), NormalizeUuid(expectedUuid), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("刷新令牌返回的 Minecraft 身份与本机已保存账户不一致；请退出后重新登录。");
        }

        return GameAccount.Microsoft(
            profile.Name,
            profile.Id,
            minecraft.AccessToken,
            xuid,
            DateTimeOffset.Now.AddSeconds(Math.Max(0, minecraft.ExpiresIn - 60)));
    }

    private async Task<MicrosoftTokenBundle> DeviceCodeSignInAsync(
        string clientId,
        IProgress<MicrosoftLoginProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var deviceResponse = await _http.PostAsync(
            DeviceCodeUrl,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["scope"] = "XboxLive.signin offline_access",
            }),
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(deviceResponse).ConfigureAwait(false);

        var device = await ReadJsonAsync<DeviceCodeResponse>(deviceResponse).ConfigureAwait(false);
        var interval = device.Interval <= 0 ? 5 : device.Interval;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (device.ExpiresIn > 0)
        {
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(device.ExpiresIn));
        }

        progress?.Report(new MicrosoftLoginProgress(
            $"浏览器将自动打开；请输入代码 {device.UserCode}。如未自动跳转，请手动打开 {device.VerificationUri}",
            device.VerificationUri,
            device.UserCode,
            device.VerificationUriComplete));

        while (!timeoutCts.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(interval), timeoutCts.Token).ConfigureAwait(false);

            using var tokenResponse = await _http.PostAsync(
                TokenUrl,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "device_code",
                    ["client_id"] = clientId,
                    ["scope"] = "XboxLive.signin offline_access",
                    ["device_code"] = device.DeviceCode,
                }),
                timeoutCts.Token).ConfigureAwait(false);

            if (tokenResponse.IsSuccessStatusCode)
            {
                var token = await ReadJsonAsync<MicrosoftTokenResponse>(tokenResponse).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(token.AccessToken))
                {
                    throw new InvalidOperationException("Microsoft 令牌响应缺少 access_token。");
                }

                return new MicrosoftTokenBundle(token.AccessToken, token.RefreshToken ?? "");
            }

            var body = await tokenResponse.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            if (body.Contains("authorization_pending", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (body.Contains("slow_down", StringComparison.OrdinalIgnoreCase))
            {
                interval += 5;
                continue;
            }

            if (body.Contains("expired_token", StringComparison.OrdinalIgnoreCase))
            {
                throw new OperationCanceledException("设备码已过期；请重新点击登录微软账户。");
            }

            if (body.Contains("authorization_declined", StringComparison.OrdinalIgnoreCase)
                || body.Contains("access_denied", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Microsoft 授权被拒绝；如需登录，请重新点击并在浏览器中同意授权。");
            }

            throw await ErrorAsync(tokenResponse, body, "Microsoft 设备码登录失败").ConfigureAwait(false);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("Microsoft 登录已取消。");
        }

        throw new OperationCanceledException("等待 Microsoft 设备码确认超时；请重新点击登录。");
    }

    private async Task<MicrosoftTokenBundle> RefreshMicrosoftTokenAsync(
        string clientId,
        string refreshToken,
        CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsync(
            TokenUrl,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = clientId,
                ["refresh_token"] = refreshToken,
                ["scope"] = "XboxLive.signin offline_access",
            }),
            cancellationToken).ConfigureAwait(false);

        await EnsureSuccessAsync(response).ConfigureAwait(false);
        var token = await ReadJsonAsync<MicrosoftTokenResponse>(response).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token.AccessToken))
        {
            throw new InvalidOperationException("Microsoft 刷新令牌响应缺少 access_token。");
        }

        return new MicrosoftTokenBundle(token.AccessToken, token.RefreshToken ?? "");
    }

    private async Task<XboxResponse> AuthenticateXboxLiveAsync(string microsoftAccessToken, CancellationToken cancellationToken)
    {
        var payload = new
        {
            Properties = new
            {
                AuthMethod = "RPS",
                SiteName = "user.auth.xboxlive.com",
                RpsTicket = $"d={microsoftAccessToken}",
            },
            RelyingParty = "http://auth.xboxlive.com",
            TokenType = "JWT",
        };

        using var response = await _http.PostAsync(XboxAuthUrl, JsonContent(payload, XboxJsonOptions), cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
        return await ReadXboxResponseAsync(response).ConfigureAwait(false);
    }

    /// <summary>
    /// XUID 兜底：XBL 与 XSTS 的 xui 只回 uhs 时，用 xboxlive.com 受众再换一次 XSTS，再读 Xbox 档案的 id。
    /// 尽力而为：失败返回空串，不阻断 Minecraft 登录。
    /// </summary>
    private async Task<string> TryFetchXuidAsync(string xblToken, string uhs, CancellationToken cancellationToken)
    {
        try
        {
            var payload = new
            {
                Properties = new
                {
                    SandboxId = "RETAIL",
                    UserTokens = new[] { xblToken },
                },
                RelyingParty = "http://xboxlive.com",
                TokenType = "JWT",
            };

            using var xstsResponse = await _http.PostAsync(XstsUrl, JsonContent(payload, XboxJsonOptions), cancellationToken).ConfigureAwait(false);
            if (!xstsResponse.IsSuccessStatusCode)
            {
                return "";
            }

            var xsts = await ReadXboxResponseAsync(xstsResponse).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(xsts.Token))
            {
                return "";
            }

            var request = new HttpRequestMessage(HttpMethod.Get, XboxProfileSettingsUrl);
            request.Headers.TryAddWithoutValidation("Authorization", $"XBL3.0 x={uhs};{xsts.Token}");
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            // 缺这个契约版本头，档案接口会直接回 400，XUID 就永远取不到。
            request.Headers.TryAddWithoutValidation("x-xbl-contract-version", "3");
            using var profileResponse = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!profileResponse.IsSuccessStatusCode)
            {
                return "";
            }

            using var document = await JsonDocument.ParseAsync(
                await profileResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (document.RootElement.TryGetProperty("profileUsers", out var users)
                && users.ValueKind == JsonValueKind.Array
                && users.GetArrayLength() > 0
                && users[0].TryGetProperty("id", out var id))
            {
                return id.GetString() ?? "";
            }

            return "";
        }
        catch (HttpRequestException)
        {
            return "";
        }
        catch (JsonException)
        {
            return "";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // 兜底请求超时：Minecraft 登录本身不受影响。
            return "";
        }
    }

    private async Task<XboxResponse> AuthenticateXstsAsync(string xblToken, string uhs, CancellationToken cancellationToken)
    {
        var payload = new
        {
            Properties = new
            {
                SandboxId = "RETAIL",
                UserTokens = new[] { xblToken },
            },
            RelyingParty = "rp://api.minecraftservices.com/",
            TokenType = "JWT",
        };

        if (string.IsNullOrWhiteSpace(uhs))
        {
            throw new InvalidOperationException("Xbox Live 响应缺少用户 UHS，无法继续 Minecraft 认证。");
        }

        using var response = await _http.PostAsync(XstsUrl, JsonContent(payload, XboxJsonOptions), cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
        var xsts = await ReadXboxResponseAsync(response).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(xsts.Uhs))
        {
            throw new InvalidOperationException("XSTS 响应缺少用户 UHS，无法继续 Minecraft 认证。");
        }

        if (!string.Equals(uhs, xsts.Uhs, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Xbox 与 XSTS 返回的用户身份不一致，已终止正版登录。");
        }

        return xsts;
    }

    private async Task<MinecraftAuthResponse> LoginMinecraftAsync(string uhs, string xstsToken, CancellationToken cancellationToken)
    {
        var identityToken = $"XBL3.0 x={uhs};{xstsToken}";
        using var response = await _http.PostAsync(
            MinecraftAuthUrl,
            JsonContent(new { identityToken }, MinecraftJsonOptions),
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
        return await ReadJsonAsync<MinecraftAuthResponse>(response).ConfigureAwait(false);
    }

    private async Task CheckOwnershipAsync(string minecraftAccessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAuthorizedGetAsync(MinecraftEntitlementUrl, minecraftAccessToken, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response).ConfigureAwait(false);
    }

    private async Task<ProfileResponse> GetMinecraftProfileAsync(string minecraftAccessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAuthorizedGetAsync(MinecraftProfileUrl, minecraftAccessToken, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            await ThrowProfileOrLicenseNotFoundAsync(minecraftAccessToken, cancellationToken).ConfigureAwait(false);
        }

        await EnsureSuccessAsync(response).ConfigureAwait(false);
        return await ReadJsonAsync<ProfileResponse>(response).ConfigureAwait(false);
    }

    private async Task ThrowProfileOrLicenseNotFoundAsync(string minecraftAccessToken, CancellationToken cancellationToken)
    {
        using var licenseResponse = await SendAuthorizedGetAsync(MinecraftLicenseUrl, minecraftAccessToken, cancellationToken).ConfigureAwait(false);
        if (!licenseResponse.IsSuccessStatusCode)
        {
            await EnsureSuccessAsync(licenseResponse).ConfigureAwait(false);
        }

        var license = await ReadJsonAsync<MinecraftLicenseResponse>(licenseResponse).ConfigureAwait(false);
        var hasJavaEdition = license.Items?.Any(item =>
            string.Equals(item.Name, "game_minecraft", StringComparison.Ordinal)) == true;

        throw new InvalidOperationException(hasJavaEdition
            ? "该账户已拥有 Minecraft Java 版，但尚未创建游戏角色/profile；请在官方客户端创建角色后重试。"
            : "该微软账户未拥有 Minecraft Java 版许可证。");
    }

    private async Task<HttpResponseMessage> SendAuthorizedGetAsync(string url, string bearerToken, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {bearerToken}");
        return await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static string NormalizeUuid(string uuid) =>
        uuid.Replace("-", "", StringComparison.Ordinal).Trim().ToLowerInvariant();

    private static async Task<XboxResponse> ReadXboxResponseAsync(HttpResponseMessage response)
    {
        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync().ConfigureAwait(false)).ConfigureAwait(false);
        var root = document.RootElement;
        var xui = root.GetProperty("DisplayClaims").GetProperty("xui")[0];
        var uhs = xui.TryGetProperty("uhs", out var uhsElement) ? uhsElement.GetString() ?? "" : "";
        var xuid = xui.TryGetProperty("xid", out var xidElement) ? xidElement.GetString() ?? "" : "";
        var token = root.GetProperty("Token").GetString() ?? "";
        return new XboxResponse(token, uhs, xuid);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            throw await ErrorAsync(response, body, "认证请求失败").ConfigureAwait(false);
        }
    }

    /// <summary>客户端 ID 前置校验：空值与格式非法都在联网前拦下，避免真实设备码请求被服务端拒绝。</summary>
    private static string NormalizeClientId(string? clientId, string suffix)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new InvalidOperationException($"未配置微软 OAuth 客户端 ID{suffix}");
        }

        if (!MicrosoftClientId.TryNormalize(clientId, out var normalized))
        {
            throw new InvalidOperationException(
                $"客户端 ID 格式不正确：需要 36 位 GUID（形如 00000000-0000-0000-0000-000000000000）。"
                + $"请从 Azure 应用注册的「概述」页复制「应用程序(客户端) ID」后重试{suffix}");
        }

        return normalized;
    }

    private static Task<Exception> ErrorAsync(HttpResponseMessage response, string body, string fallback)
    {
        var detail = DescribeFailure(response.StatusCode, body, fallback);
        Exception exception = new InvalidOperationException($"{fallback}：{(int)response.StatusCode} {response.ReasonPhrase} - {detail}");
        return Task.FromResult(exception);
    }

    /// <summary>把服务端原始报文收敛成一句可读提示，不把整段 JSON 直接抛到界面上。</summary>
    private static string DescribeFailure(System.Net.HttpStatusCode status, string? body, string fallback)
    {
        var raw = body ?? "";
        if (raw.Contains(AppRegistrationRejectedMarker, StringComparison.OrdinalIgnoreCase))
        {
            return $"客户端 ID 未获 Mojang 授权，无法调用 Minecraft 服务；请前往 {MicrosoftClientId.ReviewUrl} 提交申请，获批后重试。";
        }

        var (xerr, message) = TryReadErrorFields(raw);
        switch (xerr)
        {
            case 2148916233:
                return "该微软账户还没有 Xbox 档案；请先在 https://www.xbox.com/ 登录一次完成档案创建，再回来重试。";
            case 2148916235:
                return "该微软账户所在国家/地区不支持 Xbox Live，无法完成正版登录。";
            case 2148916238:
                return "该微软账户是未成年人账户，需要先加入 Microsoft 家庭组才能登录。";
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            return Truncate(Squeeze(message));
        }

        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            return $"{fallback}，服务端未给出更多信息。";
        }

        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            return $"服务端返回 {(int)status}，未给出可读原因；请稍后重试。";
        }

        return Truncate(Squeeze(trimmed));
    }

    private static (long XErr, string Message) TryReadErrorFields(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (0L, "");
        }

        try
        {
            using var document = JsonDocument.Parse(raw);
            return Walk(document.RootElement);
        }
        catch (JsonException)
        {
            return (0L, "");
        }

        static (long XErr, string Message) Walk(JsonElement element)
        {
            var xerr = 0L;
            var message = "";

            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    if (property.NameEquals("XErr") && property.Value.TryGetInt64(out var code))
                    {
                        xerr = code;
                    }
                    else if (property.Name is "errorMessage" or "error_description" or "message" or "Message"
                             && property.Value.ValueKind == JsonValueKind.String)
                    {
                        var value = property.Value.GetString();
                        if (string.IsNullOrWhiteSpace(message) && !string.IsNullOrWhiteSpace(value))
                        {
                            message = value;
                        }
                    }
                    else if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    {
                        var nested = Walk(property.Value);
                        if (xerr == 0)
                        {
                            xerr = nested.XErr;
                        }

                        if (string.IsNullOrWhiteSpace(message))
                        {
                            message = nested.Message;
                        }
                    }
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    var nested = Walk(item);
                    if (xerr == 0)
                    {
                        xerr = nested.XErr;
                    }

                    if (string.IsNullOrWhiteSpace(message))
                    {
                        message = nested.Message;
                    }
                }
            }

            return (xerr, message);
        }
    }

    private static string Squeeze(string value)
    {
        var parts = value.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(' ', parts);
    }

    private static string Truncate(string value) =>
        value.Length <= MaxDetailLength ? value : string.Concat(value.AsSpan(0, MaxDetailLength), "…");

    private static StringContent JsonContent(object payload, JsonSerializerOptions options)
    {
        return new StringContent(JsonSerializer.Serialize(payload, options), Encoding.UTF8, "application/json");
    }

    private static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response)
    {
        await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        var value = await JsonSerializer.DeserializeAsync<T>(stream, ResponseJsonOptions).ConfigureAwait(false);
        if (value is null)
        {
            throw new InvalidOperationException($"认证响应无法解析为 {typeof(T).Name}。");
        }

        return value;
    }

    private sealed record DeviceCodeResponse(
        string DeviceCode,
        string UserCode,
        string VerificationUri,
        int Interval,
        int ExpiresIn,
        string? VerificationUriComplete = null);

    private sealed record MicrosoftTokenResponse(string AccessToken, string? RefreshToken);

    private sealed record MicrosoftTokenBundle(string AccessToken, string RefreshToken);

    private sealed record MinecraftAuthResponse(string AccessToken, int ExpiresIn);

    private sealed record ProfileResponse(string Id, string Name);

    private sealed record MinecraftLicenseResponse(IReadOnlyList<LicenseItem>? Items);

    private sealed record LicenseItem(string? Name);

    private sealed record XboxResponse(string Token, string Uhs, string Xuid);
}

