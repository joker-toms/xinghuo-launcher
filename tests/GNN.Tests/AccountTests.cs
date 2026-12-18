using System.Net;
using System.Net.Http;
using System.Text;
using GNN.App.Services;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class AccountTests
{
    [Fact]
    public void OfflineAccountUsesDeterministicOfflineIdentity()
    {
        var account = AccountResolver.Resolve(new LauncherConfig { OfflineName = "Alex" });

        Assert.Equal("offline", account.Type);
        Assert.Equal("Alex", account.Username);
        Assert.Equal("0", account.AccessToken);
        Assert.Equal("legacy", account.UserType);
        Assert.False(account.IsExpired);
    }

    [Fact]
    public void MicrosoftAccountRequiresStoredProfile()
    {
        var exception = Assert.Throws<LaunchValidationException>(() =>
            AccountResolver.Resolve(new LauncherConfig { AccountType = "microsoft" }));

        Assert.Contains("尚未登录", exception.Message);
    }

    [Fact]
    public void MicrosoftAccountRejectsExpiredProfile()
    {
        var config = new LauncherConfig
        {
            AccountType = "microsoft",
            MsUsername = "Alex",
            MsUuid = "11111111-1111-1111-1111-111111111111",
            MsAccessToken = "mc-token",
            MsProfileExpiresAt = DateTimeOffset.Now.AddMinutes(-1).ToString("o"),
        };

        var exception = Assert.Throws<LaunchValidationException>(() => AccountResolver.Resolve(config));

        Assert.Contains("过期", exception.Message);
    }

    [Fact]
    public void LegacyMojangAccountTypeIsTreatedAsMicrosoft()
    {
        var config = ValidMicrosoftConfig();
        config = config with { AccountType = "mojang" };

        var account = AccountResolver.Resolve(config);

        Assert.Equal("microsoft", account.Type);
        Assert.Equal("msa", account.UserType);
    }

    [Fact]
    public void MicrosoftLaunchArgumentsUseStoredProfileInsteadOfOfflineToken()
    {
        var account = GameAccount.Microsoft(
            "Alex",
            "11111111-1111-1111-1111-111111111111",
            "mc-token",
            "xuid-1",
            DateTimeOffset.Now.AddHours(1));
        var version = new ResolvedVersion(
            "test", "test", "net.minecraft.client.main.Main", "test", "legacy", 21,
            [], [], [], null, "release", null);
        var gameDir = Path.Combine(Path.GetTempPath(), "gnn-account-test");
        var instance = new InstanceDescriptor { Name = "test", MinecraftDir = gameDir, VersionId = "test" };

        var arguments = LaunchArguments.Compose(
            version,
            new LauncherConfig(),
            account,
            instance,
            new LaunchOptions(),
            new LaunchEnvironment(),
            gameDir,
            Path.Combine(Path.GetTempPath(), "gnn-account-test", "assets"),
            "test",
            Path.Combine(Path.GetTempPath(), "gnn-account-test", "natives"),
            Path.Combine(Path.GetTempPath(), "gnn-account-test", "libraries"),
            "test-classpath");

        AssertGameArg(arguments.Game, "--username", "Alex");
        AssertGameArg(arguments.Game, "--uuid", "11111111111111111111111111111111");
        AssertGameArg(arguments.Game, "--accessToken", "mc-token");
        AssertGameArg(arguments.Game, "--userType", "msa");
    }

    [Fact]
    public void MicrosoftProfileFieldsRoundTripThroughConfig()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gnn-account-config-{Guid.NewGuid():N}.json");
        try
        {
            var saved = ValidMicrosoftConfig().Save(path);
            var loaded = LauncherConfig.Load(path);

            Assert.Equal(saved.MsUsername, loaded.MsUsername);
            Assert.Equal(saved.MsUuid, loaded.MsUuid);
            Assert.Equal(saved.MsXuid, loaded.MsXuid);
            Assert.Equal(saved.MsAccessToken, loaded.MsAccessToken);
            Assert.Equal(saved.MsProfileExpiresAt, loaded.MsProfileExpiresAt);
            Assert.Equal(saved.MsRefreshToken, loaded.MsRefreshToken);
            Assert.Equal(saved.MsClientId, loaded.MsClientId);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task MicrosoftRefreshTokenReplaysFullMinecraftChainThroughFakeHttp()
    {
        var handler = new FakeAuthHandler();
        handler.Responses.Enqueue(JsonResponse("""
            {
              "access_token": "ms-access",
              "refresh_token": "new-refresh",
              "expires_in": 3600
            }
            """));
        handler.Responses.Enqueue(JsonResponse(XboxJson));
        handler.Responses.Enqueue(JsonResponse(XboxJson));
        handler.Responses.Enqueue(JsonResponse("""
            {
              "access_token": "mc-access",
              "expires_in": 1200
            }
            """));
        handler.Responses.Enqueue(JsonResponse("""
            {
              "items": []
            }
            """));
        handler.Responses.Enqueue(JsonResponse("""
            {
              "id": "11111111-1111-1111-1111-111111111111",
              "name": "Alex"
            }
            """));

        var service = new MicrosoftAccountService(new HttpClient(handler));
        var result = await service.RefreshAsync("35b8512d-ac2b-4c21-a906-8d48171079ff", "old-refresh", null, CancellationToken.None);

        Assert.Equal("Alex", result.Account.Username);
        Assert.Equal("11111111111111111111111111111111", result.Account.Uuid);
        Assert.Equal("mc-access", result.Account.AccessToken);
        Assert.Equal("xuid-1", result.Account.Xuid);
        Assert.Equal("new-refresh", result.RefreshToken);
        Assert.True(result.Account.ExpiresAt > DateTimeOffset.Now.AddMinutes(10));

        var tokenBody = handler.RequestBodies[0];
        Assert.Contains("grant_type=refresh_token", tokenBody);
        Assert.Contains("refresh_token=old-refresh", tokenBody);
        Assert.Contains("client_id=35b8512d-ac2b-4c21-a906-8d48171079ff", tokenBody);
        Assert.Contains("scope=XboxLive.signin+offline_access", tokenBody);
    }

    [Fact]
    public async Task MicrosoftDeviceCodeLoginReturnsRefreshTokenThroughFakeHttp()
    {
        var handler = new FakeAuthHandler();
        handler.Responses.Enqueue(JsonResponse("""
            {
              "device_code": "device-1",
              "user_code": "ABC123",
              "verification_uri": "https://login.microsoftonline.com/device",
              "interval": 1
            }
            """));
        handler.Responses.Enqueue(JsonResponse("""
            {
              "access_token": "ms-access",
              "refresh_token": "login-refresh",
              "expires_in": 3600
            }
            """));
        handler.Responses.Enqueue(JsonResponse(XboxJson));
        handler.Responses.Enqueue(JsonResponse(XboxJson));
        handler.Responses.Enqueue(JsonResponse("""
            {
              "access_token": "mc-access",
              "expires_in": 1200
            }
            """));
        handler.Responses.Enqueue(JsonResponse("""
            {
              "items": []
            }
            """));
        handler.Responses.Enqueue(JsonResponse("""
            {
              "id": "11111111-1111-1111-1111-111111111111",
              "name": "Alex"
            }
            """));

        MicrosoftLoginProgress? progress = null;
        var progressReporter = new Progress<MicrosoftLoginProgress>(value => progress = value);
        var service = new MicrosoftAccountService(new HttpClient(handler));
        var result = await service.LoginAsync("35b8512d-ac2b-4c21-a906-8d48171079ff", progressReporter, CancellationToken.None);

        Assert.Equal("Alex", result.Account.Username);
        Assert.Equal("mc-access", result.Account.AccessToken);
        Assert.Equal("login-refresh", result.RefreshToken);
        Assert.Equal("ABC123", progress!.UserCode);
        Assert.Equal("https://login.microsoftonline.com/device", progress.VerificationUri);
        Assert.Contains("grant_type=device_code", handler.RequestBodies[1]);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private const string XboxJson = """
        {
          "Token": "xbox-token",
          "DisplayClaims": {
            "xui": [
              {
                "uhs": "uhs-1",
                "xid": "xuid-1"
              }
            ]
          }
        }
        """;

    private sealed class FakeAuthHandler : HttpMessageHandler
    {
        public Queue<HttpResponseMessage> Responses { get; } = new();
        public List<string> RequestBodies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestBodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            return Responses.Dequeue();
        }
    }

    private static LauncherConfig ValidMicrosoftConfig() => new()
    {
        AccountType = "microsoft",
        MsUsername = "Alex",
        MsUuid = "11111111-1111-1111-1111-111111111111",
        MsXuid = "xuid-1",
        MsAccessToken = "mc-token",
        MsProfileExpiresAt = DateTimeOffset.Now.AddHours(1).ToString("o"),
        MsRefreshToken = "ms-refresh-token",
        MsClientId = "35b8512d-ac2b-4c21-a906-8d48171079ff",
    };

    private static void AssertGameArg(IReadOnlyList<string> args, string key, string value)
    {
        var index = Array.IndexOf(args.ToArray(), key);
        Assert.True(index >= 0 && index + 1 < args.Count, $"缺少参数 {key}");
        Assert.Equal(value, args[index + 1]);
    }
}

