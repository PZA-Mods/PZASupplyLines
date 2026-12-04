# Draft Upstream Issue for MeitouClient (LOCAL DRAFT — DO NOT POST WITHOUT PZA'S OK)

Author: PZA. Prepared per `MeitouClient/CONTRIBUTING.md` (small hook, explains *why*, checks mod-side alternatives first, ends with *"Can I submit a PR for this?"*).

---

## Title
Modding hook: read-only `ITownWealthFilter` for `ShopFiller` restock wealth

## Body

### Why
In `Meitou.Simulation/Trading/Shop.cs`, `ShopFiller` computes both a shop's restocked item count (`n = round(U(0.8, 1.2) * vendors fill total amount * wealth)`) and its starting/restock purse (`trunc(clamp(0.25 * placed_value, 3000, 25000) * wealth)`) using a fixed `wealth = 1.0f`.

For economy mods (such as **PZA's Supply Lines**, which tracks per-town stock, caravans, sieges, and town treasuries):
- **Shop purses & daily NPC wages** can already be scaled cleanly on the mod side via `Squad.Money` at `SystemAnchor.AfterPart(StandardParts.Trade)` without touching Meitou.
- **Restocked item quantities** inside `ShopFiller`, however, cannot be adjusted cleanly from a mod without fragile Harmony patches on `ShopFiller` internals — so a besieged or cut-off town still restocks full shelves of food and gear even when its supply lines are broken.

### Proposed Hook (minimal, same shape as `ITradePriceFilter`)
Add a single-method, read-only interface in `Meitou.Simulation.Trading`:

```csharp
public interface ITownWealthFilter : ITickSystem
{
    /// <summary>Scales the town-wealth multiplier passed to ShopFiller (default 1.0f). Pure read; clamped to [0.1f, 3.0f] by the engine.</summary>
    float Wealth(World world, int townIndex, float wealth);
}
```

- **Default / no mods:** `wealth` stays `1.0f` (100% vanilla parity, zero overhead when no system implements `ITownWealthFilter`).
- **Multiple mods:** composed in system order, just like `ITradePriceFilter`, and clamped to a finite positive range (`[0.1f, 3.0f]`) with the same fault-isolation rule as `ITradePriceFilter`.
- **Save / hash impact:** none (shop contents and purses are already hashed/saved).

Can I submit a PR for this?
