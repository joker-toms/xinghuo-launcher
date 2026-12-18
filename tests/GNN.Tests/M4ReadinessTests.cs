using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class M4ReadinessTests
{
    [Fact]
    public void MicrosoftLoginRemainsBlockedUntilApprovedClientAndRealSessionAcceptance()
    {
        var decision = M4Readiness.MicrosoftLogin();

        Assert.False(decision.Allowed);
        Assert.Contains("approvedClientId", decision.Requirements);
        Assert.Contains("entitlementAndProfile", decision.Requirements);
        Assert.Contains("refreshTokenRecovery", decision.Requirements);
        Assert.Contains("realAcceptance", decision.Requirements);
    }

    [Fact]
    public void ExternalAuthRemainsBlockedWithoutInjectorArtifactVerifiedRuntimeAndRealJoinAcceptance()
    {
        var decision = M4Readiness.ExternalAuth();

        Assert.False(decision.Allowed);
        Assert.Contains("authServerHttps", decision.Requirements);
        Assert.Contains("noPasswordPersisted", decision.Requirements);
        Assert.Contains("authlibInjectorArtifact", decision.Requirements);
        Assert.Contains("jvmAgentInstallOrder", decision.Requirements);
        Assert.Contains("realLoginAndJoin", decision.Requirements);
    }

    [Fact]
    public void ExternalAccountResolverBlocksLaunchUntilM4ExternalAuthIsAccepted()
    {
        var config = new LauncherConfig
        {
            AccountType = "external",
            ExternalAuthServer = "https://skin.example.test/api/yggdrasil",
            ExternalUsername = "Alex",
            ExternalUuid = "11111111-1111-1111-1111-111111111111",
            ExternalAccessToken = "external-token",
        };

        var exception = Assert.Throws<LaunchValidationException>(() => AccountResolver.Resolve(config));

        Assert.Contains("外置登录尚未验收", exception.Message);
        Assert.Contains(exception.Details, detail => detail.StartsWith("authlibInjectorArtifact:", StringComparison.Ordinal));
    }

    [Fact]
    public void ExternalAccountNormalizesHttpsServerAndCompactUuid()
    {
        var account = GameAccount.External(
            "https://skin.example.test/api/yggdrasil/",
            "Alex",
            "11111111-1111-1111-1111-111111111111",
            "external-token",
            DateTimeOffset.Now.AddHours(1));

        Assert.True(account.IsExternal);
        Assert.Equal("external", account.Type);
        Assert.Equal("mojang", account.UserType);
        Assert.Equal("https://skin.example.test/api/yggdrasil", account.AuthServer);
        Assert.Equal("11111111111111111111111111111111", account.Uuid);
    }

    [Theory]
    [InlineData("http://skin.example.test/api/yggdrasil")]
    [InlineData("https://")]
    [InlineData("not-a-url")]
    [InlineData("")]
    public void ExternalAuthServerMustBeAbsoluteHttpsUrl(string? url)
    {
        Assert.False(M4Readiness.IsHttpsAuthServerUrl(url));
        Assert.Throws<ArgumentException>(() => M4Readiness.NormalizeAuthServerUrl(url));
    }

    [Fact]
    public void DirectLanIsAllowedButThirdPartyTunnelAndP2pProvidersRemainBlocked()
    {
        var providers = M4Readiness.KnownProviders();
        Assert.Equal(3, providers.Count);

        var direct = M4Readiness.Multiplayer("direct-lan");
        var sakura = M4Readiness.Multiplayer("sakura");
        var terracotta = M4Readiness.Multiplayer("terracotta");
        var unknown = M4Readiness.Multiplayer("lan-party");

        Assert.True(direct.Allowed);
        Assert.False(sakura.Allowed);
        Assert.False(terracotta.Allowed);
        Assert.False(unknown.Allowed);
        Assert.Contains("verifiedRuntime", sakura.Requirements);
        Assert.Contains("realAcceptance", sakura.Requirements);
        Assert.Contains("verifiedRuntime", terracotta.Requirements);
        Assert.Contains("realAcceptance", terracotta.Requirements);
    }

    [Fact]
    public void ExternalAccountFieldsRoundTripThroughConfigWithoutPassword()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gnn-m4-config-{Guid.NewGuid():N}.json");
        try
        {
            var saved = new LauncherConfig
            {
                AccountType = "external",
                ExternalAuthServer = "https://skin.example.test/api/yggdrasil",
                ExternalUsername = "Alex",
                ExternalUuid = "11111111111111111111111111111111",
                ExternalAccessToken = "external-token",
                ExternalClientToken = "external-client-token",
                ExternalProfileExpiresAt = DateTimeOffset.Now.AddHours(1).ToString("o"),
            };

            saved.Save(path);
            var loaded = LauncherConfig.Load(path);

            Assert.Equal(saved.AccountType, loaded.AccountType);
            Assert.Equal(saved.ExternalAuthServer, loaded.ExternalAuthServer);
            Assert.Equal(saved.ExternalUsername, loaded.ExternalUsername);
            Assert.Equal(saved.ExternalUuid, loaded.ExternalUuid);
            Assert.Equal(saved.ExternalAccessToken, loaded.ExternalAccessToken);
            Assert.Equal(saved.ExternalClientToken, loaded.ExternalClientToken);
            Assert.Equal(saved.ExternalProfileExpiresAt, loaded.ExternalProfileExpiresAt);
            Assert.DoesNotContain("password", loaded.GetType().GetProperties().Select(property => property.Name), StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
