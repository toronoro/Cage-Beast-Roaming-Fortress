using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using HarmonyLib;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Ragdolls;

namespace CageBeastMobile;
public enum DeckCondition { Awake, Unconscious, Dead }

internal sealed partial class Seats : IRemovalVeto
{
    internal static DeckCondition Condition(CharacterCold c) => c.DiedTick >= 0 || c.Medical is { Dead:true } ? DeckCondition.Dead :
        c.Medical is { Unconscious:true } ? DeckCondition.Unconscious : DeckCondition.Awake;
    static CarrierId DeckOwner(LastingId id) => CarrierId.Of(Entry.Owner,unchecked((int)id.Value));
    static bool FreeOfOtherHolds(CharacterCold c,LastingId beast) => c.CarriedBy.IsNone && c.InSomething==HeldState.None &&
        (c.ModHold==null || c.ModHold.By==DeckOwner(beast));
    bool Handler(World w,int h,bool order) {
        var c=w.Characters.Cold(h)!;
        return Living(c) && c.ModHold==null && c.DrawAnchor==null && c.InSomething==HeldState.None &&
            !crew.Exists(row=>row.Gunner==c.LastingId) && CarrySystem.CanCarry(w,c,ordered:order);
    }
    static bool Alongside(World w,int h,int b) {
        var at=Pos(w,h);var beast=Pos(w,b);var nav=w.Walkability;
        if (Dist(at,beast)>Reach*Reach || nav.AwaitsMesh(at.X,at.Z) || nav.AwaitsMesh(beast.X,beast.Z)) return false;
        at=nav.SurfacePoint(at,1);beast=nav.SurfacePoint(beast,1);
        return nav.IsOnSurface(at.X,at.Z,at.Y) && nav.IsOnSurface(beast.X,beast.Z,beast.Y) && nav.LineOfSight(at,beast);
    }
    // Use the actual stock link: same body, inventory, medical state, pose and both ends of the shoulder relation.
    static readonly Action<CarrySystem,World,int,int> Shoulder=AccessTools.Method(typeof(CarrySystem),"Link",
        [typeof(World),typeof(int),typeof(int)]).CreateDelegate<Action<CarrySystem,World,int,int>>();
    // Resolve the instance delegate before registering any gameplay or publishing the first seat.
    internal static void CheckCarryLink() => _ = Shoulder.Method;
    bool TakePassenger(World w,int index,int h,DeckCondition wanted,bool order) {
        if(index<0 || wanted==DeckCondition.Awake) return false;
        var row=crew[index];var t=w.Characters;
        if(pendingLanding.ContainsKey(row) || !Try(w,w.LastingIds.Find(row.Beast),out var b) || !Try(w,w.LastingIds.Find(row.Gunner),out var n) || n==h) return false;
        var bc=t.Cold(b)!;var body=t.Cold(n)!;
        if(!HasPack(bc) || !Living(bc) || bc.Medical!.Incapacitated || Condition(body)!=wanted ||
            !FreeOfOtherHolds(body,row.Beast) || !body.Carrying.IsNone || body.Race?.Carriable!=true || !Handler(w,h,order) || !Alongside(w,h,b) ||
            w.SystemOf<CarrySystem>() is not {} carry) return false;
        // No intermediate ground placement. Clear only this pad, after both ends of the stock link exist.
        if(order) TaskStart.End(w,h,TaskEnd.Stopped); // An old pickup task must not attach a second body after this order.
        Shoulder(carry,w,h,n);
        body.ModClip=null;body.ModHold=null;body.CarriedAwake=false;body.CarryRelink=null;t.Cold(h)!.CarryRelink=null;
        DropDeckAt(index);return true;
    }
    // Native Lift attaches at 40% and may attach the same body again until the clip ends.
    // End only this matching PickUp while the link is still intact. Never interrupt a put-down or move.
    static bool FinishLift(World w,int h,CharacterId cargo) {
        var t=w.Characters; var actor=t.Cold(h)!;
        if (actor.Carrying!=cargo || cargo.IsNone || !Try(w,cargo,out int n) || t.Cold(n)?.CarriedBy!=t.IdOf(h)) return false;
        var task=(CharacterTask)t.Next[h].Task;
        if (task!=CharacterTask.PickUp) return task!=CharacterTask.PutDown;
        if (actor.CarryTarget!=cargo) return false;
        if (w.SystemOf<CarrySystem>() is not {} carry) return false;
        carry.Interrupted(w,h);
        return actor.Carrying==cargo && t.Cold(n)?.CarriedBy==t.IdOf(h) && actor.CarryTarget!=cargo;
    }

