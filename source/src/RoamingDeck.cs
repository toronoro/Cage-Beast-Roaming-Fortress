using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Data;
using Meitou.Data.Fcs;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation.Player;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Population;

namespace CageBeastMobile;
internal sealed partial class Seats
{
    internal const string Merc="35-CageBeastMobile.mod", Noble="36-CageBeastMobile.mod", Hunter="96172-rebirth.mod";
    internal static bool CaravanKind(string? template) => template is Caravan or Merc or Noble;
    internal static bool DeckMember(string template,string? record,int role) => template==Noble && role==(int)SquadRole.Leader && record==Hunter || role==(int)SquadRole.Squad2 && record==(template switch { Caravan=>"95765-rebirth.mod", Merc=>"1227-gamedata.base", Noble=>"51743-Dialogue.mod", _=>"" });
    void SeatNewEscort(World w,PopulationSystem pop,Squad squad,LastingId beast)
    {
        int pad=0;
        foreach(var id in squad.Members.OrderBy(id=>id==squad.Leader?0:1)){
            if(!Try(w,id,out int i)||w.Characters.Cold(i) is not {} c||!DeckMember(squad.TemplateId,c.RecordId,c.Role)||!Living(c))continue;
            var lasting=w.LastingIds.GetOrGive(id); if(lasting.IsNone || pad>=7)continue;
            // Only freshly generated military kit. A returning squad, a dismounted rider and a looted NPC never come here.
            if(!PrepareArcher(pop,c)){log("Cage deck: fresh archer lacks usable bow/bolts: "+c.RecordId);continue;}
            int k = pad++; // Alternate port and starboard on a partially filled deck.
            crew.Add((beast,lasting,k==0 ? 0 : (k+1)/2 + (k%2==0 ? 3 : 0)));
        }
    }
    static bool PrepareArcher(PopulationSystem pop,CharacterCold c)
    {
        if(c.Inventory is not {} inv || c.Stats is not {} stats)return false;
        bool hunter=c.RecordId==Hunter;string bow=hunter?"66290-Newwworld.mod":Bow, bolts=hunter?"96000-Newwworld.mod":Ammo;
        if(c.Fighter?.Crossbow?.Data.StringId!=bow){var item=pop.Data.Items.Create(bow,1,hunter ? .85f : .55f);if(item==null)return false;
            inv.Items.RemoveAll(v=>v.Section=="back");if(!InventoryCommands.TryEquip(inv,item,c))return false;}
        if(!inv.All().Any(i=>i.Record==bolts&&i.Charges>0)){var stack=pop.Data.Items.Create(bolts);if(stack==null||!inv.Add(stack))return false;}
        stats[StatsEnumerated.Crossbows]=Math.Max(stats[StatsEnumerated.Crossbows],35);stats[StatsEnumerated.Perception]=Math.Max(stats[StatsEnumerated.Perception],30);
        c.Orders|=CharacterOrders.Ranged; CharacterRefresh.Refresh(pop.Data,c,CharacterRefreshKind.Equipment);
        return c.Fighter?.Crossbow?.Data.StringId==bow && Ammunition.FirstCarried(inv,c.Fighter.Crossbow.Data)>=0;
    }
}

