using System.Globalization;

namespace Campofinale.Commands;

/// <summary>Player commands submitted from the local friend conversation.</summary>
public static class PlayerCommandInput
{
    public const string Hint = "发一条预设短语打开指令栏，输入 /help";
    private static readonly Dictionary<string,string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["帮助"]="help", ["回血"]="heal", ["治疗"]="heal", ["体力"]="stamina",
        ["角色"]="charinfo", ["满级"]="charmax", ["世界等级"]="worldlevel", ["传送"]="tp"
    };
    // These commands run with the sender as their only target. No server administration.
    private static readonly HashSet<string> Supported = new(StringComparer.Ordinal)
    {
        "heal", "stamina", "charinfo", "idlist", "charmax", "giveallchars", "give", "level",
        "playerlevel", "worldlevel", "mv", "tp", "scene", "spawn", "nickname", "unlockall"
    };
    private const string Help =
        "输入一条指令后按回车，按 Esc 关闭。再次发送预设短语可重新打开。\n" +
        "/heal　全队治疗和复活\n/stamina 120　设定体力（0 到 999）\n/charinfo　查看已持有角色\n" +
        "/idlist chars　查询角色 ID，也支持 enemies 和 scenes\n/give item 物品ID 数量　添加物品\n" +
        "/give char 角色ID 等级　添加角色\n/level 角色ID 等级　调整角色等级\n" +
        "/tp x y z　传送，/mv w 2　前移两米\n/scene 场景编号　进入指定场景\n" +
        "/playerlevel 等级　调整冒险等级\n/worldlevel 等级　调整世界等级\n/nickname 名字　改名\n" +
        "其他指令　/charmax、/giveallchars、/spawn、/unlockall。更改会写入存档。\n" +
        "也可以输入中文，例如 帮助、回血、体力120。";
    public static bool Enabled(Player p) =>
        Server.config?.robotFriend?.chatCommandsEnabled == true && CommandManager.HasInGameAccess(p);

    public static string Run(Player player, string raw)
    {
        if (!Enabled(player)) return "当前玩家未启用本地指令。";
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 512 || raw.Any(char.IsControl))
            return "请输入一条不超过 512 个字符的指令。";
        string line = raw.Trim();
        if (line.StartsWith("命令", StringComparison.Ordinal)) line = line[2..].TrimStart();
        line = line.TrimStart('/', '／').TrimStart();
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "请输入 /help 查看指令。";
        string verb = parts[0].ToLowerInvariant();
        string[] args = parts[1..];
        if (verb.StartsWith("体力", StringComparison.Ordinal) && verb.Length > 2 && args.Length == 0)
        {
            args = new[]{verb[2..]};
            verb = "体力";
        }
        verb = Names.GetValueOrDefault(verb, verb);
        if (verb == "help") return Help;
        if (!Supported.Contains(verb)) return "未知或不支持的指令，请输入 /help 查看列表。";
        if (verb == "scene" && (args.Length != 1 || !int.TryParse(args[0], out int scene) || scene <= 0))
            return "用法 /scene 场景编号";
        if (verb == "scene" && !Resource.ResourceManager.HasSceneNumber(int.Parse(args[0])))
            return "找不到该场景，请输入 /idlist scenes 查询。";
        if (verb == "heal" && args.Length > 0) return "用法 /heal";
        if (verb == "spawn" && (args.Length != 3 || !int.TryParse(args[1], out int level)
            || level < 1 || !int.TryParse(args[2], out int count) || count < 1 || count > 100))
            return "用法 /spawn 敌人ID 等级 数量，单次 1 到 100 个。";
        if (verb == "give" && args.Length > 0 && args[0] == "char"
            && (args.Length != 3 || !int.TryParse(args[2], out int charLevel) || charLevel is < 1 or > 99))
            return "用法 /give char 角色ID 等级，等级范围为 1 到 99。";
        if (verb == "give" && args.Length >= 2 && args[0] == "item" && args[1] != "all"
            && (args.Length != 3 || !int.TryParse(args[2], out int amount) || amount < 1))
            return "用法 /give item 物品ID 数量，数量须为正整数。";
        if (verb == "stamina" && (args.Length != 1 || !uint.TryParse(args[0], out uint value) || value > 999))
            return "用法 /stamina 120，范围为 0 到 999。";
        if (verb == "tp" && args.Length > 0 && (args.Length != 3 || args.Any(a => a != "~" &&
            (!float.TryParse(a.Replace(",", ".").Replace("--","-"), NumberStyles.Float,
                CultureInfo.InvariantCulture, out float v) || !float.IsFinite(v)))))
            return "用法 /tp x y z";
        if (!CommandManager.TryRunInGame(player,verb,args,out var result))
            return "指令未完成，请核对参数和游戏状态。";
        if (verb == "heal" && result == "Healed!") return "队伍已治疗。";
        return result;
    }
}
