using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;
using Meitou.Simulation.Trading;

namespace CageBeastMobile;

internal static class MarketRules
{
    internal const string Farm = "53642-rebirth.mod", UcFarm = "5-CageBeastMobile.mod";
    internal const string Empire = "defaultEmpireFactionSID", Nomads = "42097-rebirth.mod", Stock = "3-CageBeastMobile.mod";
    internal const string RoadNomads="63537-rebirth.mod", TownNomads="63750-rebirth.mod";

    // Supply existing traders only. Creating a shop on a squad without vendor lists makes the
    // native restock wipe its worn bags. Never convert the animal-only travelling squad.
    static void EditNomadShop(ModDataContext c,string id)
    {
        if (c.Data.Find(id) is not { Type:FcsRecordType.SquadTemplate } shop ||
            shop.GetReferences("faction").FirstOrDefault().TargetStringId!=Nomads ||
            !shop.Bools.TryGetValue("is trader",out bool trades) || !trades) return;
        var lists=shop.GetReferences("vendors").ToArray();
        if (lists.Length==0) return;
        var extra=new List<FcsReference>();
        foreach (var stock in new[]{Stock,NomadPanniers.Stock})
            if (c.Data.Find(stock) is {Type:FcsRecordType.VendorList} && !lists.Any(r=>r.TargetStringId==stock))
                extra.Add(new(stock,10,0,0));
        if (extra.Count>0) c.Edit(id).References["vendors"]=extra;
    }

    // The vanilla shop called 'farm shop UC' belongs to Free Traders even in Heft. Some foreign towns use it too.
    // Derive the local variant from the *merged* farm (including Kaizo), not a frozen copy in the distributable.
    internal static void EditShops(ModDataContext c)
    {
        EditNomadShop(c,TownNomads);
        EditNomadShop(c,RoadNomads);
        if (c.Data.Find(Farm) is not { } farm || c.Data.Find(Stock) is null || c.Data.Find(Empire) is null) return;
        var local = c.Add(UcFarm, FcsRecordType.SquadTemplate, "UC farm shop - licensed saddlery");
        Copy(farm.Bools, local.Bools); Copy(farm.Floats, local.Floats); Copy(farm.Ints, local.Ints);
        Copy(farm.Vector3S, local.Vector3S); Copy(farm.Vector4S, local.Vector4S);
        Copy(farm.Strings, local.Strings); Copy(farm.Filenames, local.Filenames);
        foreach (string list in farm.ReferenceLists)
            local.References[list] = farm.GetReferences(list).Select(r => Link(r, r.TargetStringId)).ToList();
        local.References["faction"] = [new(Empire, 0, 0, 0)];
        if (!local.References.TryGetValue("vendors", out var vendors)) local.References["vendors"] = vendors = [];
        if (!vendors.Any(r => r.TargetStringId == Stock)) vendors.Add(new(Stock, 1, 0, 0));
        if (!vendors.Any(r => r.TargetStringId == NomadPanniers.Stock)) vendors.Add(new(NomadPanniers.Stock, 1, 0, 0));
        int count = 0;
        foreach (var town in c.Data.OfType(FcsRecordType.Town))
        {
            if (town.GetReferences("faction").FirstOrDefault().TargetStringId != Empire) continue;
            var original = town.GetReferences("residents").FirstOrDefault(r => r.TargetStringId == Farm);
            if (original.TargetStringId != Farm) continue;
            c.Edit(town.StringId).References["residents"] = [FcsReference.Removed(Farm), Link(original, UcFarm)];
            count++;
        }
        c.Log("UC farm shop allocation: " + count + " eligible town records; no change to foreign shops or slave farms.");
    }

    static void Copy<T>(IReadOnlyDictionary<string,T> source, IDictionary<string,T> target)
    { foreach (var (key, value) in source) target[key] = value; }
    static FcsReference Link(GameReference r, string id) => new(id, r.Values.Value0, r.Values.Value1, r.Values.Value2);

    internal static bool CanRetail(World w, int seller)
    {
        var data = w.SystemOf<PopulationSystem>()?.Data;
        if (data == null || w.Characters.Cold(seller) is not { } c || w.Squads.Find(c.SquadId) is not { } shop) return false;
        if (shop.TemplateId is TownNomads or RoadNomads)
            return data.FactionId(c.Faction)==Nomads && data.FactionId(shop.Faction)==Nomads;
        if (shop.TemplateId is not (UcFarm or Farm) || data.FactionId(c.Faction) != Empire || data.FactionId(shop.Faction) != Empire) return false;
        return (uint)shop.Town < (uint)data.SiteFactions.Count && data.FactionId(data.SiteFactions[shop.Town]) == Empire;
    }

    internal static bool DressCarrier(PopulationData data, CharacterCold c)
    {
        if (!SaddleAge.Allowed(c) || c.Inventory == null) return false;
        if (c.Inventory.Backpack?.Record == Entry.Bag) return true;
        if (c.Inventory.Backpack != null || data.Items.Create(Entry.Bag) is not { } item || !InventoryCommands.TryWearBag(c.Inventory, item, c)) return false;
        CharacterRefresh.Refresh(data, c, CharacterRefreshKind.Equipment);
        return true;
    }

    // Only still-unsold NPC animals. Never migrate an animal that already belongs to the player.
    // Retain any legacy cargo with its seller. If it cannot be moved intact, do not offer that animal.
    internal static bool BareForSale(PopulationData data, CharacterCold seller, CharacterCold animal)
    {
        if (animal.IsPlayer || animal.RecordId != Entry.Animal || animal.Inventory?.Backpack is not { } bag) return true;
        if (bag.Contents is { Items.Count: > 0 } && seller.Inventory?.Add(bag) != true) return false;
        animal.Inventory.Items.Remove(bag);
        CharacterRefresh.Refresh(data, animal, CharacterRefreshKind.Equipment);
        return true;
    }

