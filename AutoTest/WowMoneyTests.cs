using System.Xml.Linq;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WoWAHStats.Components.Shared;

namespace AutoTest;

public sealed class WowMoneyTests
{
    [Theory]
    [InlineData(0, "0c")]
    [InlineData(99, "99c")]
    [InlineData(100, "1s")]
    [InlineData(9_999, "99s 99c")]
    [InlineData(10_000, "1g")]
    [InlineData(10_001, "1g 1c")]
    [InlineData(12_345, "1g 23s 45c")]
    [InlineData(-1, "-1c")]
    [InlineData(-100, "-1s")]
    [InlineData(-12_345, "-1g 23s 45c")]
    [InlineData(long.MinValue, "-922337203685477g 58s 8c")]
    [InlineData(long.MaxValue, "922337203685477g 58s 7c")]
    public async Task RendersSignedDenominations(long copper, string expected)
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(WowMoney.Copper)] = copper
            });
            var component = await renderer.RenderComponentAsync<WowMoney>(parameters);
            return component.ToHtmlString();
        });

        var amount = XElement.Parse($"<amount>{html}</amount>", LoadOptions.PreserveWhitespace);
        Assert.Equal(expected, amount.Value);
        var classes = expected.Split(' ').Select(part => part[^1] switch
        {
            'g' => "currency-gold",
            's' => "currency-silver",
            _ => "currency-copper"
        });
        Assert.Equal(classes, amount.Elements("span").Select(span => (string?)span.Attribute("class")));
    }
}
