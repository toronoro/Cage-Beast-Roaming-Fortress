using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;

namespace CageBeastMobile;
internal sealed partial class Seats
{
    // A claim to TRY returning, not a reserved seat. Only a completed living-KO dismount can create one.
    sealed class ReturnPlace(LastingId beast,LastingId rider,int pad) {
        public readonly LastingId Beast=beast,Rider=rider;
        public readonly int Pad=pad;
        public RunningTask? Walk;
        public long NextWalk;
    }
    readonly List<ReturnPlace> returning=[];
    const float LocalRegroup=600; // Mount at the same Reach as a player. The living beast’s collision hull stops walkers short of its centre.

    static bool OwnSquad(World w,CharacterCold bc,int b,CharacterCold c,int n) =>
        w.Squads.Find(bc.SquadId) is {} troop && CaravanKind(troop.TemplateId) && c.SquadId==troop.Id &&
        !bc.IsPlayer && !c.IsPlayer && c.Faction==bc.Faction && c.Faction==troop.Faction &&
        troop.Members.Contains(w.Characters.IdOf(b)) && troop.Members.Contains(w.Characters.IdOf(n));

    void RememberEscort(World w,int b,int n,(LastingId Beast,LastingId Gunner,int Pad) row) {
        var bc=w.Characters.Cold(b)!;var c=w.Characters.Cold(n)!;
        if(!convoys.Contains(row.Beast) || !OwnSquad(w,bc,b,c,n) || !Living(c) || c.SlaveState==1 ||
            returning.Exists(q=>q.Rider==row.Gunner || q.Beast==row.Beast && q.Pad==row.Pad)) return;
        returning.Add(new(row.Beast,row.Gunner,row.Pad));
    }

    static bool QuietTask(CharacterCold c,CharacterTask task,ReturnPlace q) {
        if(c.InCombat || c.Fleeing || c.OrderQueue.Count!=0 || c.Running?.Source is TaskSource.Order or TaskSource.Job or TaskSource.Reaction) return false;
        // Leave rescue, first aid, combat, looting and specific NPC errands to their actual owners.
        if(c.Running is {} run && !ReferenceEquals(run,q.Walk) && run.Task is not (CharacterTask.Idle or CharacterTask.Wander or CharacterTask.Follow) &&
            !(run.Task==CharacterTask.GoTo && run.Row is TaskType.MoveOnFreeWill or TaskType.Patrol or TaskType.Wanderer or
                TaskType.WanderingTrader or TaskType.TravelToTargetTown or TaskType.TravelToTargetTownFast or TaskType.TravelToTargetPackage)) return false;
        return task is CharacterTask.Idle or CharacterTask.Wander or CharacterTask.Follow or CharacterTask.GoTo;
    }
    static bool Armed(World w,int n,CharacterCold c) => c.Fighter?.Crossbow is {} bow &&
        (bow.InfiniteAmmo || Ammunition.FirstCarried(c.Inventory,bow.Data)>=0 || w.SystemOf<CombatSystem>()?.StateOf(w.Characters.IdOf(n)).Loaded>0);
    static void EndReturnWalk(World w,int n,ReturnPlace q) {
        if(q.Walk!=null && ReferenceEquals(w.Characters.Cold(n)?.Running,q.Walk) && w.Characters.Next[n].Task==(byte)CharacterTask.GoTo)
            TaskStart.End(w,n,TaskEnd.Done);
        q.Walk=null;
    }

