using System;
using System.Linq;
using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Kidnap;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;

namespace CageBeastMobile;
internal sealed partial class Seats
{
    // Seats are allocated only at the beast. The longer distance lets an escort walk there, not teleport its prisoner.
    const float Rendezvous = 512;

    void CollectRoadCaptives(World w, PopulationSystem pop, Squad troop, int b, LastingId beast)
    {
        if (NextEmpty(beast) < 0) return;
        var t = w.Characters;
        var carry = w.SystemOf<CarrySystem>();
        if (carry == null) return;
        // The engine's ownership list also includes captives that remain members of their original platoon.
        var candidates = CaptiveSystem.SlavesOf(w, troop)
            .Where(n => t.Cold(n) is {} c && CanBoardRoad(w, pop, troop, c, n))
            .OrderBy(n => Dist(Pos(w, n), Pos(w, b))).ThenBy(n => n).ToArray();
        bool guided = false;
        foreach (int n in candidates)
        {
            int side = NextEmpty(beast);
            if (side < 0) break; // Leave the seventh in its native follow/carry state, including its links and orders.
            var c = t.Cold(n)!;
            int mover = n;
            bool carried = !c.CarriedBy.IsNone;
            if (carried && (!Try(w, c.CarriedBy, out mover) || t.Cold(mover) is not {} escort || escort.Carrying != t.IdOf(n) ||
                !AvailableGuard(t, troop, mover, escort))) continue;
            float gap = Dist(Pos(w, mover), Pos(w, b));
            if (gap > Rendezvous * Rendezvous) continue;
            if (gap > Reach * Reach)
            {
                if (!guided && w.Tick % 36 == 0 && !t.Cold(b)!.InCombat)
                    guided = GuideToBeast(w, troop, b, mover, n, carried, carry);
                continue;
            }
            if (!carried && !Guards(w, troop).Any(g => Dist(Pos(w, g), Pos(w, b)) <= Reach * Reach)) continue;
            // No state change until all checks pass. LetGo is the engine's cage handoff, not its hostile Put Down order.
            var id = w.LastingIds.GetOrGive(t.IdOf(n));
            if (id.IsNone || beast.IsNone) continue; // A pending actor must not lose its shoulder or create an unsavable seat.
            if (carried && !carry.LetGo(w, mover)) continue;
            if (carried) { c.CarryRelink = null; t.Cold(mover)!.CarryRelink = null; }
            var seat = new Seat(beast, side, id, Pos(w, b));
            TaskStart.End(w, n, TaskEnd.Stopped);
            seats.Add(seat); Hold(w, b, n, seat);
            log("Road captive boarded: " + id + " -> " + beast + ":" + side + (carried ? " from escort" : " from ground"));
        }
    }

    bool CanBoardRoad(World w, PopulationSystem pop, Squad troop, CharacterCold c, int n)
    {
        if (!Living(c) || c.Race is not { Carriable: true } || c.Appearance?.Animal != null || c.InCombat ||
            c.SlaveState != 1 || c.SlaveMaster != troop.Id || c.SlaveOwner != troop.Faction || c.Freed || c.ObedienceLost ||
            c.InSomething != HeldState.None || c.ModHold != null || !c.Carrying.IsNone || c.CarryRelink != null ||
            !c.LastingId.IsNone && seats.Exists(s => s.Npc == c.LastingId)) return false;
        if (w.Squads.Find(c.SquadId) is not {} own || !own.Members.Contains(w.Characters.IdOf(n))) return false;
        return !own.TemplateId.StartsWith("sandbox ", StringComparison.Ordinal) || pop.Data.Db.Find(own.TemplateId)?.Type == FcsRecordType.SquadTemplate;
    }

    static bool AvailableGuard(CharacterTable t, Squad troop, int g, CharacterCold guard) =>
        guard.SquadId == troop.Id && guard.ModHold == null && !guard.IsPlayer && guard.SlaveState != 1 && guard.Appearance?.Animal == null &&
        guard.RecordId is "95765-rebirth.mod" or "95766-rebirth.mod" && guard.Medical is { Dead: false, Incapacitated: false } &&
        !guard.IsImprisoned && !guard.InCombat && guard.CarriedBy.IsNone && troop.Members.Contains(t.IdOf(g));

    static int[] Guards(World w, Squad troop) => troop.Members
        .Where(id => Try(w, id, out int g) && w.Characters.Cold(g) is {} c && AvailableGuard(w.Characters, troop, g, c))
        .Select(id => id.Slot).ToArray();

    static bool Routine(World w, int slot) => (CharacterTask)w.Characters.Next[slot].Task is
        CharacterTask.Idle or CharacterTask.Wander or CharacterTask.Follow or CharacterTask.GoTo;

    static bool GuideToBeast(World w, Squad troop, int b, int mover, int n, bool carried, CarrySystem carry)
    {
        var t = w.Characters;
        if (!carried && t.Cold(n)!.Medical!.Incapacitated)
        {
            // If a native lift is already under way, do not restart it or dispatch a second guard.
            var guards = Guards(w, troop);
            if (guards.Any(g => t.Cold(g)!.CarryTarget == t.IdOf(n))) return true;
            int g = guards.Where(g => Routine(w,g) && CarrySystem.CanCarry(w,t.Cold(g)!) && Dist(Pos(w,g),Pos(w,n)) <= Rendezvous * Rendezvous)
                          .OrderBy(g => Dist(Pos(w,g),Pos(w,n))).ThenBy(g => g).FirstOrDefault(-1);
            return g >= 0 && carry.BeginPickUp(w, g, t.IdOf(n));
        }
        if (!Routine(w, mover) || t.Cold(mover)!.Medical!.Incapacitated) return false;
        var dest = Pos(w, b); var target = new Vector2(dest.X, dest.Z);
        if ((CharacterTask)t.Next[mover].Task == CharacterTask.GoTo && Vector2.DistanceSquared(t.Next[mover].Goal,target) < 16*16) return true;
        return TaskStart.Walk(w, mover, dest, SpeedMode.Run, carried ? TaskType.CarryWoundedSlaves : TaskType.FollowSlavemaster, TaskSource.Goal) == StartResult.Started;
    }
}
