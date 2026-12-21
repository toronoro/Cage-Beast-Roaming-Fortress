using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Weather;

namespace CageBeastMobile;

internal sealed partial class Seats
{
    // Never cache a slot or save immunity: a transfer, an unload or a removed saddle must take effect immediately.
    bool HasRoof(World w, LastingId beast) => Try(w, w.LastingIds.Find(beast), out int b) &&
        w.Characters.Cold(b) is { } bearer && bearer.LastingId == beast && HasPack(bearer) && Living(bearer);

    internal bool UnderRainRoof(World w, int slot)
    {
        if (w.Characters.Cold(slot) is not { } c) return false;
        if (HasPack(c)) return true; // 0.26.2 already skips weather damage for animals.
        if (c.ModHold is not { } hold || !c.CarriedBy.IsNone || c.LastingId.IsNone) return false;
        if (c.InSomething == HeldState.None)
        {
            foreach (var row in crew)
                if (row.Gunner == c.LastingId && hold.By == DeckOwner(row.Beast) && !lostPlatform.ContainsKey(row))
                    return HasRoof(w, row.Beast);
        }
        else if (c.IsImprisoned)
        {
            foreach (var seat in seats)
                if (seat.Npc == c.LastingId && !seat.Releasing && hold.By == DeckOwner(seat.Beast) && c.InWhat == seat.Key)
                    return HasRoof(w, seat.Beast);
        }
        return false;
    }
}

// Bare feet on a raised deck are not touching acidic ground. Leave water state and weather intact.
[HarmonyPatch(typeof(WeatherSystem), "AcidUnderfoot")]
internal static class SaddleGroundProtection
{
    static void Prefix(World world, int i, CharacterCold cold, ref bool outdoors)
    {
        if (outdoors && cold.ModHold!=null && cold.InSomething==HeldState.None &&
            world.SystemOf<Seats>() is {} seats && seats.UnderRainRoof(world,i)) outdoors=false;
    }
}

// Only AcidRain asks this question. Preserve other roofs, the regional weather, and every non-rain hazard.
[HarmonyPatch(typeof(WeatherSystem), "Sheltered")]
internal static class SaddleRainShelter
{
    static void Postfix(World world, int slot, ref bool __result)
    {
        if (!__result && world.SystemOf<Seats>() is { } seats) __result = seats.UnderRainRoof(world, slot);
    }
}
