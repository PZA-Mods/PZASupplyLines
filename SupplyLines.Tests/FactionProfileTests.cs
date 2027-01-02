// PZA's Supply Lines: faction profiles read from loaded FactionData (0.21.0). Author: PZA. Licence: GPLv3 or later.
using Meitou.Data.Gameplay;
using PZA.SupplyLines.Meitou.Game;
using Xunit;

namespace PZA.SupplyLines.Tests;

public class FactionProfileTests
{
    static FactionData Faction(string id, string name, FundamentalType type = FundamentalType.Civilian, string? legal = null,
        bool notReal = false) => new()
    {
        Id = id, Name = name, FundamentalType = type, LegalSystem = legal, NotReal = notReal,
    };

    static FactionProfileResolver Resolver(params FactionData[] factions) => new(factions);

    static PlaceSpec Spec(string id, TownType type, string? faction, Profile? profile, IEnumerable<Good>? farm = null,
        bool smithy = false) => new(id, id, (int)type, faction, false, ItemCatalog.DefaultCulture, 20, 0,
            new HashSet<Good>(farm ?? []), new HashSet<Good>(), false, false, smithy, false, 0, 0, false, profile);

    [Fact]
    public void Core_profiles_and_blocs_match_the_hand_tuned_tables()
    {
        var r = Resolver(Faction(SupplyLore.HolyNation, "Holy Nation"), Faction(SupplyLore.UnitedCities, "United Cities"),
            Faction(SupplyLore.SlaveTraders, "Slave Traders", FundamentalType.Slaver), Faction(SupplyLore.TradersGuild, "Traders Guild"),
            Faction(SupplyLore.Shek, "Shek Kingdom"), Faction("bandit", "Bandits"));

        Assert.Equal(new Profile(SupplyLore.HolyNation, SupplyLore.HolyNation, FoodMult: 1.3), r.Resolve(SupplyLore.HolyNation, false));
        Assert.Equal(new Profile(SupplyLore.UnitedCities, SupplyLore.UnitedCities, Slaver: true), r.Resolve(SupplyLore.UnitedCities, false));
        Assert.Equal(new Profile(SupplyLore.SlaveTraders, SupplyLore.UnitedCities, FoodMult: 1.2, Slaver: true), r.Resolve(SupplyLore.SlaveTraders, false));
        Assert.Equal(new Profile(SupplyLore.TradersGuild, SupplyLore.UnitedCities), r.Resolve(SupplyLore.TradersGuild, false));
        Assert.Equal(new Profile(SupplyLore.Shek, SupplyLore.Shek, ArmsMult: 2.0), r.Resolve(SupplyLore.Shek, false));
        Assert.Equal(new Profile("bandit", "bandit"), r.Resolve("bandit", false));
        Assert.Equal(SupplyLore.Unowned, r.Resolve(null, false));
        Assert.Equal(SupplyLore.Unowned, r.Resolve("", false));

        var fauna = r.Resolve(SupplyLore.HolyNation, true);
        Assert.True(fauna.Fauna && fauna.Unpeopled);
        Assert.Equal("", fauna.Bloc);
        Assert.False(fauna.Inert);
    }

    [Fact]
    public void Slaver_comes_from_FundamentalType_and_legal_system_gives_the_parents_bloc()
    {
        var r = Resolver(
            Faction(SupplyLore.HolyNation, "Holy Nation"),
            Faction("highlanders", "Highlanders", FundamentalType.LawEnforcement, "highlanders"),
            Faction("scavengers", "Scavengers", FundamentalType.Slaver),
            Faction("rebirth", "Rebirth", FundamentalType.LawEnforcement, SupplyLore.HolyNation),
            Faction("slaver-prison", "Slaver Prison", FundamentalType.LawEnforcement, "highlanders"),
            Faction("rebirth-child", "Rebirth Child", FundamentalType.Civilian, "rebirth"),
            Faction("self", "Self", FundamentalType.Civilian, "self"),
            Faction("no-legal", "No Legal"));

        var scav = r.Resolve("scavengers", false);
        Assert.True(scav.Slaver);
        Assert.Equal("scavengers", scav.Bloc);
        Assert.Equal(1.0, scav.FoodMult);

        var rebirth = r.Resolve("rebirth", false);
        Assert.False(rebirth.Slaver);
        Assert.False(rebirth.Inert);
        Assert.Equal(SupplyLore.HolyNation, rebirth.Bloc);

        Assert.Equal("highlanders", r.Resolve("slaver-prison", false).Bloc);
        Assert.Equal(SupplyLore.HolyNation, r.Resolve("rebirth-child", false).Bloc);
        Assert.Equal("self", r.Resolve("self", false).Bloc);
        Assert.Equal("no-legal", r.Resolve("no-legal", false).Bloc);
        Assert.Equal("scavengers", r.BlocOf("scavengers"));

        var unknown = r.Resolve("missing-mod-faction", false);
        Assert.Equal(new Profile("missing-mod-faction", "missing-mod-faction"), unknown);
    }

