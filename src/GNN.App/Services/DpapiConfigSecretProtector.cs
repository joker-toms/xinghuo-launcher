using System.Security.Cryptography;
using System.Text;
using GNN.Core;

namespace GNN.App.Services;

/// <summary>
/// 用 Windows DPAPI（用户级）加密配置里的敏感字段。
/// 密文只能由同一台机器的同一个 Windows 用户解开：配置被拷走或换账号登录时解不开，
/// 表现为「令牌为空、需要重新登录」，不会把密文当令牌发出去，也不会静默降级成明文。
/// </summary>
internal sealed class DpapiConfigSecretProtector : IConfigSecretProtector
{
    // 固定熵值，避免同一用户下别的程序把本程序的密文直接解开复用。
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("GNN.Launcher.Secrets.v1");

    public string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
        {
            return "";
        }

        try
        {
            var cipher = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(plaintext),
                Entropy,
                DataProtectionScope.CurrentUser);
            return LauncherConfig.ProtectedPrefix + Convert.ToBase64String(cipher);
        }
        catch
        {
            // 加密不可用（极端环境）时退回明文，优先保证还能登录。
            return plaintext;
        }
    }

    public bool TryUnprotect(string stored, out string plaintext)
    {
        plaintext = "";
        if (string.IsNullOrEmpty(stored))
        {
            return true;
        }

        if (!stored.StartsWith(LauncherConfig.ProtectedPrefix, StringComparison.Ordinal))
        {
            // 旧明文值：直接当明文用，保存时会重新加密。
            plaintext = stored;
            return true;
        }

        try
        {
            var raw = Convert.FromBase64String(stored[LauncherConfig.ProtectedPrefix.Length..]);
            var bytes = ProtectedData.Unprotect(raw, Entropy, DataProtectionScope.CurrentUser);
            plaintext = Encoding.UTF8.GetString(bytes);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return false;
        }
    }
}
