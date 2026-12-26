namespace Terramap.Core.Catalogs;

/// <summary>
/// Translates persisted town-NPC type ids to profession names instead of exposing
/// the player-chosen personal name stored in the world's Npcs section.
/// </summary>
public static class NpcProfessionCatalog
{
    private static readonly IReadOnlyDictionary<int, string> ById = new Dictionary<int, string>
    {
        [17] = "商人",
        [18] = "护士",
        [19] = "军火商",
        [20] = "树妖",
        [22] = "向导",
        [37] = "老人",
        [38] = "爆破专家",
        [54] = "服装商",
        [105] = "受缚哥布林",
        [106] = "受缚巫师",
        [107] = "哥布林工匠",
        [108] = "巫师",
        [123] = "受缚机械师",
        [124] = "机械师",
        [142] = "圣诞老人",
        [160] = "松露人",
        [178] = "蒸汽朋克人",
        [207] = "染料商",
        [208] = "派对女孩",
        [209] = "机器侠",
        [227] = "油漆工",
        [228] = "巫医",
        [229] = "海盗",
        [353] = "发型师",
        [354] = "被网住的发型师",
        [357] = "蠕虫",
        [368] = "旅商",
        [369] = "渔夫",
        [376] = "沉睡渔夫",
        [377] = "蚱蜢",
        [441] = "税收官",
        [446] = "金蚱蜢",
        [448] = "金蠕虫",
        [453] = "骷髅商人",
        [484] = "附魔夜行者",
        [485] = "蛆虫",
        [486] = "鼻涕虫",
        [487] = "蚜虫",
        [548] = "永恒水晶",
        [550] = "酒馆老板",
        [579] = "昏迷男子",
        [588] = "高尔夫球手",
        [589] = "高尔夫球手",
        [606] = "蝇蛆",
        [633] = "动物学家",
        [637] = "猫咪",
        [638] = "狗狗",
        [656] = "兔兔",
        [663] = "公主",
        [670] = "书呆子史莱姆",
        [678] = "酷酷史莱姆",
        [679] = "长者史莱姆",
        [680] = "笨拙史莱姆",
        [681] = "天后史莱姆",
        [682] = "暴躁史莱姆",
        [683] = "神秘史莱姆",
        [684] = "侍卫史莱姆",
        [685] = "老旧摇摇箱",
    };

    public static string? GetProfessionName(int spriteId) =>
        ById.TryGetValue(spriteId, out string? name) ? name : null;
}
