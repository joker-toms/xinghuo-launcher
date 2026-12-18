using System.Net;
using System.Text;
using System.Text.Json;
using GNN.App.Services;
using Xunit;

namespace GNN.Tests;

public sealed class MicrosoftAccountServiceTests
{
    private const string ApprovedClientId = "35b8512d-ac2b-4c21-a906-8d48171079ff";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    public async Task DeviceCodePipelineMapsXboxProfileAndRefreshToken()
    {
        var handler = new FakeMicrosoftHandler();
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);

        var result = await service.LoginAsync(ApprovedClientId, null, CancellationToken.None);

        Assert.Equal("microsoft", result.Account.Type);
        Assert.Equal("TestPlayer", result.Account.Username);
        Assert.Equal("1234567890abcdef", result.Account.Uuid);
        Assert.Equal("mc-access-token", result.Account.AccessToken);
        Assert.Equal("xuid", result.Account.Xuid);
        Assert.NotNull(result.Account.ExpiresAt);
        Assert.Equal("device-refresh-token", result.RefreshToken);
        Assert.Contains(handler.Requests, request => request.Uri.Contains("/devicecode", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, request => request.Uri.Contains("/user/authenticate", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, request => request.Uri.Contains("/xsts/authorize", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, request => request.Uri.Contains("/authentication/login_with_xbox", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, request => request.Uri.Contains("/entitlements/mcstore", StringComparison.Ordinal));
        Assert.Contains(handler.Requests, request => request.Uri.Contains("/minecraft/profile", StringComparison.Ordinal));
        var xstsRequest = Assert.Single(handler.Requests, request => request.Uri.Contains("/xsts/authorize", StringComparison.Ordinal));
        Assert.Contains("\"RelyingParty\":\"rp://api.minecraftservices.com/\"", xstsRequest.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeviceCodeProgressExposesCompleteVerificationUri()
    {
        var handler = new FakeMicrosoftHandler();
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);
        var collected = new List<MicrosoftLoginProgress>();

        await service.LoginAsync(ApprovedClientId, new CollectingProgress(collected), CancellationToken.None);

        var info = Assert.Single(collected);
        Assert.Equal("ABC123", info.UserCode);
        Assert.Equal("https://example.invalid/device", info.VerificationUri);
        Assert.Equal("https://example.invalid/device?otc=ABC123", info.VerificationUriComplete);
        Assert.DoesNotContain("oauth2/v2.0/token", info.Message, StringComparison.Ordinal);
    }

    private sealed class CollectingProgress(List<MicrosoftLoginProgress> sink) : IProgress<MicrosoftLoginProgress>
    {
        public void Report(MicrosoftLoginProgress value) => sink.Add(value);
    }

    [Fact]
    public async Task RefreshTokenPipelineRotatesRefreshTokenAndMapsNewProfile()    {
        var handler = new FakeMicrosoftHandler();
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);

        var result = await service.RefreshAsync(ApprovedClientId, "stored-refresh-token", "1234567890abcdef", CancellationToken.None);

        Assert.Equal("microsoft", result.Account.Type);
        Assert.Equal("TestPlayer", result.Account.Username);
        Assert.Equal("mc-access-token", result.Account.AccessToken);
        Assert.Equal("rotated-refresh-token", result.RefreshToken);
        var tokenRequest = Assert.Single(handler.Requests, request => request.Uri.Contains("/token", StringComparison.Ordinal));
        Assert.Contains("grant_type=refresh_token", tokenRequest.Body, StringComparison.Ordinal);
        Assert.Contains("refresh_token=stored-refresh-token", tokenRequest.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshRejectsChangedMinecraftProfileUuid()
    {
        var handler = new FakeMicrosoftHandler();
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RefreshAsync(ApprovedClientId, "stored-refresh-token", "different-profile-uuid", CancellationToken.None));

        Assert.Contains("身份与本机已保存账户不一致", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task LoginRejectsMissingClientIdBeforeNetwork(string clientId)
    {
        var handler = new FakeMicrosoftHandler();
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.LoginAsync(clientId, null, CancellationToken.None));

        Assert.Contains("未配置微软 OAuth 客户端 ID", exception.Message);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("35b8512d-ac2b-4c21-a906")]
    [InlineData("35b8512d-ac2b-4c21-a906-8d48171079f")]
    public async Task LoginRejectsMalformedClientIdBeforeNetwork(string clientId)
    {
        var handler = new FakeMicrosoftHandler();
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.LoginAsync(clientId, null, CancellationToken.None));

        Assert.Contains("格式不正确", exception.Message);
        Assert.Contains("36 位 GUID", exception.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task LoginNormalizesBracedClientIdBeforeSending()
    {
        var handler = new FakeMicrosoftHandler();
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);

        await service.LoginAsync("{" + ApprovedClientId.ToUpperInvariant() + "}", null, CancellationToken.None);

        var deviceRequest = Assert.Single(handler.Requests, request => request.Uri.EndsWith("/devicecode", StringComparison.Ordinal));
        Assert.Contains($"client_id={ApprovedClientId}", deviceRequest.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MinecraftAppRegistrationRejectionBecomesReadableMessage()
    {
        var handler = new FakeMicrosoftHandler { MinecraftRejectsAppRegistration = true };
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.LoginAsync(ApprovedClientId, null, CancellationToken.None));

        Assert.Contains("未获 Mojang 授权", exception.Message);
        Assert.Contains("aka.ms/mce-reviewappid", exception.Message);
        Assert.DoesNotContain("\"path\"", exception.Message);
        Assert.DoesNotContain("{", exception.Message);
        Assert.DoesNotContain("\n", exception.Message);
    }

    [Fact]
    public async Task XstsMissingXboxProfileBecomesReadableMessage()
    {
        var handler = new FakeMicrosoftHandler { XstsXErr = 2148916233 };
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.LoginAsync(ApprovedClientId, null, CancellationToken.None));

        Assert.Contains("Xbox 档案", exception.Message);
        Assert.DoesNotContain("2148916233", exception.Message);
    }

    [Fact]
    public async Task XstsWithoutXidFallsBackToXboxLiveXuid()
    {
        var handler = new FakeMicrosoftHandler { OmitXstsXid = true };
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);

        var result = await service.LoginAsync(ApprovedClientId, null, CancellationToken.None);

        Assert.Equal("xuid", result.Account.Xuid);
    }

    [Fact]
    public async Task XuidFallsBackToXboxProfileServiceWhenXuiHasNoXid()
    {
        var handler = new FakeMicrosoftHandler { OmitXstsXid = true, OmitXboxLiveXid = true };
        using var http = new HttpClient(handler);
        var service = new MicrosoftAccountService(http);

        var result = await service.LoginAsync(ApprovedClientId, null, CancellationToken.None);

        Assert.Equal("2535400000000000", result.Account.Xuid);
        Assert.Contains(handler.Requests, request => request.Uri.Contains("profile.xboxlive.com", StringComparison.Ordinal));
    }

    private sealed class FakeMicrosoftHandler : HttpMessageHandler
    {
        private int _deviceCodeAttempts;

        public bool MinecraftRejectsAppRegistration { get; init; }

        public long XstsXErr { get; init; }

        /// <summary>真实 XSTS 换 Minecraft 令牌时通常只回 uhs，用它复现"XSTS 不带 xid"。</summary>
        public bool OmitXstsXid { get; init; }

        /// <summary>真实 Xbox Live 用户认证只回 uhs；用它复现"XBL 也不带 xid"。</summary>
        public bool OmitXboxLiveXid { get; init; }

        public List<(string Method, string Uri, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Requests.Add((request.Method.Method, request.RequestUri?.ToString() ?? "", body));
            var uri = request.RequestUri?.ToString() ?? "";

            if (uri.EndsWith("/devicecode", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.OK, new
                {
                    deviceCode = "device-code",
                    userCode = "ABC123",
                    verificationUri = "https://example.invalid/device",
                    verificationUriComplete = "https://example.invalid/device?otc=ABC123",
                    interval = 1,
                });
            }

            if (uri.EndsWith("/token", StringComparison.Ordinal))
            {
                if (body.Contains("grant_type=refresh_token", StringComparison.Ordinal))
                {
                    return Json(HttpStatusCode.OK, new { access_token = "mc-access-token", refresh_token = "rotated-refresh-token" });
                }

                if (_deviceCodeAttempts++ == 0)
                {
                    return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    {
                        Content = new StringContent("{\"error\":\"authorization_pending\"}", Encoding.UTF8, "application/json"),
                    };
                }

                return Json(HttpStatusCode.OK, new { access_token = "microsoft-access-token", refresh_token = "device-refresh-token" });
            }

            if (uri.EndsWith("/user/authenticate", StringComparison.Ordinal))
            {
                return RawJson(HttpStatusCode.OK, OmitXboxLiveXid
                    ? """{"Token":"xbl-token","DisplayClaims":{"xui":[{"uhs":"xbl-uhs"}]}}"""
                    : """{"Token":"xbl-token","DisplayClaims":{"xui":[{"uhs":"xbl-uhs","xid":"xuid"}]}}""");
            }

            if (uri.Contains("profile.xboxlive.com/users/me/profile/settings", StringComparison.Ordinal))
            {
                return RawJson(HttpStatusCode.OK, """
                    {"profileUsers":[{"id":"2535400000000000","settings":[{"id":"Gamertag","value":"TestPlayer"}]}]}
                    """);
            }

            if (uri.EndsWith("/xsts/authorize", StringComparison.Ordinal))
            {
                if (XstsXErr != 0)
                {
                    return RawJson(System.Net.HttpStatusCode.Unauthorized, $$"""
                        {"Identity":"0","XErr":{{XstsXErr}},"Message":"","Redirect":"https://start.ui.xboxlive.com/AddChildToFamily"}
                        """);
                }

                if (OmitXstsXid)
                {
                    return RawJson(HttpStatusCode.OK, """
                        {"Token":"xsts-token","DisplayClaims":{"xui":[{"uhs":"xbl-uhs"}]}}
                        """);
                }

                return RawJson(HttpStatusCode.OK, """
                    {"Token":"xsts-token","DisplayClaims":{"xui":[{"uhs":"xbl-uhs","xid":"xuid"}]}}
                    """);
            }

            if (uri.EndsWith("/authentication/login_with_xbox", StringComparison.Ordinal))
            {
                if (MinecraftRejectsAppRegistration)
                {
                    return RawJson(HttpStatusCode.Forbidden, """
                        {"path":"/authentication/login_with_xbox","errorMessage":"Invalid app registration, see https://aka.ms/AppRegInfo for more information"}
                        """);
                }

                return Json(HttpStatusCode.OK, new { access_token = "mc-access-token", expires_in = 3600 });
            }

            if (uri.EndsWith("/entitlements/mcstore", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.OK, new { items = Array.Empty<object>() });
            }

            if (uri.EndsWith("/minecraft/profile", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.OK, new { id = "1234567890abcdef", name = "TestPlayer" });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(HttpStatusCode status, object payload) => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json"),
        };

        private static HttpResponseMessage RawJson(HttpStatusCode status, string json) => new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }
}

