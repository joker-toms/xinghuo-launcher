using System.Text;
using System.Text.RegularExpressions;

namespace GNN.App.Services;

/// <summary>
/// 机械翻译用的内置术语表：整句翻译前先把已知术语换成占位符保护，翻译后再换回固定中文。
/// 这样 MT 不会把 Redstone 翻成「红石矿」、把 Netherite 翻成「下界合金锭」之类，术语在全库里保持一致；
/// 整条文本本身就是一个术语时直接本地出结果，不消耗一次网络请求。
/// </summary>
public static class ModGlossary
{
    private static readonly Dictionary<string, string> Terms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["redstone"] = "红石",
        ["redstone flux"] = "红石能量",
        ["netherite"] = "下界合金",
        ["nether"] = "下界",
        ["the nether"] = "下界",
        ["end stone"] = "末地石",
        ["the end"] = "末地",
        ["end portal"] = "末地传送门",
        ["nether portal"] = "下界传送门",
        ["shulker box"] = "潜影盒",
        ["shulker"] = "潜影贝",
        ["elytra"] = "鞘翅",
        ["beacon"] = "信标",
        ["enchanting table"] = "附魔台",
        ["anvil"] = "铁砧",
        ["grindstone"] = "砂轮",
        ["smoker"] = "烟熏炉",
        ["blast furnace"] = "高炉",
        ["crafting table"] = "工作台",
        ["furnace"] = "熔炉",
        ["chest"] = "箱子",
        ["barrel"] = "木桶",
        ["hopper"] = "漏斗",
        ["dropper"] = "投掷器",
        ["dispenser"] = "发射器",
        ["piston"] = "活塞",
        ["sticky piston"] = "黏性活塞",
        ["observer"] = "侦测器",
        ["repeater"] = "红石中继器",
        ["comparator"] = "红石比较器",
        ["daylight detector"] = "阳光探测器",
        ["note block"] = "音符盒",
        ["jukebox"] = "唱片机",
        ["cauldron"] = "炼药锅",
        ["brewing stand"] = "酿造台",
        ["spawner"] = "刷怪笼",
        ["mob spawner"] = "刷怪笼",
        ["villager"] = "村民",
        ["wandering trader"] = "流浪商人",
        ["iron golem"] = "铁傀儡",
        ["snow golem"] = "雪傀儡",
        ["enderman"] = "末影人",
        ["endermite"] = "末影螨",
        ["creeper"] = "苦力怕",
        ["zombie"] = "僵尸",
        ["skeleton"] = "骷髅",
        ["wither skeleton"] = "凋灵骷髅",
        ["blaze"] = "烈焰人",
        ["ghast"] = "恶魂",
        ["slime"] = "史莱姆",
        ["magma cube"] = "岩浆怪",
        ["guardian"] = "守卫者",
        ["elder guardian"] = "远古守卫者",
        ["drowned"] = "溺尸",
        ["husk"] = "尸壳",
        ["stray"] = "流浪者",
        ["phantom"] = "幻翼",
        ["pillager"] = "掠夺者",
        ["vindicator"] = "卫道士",
        ["evoker"] = "唤魔者",
        ["ravager"] = "劫掠兽",
        ["witch"] = "女巫",
        ["wither"] = "凋灵",
        ["ender dragon"] = "末影龙",
        ["biome"] = "生物群系",
        ["dimension"] = "维度",
        ["chunk"] = "区块",
        ["structure"] = "结构",
        ["dungeon"] = "地牢",
        ["stronghold"] = "要塞",
        ["mineshaft"] = "废弃矿井",
        ["village"] = "村庄",
        ["raid"] = "袭击",
        ["advancement"] = "进度",
        ["recipe"] = "配方",
        ["ingredient"] = "原料",
        ["stack size"] = "堆叠数量",
        ["durability"] = "耐久度",
        ["cooldown"] = "冷却时间",
        ["hunger"] = "饥饿值",
        ["saturation"] = "饱和度",
        ["experience"] = "经验",
        ["xp"] = "经验",
        ["tick"] = "刻",
        ["tps"] = "TPS",
        ["server"] = "服务器",
        ["client"] = "客户端",
        ["dedicated server"] = "专用服务器",
        ["singleplayer"] = "单人游戏",
        ["multiplayer"] = "多人游戏",
        ["world"] = "世界",
        ["seed"] = "种子",
        ["modpack"] = "整合包",
        ["resource pack"] = "资源包",
        ["data pack"] = "数据包",
        ["shader pack"] = "光影包",
        ["keybind"] = "按键绑定",
        ["keybinding"] = "按键绑定",
        ["config"] = "配置",
        ["tooltip"] = "提示框",
        ["gui"] = "界面",
        ["hud"] = "HUD",
        ["jei"] = "JEI",
        ["rei"] = "REI",
        ["jade"] = "Jade",
        ["waila"] = "WAILA",
        ["the one probe"] = "探测工具",
        ["kubejs"] = "KubeJS",
        ["patchouli"] = "帕秋莉手册",
        ["mekanism"] = "通用机械",
        ["thermal expansion"] = "热力膨胀",
        ["thermal foundation"] = "热力基本",
        ["thermal dynamics"] = "热动力学",
        ["immersive engineering"] = "沉浸工程",
        ["create"] = "机械动力",
        ["botania"] = "植物魔法",
        ["blood magic"] = "血魔法",
        ["applied energistics"] = "应用能源",
        ["ae2"] = "AE2",
        ["refined storage"] = "精致存储",
        ["tinkers construct"] = "匠魂",
        ["twilight forest"] = "暮色森林",
        ["farmer's delight"] = "农夫乐事",
        ["farmers delight"] = "农夫乐事",
        ["curseforge"] = "CurseForge",
        ["modrinth"] = "Modrinth",
        ["mojang"] = "Mojang",
        ["forge"] = "Forge",
        ["neoforge"] = "NeoForge",
        ["fabric"] = "Fabric",
        ["quilt"] = "Quilt",
        ["optifine"] = "OptiFine",
        ["sodium"] = "Sodium",
        ["iris"] = "Iris",
        ["shaders"] = "光影",
        ["chunk loading"] = "区块加载",
        ["mob griefing"] = "生物破坏方块",
        ["keep inventory"] = "死亡不掉落",
        ["hardcore"] = "极限模式",
        ["creative mode"] = "创造模式",
        ["survival mode"] = "生存模式",
        ["adventure mode"] = "冒险模式",
        ["spectator mode"] = "旁观模式",
    };

    private static readonly Regex ProtectPattern = BuildProtectPattern();

    private static readonly Regex SlotPattern = new(@"\[\[(\d{1,3})\]\]", RegexOptions.Compiled);

    /// <summary>术语条数，界面/报告用。</summary>
    public static int Count => Terms.Count;

    /// <summary>整条文本就是一个术语（大小写、首尾标点不敏感）时直接给中文，不走网络。</summary>
    public static bool TryTranslateWhole(string text, out string translated)
    {
        translated = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var key = text.Trim().TrimEnd('.', '!', '?', ':', '，', '。', '！', '？').Trim();
        if (key.Length < 2 || !Terms.TryGetValue(key, out var zh))
        {
            return false;
        }

        translated = zh;
        return true;
    }

    /// <summary>把句子里命中的术语换成 [[n]] 占位符，译文回来后由 <see cref="Restore"/> 换回固定中文。</summary>
    public static string Protect(string text, out IReadOnlyList<string> slots)
    {
        var found = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            slots = found;
            return text;
        }

        var protectedText = ProtectPattern.Replace(text, match =>
        {
            found.Add(Terms[match.Value]);
            return "[[" + (found.Count - 1) + "]]";
        });

        slots = found;
        return protectedText;
    }

    /// <summary>把 [[n]] 换回术语中文；编号越界或占位符被 MT 破坏时保留原文，不抛异常。</summary>
    public static string Restore(string text, IReadOnlyList<string> slots)
    {
        if (string.IsNullOrEmpty(text) || slots.Count == 0)
        {
            return text;
        }

        return SlotPattern.Replace(text, match =>
        {
            if (!int.TryParse(match.Groups[1].Value, out var index) || index < 0 || index >= slots.Count)
            {
                return match.Value;
            }

            return slots[index];
        });
    }

    private static Regex BuildProtectPattern()
    {
        var ordered = Terms.Keys.OrderByDescending(k => k.Length).ToArray();
        var builder = new StringBuilder(@"\b(");
        for (var i = 0; i < ordered.Length; i++)
        {
            if (i > 0)
            {
                builder.Append('|');
            }

            builder.Append(Regex.Escape(ordered[i]));
        }

        builder.Append(@")\b");
        return new Regex(builder.ToString(), RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    }
}