using Neo;
using NeoOrder.OneGate.Models;
using NeoOrder.OneGate.Services;
using System.Diagnostics;
using System.Net;
using System.Numerics;
using Xunit;

namespace OneGateApp.RegressionTests;

public class AssetPricesTests
{
    static AssetInfo Asset(string symbol, BigInteger balance, byte decimals = 0) => new()
    {
        Token = new() { Hash = UInt160.Zero, Name = symbol, Symbol = symbol, Decimals = decimals },
        Balance = balance
    };

    sealed class Quotes(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(reply(request));
    }

    static HttpClient Client(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(new Quotes(_ => new(status) { Content = new StringContent(json) })) { BaseAddress = new("https://example.invalid") };

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("[null, {\"symbol\":\"X\",\"price\":9}]")]
    [InlineData("[{\"symbol\":\"NEOEURT\",\"price\":9}]")]
    [InlineData("[{\"symbol\":\"NEOUSDT\",\"price\":0}]")]
    [InlineData("[{\"symbol\":\"NEOUSDT\",\"price\":-1}]")]
    [InlineData("[{\"symbol\":\"NEOUSDT\",\"price\":1},{\"symbol\":\"NEOUSDT\",\"price\":2}]")]
    [InlineData("[]", HttpStatusCode.ServiceUnavailable)]
    public async Task MissingOrAmbiguousPricePreservesQuantity(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        var neo = Asset("NEO", 6);
        neo.Token.Price = 10;
        using var client = Client(body, status);
        await AssetPrices.LoadAsync(client, [neo]);

        Assert.Equal("6 NEO", neo.DisplayBalance);
        Assert.Null(neo.Token.Price);
        Assert.Equal("N/A", neo.DisplayValuation);
        Assert.Null(AssetPrices.GetTotal([neo]));
    }

    sealed class PendingQuotes : HttpMessageHandler
    {
        public CancellationToken RequestToken { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestToken = cancellationToken;
            return new TaskCompletionSource<HttpResponseMessage>().Task.WaitAsync(cancellationToken);
        }
    }

    [Fact]
    public async Task TimeoutCancelsPendingRequestAndPreservesBalance()
    {
        var handler = new PendingQuotes();
        using var client = new HttpClient(handler)
        {
            BaseAddress = new("https://example.invalid"),
            Timeout = Timeout.InfiniteTimeSpan
        };
        var neo = Asset("NEO", 6);
        neo.Token.Price = 10;

        var elapsed = Stopwatch.StartNew();
        var load = AssetPrices.LoadAsync(client, [neo]);
        Assert.False(load.IsCompleted);
        await load.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(handler.RequestToken.IsCancellationRequested);
        Assert.True(elapsed.Elapsed >= TimeSpan.FromSeconds(4));
        Assert.Equal("6 NEO", neo.DisplayBalance);
        Assert.Null(neo.Valuation);
    }

    [Fact]
    public async Task ExactPairsUpdateVisibleRowsRegardlessOfResponseOrder()
    {
        using var client = Client("""
            [{"symbol":"EXTRA","price":3},{"symbol":"GASUSDT","price":"2"},{"symbol":"NEOUSDT","price":10}]
            """);
        var neo = Asset("NEO", 6);
        var gas = Asset("GAS", 100000000, 8);
        List<string?> changes = [];
        neo.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        await AssetPrices.LoadAsync(client, [neo, gas]);

        Assert.Contains(nameof(AssetInfo.DisplayValuation), changes);
        Assert.Equal(60m, neo.Valuation);
        Assert.Equal(2m, gas.Valuation);
        Assert.Equal(62m, AssetPrices.GetTotal([neo, gas]));
        var single = Asset("NEO", 1);
        await AssetPrices.LoadAsync(client, [single]);
        Assert.Equal(10m, single.Token.Price);
    }

    [Fact]
    public async Task AnUnpricedHoldingCannotTurnASubtotalIntoATotal()
    {
        using var client = Client("""[{"symbol":"GASUSDT","price":2}]""");
        var gas = Asset("GAS", 100000000, 8);
        var neo = Asset("NEO", 6);
        await AssetPrices.LoadAsync(client, [neo, gas]);

        Assert.Equal(2m, gas.Valuation);
        Assert.Null(AssetPrices.GetTotal([neo, gas]));
        Assert.Equal(2m, AssetPrices.GetTotal([gas, Asset("NEO", 0)]));
        Assert.Equal(0m, AssetPrices.GetTotal([Asset("NEO", 0)]));
    }

    [Fact]
    public void UnrepresentableValuesAreUnknown()
    {
        var neo = Asset("NEO", 1);
        neo.Token.Price = decimal.MaxValue;
        Assert.Equal(decimal.MaxValue, AssetPrices.GetTotal([neo]));
        Assert.Null(AssetPrices.GetTotal([neo, neo]));
        var huge = Asset("TEST", BigInteger.Pow(10, 40));
        huge.Token.Price = 1;
        Assert.Equal("N/A", huge.DisplayValuation);
    }

    [Fact]
    public async Task InvalidResponseEncodingDoesNotHideTheAsset()
    {
        using var client = new HttpClient(new Quotes(_ =>
        {
            var content = new StringContent("[]");
            content.Headers.ContentType!.CharSet = "invalid-encoding";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        })) { BaseAddress = new("https://example.invalid") };
        var neo = Asset("NEO", 6);
        await AssetPrices.LoadAsync(client, [neo]);
        Assert.Null(neo.Valuation);
        Assert.Equal("6 NEO", neo.DisplayBalance);
    }

    [Fact]
    public async Task EachSymbolIsOneQueryParameter()
    {
        using var client = new HttpClient(new Quotes(request =>
        {
            Assert.Equal("?symbol=A%26B%2BCUSDT&symbol=NEOUSDT", request.RequestUri!.Query);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
        })) { BaseAddress = new("https://example.invalid") };
        await AssetPrices.LoadAsync(client, [Asset("A&B+C", 1), Asset("NEO", 3)]);
    }
}
