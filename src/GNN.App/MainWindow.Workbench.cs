// 星火启动器 · 工作台子页（资源入口 / 导入 / 规则开关）
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using GNN.Core;
using GNN.Rules;
using GNN.App.Services;

namespace GNN.App;

public partial class MainWindow
{
    // ── 工作台子页 ───────────────────────────────────────────────
    /// <summary>目录分类 slug 到界面标签；未登记的 slug 原样显示，避免新分类被吞掉。</summary>
    private static readonly Dictionary<string, string> LibTagLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["adventure"] = "冒险",
        ["combat"] = "战斗",
        ["optimization"] = "性能优化",
        ["decoration"] = "装饰",
        ["technology"] = "科技",
        ["magic"] = "魔法",
        ["worldgen"] = "地形",
        ["library"] = "前置库",
        ["utility"] = "实用",
        ["storage"] = "存储",
        ["management"] = "管理",
        ["multiplayer"] = "多人",
        ["transport"] = "交通",
        ["mobs"] = "生物",
        ["equipment"] = "装备",
        ["food"] = "食物",
        ["economy"] = "经济",
        ["minigame"] = "小游戏",
        ["lighting"] = "光影优化",
        ["tweaks"] = "调整",
        ["cursed"] = "离谱",
        ["datapack"] = "数据包",
        ["shader"] = "光影",
        ["realistic"] = "写实",
        ["fantasy"] = "奇幻",
        ["challenging"] = "硬核",
        ["kitchen-sink"] = "整合包",
        ["quests"] = "任务",
        ["game-mechanics"] = "机制",
        ["structures"] = "结构",
        ["biomes"] = "生物群系",
        ["biome"] = "生物群系",
        ["dimension"] = "维度",
        ["dimensions"] = "维度",
        ["exploration"] = "探索",
        ["building"] = "建筑",
        ["blocks"] = "方块",
        ["items"] = "物品",
        ["world"] = "世界",
        ["underground"] = "地下",
        ["themed"] = "主题",
        ["simplistic"] = "简约",
        ["audio"] = "音效",
        ["gui"] = "界面",
        // CurseForge 分类是英文名而不是 slug，这里补齐常用项；未登记的仍原样显示。
        ["API and Library"] = "前置库",
        ["Map and Information"] = "地图与信息",
        ["Armor, Tools, and Weapons"] = "装备与武器",
        ["Ores and Resources"] = "矿物与资源",
        ["Player Transport"] = "交通",
        ["World Gen"] = "地形",
        ["World Generation"] = "地形",
        ["Performance"] = "性能优化",
        ["Redstone"] = "红石",
        ["Energy"] = "能源",
        ["Automation"] = "自动化",
        ["Processing"] = "加工",
        ["Server"] = "服务器",
        ["Server Utility"] = "服务器工具",
        ["Cosmetic"] = "外观",
        ["Addons"] = "附属",
        ["Miscellaneous"] = "杂项",
        ["Education"] = "教育",
        ["Shaders"] = "光影",
        ["Resource Packs"] = "材质包",
        ["Data Packs"] = "数据包",
        ["Twitch Integration"] = "直播集成",
        ["Genetics"] = "基因",
        ["Tinkering"] = "改装",
        ["Armor"] = "盔甲",
        ["Tools"] = "工具",
        ["Weapons"] = "武器",
        ["Lucky Blocks"] = "幸运方块",
        ["Skyblock"] = "空岛",
        ["Hardcore"] = "硬核",
        ["Sci-Fi"] = "科幻",
        ["Medieval"] = "中世纪",
        ["Modern"] = "现代",
        ["Steampunk"] = "蒸汽朋克",
        ["Vanilla+"] = "原版增强",
        ["Parkour"] = "跑酷",
        ["Puzzle"] = "解谜",
        ["RPG"] = "角色扮演",
        ["Strategy"] = "策略",
        ["Sandbox"] = "沙盒",
        ["Fonts"] = "字体",
        ["Map"] = "地图",
        ["Create"] = "Create 附属",
        ["Adventure and RPG"] = "冒险与角色扮演",
        ["Creation"] = "创造",
        ["Game Map"] = "游戏地图",
        ["Configuration"] = "配置",
        ["Guidebook"] = "指南书",
        ["Recipes"] = "配方",
        ["Progression"] = "进度",
        ["Utility"] = "实用工具",
        ["Library"] = "前置库",
        ["Mod Support"] = "Mod 支持",
        ["Realistic"] = "写实"
    };

    /// <summary>目录里与加载器同级的 slug：这些不是「分类」，副标题已经写了加载器，标签行不再重复。</summary>
    private static readonly HashSet<string> LibLoaderSlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        "fabric", "forge", "neoforge", "quilt", "babric", "liteloader", "rift", "modloader",
        "iris", "optifine", "canvas", "vanillashader", "bukkit", "paper", "purpur", "spigot",
        "folia", "velocity", "bungeecord", "waterfall", "sponge", "datapack"
    };

    /// <summary>把分类 slug 列表转成界面标签；最多保留 4 个，避免一行标签把标题挤掉。</summary>
    private static IReadOnlyList<string> LibTags(IEnumerable<string> categories)
    {
        var tags = new List<string>();
        foreach (var raw in categories)
        {
            var key = raw?.Trim();
            if (string.IsNullOrWhiteSpace(key) || LibLoaderSlugs.Contains(key))
            {
                continue;
            }

            var label = LibTagLabels.TryGetValue(key, out var mapped) ? mapped : key;
            if (!tags.Contains(label))
            {
                tags.Add(label);
            }

            if (tags.Count >= 4)
            {
                break;
            }
        }

        return tags;
    }

    private void LibWorldRefresh_Click(object sender, RoutedEventArgs e) => RefreshWorldChoices(selectFirst: false);

    private void LibWorldHead_Click(object sender, RoutedEventArgs e)
    {
        if (LibWorldPopup is null)
        {
            return;
        }

        LibWorldPopup.IsOpen = !LibWorldPopup.IsOpen;
    }

    private void LibWorldChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string name } chip)
        {
            return;
        }

        _libWorld = name;
        if (LibWorldList is not null)
        {
            foreach (var other in LibWorldList.Children.OfType<CheckBox>())
            {
                other.IsChecked = ReferenceEquals(other, chip);
            }
        }

        UpdateWorldHead();
        if (LibWorldPopup is not null)
        {
            LibWorldPopup.IsOpen = false;
        }
    }

    private void UpdateWorldHead()
    {
        if (LibWorldHead is null)
        {
            return;
        }

        LibWorldHead.Content = $"存档　{(_libWorld is null ? "未选择" : _libWorld)}　▾";
    }

    /// <summary>列出实例 saves 下的世界名，供数据包选择落地位置；已选世界保持不变。</summary>
    private void RefreshWorldChoices(bool selectFirst)
    {
        if (LibWorldList is null)
        {
            return;
        }

        var root = LibraryRoot(GetLibraryVersion());
        var names = new List<string>();
        if (root is not null)
        {
            var saves = Path.Combine(root, "saves");
            try
            {
                if (Directory.Exists(saves))
                {
                    names.AddRange(Directory.EnumerateDirectories(saves)
                        .Select(Path.GetFileName)
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Select(name => name!)
                        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
                }
            }
            catch (Exception)
            {
                // 目录读不到就按"没有存档"处理，界面给提示，不抛到 UI 线程。
            }
        }

        if (_libWorld is not null && !names.Contains(_libWorld))
        {
            _libWorld = null;
        }

        if (_libWorld is null && names.Count > 0 && (selectFirst || LibWorldHead?.Content is null))
        {
            _libWorld = names[0];
        }

        LibWorldList.Children.Clear();
        if (names.Count == 0)
        {
            LibWorldList.Children.Add(new TextBlock
            {
                Text = "该实例还没有存档\n先运行一次游戏生成世界",
                FontSize = 11,
                Foreground = (Brush)FindResource("MutedBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 2, 4, 2)
            });
        }
        else
        {
            foreach (var name in names)
            {
                var chip = new CheckBox
                {
                    Style = (Style)FindResource("FilterChip"),
                    Content = name,
                    Tag = name,
                    Margin = new Thickness(0, 0, 0, 6),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    IsChecked = name == _libWorld
                };
                chip.Click += LibWorldChip_Click;
                LibWorldList.Children.Add(chip);
            }
        }

        UpdateWorldHead();
        if (LibWorldHead is not null)
        {
            LibWorldHead.ToolTip = names.Count == 0 ? "该实例还没有存档；先运行一次游戏生成世界，数据包才有地方落。" : null;
        }
    }

    /// <summary>资源类型对应的 Segoe MDL2 字形；页签、标题与列表条目共用一套，避免同一类资源出现两种图标。</summary>
    private static string KindGlyph(ResourceKind kind) => kind switch
    {
        ResourceKind.Mod => "\uEA86",           // 方块
        ResourceKind.ResourcePack => "\uE790",  // 调色板
        ResourceKind.World => "\uE909",         // 地球（世界/地图同属一类）
        ResourceKind.Datapack => "\uE8B7",      // 文件夹：数据包按世界落盘
        ResourceKind.Modpack => "\uE7B8",       // 包裹
        _ => "\uE706",                          // 太阳：光影
    };

    private void WorkTab_Checked(object sender, RoutedEventArgs e)
    {
        if (WorkResPane is null || WorkCrashPane is null)
        {
            // XAML 解析过程中先是资源页签、后是崩溃页签，Checked 可能提前触发，等两个面板都建好再干活。
            return;
        }

        var index = int.TryParse((sender as FrameworkElement)?.Tag?.ToString(), out var i) ? i : 0;
        _workTabIndex = index;
        WorkCrashPane.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
        WorkTransPane.Visibility = index == 5 ? Visibility.Visible : Visibility.Collapsed;
        WorkModInfoPane.Visibility = index == 6 ? Visibility.Visible : Visibility.Collapsed;
        WorkSitesPane.Visibility = index == 7 ? Visibility.Visible : Visibility.Collapsed;

        if (index == 4)
        {
            RulesDrawer.Visibility = Visibility.Collapsed;
            if (!_crashReportsScanned)
            {
                _crashReportsScanned = true;
                ScanInstanceReports(announce: false);
            }

            return;
        }

        if (index is >= 5 and <= 7)
        {
            RulesDrawer.Visibility = Visibility.Collapsed;
            if (index == 5 && TransModList.Items.Count == 0)
            {
                RefreshMods();
            }

            if (index == 7)
            {
                UpdateSiteInstanceInfo();
            }

            return;
        }

        var (title, hint, folder, empty) = index switch
        {
            1 => ("材质包", "材质包放在实例的 resourcepacks 下，按加载器区分", "resourcepacks", "这里还没有材质包"),
            2 => ("世界", "世界（存档）放在实例的 saves 下，建议先备份再改", "saves", "这里还没有世界"),
            3 => ("整合包", "整合包独立目录管理，导入后自动生成实例", "modpacks", "这里还没有整合包"),
            9 => ("Mod", "Mod 放在实例的 mods 下；中文命名会给文件名加 MC 百科中文前缀，前置会标【前置·】", "mods", "这里还没有 Mod"),
            8 => ("数据包", "数据包按世界生效，放在 saves\\<存档>\\datapacks 下；在线获取见资源库页", "saves\\<存档>\\datapacks", "这里还没有数据包"),
            _ => ("光影", "光影包放在实例的 shaderpacks 下，需配合支持光影的加载器", "shaderpacks", "这里还没有光影包"),
        };
        ResTitle.Text = title;
        ResIcon.Text = index switch
        {
            1 => "\uE790",  // 调色板
            2 => "\uE909",  // 地球
            3 => "\uE7B8",  // 包裹
            8 => "\uE8B7",  // 文件夹：数据包
            9 => "\uEA86",  // 方块：Mod
            _ => "\uE706",  // 太阳
        };
        ResHint.Text = hint;
        ResEmptyTitle.Text = empty;
        ResPath.Text = $@"目录：gnncfg\instances\<实例>\{folder}";
        RefreshLocalList();
    }

    /// <summary>启动页资源子页签对应的资源类型：光影/材质包/世界/整合包/数据包/Mod。</summary>
    private static ResourceKind LaunchResourceKind(int index) => index switch
    {
        1 => ResourceKind.ResourcePack,
        2 => ResourceKind.World,
        3 => ResourceKind.Modpack,
        8 => ResourceKind.Datapack,
        9 => ResourceKind.Mod,
        _ => ResourceKind.ShaderPack,
    };

    private void WorkDrop_DragEnter(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void WorkResPane_Drop(object sender, DragEventArgs e) =>
        ImportDroppedFiles(e.Data, _workTabIndex, toTranslationList: false);

    private void WorkTransPane_Drop(object sender, DragEventArgs e) =>
        ImportDroppedFiles(e.Data, 5, toTranslationList: true);

    private void ImportDroppedFiles(IDataObject data, int workIndex, bool toTranslationList)
    {
        if (!data.GetDataPresent(DataFormats.FileDrop) || data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0)
        {
            return;
        }

        ImportFilePaths(paths, workIndex, toTranslationList);
    }

    public string ImportFilesForCheck(int workIndex, bool toTranslationList, params string[] paths)
    {
        ImportFilePaths(paths, workIndex, toTranslationList);
        return StatusText.Text;
    }

    private void ImportFilePaths(IEnumerable<string> paths, int workIndex, bool toTranslationList)
    {
        var slug = ImportSlug(workIndex);
        var importDir = Path.Combine(AppPaths.EnsureConfigDir(), "imports", slug);
        Directory.CreateDirectory(importDir);
        var copied = new List<FileInfo>();

        foreach (var path in paths)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            var source = new FileInfo(path);
            var baseName = Path.GetFileNameWithoutExtension(source.Name);
            var ext = Path.GetExtension(source.Name);
            var destination = Path.Combine(importDir, source.Name);
            var suffix = 1;
            while (File.Exists(destination))
            {
                destination = Path.Combine(importDir, $"{baseName}-{suffix}{ext}");
                suffix++;
            }

            File.Copy(source.FullName, destination, false);
            copied.Add(new FileInfo(destination));
        }

        if (copied.Count == 0)
        {
            StatusText.Text = "本次拖拽没有可复制的文件；当前只导入文件，不直接写入 MC 实例";
            return;
        }

        if (toTranslationList)
        {
            var entries = copied
                .Select(file => new ModEntry(
                    file.Name,
                    $"{file.Length / 1024.0:F0} KB · 翻译导入待处理",
                    file.Extension.TrimStart('.').ToLowerInvariant(),
                    file.FullName))
                .Concat(_modItems)
                .ToList();
            _modItems = entries;
            TransModList.ItemsSource = entries;
            TransModList.SelectedIndex = 0;
            TransEmpty.Visibility = Visibility.Collapsed;
        }
        else
        {
            ResEmptyTitle.Text = $"已导入 {copied.Count} 个文件";
            ResPath.Text = $"待处理目录：gnncfg\\imports\\{slug}\\{Path.GetFileName(copied[0].FullName)}";
        }

        StatusText.Text = $"已导入 {copied.Count} 个文件到{ImportLabel(workIndex)}待处理列表";
        StatusChipText.Text = "拖拽导入完成";
    }

    private static string ImportSlug(int index) => index switch
    {
        0 => "shaders",
        1 => "textures",
        2 => "worlds",
        3 => "packs",
        9 => "mods",
        5 => "translation",
        _ => "misc",
    };

    private static string ImportLabel(int index) => index switch
    {
        0 => "光影",
        1 => "材质包",
        2 => "世界存档",
        3 => "整合包",
        9 => "Mod",
        5 => "翻译模组",
        _ => "资源",
    };

    private void ToggleRules_Click(object sender, RoutedEventArgs e)
    {
        RulesDrawer.Visibility = RulesDrawer.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (RulesDrawer.Visibility == Visibility.Visible && RulesList.SelectedIndex < 0 && _pack?.Rules.Count > 0)
        {
            RulesList.SelectedIndex = 0;
        }
    }

    private void Rules_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RulesList.SelectedItem is not RuleItem rule)
        {
            return;
        }

        RuleDetailTitle.Text = rule.Title;
        RuleDetailMeta.Text = $"{rule.Id} · {CategoryNameConverter.NameOf(rule.Category)} · 置信度 {rule.Confidence:P0} · match={rule.Match}";
        RuleSignatures.ItemsSource = rule.Signature;
        RuleDetailAdvice.Text = rule.Advice;
        RuleDetailSource.Text = string.IsNullOrWhiteSpace(rule.Source) ? "未标注" : rule.Source;
    }
}
