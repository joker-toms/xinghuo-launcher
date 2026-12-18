using GNN.Core;

namespace GNN.App.Services;

public sealed record StartedLaunch(LaunchPlan Plan, LaunchSession Session);

/// <summary>启动会话工作流：构建启动计划并通过启动端口拉起 Java 进程；UI 只持有会话显示状态。</summary>
public sealed class LaunchSessionService
{
    private readonly IGameLauncher _launcher;
    private readonly Func<string?, IReadOnlyList<JavaInstall>> _javaDetector;

    public LaunchSessionService(
        IGameLauncher launcher,
        Func<string?, IReadOnlyList<JavaInstall>>? javaDetector = null)
    {
        _launcher = launcher;
        _javaDetector = javaDetector ?? (path => JavaScanner.Detect(path));
    }

    public StartedLaunch Start(InstanceDescriptor descriptor, LauncherConfig config, string javaPath)
    {
        var plan = LaunchPlanner.Build(descriptor, config, javaPath);
        var javaReport = JavaPrerequisite.Check(
            plan.Version.JavaMajor,
            _javaDetector(javaPath),
            javaPath);
        if (!javaReport.Ready)
        {
            throw new LaunchValidationException(javaReport.Message, javaReport.Details);
        }

        return new StartedLaunch(plan, _launcher.Start(plan));
    }
}
