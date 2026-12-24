// Synthetic native save regression. Requires an isolated working folder, a reviewed build and matching Meitou libraries.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using CageBeastMobile;
using HarmonyLib;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Modding;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Saving;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Navigation;
using Meitou.Simulation.Population;
using System.Collections;
using Meitou.Data.World;
using Meitou.Simulation.Carrying;
using System.Text.Json;
using Meitou.Simulation.Ragdolls;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Ai;
using Meitou.Data.Gameplay.Ai;

class Casualties
{
    const float X=500, Z=500, Ground=125, Upper=205;
    static void Check(bool ok,string reason) { if(!ok) throw new Exception(reason); }
    static void Main(string[] args) { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); AssemblyLoadContext.Default.LoadFromAssemblyPath(args[0]); Run(args); }
    static Type Seats=>typeof(Entry).Assembly.GetType("CageBeastMobile.Seats")!;
    readonly record struct Floor(float Left,float Back,float Right,float Front,float Y,float Grade=0);
    static Floor Base=>new(-150,-150,150,150,Ground);
    static Floor Full(float y)=>new(-145,-145,145,145,y);
    // Positive X/Z winding; split bridge patches have real matching neighbours on both sides of the seam.
    static NavWorld Scene(Floor[] floors,int split=-1)
    {
        var vs=new List<Vector3>();var polys=new List<int[]>();var ns=new List<int[]>();
        foreach(var f in floors){int i=vs.Count;Vector3 V(float x,float z)=>new(X+x,f.Y+f.Grade*x,Z+z);
            vs.AddRange([V(f.Left,f.Back),V(f.Right,f.Back),V(f.Right,f.Front),V(f.Left,f.Front)]);
            polys.Add([i,i+1,i+2,i+3]);ns.Add([-1,-1,-1,-1]);}
        if(split>=0){ns[split][1]=split+1;ns[split+1][3]=split;}
        return NavWorld.Empty.With(new ZoneNavMesh{ZoneX=32,ZoneZ=32,BoundsMin=Vector2.Zero,BoundsMax=new(4608,4608),
            Vertices=vs.ToArray(),Polygons=polys.ToArray(),Neighbours=ns.ToArray(),Kept=floors.Select(_=>true).ToArray(),Areas=floors.Select(_=>NavArea.Ground).ToArray()});
    }
    static NavWorld House=>Scene([Base,Full(Upper),new(-27,-27,27,27,285)]);
    static NavWorld Gap=>Scene([Base,new(-4,-4,4,4,Upper),new(9,-145,145,145,Upper),new(-145,-145,-9,145,Upper),new(-9,9,9,145,Upper),new(-9,-145,9,-9,Upper)]);
    sealed class Test : IDisposable
    {
        public readonly NavmeshWalkability Nav=new((_,_)=>Ground);public readonly World W;public readonly PopulationData Data;
        public readonly CharacterId B;public readonly CharacterId[] R=new CharacterId[7],P=new CharacterId[6];public readonly LastingId Stable;
        readonly LastingId[] riders,captives;public ITickSystem mod=null!;public Vector3 Feet=>W.Characters.Next[B.Slot].Position;
        public CharacterCold C(CharacterId id)=>W.Characters.Cold(id.Slot)!;public Vector3 AtPos(CharacterId id)=>W.Characters.Next[id.Slot].Position;
        World Table(PopulationData data){var actual=(IWalkability)Activator.CreateInstance(typeof(NavWorld).Assembly.GetType("Meitou.Simulation.Navigation.NavAdapter")!,Nav)!;
            var systems=StandardSystems.Build(data,actual,new StandardSystemOptions{Parts=StandardParts.Population|StandardParts.Combat|StandardParts.Carry|StandardParts.Body,SynchronousPaths=true,Population=new PopulationSettings{Background=false}});
            var active=systems.Systems.AsEnumerable();mod=NewMod();active=active.Append(mod);
             return new World(new WorldSettings{Seed=409,PublishSnapshots=false},actual,active);}
        public Test(PopulationData data,NavWorld mesh,float y,bool playerCaptives=false){Data=data;Set(mesh);W=Table(data);var pop=W.SystemOf<PopulationSystem>()!;
            B=pop.SpawnSandbox(W,Entry.Animal,new(X,Z),true);Stable=W.LastingIds.GetOrGive(B);BodySystem.SetAnimalAge(C(B),1.12f,true);
            Check((bool)AccessTools.Method(typeof(Entry).Assembly.GetType("CageBeastMobile.MarketRules"),"DressCarrier").Invoke(null,[data,C(B)])!,"saddle");
            for(int i=0;i<7;i++) R[i]=pop.SpawnSandbox(W,"1533662-rebirth.mod",new(X,Z),true);
            for(int i=0;i<6;i++) P[i]=pop.SpawnSandbox(W,"510-gamedata.base",new(X,Z),playerCaptives);
            W.Characters.Next[B.Slot].Position=new(X,y,Z);W.Characters.Next[B.Slot].Yaw=0;
            if(C(B).Animation is {} a){a.DrawYaw=0;a.HasDrawYaw=true;}
            riders=R.Select(id=>W.LastingIds.GetOrGive(id)).ToArray();captives=P.Select(id=>W.LastingIds.GetOrGive(id)).ToArray();
            using var m=new MemoryStream();using var q=new BinaryWriter(m);q.Write(0x3142434d);q.Write(6);
            for(int i=0;i<6;i++){q.Write(Stable.Value);q.Write(i);q.Write(captives[i].Value);q.Write(X);q.Write(y);q.Write(Z);q.Write(false);}
            q.Write(0);q.Write(true);q.Write(7);for(int i=0;i<7;i++){q.Write(Stable.Value);q.Write(riders[i].Value);q.Write(i);}
            Reset(m.ToArray());Step(1);Held(7);Cages();}

        public void WriteSlot(string folder, LastingId extra)
        {
            var bytes = Save();
            AccessTools.Method(typeof(CharacterTable),"EndTick").Invoke(W.Characters,null);
            var packet=SaveCapture.Capture(W,Data,new SaveClock(21,12,0),null);
            packet.ModData[Entry.Owner]=Wrap(bytes);
            packet.Write(folder);
            var ids = riders.Prepend(Stable).Concat(captives).Append(extra).Select(id=>id.Value).ToArray();
            File.WriteAllText(folder+".ids", JsonSerializer.Serialize(ids));
            Console.WriteLine($"written {folder}: {string.Join(",",ids)}");
        }

        public Test(PopulationData data,string folder,bool npc)
        {
            Data=data; Set(Scene([Base])); W=Table(data);
            var packet=SaveGame.Load(folder);
            Check(packet.Problems.Count==0, "damaged save: "+string.Join(", ",packet.Problems));
            var ids=JsonSerializer.Deserialize<ulong[]>(File.ReadAllText(folder+".ids"))!.Select(id=>new LastingId(id)).ToArray();
            Stable=ids[0]; riders=ids[1..8]; captives=ids[8..14];
            SaveLoader.Load(W,packet,data,new SaveLoadOptions{Appearances=data.Appearances});
            var chunks=(IDictionary)AccessTools.Method(typeof(IMod).Assembly.GetType("Meitou.Modding.ModSaveFile"),"Read").Invoke(null,[packet.ModData[Entry.Owner]])!;
            Reset((byte[])chunks["seats"]!);
            var veto=(IRemovalVeto)mod;
            if(npc)
            {
                var pop=W.SystemOf<PopulationSystem>()!;
                var p=W.Platoons.All.Single(x=>x.TemplateId=="35-CageBeastMobile.mod");
                var rows=p.Saved!.Members;
                Check(rows.Count==9 && rows.Count(m=>m.Dead || m.Medical?.Dead==true || m.Source.Medical?.Bools.GetValueOrDefault("dead")==true)==2,"expected seven living and two bodies exactly once");
                Check(rows.Count(m=>W.LastingIds.IdOf(m)==riders[1])==1,"one assigned corpse in saved platoon");
                foreach(var kind in new[]{RemovalKind.PlatoonOrphaned,RemovalKind.PlatoonDespawned})
                    Check(veto.Keep(W,new RemovalAsk(W.Tick,CharacterId.None,kind,p.Id)),"saved patient veto "+kind);
                AccessTools.Method(typeof(PopulationSystem),"Activate",[typeof(World),typeof(Platoon)]).Invoke(pop,[W,p]);
            }
            B=W.LastingIds.Find(Stable);
            for(int i=0;i<R.Length;i++)R[i]=W.LastingIds.Find(riders[i]);
            for(int i=0;i<P.Length;i++)P[i]=W.LastingIds.Find(captives[i]);
            var all=ids.Select(W.LastingIds.Find).ToArray();
            Check(!all.Any(id=>id.IsNone) && all.Distinct().Count()==15,"all original identities including unrelated dead");
            Step(300); Held(7); Cages();
            Check(C(R[1]).Medical!.Dead && C(R[4]).Medical!.Unconscious && C(all[^1]).Medical!.Dead,"patient states");
            Check(!veto.Keep(W,new RemovalAsk(W.Tick,all[^1],RemovalKind.CorpseUnloaded)),"unassigned body veto");
            if(!npc){var h=Helper(this); Take(this,1,h,true); Carried(this,1,h,true); Held(6);}
            Console.WriteLine($"PASS {folder}: 15 IDs, 2 dead, 1 KO; no unrelated assignment");
        }
        public void Set(NavWorld mesh)=>AccessTools.Method(typeof(NavmeshWalkability),"SetWorld").Invoke(Nav,[mesh]);
        ITickSystem NewMod(){var pack=Activator.CreateInstance(typeof(Entry).Assembly.GetType("CageBeastMobile.PackPose")!,new object?[]{null});
            return (ITickSystem)Activator.CreateInstance(Seats,new object?[]{(Action<string>)(_=>{}),pack})!;}
        public void Reset(byte[] save){((IModSaveData)mod).Read(new MemoryStream(save));}
        public void RequestLift(string verb,int k,CharacterId helper,LastingId expected,LastingId carrier)=>mod.Inputs(W,[new Request(verb,k,B,[helper]){Tick=W.Tick,ExpectedCarrier=carrier,ExpectedOccupant=expected}]);
        public byte[] Save(){using var m=new MemoryStream();((IModSaveData)mod).Write(m);return m.ToArray();}
        public void Step(long tick){AccessTools.Property(typeof(World),"Tick").SetValue(W,tick);mod.SlowWorld(W);}
        public Rig Rig=>((View)((ISnapshotSource)mod).Publish(W)!).Rigs.Single(v=>v.Stable==Stable);
        public void Held(int n){var d=Rig.Deck;Check(d.Count(p=>!p.Stable.IsNone)==n && R.Count(r=>C(r).ModHold!=null)==n,"wrong occupied deck/holds: expected "+n);
            for(int i=0;i<7;i++)if(!d[i].Stable.IsNone)Check(d[i].Stable==riders[i]&&d[i].Who==R[i],"wrong rider returned to pad "+i);}
        public void Cages(){var rig=Rig;for(int i=0;i<6;i++)Check(captives[i]==rig.Cages[i] && C(P[i]).IsImprisoned && C(P[i]).InWhat==Entry.Owner+":"+Stable+":"+i,"captive changed at "+i);}
        public void Off(int i)=>mod.Inputs(W,[new Request("deck-off",i,B,[R[i]]){Tick=W.Tick,ExpectedCarrier=Stable,ExpectedOccupant=riders[i]}]);
        public void Dispose()=>W.Dispose();
    }
    static byte[] Wrap(byte[] bytes) => (byte[])AccessTools.Method(typeof(Meitou.Modding.IMod).Assembly.GetType("Meitou.Modding.ModSaveFile"),"Write").Invoke(null,[new List<(string Name,byte[] Data)>{("seats",bytes)}])!;
    const string Human="1533662-rebirth.mod";
    static CharacterId Helper(Test t,bool player=true,int? faction=null) {
        var id=t.W.SystemOf<PopulationSystem>()!.SpawnSandbox(t.W,Human,new(X+10,Z),player,faction:faction);
        t.W.Characters.Place(id.Slot,t.Feet+new Vector3(11,0,0),0);return id;
    }
    static void Down(Test t,int k,bool dead) {var c=t.C(t.R[k]);if(dead){c.Medical!.Kill();c.DiedTick=t.W.Tick;}else c.Medical!.KnockOut(250);}
    static void Heal(Test t,CharacterId id){var c=t.C(id);c.Medical!.Heal(new MedicalContext(t.Data.Bodies.Constants,t.Data.BodyOptions,c.Race!));}
    static void Take(Test t,int k,CharacterId h,bool dead,LastingId? expected=null)=>t.RequestLift(dead?"deck-body":"deck-rescue",k,h,expected??t.C(t.R[k]).LastingId,t.Stable);
    static void Carried(Test t,int k,CharacterId rescuer,bool dead){var id=t.R[k];var c=t.C(id);Check(t.Rig.Deck[k].Stable.IsNone && c.ModHold==null && c.ModClip==null && c.CarriedBy==rescuer && t.C(rescuer).Carrying==id && c.Medical!.Dead==dead && (dead || c.Medical.Unconscious) && t.AtPos(id)==t.AtPos(rescuer),"same downed body on shoulder, slot cleared after link");t.Cages();}
    static void Sector(PopulationData data,bool empty)
    {
        using var t=new Test(data,Scene([Base]),Ground,true);var w=t.W;var pop=w.SystemOf<PopulationSystem>()!;int fac=data.FactionIndex("1214-gamedata.base");
        var team=new Squad{Id=w.Squads.NextId(),TemplateId="35-CageBeastMobile.mod",Name="Caravan",Faction=fac,Wild=true,Position=t.Feet,Leader=t.R[0],SpawnSize=9};w.Squads.Add(team);
        var loose=Helper(t,false,fac);var passenger=t.C(t.R[1]).LastingId;var extra=w.LastingIds.GetOrGive(loose);
        foreach(var id in t.R.Prepend(t.B).Append(loose)){var c=t.C(id);w.Squads.Find(c.SquadId)!.Members.Remove(id);c.SquadId=team.Id;c.IsPlayer=false;c.Faction=fac;team.Members.Add(id);}
        Down(t,1,true);Down(t,4,false);t.C(loose).Medical!.Kill();t.C(loose).DiedTick=1;t.Step(2);
        var types=typeof(PopulationSystem);var inner=AccessTools.Inner(types,"SiteState");var state=Activator.CreateInstance(inner,true)!;var states=Array.CreateInstance(inner,1);states.SetValue(state,0);
        AccessTools.Field(types,"_wildStates").SetValue(pop,states);AccessTools.Field(types,"_wildSites").SetValue(pop,new List<WildSite>{new(0,WildKind.Sector,WorldLayout.ZoneOf(X,Z),0,null,fac,[])});
        var siteTeams=(List<int>)AccessTools.Field(inner,"Squads").GetValue(state)!;siteTeams.Add(team.Id);pop.KeepWild=false;
        if(empty)foreach(var id in team.Members){t.C(id).Medical!.Kill();t.C(id).DiedTick=1;}
        var veto=(IRemovalVeto)t.mod;
        Check(veto.Keep(w,new RemovalAsk(w.Tick,t.R[1],RemovalKind.WildSquadDropped)),"passenger veto");
        Check(!veto.Keep(w,new RemovalAsk(w.Tick,loose,RemovalKind.WildSquadDropped)),"bystander veto");
        AccessTools.Method(typeof(CharacterTable),"EndTick").Invoke(w.Characters,null);
        AccessTools.Method(types,"KeepOccupiers").Invoke(pop,[w,0,state]);
        if(empty)
        {
            Check(siteTeams.Contains(team.Id),"no living: native drop, not parked");
            AccessTools.Method(types,"Drop",[typeof(World),inner]).Invoke(pop,[w,state]);
            Check(w.LastingIds.Find(passenger).IsNone && !w.LastingIds.KeptIds().Contains(passenger),"no phantom squad");
            Console.WriteLine("PASS no survivors: stock drop, no persistent phantom");
            return;
        }
        Check(!siteTeams.Contains(team.Id) && w.LastingIds.Find(passenger).IsNone,"sector parked");
        var map=(IDictionary)AccessTools.Field(types,"_keptWild").GetValue(pop)!;var entry=((IList)map[0]!)[0]!;var stored=(StoredSquad)AccessTools.Property(entry.GetType(),"Stored").GetValue(entry)!;
        Check(stored.Dead.Count==2 && stored.Dead.Any(x=>x.Cold.LastingId==passenger),"native dead bin holds both records prior to save");
        Check(stored.Members.Count==7 && w.LastingIds.KeptIds().Contains(passenger),"parked IDs");
        Check(veto.Keep(w,new RemovalAsk(w.Tick,CharacterId.None,RemovalKind.WildSquadDropped){Stored=stored}),"stored veto");
        t.Step(300); t.WriteSlot("wild",extra);
    }
    static void TestWrite(PopulationData data)
    {
        foreach(bool dead in new[]{false,true}){using var t=new Test(data,House,Upper,true);var h=Helper(t);Down(t,2,dead);t.Step(2);var old=t.Rig.Deck[2].Stable;int k=2;
            t.Held(7);var body=t.C(t.R[k]);Check(body.ModClip?.Name=="sleeponfloor" && (RagdollPart)AccessTools.Method(typeof(RagdollSystem),"Wanted").Invoke(null,[body])! ==RagdollPart.None,"anchored body is not a falling ragdoll");
            var before=t.Rig.Deck.Select(x=>x.Stable).ToArray();t.W.Characters.Place(h.Slot,new(X,Ground,Z),0);Take(t,k,h,dead);t.Held(7);Check(!t.Rig.Deck[k].Stable.IsNone && t.C(h).Carrying.IsNone,"refuse through floor");
            t.W.Characters.Place(h.Slot,new(X+70,Upper,Z),0);Take(t,k,h,dead);t.Held(7);
            t.W.Characters.Place(h.Slot,t.Feet+Vector3.UnitX,0);Take(t,k,h,dead,t.C(t.R[3]).LastingId);t.Held(7);
            t.C(h).Carrying=t.P[1];Take(t,k,h,dead);t.Held(7);t.C(h).Carrying=CharacterId.None;
            var weak=Helper(t);var arm=t.C(weak).Medical!.Parts.Single(p=>(p.Template.CollapsePart&4)!=0);arm.Flesh=-200;Check(!CarrySystem.LeftArmUsable(t.C(weak).Medical!),"left arm disabled");Take(t,k,weak,dead);t.Held(7);Check(t.C(weak).Carrying.IsNone,"no usable left arm");
            t.C(h).Medical!.KnockOut(30);Take(t,k,h,dead);t.Held(7);Heal(t,h);
            if(!dead){t.Off(k);t.Held(7);Heal(t,t.R[k]);Take(t,k,h,false);t.Step(3);t.Held(7);Check(body.ModClip?.Name!="sleeponfloor" && t.C(h).Carrying.IsNone,"wake cancels old click");Down(t,k,true);Take(t,k,h,false);t.Held(7); // stale patient click after death
                // New living case, without healing the dead body.
                Down(t,4,false);t.Step(4);k=4;}
            Take(t,k,h,dead);Carried(t,k,h,dead);Take(t,k,Helper(t),dead);Carried(t,k,h,dead);t.Held(6);
            Check(before.Where((id,i)=>i!=k).SequenceEqual(t.Rig.Deck.Where((q,i)=>i!=k).Select(q=>q.Stable)),"remaining six pad identities");
            Console.WriteLine("PASS player "+(dead?"corpse":"unconscious")+": same body to shoulder; range/layer, occupied shoulder, unconscious rescuer, stale row, wake/death race and duplicate click.");}
        foreach(bool unloaded in new[]{false,true}){using var t=new Test(data,Scene([Base]),Ground,true);Down(t,3,true);var loose=Helper(t);var sid=t.W.LastingIds.GetOrGive(loose);t.C(loose).Medical!.Kill();t.C(loose).DiedTick=t.W.Tick;
            t.Step(unloaded?3:BodySystem.CorpseTicksOf(t.W)+10);if(unloaded)t.W.RequestedZones=[];t.W.SystemOf<BodySystem>()!.SlowWorld(t.W);t.Held(7);Check(t.C(t.R[3]).Medical!.Dead && t.W.LastingIds.Find(sid).IsNone,"veto only the occupied corpse, same zone or expiry");
            t.W.RequestedZones=null;var h=Helper(t);var rid=t.C(t.R[3]).LastingId;Take(t,3,h,true);Carried(t,3,h,true);Check(t.W.SystemOf<CarrySystem>()!.LetGo(t.W,h.Slot),"set down original corpse");t.W.RequestedZones=[];t.W.SystemOf<BodySystem>()!.SlowWorld(t.W);Check(t.W.LastingIds.Find(rid).IsNone,"protection ends on pickup");Console.WriteLine("PASS native removal: "+(unloaded?"unloaded zone":"over twelve in-game hours")+" only while occupying a pad.");}
        using(var t=new Test(data,Scene([Base]),Ground,true))
        {
            Down(t,1,true);Down(t,4,false);var id=t.C(t.R[1]).LastingId;t.C(t.R[1]).Name="One original";var stock=t.C(t.R[1]).Inventory!.All().Select(x=>x.Record).Order().ToArray();t.Step(2);
            var stranger=Helper(t);var other=t.W.LastingIds.GetOrGive(stranger);t.C(stranger).Name="One original";t.C(stranger).Medical!.Kill();t.C(stranger).DiedTick=t.W.Tick;
            AccessTools.Method(typeof(SquadManagement),"BuryDead",[typeof(World),typeof(GameDatabase),typeof(bool)]).Invoke(null,[t.W,data.Db,false]);
            t.WriteSlot("player",other);
        }
        Sector(data,true); Sector(data,false);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string[] a)
    {
        ModList.UseModsCfg(a[2]);var order=LoadOrder.FromInstall(GameInstall.Open(a[1]));var db=GameDatabase.Load(order);Check(db.NotLoaded.Count==0 && db.Issues.All(issue=>!issue.IsProblem && issue.Kind==GameDataIssueKind.RecordAlreadyDefined),"unexpected load issues: "+string.Join(";",db.Issues.Take(3)));
        var data=PopulationData.Create(db,[],new GeneratedAppearances(db,a[1]));
        new Harmony("local.casualties.regression").PatchAll(typeof(Entry).Assembly);
        if(a[3]=="write")TestWrite(data);
        else {using var player=new Test(data,"player",false);using var wild=new Test(data,"wild",true);}
    }
}