    // Preparing and buying do not roll, cap or set age. Never mutate purchased animals.
    internal static bool PrepareNomadSale(PopulationData data, CharacterCold seller, CharacterCold animal)
    {
        if (animal.RecordId != Entry.Animal) return true;
        if (animal.IsPlayer || animal.Animal == null || animal.Stats is not { } stats || !float.IsFinite(stats.Scale) || stats.Scale < 0) return false;
        return BareForSale(data, seller, animal);
    }

    internal static Type AnimalMarket => typeof(DialogueSystem).Assembly.GetType("Meitou.Simulation.Dialogue.CharacterTrading", true)!;
}

// The retail templates' native age scatter is shared with goats, bulls, etc. Keep those native draws intact.
// Draw only new Cage Beast stock; the shop itself always lists and hands over the existing individual.
[HarmonyPatch(typeof(SquadFactory), nameof(SquadFactory.Plan))]
internal static class NomadStockAge
{
    static void Postfix(ulong seed, ulong key, ref SquadPlan __result)
    {
        if (__result.Template.Id is not (MarketRules.RoadNomads or MarketRules.TownNomads) || __result.Template.Faction != MarketRules.Nomads) return;
        MemberPlan[]? changed = null;
        for (int i=0; i<__result.Members.Count; i++)
        {
            var m = __result.Members[i];
            if (!m.IsAnimal || m.RecordId != Entry.Animal) continue;
            // Uniform biological age from birth to the pack Elder's age. A separate channel never changes other roster members.
            float age = 1.12f * Rng.Float(Rng.Hash(seed,key,RngPurpose.Spawn,0x4342474100000000UL + (uint)m.Index));
            changed ??= __result.Members.ToArray();
            changed[i] = m with { Age = age };
        }
        if (changed != null) __result = __result with { Members = changed };
    }
}

// These narrowly scoped callbacks include paused UI trades. No executable or engine file is changed.
[HarmonyPatch]
internal static class NomadOffers
{
    static MethodBase TargetMethod() => AccessTools.Method(MarketRules.AnimalMarket, "AnimalsForSale");
    static void Postfix(World world, CharacterCold sc, List<(CharacterId Id, CharacterCold Cold)> __result)
    {
        var d = world.SystemOf<PopulationSystem>()?.Data;
        if (d == null || d.FactionId(sc.Faction) != MarketRules.Nomads) return;
        __result.RemoveAll(a => !MarketRules.PrepareNomadSale(d, sc, a.Cold));
    }
}

[HarmonyPatch]
internal static class NomadHandoff
{
    static MethodBase TargetMethod() => AccessTools.Method(MarketRules.AnimalMarket, "BuyAnimals");
    static bool Prefix(World world, int seller, List<(int Slot, CharacterCold Cold, long Price)> chosen)
    {
        var d = world.SystemOf<PopulationSystem>()?.Data;
        if (d == null || world.Characters.Cold(seller) is not { } sc || d.FactionId(sc.Faction) != MarketRules.Nomads) return true;
        if (chosen.All(a => MarketRules.PrepareNomadSale(d, sc, a.Cold))) return true;
        world.Post("The trader cannot hand over that animal or its old cargo.");
        return false;
    }
}

[HarmonyPatch(typeof(TradeSystem), "Publish")]
internal static class RetailDisplay
{
    static void Postfix(World world, int t, ref TradeView __result)
    {
        if (__result.Stock.Any(i => NomadPanniers.Saddlery(i.Record)) && !MarketRules.CanRetail(world, t))
            __result = __result with { Stock = __result.Stock.Where(i => !NomadPanniers.Saddlery(i.Record)).ToArray() };
    }
}

[HarmonyPatch(typeof(TradeSystem), "Affordable")]
internal static class RetailPurchase
{
    // 0.28 stores the seller per seat. Trader terms describe prices, not a character.
    // __1 is the internal TradeWindow (Market on the earlier single-window engine).
    static readonly Func<TradeSystem, object, CharacterId> Seller = BindSeller();

    static Func<TradeSystem, object, CharacterId> BindSeller()
    {
        var method = AccessTools.Method(typeof(TradeSystem), "Affordable");
        var args = method.GetParameters();
        if (args.Length == 9 && args[1].ParameterType.FullName == "Meitou.Simulation.Trading.TradeWindow" &&
            args[1].ParameterType.GetProperty("Trader") is { CanRead: true } trader && trader.PropertyType == typeof(CharacterId))
            return (_, window) => (CharacterId)trader.GetValue(window)!;
        if (args.Length == 8 && args[1].ParameterType.Name == "Market" &&
            AccessTools.Field(typeof(TradeSystem), "_trader") is { } field && field.FieldType == typeof(CharacterId))
            return (system, _) => (CharacterId)field.GetValue(system)!;
        throw new MissingMethodException("Unsupported TradeSystem.Affordable: " + method);
    }

    static bool Prepare() => Seller != null;

    // Covers click, drag and buyback. Other items and the player's own inventory are not filtered or destroyed.
    static bool Prefix(TradeSystem __instance, World world, object __1, ItemInstance item, bool sell, ref int __result)
    {
        if (sell || !NomadPanniers.Saddlery(item.Record)) return true;
        if (world.Characters.TryResolveNext(Seller(__instance, __1), out int t) && MarketRules.CanRetail(world, t)) return true;
        __result = 0; return false;
    }
}
