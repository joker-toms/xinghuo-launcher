using GNN.Core;

namespace GNN.App;

/// <summary>
/// 一代版本启动前的 Java 前置检查结果。Core 按既有合同只校验可执行文件存在；
/// App 在这里把已探测到的本机 Java 主版本与版本 JSON 声明的需求对齐。
/// </summary>
public sealed record JavaPrerequisiteReport(
    bool Ready,
    int RequiredMajor,
    int? InstalledMajor,
    string Message,
    IReadOnlyList<string> Details)
{
    public string? InstalledPath { get; init; }

    public static JavaPrerequisiteReport ReadyUnknown(string message) =>
        new(true, 0, null, message, []);
}

/// <summary>检查本机已安装 Java 是否满足所选 Minecraft 版本；不下载、不修改系统 Java。</summary>
public static class JavaPrerequisite
{
    public static JavaPrerequisiteReport Check(
        int requiredMajor,
        IReadOnlyList<JavaInstall>? installed,
        string? configuredPath = null)
    {
        installed ??= [];
        if (requiredMajor <= 0)
        {
            return JavaPrerequisiteReport.ReadyUnknown(
                "版本未声明必需 Java 主版本；沿用 Core 既有提示合同。");
        }

        var configured = installed.FirstOrDefault(java =>
            string.Equals(java.Path, configuredPath?.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase) &&
            JavaRules.Matches(requiredMajor, java.Major));
        var match = configured
            ?? installed
                .OrderByDescending(java => java.Major)
                .FirstOrDefault(java => JavaRules.Matches(requiredMajor, java.Major));

        if (match is null)
        {
            IReadOnlyList<string> details = installed.Count == 0
                ? new List<string> { "未检测到本机 Java；一代版本不自动下载私有 Java 运行时。" }
                : new List<string>
                {
                    $"已检测到：{string.Join("、", installed.Select(java => java.Label))}",
                    $"请安装 Java {requiredMajor} 或更高版本，或在设置中指定匹配的 java.exe 后再启动。",
                };

            return new JavaPrerequisiteReport(
                false,
                requiredMajor,
                null,
                $"该版本需要 Java {requiredMajor} 或更高版本；当前未选择匹配的已安装运行时。",
                details);
        }

        return new JavaPrerequisiteReport(
            true,
            requiredMajor,
            match.Major,
            $"已选择匹配运行时：{match.Label}",
            [])
        {
            InstalledPath = match.Path,
        };
    }
}
