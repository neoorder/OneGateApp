using Neo;
using System.ComponentModel;
using System.Numerics;

namespace NeoOrder.OneGate.Models;

public class AssetInfo : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public required TokenInfo Token { get; init; }
    public required BigInteger Balance { get; init; }

    public BigDecimal DecimalBalance => new(Balance, Token.Decimals);
    public string DisplayBalance => $"{DecimalBalance} {Token.Symbol}";
    public decimal? Valuation
    {
        get
        {
            if (Token.Price is not decimal price) return null;
            try
            {
                return (decimal)Balance / (decimal)BigInteger.Pow(10, Token.Decimals) * price;
            }
            catch (OverflowException)
            {
                return null;
            }
        }
    }
    public string DisplayValuation => Valuation is decimal value ? $"≈ $ {value:N2}" : "N/A";

    internal void SetPrice(decimal? price)
    {
        if (Token.Price == price) return;
        Token.Price = price;
        PropertyChanged?.Invoke(this, new(nameof(Token)));
        PropertyChanged?.Invoke(this, new(nameof(Valuation)));
        PropertyChanged?.Invoke(this, new(nameof(DisplayValuation)));
    }

    internal static decimal? GetTotalValuation(IEnumerable<AssetInfo> assets)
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
