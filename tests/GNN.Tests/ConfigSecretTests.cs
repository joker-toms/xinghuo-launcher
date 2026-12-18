using System.Text;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>
/// 配置敏感字段加解密的接缝测试：加密落盘、旧明文迁移、解不开时按无令牌处理。
/// 这里用假实现验证 Core 的协议逻辑，真实 DPAPI 由 DpapiConfigSecretProtector 承担。
/// </summary>
public sealed class ConfigSecretTests
{
    private const string Token = "mc-access-token-plain";

    [Fact]
    public void SaveWritesCiphertextAndLoadRestoresPlaintext()
    {
        var path = TempPath();
        LauncherConfig.SecretProtector = new FakeProtector();
        try
        {
            new LauncherConfig { AccountType = "microsoft", MsUsername = "joker_toms", MsAccessToken = Token }
                .Save(path);

            var raw = File.ReadAllText(path);
            Assert.DoesNotContain(Token, raw, StringComparison.Ordinal);
            Assert.Contains(LauncherConfig.ProtectedPrefix, raw, StringComparison.Ordinal);

            var loaded = LauncherConfig.Load(path);
            Assert.Equal(Token, loaded.MsAccessToken);
            Assert.Equal("joker_toms", loaded.MsUsername);
        }
        finally
        {
            LauncherConfig.SecretProtector = null;
            File.Delete(path);
        }
    }

    [Fact]
    public void LegacyPlaintextIsUsableThenMigratesOnSave()
    {
        var path = TempPath();
        File.WriteAllText(path, $$"""{"AccountType":"microsoft","MsAccessToken":"{{Token}}"}""");
        LauncherConfig.SecretProtector = new FakeProtector();
        try
        {
            var legacy = LauncherConfig.Load(path);
            Assert.Equal(Token, legacy.MsAccessToken);

            legacy.Save(path);
            Assert.DoesNotContain(Token, File.ReadAllText(path), StringComparison.Ordinal);
            Assert.Equal(Token, LauncherConfig.Load(path).MsAccessToken);
        }
        finally
        {
            LauncherConfig.SecretProtector = null;
            File.Delete(path);
        }
    }

    [Fact]
    public void UndecryptableTokenIsTreatedAsMissing()
    {
        var path = TempPath();
        File.WriteAllText(
            path,
            $$"""{"AccountType":"microsoft","MsUsername":"joker_toms","MsAccessToken":"{{LauncherConfig.ProtectedPrefix}}broken"}""");
        LauncherConfig.SecretProtector = new FakeProtector { CanDecrypt = false };
        try
        {
            var loaded = LauncherConfig.Load(path);
            Assert.Equal("", loaded.MsAccessToken);
            Assert.Equal("joker_toms", loaded.MsUsername);
            Assert.Equal("microsoft", loaded.AccountType);
        }
        finally
        {
            LauncherConfig.SecretProtector = null;
            File.Delete(path);
        }
    }

    [Fact]
    public void WithoutProtectorConfigStaysPlaintext()
    {
        var path = TempPath();
        LauncherConfig.SecretProtector = null;
        try
        {
            new LauncherConfig { MsRefreshToken = Token }.Save(path);
            Assert.Contains(Token, File.ReadAllText(path), StringComparison.Ordinal);
            Assert.Equal(Token, LauncherConfig.Load(path).MsRefreshToken);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), $"gnn-config-{Guid.NewGuid():N}.json");

    /// <summary>用与 DPAPI 相同的「前缀 + Base64」形态，验证 Core 的加密/解密/失败分支。</summary>
    private sealed class FakeProtector : IConfigSecretProtector
    {
        public bool CanDecrypt { get; init; } = true;

        public string Protect(string plaintext) =>
            LauncherConfig.ProtectedPrefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintext));

        public bool TryUnprotect(string stored, out string plaintext)
        {
            plaintext = "";
            if (!CanDecrypt)
            {
                return false;
            }

            try
            {
                plaintext = Encoding.UTF8.GetString(
                    Convert.FromBase64String(stored[LauncherConfig.ProtectedPrefix.Length..]));
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
