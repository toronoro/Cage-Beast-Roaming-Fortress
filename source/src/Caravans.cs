using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace CageBeastMobile;
internal sealed partial class Seats
{
    internal const string Caravan = "4-CageBeastMobile.mod";
    static readonly HashSet<string> SlaveRecords = ["5258-gamedata.base", "96355-__Southern hive.mod", "96357-__Southern hive.mod", "96358-__Southern hive.mod", "96359-__Southern hive.mod", "96360-__Southern hive.mod"];
    readonly HashSet<LastingId> convoys = [];

    void DiscoverConvoys(World w)
    {
        var t = w.Characters;
        var pop = w.SystemOf<PopulationSystem>();
        if (pop == null) return;
        for (int b = 0; b < t.HighWater; ++b)
        {
            if (!t.Next[b].Alive || t.Cold(b) is not { IsPlayer: false } animal || animal.RecordId != Entry.Animal || !Living(animal) ||
                w.Squads.Find(animal.SquadId) is not {} troop || !CaravanKind(troop.TemplateId)) continue;
            var beast = w.LastingIds.GetOrGive(t.IdOf(b));
            if (beast.IsNone) continue; // Newly materializing wild actors may not have a valid handle until the next pass.
            // Never roll recipients, rearm a stripped animal, or enslave anyone on a return or cold load.
            bool fresh = !convoys.Contains(beast) && !troop.Restored && animal.Save == null;
            if (!SaddleAge.Allowed(animal)) continue; // Existing seats remain owned by their original IDs; no new captures.
            if (fresh ? !MarketRules.DressCarrier(pop.Data, animal) : !HasPack(animal)) continue;
            convoys.Add(beast);
            bool merc = troop.TemplateId == Merc;
            if (fresh) SeatNewEscort(w,pop,troop,beast);
            int boarded = 0;
            foreach (var id in troop.Members)
            {
                if (!Try(w, id, out int n) || t.Cold(n) is not {} c) continue;
                if (fresh && id == troop.Leader && c.RecordId == "95766-rebirth.mod") { c.Name = "Slave Master"; continue; }
                if (c.IsPlayer || !(merc ? MercCaptives.CaptiveMember(c.RecordId,c.Role) : SlaveRecords.Contains(c.RecordId)) || !Living(c) || c.Freed || c.ObedienceLost ||
                    !c.CarriedBy.IsNone || !c.Carrying.IsNone || seats.Exists(s => !c.LastingId.IsNone && s.Npc == c.LastingId)) continue;
                int side;
                if (fresh && c.InSomething == HeldState.None && c.ModHold == null)
                {
                    side = NextEmpty(beast);
                    if (side < 0) continue;
                    if (!merc) { FixtureRegistry.Enslave(w, c, troop.Faction, troop.Id); c.Role = (int)SquadRole.Slave; }
                }
                else
                {
                    // 0.4.1 can lose the sidecar row (even with the beast marked initialized). The native
                    // prisoner still names the original beast AND slot. Proximity/role/name are never proof.
                    if (!merc && c.SlaveState != 1 || c.InSomething != HeldState.Imprisoned || c.InWhat is null ||
                        c.SlaveMaster >= 0 && c.SlaveMaster != troop.Id) continue;
                    side = ExistingKey(beast, c.InWhat);
                    if (side < 0 || seats.Exists(s => s.Beast == beast && s.Side == side)) continue;
                }
                var captive = w.LastingIds.GetOrGive(id);
                if (captive.IsNone) continue;
                var seat = new Seat(beast, side, captive, Pos(w, b));
                TaskStart.End(w, n, TaskEnd.Stopped);
                seats.Add(seat); Hold(w, b, n, seat); boarded++;
            }
            if (troop.TemplateId==Caravan) CollectRoadCaptives(w, pop, troop, b, beast);
            if (fresh || boarded > 0) log((fresh ? "Cage caravan ready: " : "Cage caravan restored seat keys: ") + beast + ", squad=" + troop.Id + ", passengers=" + boarded);
        }
        if (w.Tick > 600 && w.Tick % 1200 == 0 && convoys.Count > 0)
            convoys.RemoveWhere(id => GoneFromStorage(w, id) && !seats.Exists(s => s.Beast == id));
    }

    int NextEmpty(LastingId beast)
    {
        for (int i = 0; i < SeatLayout.Count; i++) if (!seats.Exists(s => s.Beast == beast && s.Side == i)) return i;
        return -1;
    }
    static int ExistingKey(LastingId beast, string key)
    {
        string prefix = Entry.Owner + ":" + beast + ":";
        if (key.Length != prefix.Length + 1 || !key.StartsWith(prefix, StringComparison.Ordinal)) return -1;
        int slot = key[^1] - '0';
        return SeatLayout.Valid(slot) ? slot : -1;
    }

    // 0.25.0 LastingIds.KeptIds includes active actors, regular stored platoons and saved actors,
    // but not PopulationSystem's parked wild-sector squads. The native save writer includes them.
    // Read the same store, never modify it. Only on a cleanup tick, once for all passengers.
    static readonly FieldInfo? Parked = typeof(PopulationSystem).GetField("_keptWild", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly PropertyInfo? Stored = typeof(PopulationSystem).GetNestedType("KeptWild", BindingFlags.NonPublic)?.GetProperty("Stored");
    HashSet<LastingId>? liveOrParked;
    long scanned = -1, identityStart = -1;
    bool warned;
    // Read restarts the grace period even if loading an old campaign with a high tick number.
    bool GoneFromStorage(World w, LastingId id) => identityStart >= 0 && w.Tick - identityStart >= 180 &&
        w.Tick % 300 == 0 && !KnownAtCleanup(w, id);

    bool KeepUnresolved()
    {
        if (!warned) { log("Incomplete character storage; keeping unresolved saddle records."); warned = true; }
        return true;
    }
    bool KnownAtCleanup(World w, LastingId id)
    {
        if (scanned == w.Tick) return liveOrParked?.Contains(id) ?? true;
        scanned = w.Tick; liveOrParked = null;
        var pop = w.SystemOf<PopulationSystem>();
        if (pop == null || Stored == null || Parked?.GetValue(pop) is not IDictionary sites)
            return KeepUnresolved();
        var kept = w.LastingIds.KeptIds();
        foreach (var entry in sites.Values)
        {
            if (entry is not IEnumerable groups) return KeepUnresolved();
            foreach (var group in groups)
            {
                if (group == null || Stored.DeclaringType?.IsInstanceOfType(group) != true || Stored.GetValue(group) is not StoredSquad squad)
                    return KeepUnresolved();
                foreach (var m in squad.Members) if (!m.Cold.LastingId.IsNone) kept.Add(m.Cold.LastingId);
                foreach (var m in squad.Dead) if (!m.Cold.LastingId.IsNone) kept.Add(m.Cold.LastingId);
            }
        }
        liveOrParked = kept;
        return kept.Contains(id);
    }
}
