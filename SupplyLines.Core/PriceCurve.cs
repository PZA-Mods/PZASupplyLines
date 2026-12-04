// PZA's Supply Lines: the price curve (design section 4). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines;

/// <summary>
/// The shortage multiplier of a stock ratio r = stock / target:
///   r &lt; 1:  M = 1 + (Max − 1)(1 − r)²
///   r ≥ 1:  M = 1 − (1 − Min) · d / (1 + d),  d = (r − 1)²
/// M(0) = Max, M(1) = 1 exactly, M → Min as r grows; it never rises with r and both slopes are 0 at r = 1. A ratio that isn't a number or is
/// below 0 counts as 0 (empty).
/// </summary>
public readonly record struct PriceCurve(double Min, double Max)
{
    public double M(double r)
    {
        if (!(r >= 0)) r = 0;                                     // NaN and negatives: empty
        if (r < 1) { double e = 1 - r; return 1 + (Max - 1) * e * e; }
        double d = (r - 1) * (r - 1);
        return 1 - (1 - Min) / (1 + 1 / d);                      // d / (1 + d) without ∞/∞: d = 0 gives 0, d = ∞ gives 1
    }
}
