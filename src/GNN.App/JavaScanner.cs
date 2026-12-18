using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace GNN.App;

/// <summary>本机找到的一个 Java 运行时。</summary>
public sealed record JavaInstall(string Path, int Major, string Version)
{
    public string Label => $"Java {Major}（{Version}）";
}

/// <summary>
/// 扫描本机 Java：配置里的 JavaPath、JAVA_HOME、PATH，以及 Program Files 下常见的 JDK 目录。
/// 只做只读探测（java -version），不安装、不改环境变量；结果进程内缓存，可手动刷新。
/// </summary>
public static class JavaScanner
{
    private static IReadOnlyList<JavaInstall>? _cache;
    private static readonly Regex VersionPattern = new(@"version\s+""(?<v>[^""]+)""", RegexOptions.Compiled);

    public static IReadOnlyList<JavaInstall> Detect(string? configuredPath, bool refresh = false)
    {
        if (_cache is not null && !refresh)
        {
            return _cache;
        }

        var candidates = new List<string>();
        AddCandidate(candidates, configuredPath);

        var home = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(home))
        {
            AddCandidate(candidates, System.IO.Path.Combine(home, "bin", "java.exe"));
        }

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (dir.Contains("java", StringComparison.OrdinalIgnoreCase))
            {
                AddCandidate(candidates, System.IO.Path.Combine(dir.Trim(), "java.exe"));
            }
        }

        foreach (var root in new[]
                 {
                     Environment.GetEnvironmentVariable("ProgramFiles"),
                     Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                     System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                 })
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            foreach (var vendor in new[] { "Java", "Eclipse Adoptium", "Microsoft", "Zulu", "Amazon Corretto", "BellSoft", "Semeru" })
            {
                var vendorDir = System.IO.Path.Combine(root, vendor);
                if (!Directory.Exists(vendorDir))
                {
                    continue;
                }

                try
                {
                    foreach (var child in Directory.EnumerateDirectories(vendorDir).Take(12))
                    {
                        AddCandidate(candidates, System.IO.Path.Combine(child, "bin", "java.exe"));
                    }
                }
                catch
                {
                    // 个别目录无权限，跳过即可
                }
            }
        }

        var found = new List<JavaInstall>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var exe in candidates)
        {
            if (!seen.Add(exe))
            {
                continue;
            }

            var info = Probe(exe);
            if (info is not null)
            {
                found.Add(info);
            }
        }

        _cache = found.OrderByDescending(j => j.Major).ThenBy(j => j.Path).ToArray();
        return _cache;
    }

    private static void AddCandidate(List<string> list, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var trimmed = path.Trim().Trim('"');
        if (Directory.Exists(trimmed))
        {
            var exe = System.IO.Path.Combine(trimmed, "bin", "java.exe");
            if (File.Exists(exe))
            {
                list.Add(exe);
            }

            return;
        }

        if (File.Exists(trimmed) && trimmed.EndsWith("java.exe", StringComparison.OrdinalIgnoreCase))
        {
            list.Add(trimmed);
        }
    }

    private static JavaInstall? Probe(string exe)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, "-version")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            var text = process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(2000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }

            var match = VersionPattern.Match(text);
            if (!match.Success)
            {
                return null;
            }

            var version = match.Groups["v"].Value.Trim();
            var head = version.Split('.')[0];
            var major = version.StartsWith("1.", StringComparison.Ordinal) && version.Length > 2
                ? int.TryParse(version.Split('.')[1], out var legacy) ? legacy : 0
                : int.TryParse(head, out var modern) ? modern : 0;
            return major <= 0 ? null : new JavaInstall(exe, major, version);
        }
        catch
        {
            return null;
        }
    }
}
