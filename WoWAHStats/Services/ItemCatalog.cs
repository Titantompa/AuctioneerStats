using Core.Data;
using Core.Data.Entities;

namespace WoWAHStats.Services;

internal static class ItemCatalog
{
    public const string NamespacePrefix = "static-forever-";
    public const string Locale = "en_GB";

    public static IQueryable<ItemDisplayData> WithDisplayData(AppDbContext db, IQueryable<BattleNetItem> items) =>
        items.Select(item => new ItemDisplayData
        {
            Item = item,
            ClassName = db.BattleNetItemClasses.Where(c => c.Namespace == item.Namespace && c.Locale == item.Locale
                && c.ClassId == item.ClassId).Select(c => c.Name).FirstOrDefault(),
            SubclassName = db.BattleNetItemSubclasses.Where(s => s.Namespace == item.Namespace && s.Locale == item.Locale
                && s.ClassId == item.ClassId && s.SubclassId == item.SubclassId).Select(s => s.Name).FirstOrDefault(),
            IconUrl = db.BattleNetMedia.Where(m => m.Namespace == item.Namespace && m.Locale == item.Locale
                && m.MediaType == "item" && m.MediaId == item.MediaId && m.IconUrl != null && m.IconUrl != "")
                .Select(m => m.IconUrl).FirstOrDefault()
        });
}

internal sealed class ItemDisplayData
{
    public required BattleNetItem Item { get; init; }
    public string? ClassName { get; init; }
    public string? SubclassName { get; init; }
    public string? IconUrl { get; init; }
}
