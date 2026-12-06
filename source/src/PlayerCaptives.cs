using System.Collections.Generic;
using System.Linq;
using Meitou.Simulation;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Locks;

namespace CageBeastMobile;
internal sealed partial class Seats
{
    Rider[] PlayerRiders(World w)
    {
        var result = new List<Rider>();
        foreach (var s in seats)
        {
            if (s.Releasing || !convoys.Contains(s.Beast)) continue;
            var actor = w.LastingIds.Find(s.Npc);
            if (!Try(w, actor, out int n) || w.Characters.Cold(n) is not { IsPlayer: true } c ||
                !Living(c) || !c.IsImprisoned || c.InWhat != s.Key) continue;
            result.Add(new(actor, w.LastingIds.Find(s.Beast), s.Beast, s.Side, c.Medical!.Incapacitated == false){Occupant=s.Npc,Locked=s.Fixture?.Lock?.EffectivelyLocked!=false});
        }
        return result.ToArray();
    }

    void EscapeSelected(World w, Request q, CharacterId[] actors)
    {
        foreach (var actor in actors)
        {
            var c = w.Characters.Cold(actor.Slot)!;
            var seat = seats.Find(s => s.Npc == c.LastingId && !s.Releasing && convoys.Contains(s.Beast));
            if (seat == null || !c.IsPlayer || !c.IsImprisoned || c.InWhat != seat.Key) continue;
            if (!q.ExpectedCarrier.IsNone && (q.ExpectedCarrier != seat.Beast || q.Side != seat.Side || q.Beast!=w.LastingIds.Find(seat.Beast)) || !q.ExpectedOccupant.IsNone && q.ExpectedOccupant!=seat.Npc) continue;
            if (c.Medical is not { Dead: false, Incapacitated: false })
            { Say(w, "You must be conscious to escape the cage."); return; }
            if (seat.Fixture?.Lock is not {} door || seat.Fixture.Occupant!=actor) { Say(w,"Cage not available.");return; }
            if(q.Verb=="pick-cage") {
                if(door.EffectivelyLocked) w.SystemOf<LockSystem>()?.Inputs(w,[new PickLockOrder([actor],actor){Tick=w.Tick}]);
                return;
            }
            if (!w.Fixtures.GetOut(w,actor,w.SystemOf<CrimeSystem>())) { Say(w,SaddleText.T("Locked or no safe landing.","Клетка заперта или нет места для выхода."));return; }
            Say(w, c.Name + " escaped the caravan cage. Shackles are not removed.");
            return;
        }
        Say(w, "Select your prisoner in a caravan cage.");
    }

    static void MarkMobileEscape(World w, int n, CharacterCold c)
    {
        if (!c.IsPlayer || c.SlaveState != 1) return;
        int owner = c.SlaveOwner;
        FixtureRegistry.TagEscaped(w, c); // State 2, native wanted timer and removal of the Obedient Slave job.
        c.Escaped = true;
        if (owner >= 0) w.SystemOf<CrimeSystem>()?.SetPending(w, n, CrimeCode.EscapingPrison, owner, CharacterId.None, CrimeSystem.MinTimer);
    }
}
