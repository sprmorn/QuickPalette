namespace QuickPalette.App.Services;

/// <summary>
/// 中键轮盘黑名单（2.4.0）：内置清单覆盖全部主流 FPS 与"中键=重要操作"的场景
/// （MOBA/MMO 视角、Minecraft 取块、CAD/3D 平移旋转、绘画画布平移、浏览器自动滚屏、
/// 视频剪辑时间轴等）。命中进程在轮盘触发判定时直接跳过——绝不干扰游戏/中键操作。
/// 用户可在 设置→轮盘 中手动追加/移除（移除内置项亦可）。
/// </summary>
public static class WheelBlacklist
{
    /// <summary>内置黑名单（进程名小写、不含 .exe）</summary>
    public static readonly IReadOnlyCollection<string> Builtin = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // ── FPS / 射击（中键=标点/战术轮盘/开镜等，必须全排）──
        "csgo", "cs2", "cs16", "hl2",
        "valorant", "valorant-win64-shipping", "vgc", "riotclient", "riotclientservices",
        "r5apex", "tslgame",
        "cod", "codmw", "modernwarfare", "warzone", "blackopscoldwar", "blackops6", "mw2", "mw3",
        "bf1", "bfv", "bf2042", "battlefield",
        "overwatch", "overwatch2",
        "rainbow6", "rainbowsix", "r6",
        "fortnite", "fortnitewin64-shipping", "fortnitelauncher",
        "destiny2", "halo", "haloinfinite",
        "doom", "doometernal", "quake", "quakechampions",
        "tf2", "left4dead", "left4dead2", "payday2", "payday3",
        "killingfloor2", "kf2", "escapefromtarkov", "tarkov",
        "rust", "rustclient", "ark", "dayz",
        "splitgate", "splitgate2", "thefinals", "xdefiant",
        "marvelrivals", "deadlock", "deltaforce",
        "stalker", "stalker2", "metroexodus",
        "farcry5", "farcry6", "fc6", "ghostrecon", "wildlands", "breakpoint",
        "borderlands3", "warframe", "hunt", "huntgame",
        "hellletloose", "squad", "insurgency", "sandstorm", "readyornot", "deeprockgalactic",
        "superpeople", "scavengers", "bloodhunt", "thehunt",
        // ── 中键重度游戏（视角旋转/取块/技能轮盘）──
        "java", "javaw", "minecraft", "minecraftlauncher",                  // 中键=拾取方块
        "genshinimpact", "yuanshen", "starrail", "honkaiimpact3rd", "zenlesszonezero",
        "worldofwarcraft", "wow", "wowclassic", "ffxiv", "ffxiv_dx11",
        "blackdesert", "lostark", "tera", "newworld", "throneandliberty",
        "eldenring", "sekiro", "dark souls", "darksouls3", "monsterhunterworld", "monsterhunterwilds",
        "gtav", "gta5", "rdr2", "witcher3", "cyberpunk2077", "starfield",
        "robloxplayerbeta", "roblox",
        // ── CAD / 3D / 建模（中键=平移/旋转，绝对冲突）──
        "autocad", "acad", "acadlt", "fusion360", "solidworks", "sldworks", "inventor",
        "revit", "sketchup", "blender", "maya", "3dsmax", "3dsmax",
        "cinema4d", "c4d", "zbrush", "rhino", "rhinoceros",
        "nx", "catia", "creo", "solidedge", "keyshot", "lumion", "enscape", "twinmotion",
        "houdini", "nuke", "sketchbook",
        // ── 绘画 / 图像（中键=画布平移）──
        "krita", "gimp", "mypaint", "sai", "sai2", "paintstorm", "clipstudio", "csp",
        // ── 影音剪辑（中键=时间轴/预览平移）──
        "premiere", "aftereffects", "resolve", "fusion", "vegas", "davinciresolve",
        // ── 浏览器（中键=自动滚屏/新标签页）──
        "chrome", "firefox", "msedge", "opera", "opera_gx", "brave", "vivaldi",
        "iexplore", "waterfox", "zen", "arc", "floorp", "librewolf", "chromium",
    };

    /// <summary>是否命中黑名单（进程名匹配，不含/含 .exe 均可）</summary>
    public static bool IsBlocked(string? processName, IEnumerable<string>? userExtra)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        var name = processName.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        if (Builtin.Contains(name))
        {
            return true;
        }

        return userExtra != null && userExtra.Any(u =>
            !string.IsNullOrWhiteSpace(u) &&
            string.Equals(u.Trim().EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? u.Trim()[..^4] : u.Trim(), name,
                StringComparison.OrdinalIgnoreCase));
    }
}
