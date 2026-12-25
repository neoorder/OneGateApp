using NeoOrder.OneGate.Models;
using System.Net.Http.Json;
using System.Text.Json;

namespace NeoOrder.OneGate.Services;

static class AssetPrices
{
    public static async Task LoadAsync(HttpClient http, AssetInfo[] assets)
    {
        if (assets.Length == 0) return;
        string query = string.Join('&', assets.Select(p => $"symbol={Uri.EscapeDataString(p.Token.Symbol)}USDT"));
        Ticker?[]? tickers;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            tickers = await http.GetFromJsonAsync<Ticker?[]>($"/api/ticker/price?{query}", timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException
            or InvalidOperationException { InnerException: ArgumentException })
        {
            // Quotes are optional. A failed price request must not discard the account balances.
            tickers = null;
        }

        Dictionary<string, decimal?> prices = new(StringComparer.Ordinal);
        foreach (var ticker in tickers ?? [])
        {
            if (ticker?.Symbol is null || ticker.Price <= 0) continue;
            if (!prices.TryAdd(ticker.Symbol, ticker.Price) && prices[ticker.Symbol] != ticker.Price)
                prices[ticker.Symbol] = null;
        }
        foreach (var asset in assets)
            asset.SetPrice(prices.GetValueOrDefault(asset.Token.Symbol + "USDT"));
    }

    public static decimal? GetTotal(IEnumerable<AssetInfo> assets)
    {
        decimal total = 0;
        try
        {
            foreach (var asset in assets)
            {
                if (asset.Balance.IsZero) continue;
                if (asset.Valuation is not decimal value) return null;
                total += value;
            }
        }
        catch (OverflowException)
        {
            return null;
        }
        return total;
    }
}