    void ReturnEscorts(World w) {
        for(int i=returning.Count-1;i>=0;--i) {
            var q=returning[i];var t=w.Characters;
            bool hasB=Try(w,w.LastingIds.Find(q.Beast),out int b),hasN=Try(w,w.LastingIds.Find(q.Rider),out int n);
            var bc=hasB?t.Cold(b):null;var c=hasN?t.Cold(n):null;
            // Check irreversible changes even while the other actor is parked or before the next walking pulse.
            if(bc!=null && (!Living(bc)||!HasPack(bc)||bc.IsPlayer||!SaddleAge.Allowed(bc)) ||
                c!=null && (!Living(c)||c.IsPlayer||c.SlaveState==1||c.IsImprisoned) ||
                !hasB && GoneFromStorage(w,q.Beast) || !hasN && GoneFromStorage(w,q.Rider) ||
                hasB && hasN && !OwnSquad(w,bc!,b,c!,n) ||
                crew.Exists(r=>r.Gunner==q.Rider || r.Beast==q.Beast && r.Pad==q.Pad)) {
                if(hasN) EndReturnWalk(w,n,q);returning.RemoveAt(i);continue;
            }
            if(!hasN) continue;
            if(!hasB || bc!.Medical!.Incapacitated || !bc.CarriedBy.IsNone || bc.InSomething!=HeldState.None ||
                c!.Medical is not {Incapacitated:false,Prone:false,BothArmsWork:true} || c.WaterState==3 ||
                c.InSomething!=HeldState.None || !c.CarriedBy.IsNone || !c.Carrying.IsNone || c.ModHold!=null || c.DrawAnchor!=null ||
                !QuietTask(c,(CharacterTask)t.Next[n].Task,q)) { EndReturnWalk(w,n,q);continue; }
            if(w.Tick%6!=0) continue;
            var dest=Pos(w,b);float d2=Dist(Pos(w,n),dest);
            var nav=w.Walkability;var from=Pos(w,n);
            if(!Armed(w,n,c) || d2>LocalRegroup*LocalRegroup || nav.AwaitsMesh(dest.X,dest.Z) || nav.AwaitsMesh(from.X,from.Z)) {EndReturnWalk(w,n,q);continue;}
            if(d2<=Reach*Reach && Alongside(w,n,b)) {
                TaskStart.End(w,n,TaskEnd.Stopped);c.Path=[];
                crew.Add((q.Beast,q.Rider,q.Pad));returning.RemoveAt(i);continue;
            }
            // An ordinary, interruptible NPC walk to the FOOT surface; never set the actor's position to cross a gap.
            if(w.Tick<q.NextWalk || w.SystemOf<MovementSystem>()==null) continue;
            var feet=nav.SurfacePoint(dest,1);
            if(!nav.IsOnSurface(feet.X,feet.Z,feet.Y)) continue;
            ref var hot=ref t.Next[n];var flat=new Vector2(feet.X,feet.Z);
            if(q.Walk!=null && ReferenceEquals(c.Running,q.Walk) && hot.Task==(byte)CharacterTask.GoTo &&
                (hot.Flags&(ushort)MoveFlags.AnyPath)!=0 && c.GoalHeight is float y && MathF.Abs(y-feet.Y)<2 && Vector2.DistanceSquared(flat,hot.Goal)<12*12) continue;
            q.NextWalk=w.Tick+(c.PathFailed?90:24);
            if(TaskStart.Walk(w,n,feet,c.RunSpeed,TaskType.MoveOnFreeWill,TaskSource.Goal)==StartResult.Started) q.Walk=c.Running;
        }
    }

    void WriteReturns(BinaryWriter wr) {
        if(returning.Count==0) return;
        wr.Write(0x31544552);wr.Write(returning.Count); // RET1, after DLN1/DLS1 (possibly empty). No new bytes for ordinary saves.
        foreach(var q in returning){wr.Write(q.Beast.Value);wr.Write(q.Rider.Value);wr.Write(q.Pad);}
    }
    void ReadReturns(BinaryReader br) {
        if(br.BaseStream.Position==br.BaseStream.Length) return;
        if(br.ReadInt32()!=0x31544552) throw new InvalidDataException("Invalid escort return extension");
        int count=br.ReadInt32();if((uint)count>10000) throw new InvalidDataException("Invalid escort return count");
        var ids=new HashSet<LastingId>();var pads=new HashSet<(LastingId,int)>();
        for(int i=0;i<count;i++) {var b=new LastingId(br.ReadUInt64());var n=new LastingId(br.ReadUInt64());int pad=br.ReadInt32();
            if(b.IsNone || n.IsNone || b==n || (uint)pad>=7 || !ids.Add(n) || !pads.Add((b,pad))) throw new InvalidDataException("Invalid returning escort");
            returning.Add(new(b,n,pad));}
    }
}
