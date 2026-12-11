namespace backend.Hasse;

/// <summary>
/// Claudes listpriser i USD per miljon tokens, december 2026. Uppdatera här om modellen eller priserna ändras.
/// Cacheskrivning är 1,25 × input (5 minuters cache).
/// </summary>
public static class Pricing
{
    private record Price(double Input, double Output, double CacheWrite, double CacheRead);

    private static readonly (string Model, Price Price)[] Models =
    [
        ("claude-sonnet-5-5", new(2.00, 10.00, 2.50, 0.10)),
        ("claude-opus-5-5", new(4.00, 20.00, 5.00, 0.20)),
        ("claude-haiku-5-5", new(0.10, 0.50, 0.125, 0.01)),  // cacheläsning uppskattad till 0,1 × input
    ];

    /// <summary>Kostnaden för ett anrop, eller 0 om modellen saknas i tabellen.</summary>
    public static double CostUsd(string? model, long input, long output, long cacheWrite, long cacheRead)
    {
        var price = Models.FirstOrDefault(m => model?.StartsWith(m.Model) == true).Price;
        if (price is null) return 0;
        return (input * price.Input + output * price.Output + cacheWrite * price.CacheWrite + cacheRead * price.CacheRead) / 1_000_000;
    }
}