    // Only an incapacitated squadmate already on this handler’s shoulder. Never a prisoner, pet or body.
    CharacterId Patient(World w, CharacterId handler, CharacterCold h) {
        var id=h.Carrying;
        if (!CageHandler(h) || h.InSomething!=HeldState.None || h.ModHold!=null || h.DrawAnchor!=null ||
            id.IsNone || id==handler || !Try(w,id,out int n) || w.Characters.Cold(n) is not { IsPlayer:true } p ||
            p.CarriedBy!=handler || !p.Carrying.IsNone || !Living(p) || Condition(p)!=DeckCondition.Unconscious ||
            p.Race?.Carriable!=true || p.Animal!=null || p.Appearance?.Animal!=null || p.Fighter?.IsAnimal==true ||
            p.InSomething!=HeldState.None || p.ModHold!=null || p.DrawAnchor!=null ||
            !p.LastingId.IsNone && (crew.Exists(x=>x.Gunner==p.LastingId) || seats.Exists(s=>s.Npc==p.LastingId)))
            return CharacterId.None;
        return id;
    }

    CageIssue BoardPatient(World w, Request q, int b, CharacterCold beast) {
        var t=w.Characters;
        if (q.Beast!=t.IdOf(b) || q.ExpectedCarrier!=beast.LastingId ||
            !q.ExpectedOccupant.IsNone || (uint)q.Side>=DeckLayout.Pads.Length || !SaddleAge.Allowed(beast) ||
            beast.Medical?.Incapacitated!=false || crew.Exists(x=>x.Beast==q.ExpectedCarrier && x.Pad==q.Side))
            return CageIssue.DeckChanged;
        if (q.Actors.Length!=1 || !Try(w,q.Actors[0],out int h) || t.Cold(h) is not {} handler ||
            q.ExpectedCargo.IsNone || Patient(w,q.Actors[0],handler)!=q.ExpectedCargo ||
            w.SystemOf<CarrySystem>() is not {} carry) return CageIssue.PatientChanged;
        if (!Alongside(w,h,b)) return CageIssue.TooFar;
        var carrier=w.LastingIds.GetOrGive(q.Beast);
        if (carrier.IsNone || w.LastingIds.Find(carrier)!=q.Beast) return CageIssue.NoBeast;
        var id=w.LastingIds.GetOrGive(q.ExpectedCargo);
        if (id.IsNone || w.LastingIds.Find(id)!=q.ExpectedCargo || crew.Exists(x=>x.Gunner==id)) return CageIssue.PatientChanged;
        // LetGo clears the native two-way link without a put-down knockout. DeckTick takes over this tick.
        if (!FinishLift(w,h,q.ExpectedCargo) || !carry.LetGo(w,h)) return CageIssue.PatientChanged;
        var patient=t.Cold(q.ExpectedCargo.Slot)!;
        handler.CarryRelink=null; patient.CarryRelink=null;
        patient.ModHold=new CharacterHold(DeckOwner(carrier));
        patient.ModClip=new ModClip("sleeponfloor",long.MaxValue);
        crew.Add((carrier,id,q.Side));
        return CageIssue.None;
    }

