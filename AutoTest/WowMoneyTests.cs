using System.Xml.Linq;
using AuctioneerStats.Components.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AutoTest;

public class WowMoneyTests
{
    [Theory]
    [InlineData(0L, "0c")]
    [InlineData(12_345L, "1g 23s 45c")]
    [InlineData(-12_345L, "-1g 23s 45c")]
    [InlineData(99L, "99c")]
    [InlineData(100L, "1s")]
    [InlineData(9_999L, "99s 99c")]
    [InlineData(10_000L, "1g")]
    [InlineData(10_001L, "1g 1c")]
    [InlineData(-100L, "-1s")]
    [InlineData(long.MaxValue, "922337203685477g 58s 7c")]
    [InlineData(long.MinValue, "-922337203685477g 58s 8c")]
    public async Task RendersSignedCopperAmount(long copper, string expected)
    {
        var amount = await RenderAsync(copper);

        Assert.Equal(expected, amount.Value);
    }

    [Fact]
    public async Task RendersCumulativeCopperAboveTheSingleListingLimit()
    {
        var amount = await RenderAsync(0, 2m * long.MaxValue);

        Assert.Equal("1844674407370955g 16s 14c", amount.Value);
    }

    [Fact]
    public async Task AssignsNumericAndDenominationClasses()
    {
        var amount = await RenderAsync(-12_345);

        Assert.Equal("tabular-nums", (string?)amount.Attribute("class"));
        Assert.Collection(amount.Elements("span"),
            span => AssertDenomination(span, "currency-gold", "1g"),
            span => AssertDenomination(span, "currency-silver", "23s"),
            span => AssertDenomination(span, "currency-copper", "45c"));
    }

    private static async Task<XElement> RenderAsync(long copper, decimal? totalCopper = null)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(WowMoney.Copper)] = copper,
            [nameof(WowMoney.TotalCopper)] = totalCopper
        });

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var component = await renderer.RenderComponentAsync<WowMoney>(parameters);
            return XElement.Parse(component.ToHtmlString(), LoadOptions.PreserveWhitespace);
        });
    }

    private static void AssertDenomination(XElement span, string cssClass, string text)
    {
        Assert.Equal(cssClass, (string?)span.Attribute("class"));
        Assert.Equal(text, span.Value);
    }
}
