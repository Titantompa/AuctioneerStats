using System.Text.Json;
using Core.Data.Entities;

namespace Importer;

internal static class BattleNetAuctions
{
    private static readonly Dictionary<int, (int Ruleset, string Name)> Houses = new()
    {
        [110] = (1, "Alliance PVP"),
        [111] = (2, "Alliance Normal"),
        [112] = (4, "Alliance Hardcore"),
        [113] = (1, "Horde PVP"),
        [114] = (2, "Horde Normal"),
        [115] = (4, "Horde Hardcore"),
        [116] = (1, "Blackwater PVP"),
        [117] = (2, "Blackwater Normal"),
        [118] = (4, "Blackwater Hardcore"),
        [119] = (3, "Alliance RP"),
        [120] = (3, "Horde RP"),
        [121] = (3, "Blackwater RP"),
        [123] = (15, "Alliance RP PVP"),
        [124] = (15, "Horde RP PVP"),
        [125] = (15, "Blackwater RP PVP")
    };

    public static IEnumerable<(int Id, string Name)> SelectHouses(AuctionHouseIndex index)
    {
        foreach (var house in index.Houses)
        {
            if (Houses.TryGetValue(house.HouseId, out var mapped) && mapped.Ruleset == index.Ruleset)
            {
                yield return (house.HouseId, mapped.Name);
            }
        }
    }

    public static async Task<List<AuctionHouseIndexEntry>> ReadIndexAsync(
        HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var auctions = RequireAuctions(document.RootElement);
        var houses = new List<AuctionHouseIndexEntry>(auctions.GetArrayLength());
        var houseIds = new HashSet<int>();
        foreach (var house in auctions.EnumerateArray())
        {
            if (!TryProperty(house, "id", out var id) || id.ValueKind != JsonValueKind.Number
                || !id.TryGetInt32(out var houseId) || houseId <= 0 || !houseIds.Add(houseId)
                || !TryProperty(house, "name", out var name))
            {
                throw new JsonException("Invalid or duplicate auction-house entry.");
            }

            if (TryProperty(name, "en_GB", out var englishName))
            {
                name = englishName;
            }

            if (name.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(name.GetString()))
            {
                throw new JsonException("The auction house has no English name.");
            }

            houses.Add(new AuctionHouseIndexEntry { HouseId = houseId, Name = name.GetString()! });
        }

        return houses;
    }

    public static async Task<(int ListingCount, List<CommodityObservation> Observations)> ReadObservationsAsync(
        HttpContent content, Uri requestUri, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        // The live commodity endpoint omits "auctions" for an empty house and sends only its self link.
        if (TryProperty(root, "_links", out var links) && root.GetPropertyCount() == 1
            && TryProperty(links, "self", out var self) && TryProperty(self, "href", out var href)
            && href.ValueKind == JsonValueKind.String && Uri.TryCreate(href.GetString(), UriKind.Absolute, out var selfUri)
            && selfUri == requestUri)
        {
            return (0, []);
        }

        var totals = new Dictionary<(int ItemId, long Price), long>();
        var auctions = RequireAuctions(root);
        foreach (var listing in auctions.EnumerateArray())
        {
            if (!TryProperty(listing, "item", out var item) || !TryProperty(item, "id", out var id)
                || id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var itemId) || itemId <= 0
                || !TryReadInt64(listing, "unit_price", out var price) || price < 0
                || !TryReadInt64(listing, "quantity", out var quantity) || quantity <= 0)
            {
                throw new JsonException("Invalid commodity listing.");
            }

            var key = (itemId, price);
            totals[key] = checked(totals.GetValueOrDefault(key) + quantity);
        }

        return (auctions.GetArrayLength(), totals.Select(total => new CommodityObservation
        {
            ItemId = total.Key.ItemId,
            UnitPriceCopper = total.Key.Price,
            Quantity = total.Value
        }).ToList());
    }

    private static JsonElement RequireAuctions(JsonElement root)
    {
        if (TryProperty(root, "auctions", out var auctions) && auctions.ValueKind == JsonValueKind.Array)
        {
            return auctions;
        }

        throw new JsonException("Expected an auctions array.");
    }

    private static bool TryProperty(JsonElement element, string name, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value);
    }

    private static bool TryReadInt64(JsonElement element, string name, out long value)
    {
        value = default;
        return TryProperty(element, name, out var property)
            && property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out value);
    }
}
