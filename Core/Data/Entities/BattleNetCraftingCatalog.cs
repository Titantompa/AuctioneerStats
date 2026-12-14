namespace Core.Data.Entities;

public interface IBattleNetCraftingDownload
{
    string Namespace { get; set; }
    string Locale { get; set; }
    DateTime DownloadedUtc { get; set; }
    DateTime? LastModifiedUtc { get; set; }
}

public sealed class BattleNetProfessionIndex : IBattleNetCraftingDownload
{
    public string Namespace { get; set; } = "";
    public string Locale { get; set; } = "";
    public DateTime DownloadedUtc { get; set; }
    public DateTime? LastModifiedUtc { get; set; }
    public int[] ProfessionIds { get; set; } = [];
}

public sealed class BattleNetProfession : IBattleNetCraftingDownload
{
    public string Namespace { get; set; } = "";
    public string Locale { get; set; } = "";
    public int ProfessionId { get; set; }
    public string Name { get; set; } = "";
    public DateTime DownloadedUtc { get; set; }
    public DateTime? LastModifiedUtc { get; set; }
    public List<BattleNetDiscoveredSkillTier> SkillTiers { get; set; } = [];
}

public sealed class BattleNetDiscoveredSkillTier
{
    public string Namespace { get; set; } = "";
    public string Locale { get; set; } = "";
    public int ProfessionId { get; set; }
    public int SkillTierId { get; set; }
    public string Name { get; set; } = "";
}

public sealed class BattleNetSkillTier : IBattleNetCraftingDownload
{
    public string Namespace { get; set; } = "";
    public string Locale { get; set; } = "";
    public int ProfessionId { get; set; }
    public int SkillTierId { get; set; }
    public string Name { get; set; } = "";
    public DateTime DownloadedUtc { get; set; }
    public DateTime? LastModifiedUtc { get; set; }
    public List<BattleNetSkillTierRecipe> Recipes { get; set; } = [];
}

public sealed class BattleNetSkillTierRecipe
{
    public string Namespace { get; set; } = "";
    public string Locale { get; set; } = "";
    public int ProfessionId { get; set; }
    public int SkillTierId { get; set; }
    public int RecipeId { get; set; }
}

public sealed class BattleNetRecipe : IBattleNetCraftingDownload
{
    public string Namespace { get; set; } = "";
    public string Locale { get; set; } = "";
    public int RecipeId { get; set; }
    public string Name { get; set; } = "";
    public DateTime DownloadedUtc { get; set; }
    public DateTime? LastModifiedUtc { get; set; }
    public List<BattleNetRecipeItem> Items { get; set; } = [];
}

public enum BattleNetRecipeItemKind
{
    Ingredient,
    Output,
    AllianceOutput,
    HordeOutput
}

public sealed class BattleNetRecipeItem
{
    public string Namespace { get; set; } = "";
    public string Locale { get; set; } = "";
    public int RecipeId { get; set; }
    public int Position { get; set; }
    public int ItemId { get; set; }
    public BattleNetRecipeItemKind Kind { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? MinimumQuantity { get; set; }
    public decimal? MaximumQuantity { get; set; }
}

public sealed class BattleNetCraftingRetry
{
    public string Namespace { get; set; } = "";
    public string Locale { get; set; } = "";
    public string Resource { get; set; } = "";
    public DateTime? RetryAfterUtc { get; set; }
    public DateTime AttemptedUtc { get; set; }
}
