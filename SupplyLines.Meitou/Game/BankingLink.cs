// PZA's Supply Lines for Meitou: optional read-only link to Cats and Banking (CatsAndBanking.BankingApi v1).
// Author: PZA. Licence: GPLv3 or later. Pure runtime reflection: zero compile-time dependency, neutral when absent.
using System.Reflection;
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Reads the player's shared bank account summary from <c>CatsAndBanking.BankingApi</c> v1 when installed.</summary>
public sealed class BankingLink
{
    bool _probed;
    MethodInfo? _snapshot;

    public bool Bound => _snapshot != null;

    public bool Probe()
    {
        if (_probed) return Bound;
        _probed = true;
        try
        {
            var api = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "InventoryCats", StringComparison.OrdinalIgnoreCase))
                ?.GetType("CatsAndBanking.BankingApi");
            if (api?.GetField("Version")?.GetRawConstantValue() is int v && v >= 1)
                _snapshot = api.GetMethod("Snapshot", [typeof(object)]);
        }
        catch (Exception) { _snapshot = null; }
        return Bound;
    }

    public string? ReadSummary(World world)
    {
        if (!_probed) Probe();
        if (_snapshot == null) return null;
        try
        {
            if (_snapshot.Invoke(null, [world]) is not IReadOnlyDictionary<string, object> account) return null;
            long savings = account.TryGetValue("Savings", out var sv) && sv is long l ? l : 0;
            int debt = account.TryGetValue("OutstandingLoan", out var dv) && dv is int d ? d : 0;
            bool defaulted = account.TryGetValue("Defaulted", out var ov) && ov is true;
            int rate = account.TryGetValue("WeeklyInterestPercent", out var rv) && rv is int r ? r : 0;
            double dueHour = account.TryGetValue("LoanDueHour", out var hv) && hv is double h && double.IsFinite(h) ? h : 0;

            string loanPart = debt <= 0
                ? "no loan"
                : defaulted
                    ? $"OVERDUE loan {debt:N0} cats"
                    : $"loan {debt:N0} cats (due in {Math.Max(0, dueHour - world.GameHours):F0}h)";
            return $"Traders Guild Bank: {savings:N0} cats saved ({rate}%/wk) | {loanPart}";
        }
        catch (Exception) { return null; }
    }
}