    [Fact]
    public void NotReal_factions_are_inert()
    {
        var r = Resolver(Faction("ancient-ruins", "Ancient Ruins None", FundamentalType.Bandit, notReal: true),
            Faction("people", "People", FundamentalType.Bandit));
        var inert = r.Resolve("ancient-ruins", false);
        Assert.True(inert.Inert && inert.Unpeopled);
        Assert.False(inert.Fauna || inert.Slaver);
        Assert.Equal("ancient-ruins", inert.Bloc);

        var people = r.Resolve("people", false);
        Assert.False(people.Unpeopled);
        Assert.True(r.Resolve("ancient-ruins", true).Unpeopled);
    }

    [Fact]
    public void Legal_system_cycles_resolve_deterministically()
    {
        FactionData[] Factions() => [Faction("b", "B", legal: "a"), Faction("a", "A", legal: "b")];
        var first = Resolver(Factions());
        Assert.Equal("a", first.BlocOf("a"));
        Assert.Equal("a", first.BlocOf("b"));

        var second = Resolver(Factions());
        Assert.Equal("a", second.BlocOf("b"));
        Assert.Equal("a", second.BlocOf("a"));
    }

    [Fact]
    public void Resolved_profiles_flow_into_nodes_and_a_replan_updates_an_overridden_holder()
    {
        var r = Resolver(
            Faction(SupplyLore.HolyNation, "Holy Nation"),
            Faction("rebirth", "Rebirth", FundamentalType.LawEnforcement, SupplyLore.HolyNation),
            Faction("ancient-ruins", "Ancient Ruins None", FundamentalType.Bandit, notReal: true),
            Faction("scavengers", "Scavengers", FundamentalType.Slaver));

        var nodes = PlaceBuilder.BuildNodes([
            Spec("rebirth", TownType.Town, "rebirth", r.Resolve("rebirth", false)),
            Spec("ancient-ruins", TownType.Village, "ancient-ruins", r.Resolve("ancient-ruins", false), farm: [Good.Grain]),
            Spec("scavengers", TownType.Town, "scavengers", r.Resolve("scavengers", false), smithy: true),
        ]);

        var rebirthNode = nodes.Single(n => n.Id == "town:rebirth");
        Assert.Equal(SupplyLore.HolyNation, rebirthNode.Holder.Bloc);
        Assert.False(rebirthNode.Asleep);

        var ruinNode = nodes.Single(n => n.Id == "town:ancient-ruins");
        Assert.True(ruinNode.Holder.Unpeopled);
        Assert.True(ruinNode.Asleep);                                    // inert: no work, food or trade
        Assert.All(ruinNode.Make, m => Assert.Equal(0, m));

        var scavNode = nodes.Single(n => n.Id == "town:scavengers");
        Assert.True(scavNode.Holder.Slaver);
        Assert.True(scavNode.Smithy > 0);

        // A replan after a Dustlife takeover carries the new holder's resolved profile, not the game's old one.
        var oldSpec = Spec("changed", TownType.Village, SupplyLore.HolyNation, r.Resolve(SupplyLore.HolyNation, false), farm: [Good.Grain]);
        var world = new SupplyWorld([new Node("town:changed", PlaceKind.Resource, new Profile("rebirth", "rebirth"),
            ItemCatalog.DefaultCulture) { X = 0, Z = 0 }]);
        var replanned = FoodReplan.WithHolders([oldSpec], world, _ => false, r);
        var changed = Assert.Single(replanned);
        Assert.Equal("rebirth", changed.HolderFaction);
        Assert.Equal(r.Resolve("rebirth", false), changed.HolderProfile);
        Assert.Equal(SupplyLore.HolyNation, changed.HolderProfile!.Bloc);
    }
}