    void PlayerLift(World w,Request q,int b) {
        if(q.Actors.Length!=1 || q.ExpectedOccupant.IsNone || q.ExpectedCarrier.IsNone || !Try(w,q.Actors[0],out int h) || w.Characters.Cold(h)?.IsPlayer!=true) return;
        var id=w.Characters.Cold(b)!.LastingId;
        int i=crew.FindIndex(x=>x.Beast==id && x.Gunner==q.ExpectedOccupant && x.Pad==q.Side);
        if(!TakePassenger(w,i,h,q.Verb=="deck-body"?DeckCondition.Dead:DeckCondition.Unconscious,true))
            Say(w,SaddleText.T("Cannot lift this passenger now.","Сейчас этого пассажира снять нельзя."));
    }
    // Rescue only adapts the lift that the native job/goal has ALREADY assigned to this particular patient.
    // The stock chooser still controls beds, priorities, leadership and diplomacy; never dispatch a patrol to collect bodies.
    internal bool NativeRescue(CarrySystem carry,World w,int h) {
        var t=w.Characters;var c=t.Cold(h)!;
        if(c.Running is not { Task:CharacterTask.PickUp, Row:TaskType.FindAndRescueLeader or TaskType.FindAndRescueIfTheresBeds } run ||
            run.Target!=c.CarryTarget || !Try(w,run.Target,out int n) || t.Cold(n) is not {} body || body.LastingId.IsNone) return true;
        int i=crew.FindIndex(x=>x.Gunner==body.LastingId);if(i<0) return true;
        var row=crew[i];
        if(Condition(body)==DeckCondition.Unconscious && carry.Friendly(c,body) && Handler(w,h,false) && FreeOfOtherHolds(body,row.Beast) &&
            !pendingLanding.ContainsKey(row) && Try(w,w.LastingIds.Find(row.Beast),out int b) && t.Cold(b) is {} bc && HasPack(bc) && Living(bc) && !bc.Medical!.Incapacitated) {
            if(!Alongside(w,h,b)) {
                // The pad itself can be beside an upper ceiling. Ask the normal walker for the carrier's FOOT surface instead.
                var nav=w.Walkability;var at=Pos(w,b);c.LiftTime=-1;
                if(nav.AwaitsMesh(at.X,at.Z)){TaskStart.End(w,h,TaskEnd.Stopped);return false;}
                var feet=nav.SurfacePoint(at,1);var flat=new Vector2(feet.X,feet.Z);ref var hot=ref t.Next[h];
                bool same=c.GoalHeight is float y && MathF.Abs(y-feet.Y)<1 && Vector2.DistanceSquared(hot.Goal,flat)<16;
                if(!nav.IsOnSurface(feet.X,feet.Z,feet.Y) || same && c.PathFailed && (hot.Flags&(ushort)(MoveFlags.NeedPath|MoveFlags.Pending))==0)
                    TaskStart.End(w,h,TaskEnd.Stopped);
                else if(!same || (hot.Flags&(ushort)MoveFlags.AnyPath)==0 && hot.TaskTime<=0) {
                    MovementSystem.AimAt(t,h,feet,c.RunSpeed);hot.TaskTime=1;
                }
                return false;
            }
            if(TakePassenger(w,i,h,DeckCondition.Unconscious,false)){TaskStart.End(w,h,TaskEnd.Done);return false;}
        }
        TaskStart.End(w,h,TaskEnd.Stopped);return false;
    }
    internal bool Assigned(LastingId id)=>!id.IsNone && crew.Exists(row=>row.Gunner==id);
    // A lost deck still owns its patient while waiting for safe ground. The pending marker
    // alone is not a veto: require this exact occupied row, with no other holder.
    bool OwnsPassenger(CharacterCold c) => !c.LastingId.IsNone && c.CarriedBy.IsNone && c.InSomething==HeldState.None &&
        crew.Exists(row=>row.Gunner==c.LastingId && (c.ModHold is not {} hold || hold.By==DeckOwner(row.Beast) ||
            hold.By==LandingHold && (lostPlatform.ContainsKey(row) || MissingOrigin(row))));
    // The engine asks about a wild squad member by member, or once for the parked squad.
    bool Patient(CharacterCold c) => Condition(c)!=DeckCondition.Awake && OwnsPassenger(c);
    bool Patient(World w,CharacterId who) => Try(w,who,out int n) && w.Characters.Cold(n) is {} c && Patient(c);
    bool HasPatients(Meitou.Simulation.Factions.StoredSquad s) =>
        s.Members.Any(m=>Patient(m.Cold)) || s.Dead.Any(m=>Patient(m.Cold));
    // After reload, a saved wild squad is a platoon. IdOf excludes gone and active actors.
    bool Patient(World w,Meitou.Simulation.Saving.SavedMember m) => Assigned(w.LastingIds.IdOf(m)) &&
        (m.Dead || (m.Medical?.Dead ?? m.Source.Medical?.Bools.GetValueOrDefault("dead")==true) ||
         (m.Medical?.Unconscious ?? m.Source.Medical?.Bools.GetValueOrDefault("unconcious")==true));
    // Only bodies with an extant station are protected. A stretcher is not a cage, a live actor or a new squad member.
    public bool Keep(World w,in RemovalAsk ask) {
        if (ask.Kind is RemovalKind.CorpseDecayed or RemovalKind.CorpseUnloaded)
            return Try(w,ask.Character,out int n) && w.Characters.Cold(n) is {} c && OwnsPassenger(c);
        if (ask.Kind==RemovalKind.WildSquadDropped)
            return ask.Stored is {} wild ? HasPatients(wild) : Patient(w,ask.Character);
        if(ask.Kind is not (RemovalKind.PlatoonDespawned or RemovalKind.PlatoonOrphaned) || w.Platoons.Find(ask.Platoon) is not {} p) return false;
        if(p.Stored is {} store && HasPatients(store)) return true;
        if(p.Saved is {} saved && saved.Members.Any(m=>Patient(w,m))) return true;
        return w.Squads.Find(p.SquadId) is {} squad && squad.Members.Any(who=>Patient(w,who));
    }
}

[HarmonyPatch(typeof(CarrySystem),"Lift")]
internal static class SaddleRescueLift {
    static bool Prefix(CarrySystem __instance,World world,int i) => world.SystemOf<Seats>()?.NativeRescue(__instance,world,i) ?? true;
}

// A free whole-body ragdoll would fall out of a moving saddle independently of its owner's stable seat.
// The bed/cage/shoulder and free-body paths remain native. The held animation uses the stock downed clip.
[HarmonyPatch(typeof(RagdollSystem),"Wanted")]
internal static class SaddlePassengerPose {
    internal static bool DownOnDeck(CharacterCold cold) =>
        cold.ModHold is {} hold && DeckWatch.IsStation(hold) &&
        cold.InSomething==HeldState.None && cold.CarriedBy.IsNone && Seats.Condition(cold)!=DeckCondition.Awake;

    static void Postfix(CharacterCold cold,ref RagdollPart __result) {
        if (DownOnDeck(cold)) __result=RagdollPart.None;
    }
}

// Wanted refuses the physical body, but HasRagdoll still reports the race rig. AnimationSystem
// would then freeze the previous layers for that nonexistent body instead of playing our lying clip.
[HarmonyPatch(typeof(RagdollSystem),nameof(RagdollSystem.HasRagdoll))]
internal static class SaddleDownedClip {
    static void Postfix(CharacterCold cold,ref bool __result) {
        if (__result && cold.ModClip is { Name:"sleeponfloor" } && SaddlePassengerPose.DownOnDeck(cold))
            __result=false;
    }
}
