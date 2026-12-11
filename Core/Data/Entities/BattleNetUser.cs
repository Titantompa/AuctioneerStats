namespace Core.Data.Entities;

public sealed class BattleNetUser(string id)
{
    public string Id { get; } = id;
}
