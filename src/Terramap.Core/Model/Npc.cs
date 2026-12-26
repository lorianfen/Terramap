namespace Terramap.Core.Model;

public sealed record Npc(
    int SpriteId,
    string DisplayName,
    float X,
    float Y,
    bool IsHomeless,
    int HomeX,
    int HomeY,
    int? VariationIndex,
    bool? HomelessDespawn);

public sealed record MobSpawn(int SpriteId, float X, float Y);

