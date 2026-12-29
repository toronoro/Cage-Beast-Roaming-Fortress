using System;
using System.Linq;
using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;

namespace CageBeastMobile;
public enum CageIssue { None, NoHandler, TooFar, NoBeast, Changed, Age, NoCargo, NoShoulder, Unavailable, Leaving, Landing, Failed, DeckChanged, DeckBlocked, PatientChanged }
public sealed record CageReply(long Ticket,CageIssue Issue);

internal sealed partial class Seats
{
    // This acknowledgement belongs to this live world only; it is not a saved command or a callback into the UI.
    CageReply? cageReply;
    static bool IsCageCommand(string verb) => verb is "load" or "pickup" or "free" or "uncrew" or "deck-off-all" or "deck-patient";
    internal static bool InCageReach(Vector3 a,Vector3 b) => Dist(a,b)<=Reach*Reach;
    static bool CageHandler(CharacterCold c) => c.IsPlayer && Living(c) && !c.Medical!.Incapacitated && c.Animal==null &&
        c.Appearance?.Animal==null && c.Fighter?.IsAnimal!=true && c.CarriedBy.IsNone && !c.IsImprisoned;
    CharacterId Cargo(World w,CharacterId actor,CharacterCold handler)
    {
        var id=handler.Carrying;
        if (!Try(w,id,out int n) || w.Characters.Cold(n) is not {IsPlayer:false} p || p.CarriedBy!=actor || !Living(p) ||
            p.Animal!=null || p.Appearance?.Animal!=null || p.Fighter?.IsAnimal==true || !p.Carrying.IsNone || p.ModHold!=null ||
            p.InSomething!=HeldState.None || (!p.LastingId.IsNone && seats.Exists(s=>s.Npc==p.LastingId))) return CharacterId.None;
        var squad=w.Squads.Find(p.SquadId);
        if (squad==null || !squad.Members.Contains(id)) return CharacterId.None;
        if (squad.TemplateId.StartsWith("sandbox ",StringComparison.Ordinal) &&
            w.SystemOf<PopulationSystem>()?.Data.Db.Find(squad.TemplateId) is not {Type:FcsRecordType.SquadTemplate}) return CharacterId.None;
        return id;
    }
    // A pending lift can still attach its old target even though Carrying is empty now.
    // No new stock task will end a fight here. Reject a busy carrier both in the UI and on click.
    static bool FreeShoulder(World w,int slot,CharacterCold c) =>
        (CharacterTask)w.Characters.Next[slot].Task is not (CharacterTask.PickUp or CharacterTask.PutDown) &&
        CarrySystem.CanCarry(w,c,ordered:false);
    static CageIssue Captive(World w,Seat s,out int n)
    {
        n=-1;
        if (s.Releasing) return CageIssue.Leaving;
        if (!Try(w,w.LastingIds.Find(s.Npc),out n) || w.Characters.Cold(n) is not {Race.Carriable:true,IsImprisoned:true} p ||
            !Living(p) || p.InWhat!=s.Key || !p.CarriedBy.IsNone || !p.Carrying.IsNone || p.ModHold is {} hold && hold.By!=DeckOwner(s.Beast))
            return CageIssue.Unavailable;
        return CageIssue.None;
    }
    void CageDone(World w,Request q,CageIssue issue)
    {
        if (q.Ticket>0) cageReply=new(q.Ticket,issue);
        if (issue!=CageIssue.None) Say(w,SaddleText.Issue(issue));
    }
    CageIssue Transfer(World w,Request q,int b,CharacterId[] actors)
    {
        var t=w.Characters;var beast=t.Cold(b)!;
        if (!SeatLayout.Valid(q.Side)) return CageIssue.Changed;
        var owner=w.LastingIds.GetOrGive(t.IdOf(b));
        var seat=seats.Find(s=>s.Beast==owner && s.Side==q.Side);
        if (q.CheckCage && (seat?.Npc ?? LastingId.None)!=q.ExpectedOccupant) return CageIssue.Changed;
        var available=actors.Where(a=>CageHandler(t.Cold(a.Slot)!)).ToArray();
        if (available.Length==0) return CageIssue.NoHandler;
        var near=available.Where(a=>InCageReach(Pos(w,a.Slot),Pos(w,b))).ToArray();
        if (near.Length==0) return CageIssue.TooFar;
        if (q.Verb=="uncrew") return Uncrew(w,b,owner);
        if (q.Verb=="load") {
            if (!SaddleAge.Allowed(beast)) return CageIssue.Age;
            if (seat!=null) return CageIssue.Changed;
            foreach (var actor in near) {
                var captive=Cargo(w,actor,t.Cold(actor.Slot)!);
                if (!q.ExpectedCargo.IsNone && q.ExpectedCargo!=captive) return CageIssue.Changed;
                if (!captive.IsNone) return Board(w,b,owner,q.Side,actor,captive.Slot) ? CageIssue.None : CageIssue.Failed;
            }
            return CageIssue.NoCargo;
        }
        if (seat==null) return CageIssue.Changed;
        var issue=Captive(w,seat,out int n);
        if (issue!=CageIssue.None) return issue;
        var who=near.FirstOrDefault(a=>FreeShoulder(w,a.Slot,t.Cold(a.Slot)!),CharacterId.None);
        return who.IsNone ? CageIssue.NoShoulder : TakeFromCage(w,seat,who,n);
    }
    CageIssue TakeFromCage(World w,Seat seat,CharacterId actor,int n)
    {
        var t=w.Characters;var passenger=t.Cold(n)!;
        // Serial input: nothing is published with this captive on the ground between the two holders.
        if (w.SystemOf<CarrySystem>() is not {} carry || !w.Fixtures.Release(w,t.IdOf(n))) return CageIssue.Failed;
        passenger.DrawAnchor=null;passenger.ModHold=null;passenger.ModClip=null;passenger.CageClips=default;
        // Link stops an awake captive, drops stale orders and owns the pose and both endpoints.
        bool awake=passenger.Medical?.Incapacitated==false;
        if (!awake) TaskStart.End(w,n,TaskEnd.Stopped);
        Shoulder(carry,w,actor.Slot,n);
        passenger.Path=[]; passenger.CarriedAwake=awake;
        passenger.CarryRelink=null;t.Cold(actor.Slot)!.CarryRelink=null;
        UnbindLock(seat);seats.Remove(seat);Say(w,"Picked up "+passenger.Name+" from "+SeatLayout.Name(seat.Side)+".");return CageIssue.None;
    }
    bool LegacyExitAvailable(World w,int b,LastingId owner)
    {
        // A preview must never reserve a spot in the actual evacuation planner.
        var preview=new DeckLanding();
        return crew.Any(row=>row.Beast==owner && !lostPlatform.ContainsKey(row) && Try(w,w.LastingIds.Find(row.Gunner),out int n) &&
            FreeOfOtherHolds(w.Characters.Cold(n)!,owner) && preview.TryFind(w,Pos(w,b),Yaw(w,b),row.Pad,out _));
    }
    CageIssue Uncrew(World w,int b,LastingId owner)
    {
        if (SaddleAge.Allowed(w.Characters.Cold(b)!) || !crew.Any(row=>row.Beast==owner)) return CageIssue.Changed;
        for(int i=crew.Count-1;i>=0;--i) {
            var row=crew[i];if (row.Beast!=owner || lostPlatform.ContainsKey(row) || !Try(w,w.LastingIds.Find(row.Gunner),out int n)) continue;
            if (LandCrew(w,n,b,row.Pad)) DropDeckAt(i);
        }
        return crew.Any(row=>row.Beast==owner) ? CageIssue.Landing : CageIssue.None;
    }
}
