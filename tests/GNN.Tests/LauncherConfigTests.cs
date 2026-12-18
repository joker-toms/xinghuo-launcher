using GNN.Core;
using Xunit;

namespace GNN.Tests;

public class LauncherConfigTests
{
    [Fact]
    public void 不存在配置文件时给出默认值()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gnn-missing-{Guid.NewGuid():N}.json");

        var config = LauncherConfig.Load(path);

        Assert.Equal("offline", config.AccountType);
        Assert.Equal(4096, config.MemoryMb);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void 保存后再读回字段一致()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gnn-config-{Guid.NewGuid():N}.json");
        var saved = new LauncherConfig
        {
            AccountType = "mojang",
            MojangEmail = "steve@example.com",
            MemoryMb = 8192,
            MemoryMode = "custom",
            JavaPath = @"C:\jdk\bin\javaw.exe",
            LastVersion = "1.20.1-forge",
            JvmArgs = "-XX:+UseG1GC -Xss4m",
        }.Save(path);

        var loaded = LauncherConfig.Load(path);
        File.Delete(path);

        Assert.Equal(saved.AccountType, loaded.AccountType);
        Assert.Equal(saved.MemoryMb, loaded.MemoryMb);
        Assert.Equal("custom", loaded.MemoryMode);
        Assert.Equal(saved.JavaPath, loaded.JavaPath);
        Assert.Equal(saved.LastVersion, loaded.LastVersion);
        Assert.Equal(saved.MojangEmail, loaded.MojangEmail);
        Assert.Equal(saved.JvmArgs, loaded.JvmArgs);
    }

    [Fact]
    public void 启动动画开关与自定义图默认值与往返一致()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gnn-splash-{Guid.NewGuid():N}.json");

        var fresh = LauncherConfig.Load(path);
        Assert.True(fresh.SplashEnabled);
        Assert.Equal("", fresh.SplashCustomImage);

        var saved = (fresh with { SplashEnabled = false, SplashCustomImage = @"D:\pics\spark.png" }).Save(path);
        var loaded = LauncherConfig.Load(path);
        File.Delete(path);

        Assert.False(saved.SplashEnabled);
        Assert.False(loaded.SplashEnabled);
        Assert.Equal(@"D:\pics\spark.png", loaded.SplashCustomImage);
    }

    [Fact]
    public void 旧版配置缺动画字段时按开启回落()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gnn-legacy-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{\"AccountType\":\"offline\",\"MemoryMb\":4096}");

        var config = LauncherConfig.Load(path);
        File.Delete(path);

        Assert.True(config.SplashEnabled);
        Assert.Equal("", config.SplashCustomImage);
    }

    [Fact]
    public void 配置里的null字段收敛为默认值而不抛()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gnn-null-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {"AccountType":null,"OfflineName":null,"JavaPath":null,"LastVersion":null,
             "JvmArgs":null,"SplashCustomImage":null,"CurseForgeApiKey":null,
             "ThemeTone":null,"AccentColor":null,"FontFamily":null,"MemoryMode":null}
            """);

        var config = LauncherConfig.Load(path);
        File.Delete(path);

        Assert.Equal("offline", config.AccountType);
        Assert.Equal("Steve", config.OfflineName);
        Assert.Equal("", config.JavaPath);
        Assert.Equal("", config.LastVersion);
        Assert.Equal("", config.SplashCustomImage);
        Assert.Equal("", config.CurseForgeApiKey);
        Assert.Equal(Theme.DefaultTone, config.ThemeTone);
        Assert.Equal(Theme.DefaultAccent, config.AccentColor);
        Assert.Equal("fixed", config.MemoryMode);
        Assert.NotNull(config.AccountType);
        Assert.NotNull(config.JvmArgs);
    }

    [Fact]
    public void 越界数值与未知枚举被收敛到合法值()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gnn-clamp-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {"AccountType":"hacker","MemoryMb":999999999,"FontScale":99,"MemoryMode":"weird"}
            """);

        var config = LauncherConfig.Load(path);
        File.Delete(path);

        Assert.Equal("offline", config.AccountType);
        Assert.InRange(config.MemoryMb, 512, 131072);
        Assert.InRange(config.FontScale, 0.8, 1.6);
        Assert.Equal("fixed", config.MemoryMode);
    }

    [Fact]
    public void 配置损坏时回退默认值而不抛()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gnn-broken-{Guid.NewGuid():N}.json");
        var backup = path + ".corrupt.bak";
        File.WriteAllText(path, "{ this is not json");

        var config = LauncherConfig.Load(path);

        Assert.Equal("offline", config.AccountType);
        Assert.Equal(4096, config.MemoryMb);
        Assert.True(File.Exists(backup));
        Assert.Equal("{ this is not json", File.ReadAllText(backup));
        File.Delete(path);
        File.Delete(backup);
    }

    [Fact]
    public void 保存采用临时文件原子替换且不留下临时文件()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gnn-atomic-{Guid.NewGuid():N}.json");
        new LauncherConfig { MemoryMb = 6144 }.Save(path);

        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
        Assert.Equal(6144, LauncherConfig.Load(path).MemoryMb);

        // 再次保存覆盖旧文件：内容更新且依然没有残留临时文件
        new LauncherConfig { MemoryMb = 8192 }.Save(path);
        Assert.Equal(8192, LauncherConfig.Load(path).MemoryMb);
        Assert.False(File.Exists(path + ".tmp"));
        File.Delete(path);
    }
}
