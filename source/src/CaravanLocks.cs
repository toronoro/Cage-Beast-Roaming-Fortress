using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace CageBeastMobile;
internal sealed partial class Seats
{
    const string CageRecord="1783-gamedata.base";
    // 0.25 has no public movable-fixture API. Publish an owned ID to native lock orders, NOT a building
    // or a free town cage that wardens could select. Nothing is registered once either actor streams out.
    static readonly AccessTools.FieldRef<FixtureRegistry,Dictionary<string,Fixture>> ById=AccessTools.FieldRefAccess<FixtureRegistry,Dictionary<string,Fixture>>("_byId");
    static readonly Action<Fixture,Vector3> SetAt=AccessTools.MethodDelegate<Action<Fixture,Vector3>>(AccessTools.PropertySetter(typeof(Fixture),nameof(Fixture.Position)));
    static readonly Action<Fixture,float> SetFacing=AccessTools.MethodDelegate<Action<Fixture,float>>(AccessTools.PropertySetter(typeof(Fixture),nameof(Fixture.Yaw)));
    FixtureRegistry? registry;
    void BindLock(World w,Seat s,int b,int n,Vector3 at,float yaw) {
        if(!convoys.Contains(s.Beast) || w.Characters.Cold(b)!.IsPlayer) return;
        var reg=w.Fixtures;registry=reg;var id=w.Characters.IdOf(n);var owner=w.Characters.Cold(b)!.Faction;
        if(s.Fixture==null) {
            var data=w.SystemOf<PopulationSystem>()?.Data;if(data?.Db.Find(CageRecord) is not {} record) return;
            var faction=(uint)owner<(uint)data.Factions.Count?data.Factions[owner]:null;
            s.Door??=new LockState{Locked=true,Level=FixtureRegistry.RollLevel(w.Seed,s.Key,faction,record.GetInt("lock level bonus"),false),Hardness=record.GetFloat("hardness")};
            var live=new Fixture{Id=s.Key,Building=s.Key,RecordId=CageRecord,Kind=FixtureKind.Cage,Position=at,Yaw=yaw,Owner=owner,Clips=Clips,Restrains=true,Lock=s.Door,Occupant=id};
            if(!ById(reg).TryAdd(s.Key,live)) return; // Never overwrite an object another owner registered.
            s.Fixture=live;
        }
        s.Fixture.Occupant=id; // A native stream-out/in can reuse the slot between two mod ticks.
        SetAt(s.Fixture,at);SetFacing(s.Fixture,yaw);s.Fixture.Owner=owner;
    }
    void UnbindLock(Seat s) {
        if(s.Fixture!=null && registry!=null && ReferenceEquals(registry.Find(s.Key),s.Fixture)) ById(registry).Remove(s.Key);
        s.Fixture=null; // retain the seat's lock object (including a stopped pick and its next roll)
    }
    static void WriteDoor(BinaryWriter w,LockState? l) {
        w.Write(l!=null);if(l==null)return;
        w.Write(l.Level);w.Write(l.Hardness);w.Write(l.Locked);w.Write(l.Broken);w.Write(l.OwnerBroken);w.Write(l.PickTime);w.Write(l.NextRoll);w.Write(l.Rolls);
    }
    static LockState? ReadDoor(BinaryReader r) {
        if(!r.ReadBoolean()) return null;
        var l=new LockState{Level=r.ReadInt32(),Hardness=r.ReadSingle(),Locked=r.ReadBoolean(),Broken=r.ReadBoolean(),OwnerBroken=r.ReadBoolean(),PickTime=r.ReadSingle(),NextRoll=r.ReadSingle(),Rolls=r.ReadInt32()};
        if(l.Level is <0 or >100 || l.Rolls<0 || !float.IsFinite(l.Hardness) || !float.IsFinite(l.PickTime) || !float.IsFinite(l.NextRoll) || l.PickTime<0 || l.NextRoll<=0) throw new InvalidDataException("Invalid caravan lock");
        return l;
    }
    internal bool CanExitLockedRig(World w,CharacterId id,out Vector3? ground) {
        ground=null;if(!Try(w,id,out int n) || w.Characters.Cold(n) is not {IsPlayer:true,IsImprisoned:true,InWhat:{} key} c || !key.StartsWith(Entry.Owner+":",StringComparison.Ordinal)) return true;
        var s=seats.Find(row=>row.Npc==c.LastingId && row.Key==key && !row.Releasing);
        if(s?.Fixture==null || s.Fixture.Occupant!=id || !ReferenceEquals(w.Fixtures.Find(key),s.Fixture) || s.Door?.EffectivelyLocked!=false ||
            c.Medical?.Incapacitated!=false || !Try(w,w.LastingIds.Find(s.Beast),out int b)) return false;
        float yaw=Yaw(w,b)+MathF.Atan2(SeatLayout.Left(s.Side)?-43:43,(s.Side/2-1)*13);
        if(!landing.TryFind(w,Pos(w,b),yaw,0,out var p)) return false;ground=p;return true;
    }
    internal void LandEscape(World w,CharacterId id,Vector3 ground) {
        var c=w.Characters.Cold(id.Slot)!;var s=seats.Find(row=>row.Npc==c.LastingId && convoys.Contains(row.Beast));
        if(s==null || c.IsImprisoned) return;
        // Native GetOut applied the sentence/crime/slave transition; preserve those results and the worn shackles.
        Release(w,Try(w,w.LastingIds.Find(s.Beast),out int b)?b:-1,id.Slot,s,ground);
    }
}
[HarmonyPatch(typeof(FixtureRegistry),nameof(FixtureRegistry.GetOut))]
internal static class CaravanExitSurface {
    static bool Prefix(World world,CharacterId prisoner,ref bool __result,out Vector3? __state) {
        __state=null;if(world.SystemOf<Seats>()?.CanExitLockedRig(world,prisoner,out __state)!=false) return true;
        __result=false;return false;
    }
    static void Postfix(World world,CharacterId prisoner,bool __result,Vector3? __state) {
        if(__result && __state is Vector3 at) world.SystemOf<Seats>()?.LandEscape(world,prisoner,at);
    }
}