// The population normally gives every member its squad faction. Roll the actual captive records against live diplomacy at materialization, before bodies, looks or IDs exist.
[HarmonyPatch(typeof(PopulationSystem),"SpawnSquad")]
internal static class MercCaptives
{
    static readonly string[] Pool=["50518-rebirth.mod","41587-rebirth.mod","42035-rebirth.mod"];
    internal static bool CaptiveMember(string? id,int role)=>role==(int)SquadRole.Squad1 && id is not (null or "1292-gamedata.base" or Entry.Animal);
    internal sealed record Candidate(string Record,string Faction);
    static readonly ConditionalWeakTable<GameDatabase,Candidate[]> Pools=new();
    static Candidate[] Candidates(GameDatabase db){var seen=new HashSet<Candidate>();
        foreach(string template in db.OfType(FcsRecordType.BiomeGroup).SelectMany(g=>g.GetReferences("homeless spawns")).Select(r=>r.TargetStringId).Distinct()){
            if(Seats.CaravanKind(template)||db.Find(template) is not {Type:FcsRecordType.SquadTemplate} squad || squad.GetReferences("faction").FirstOrDefault().TargetStringId is not {} faction)continue;
            // SpawnMember assigns the SQUAD faction. Do not assume all drifters of the same character record are enemies.
            foreach(var row in squad.GetReferences("squad").Concat(squad.GetReferences("squad2"))){var c=db.Find(row.TargetStringId);
                if(c is {Type:FcsRecordType.Character} && !UniqueCharacters.IsUnique(c) && !c.GetBool("starts enslaved") && !c.GetBool("slave") &&
                    c.StringId is not ("1292-gamedata.base" or "1289-gamedata.base") && c.StringId!=Seats.Hunter)seen.Add(new(c.StringId,faction));}}
        foreach(string id in Pool)if(db.Find(id) is {} c && !UniqueCharacters.IsUnique(c) && c.GetReferences("faction").FirstOrDefault().TargetStringId is {} f)seen.Add(new(id,f));
        return seen.OrderBy(x=>x.Faction,StringComparer.Ordinal).ThenBy(x=>x.Record,StringComparer.Ordinal).ToArray();}
    internal static Candidate[] Enemies(PopulationData d,int guild)=>Pools.GetValue(d.Db,Candidates).Where(x=>{int f=d.FactionIndex(x.Faction);return f>=0 && d.Relations.IsHostile(f,guild) && !d.Relations.Coexists(f,guild);}).ToArray();
    static readonly Type Built=AccessTools.Inner(typeof(PopulationSystem),"BuiltSquad"), Member=AccessTools.Inner(typeof(PopulationSystem),"BuiltMember");
    static readonly PropertyInfo Plan=Built.GetProperty("Plan")!, Members=Built.GetProperty("Members")!, Who=Member.GetProperty("Plan")!;
    internal static readonly ConditionalWeakTable<object,Candidate> Chosen=new();
    static void Prefix(PopulationSystem __instance,World world,object built){if(((SquadPlan)Plan.GetValue(built)!).Template.Id!=Seats.Merc)return;
        var data=__instance.Data;var allowed=Enemies(data,data.FactionIndex("1214-gamedata.base"));var rows=(IList)Members.GetValue(built)!;
        for(int i=rows.Count-1;i>=0;i--){var m=(MemberPlan)Who.GetValue(rows[i])!;if(Array.IndexOf(Pool,m.RecordId)<0||m.Role!=SquadRole.Squad1)continue;
            if(allowed.Length==0){rows.RemoveAt(i);continue;} // Never replace enemies with neutrals when nobody qualifies.
            ulong key=Rng.Hash(world.Seed,unchecked((ulong)world.Tick)^Rng.Key(world.Characters.PeekNextId()),RngPurpose.Spawn,(ulong)i);
            var x=allowed[Rng.Int(key,allowed.Length)];var look=data.Appearances?.Create(x.Record,x.Faction,(int)(key&int.MaxValue),Seats.Merc);
            var member=Activator.CreateInstance(Member,m with{RecordId=x.Record},look)!;
            Chosen.Add(member,x);rows[i]=member;
        }
    }
}
[HarmonyPatch(typeof(PopulationSystem),"SpawnMember")]
internal static class CaptiveOrigin
{
    static void Postfix(PopulationSystem __instance,World world,Squad squad,object member,CharacterId __result){
        if(squad.TemplateId==Seats.Merc && MercCaptives.Chosen.TryGetValue(member,out var x) && world.Characters.Cold(__result.Slot) is {} c)c.Faction=__instance.Data.FactionIndex(x.Faction);
    }
}
