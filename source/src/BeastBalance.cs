using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
namespace CageBeastMobile;
internal static class BeastBalance {
    const string Key=Entry.Owner+".species"; internal const string Race="42068-small_changes_otto.mod";
    internal static readonly float FirstElder=MathF.BitIncrement(AnimalData.GrowUntil);
    internal static bool AtStalledAge(CharacterCold c,float age)=>age==AnimalData.GrowUntil && c is {RecordId:Entry.Animal,Animal:not null,DiedTick:<0,Medical:{Dead:false}};
    internal static void Apply(CharacterStats s){var cfg=BalanceOptions.Current;if(!float.IsFinite(s.Scale)||s.Scale<0)return;
        foreach(var stat in StatsInfo.RecordStats){int pct=stat==StatsEnumerated.Toughness?cfg.Toughness:cfg.Skills;float trained=s.Stored(stat);
            float off=pct==100?0:MathF.Min(trained*pct/100f,100f/MathF.Max(1,s.Scale))-trained;
            if(off==0)s.Modifiers.Remove(Key,stat);else s.Modifiers.Set(Key,stat,off);}}
    // Save native units so loading under another setting (or without the code mod) never rescales a wound twice.
    internal static readonly ConditionalWeakTable<MedicalState,object> Bound=new();
    internal static void Health(MedicalState m,RaceData race){Bound.GetValue(m,_=>new object());int pct=BalanceOptions.Current.Health;
        foreach(var p in m.Parts){if(p.Limb!=LimbState.Original)continue;var origin=race.Anatomy.FirstOrDefault(a=>a.Part.StringId==p.Template.StringId).BaseHp;if(origin<=0)continue;
            float size=p.BodyScale*p.HpMultiplier;if(size<=0)continue;float basis=pct==100?origin:MathF.Min(origin*pct*.01f,1000f/size);
            if(Math.Abs(basis-p.BaseHp)<.0001f||p.BaseHp<=0)continue;float ratio=basis/p.BaseHp;p.BaseHp=basis;Scale(p,ratio);}}
    internal static void Scale(HealthPart p,float r){p.Flesh*=r;p.Stun*=r;p.Bandage*=r;p.Rig*=r;p.Wear*=r;}
    internal static void Refresh(World w){var t=w.Characters;for(int i=0;i<t.HighWater;i++)if(t.Next[i].Alive&&t.Cold(i) is {RecordId:Entry.Animal,Stats:{} s,Medical:{} m,Race:{} race} c){if(AtStalledAge(c,s.Scale))BodySystem.SetAnimalAge(c,FirstElder);Apply(s);Health(m,race);}}
}
[HarmonyPatch(typeof(BodyFactory),nameof(BodyFactory.Create))] internal static class BeastBorn{static void Postfix(GameRecord? character,(RaceData Race,CharacterStats Stats,MedicalState Medical) __result){if(character?.StringId==Entry.Animal){BeastBalance.Apply(__result.Stats);BeastBalance.Health(__result.Medical,__result.Race);}}}
[HarmonyPatch(typeof(BodySystem),nameof(BodySystem.SetAnimalAge))] internal static class BeastGrowth{static void Prefix(CharacterCold cold,ref float age){if(BeastBalance.AtStalledAge(cold,age))age=BeastBalance.FirstElder;}static void Postfix(CharacterCold cold,bool __result){if(__result&&cold is {RecordId:Entry.Animal,Stats:{} s,Race:{} r,Medical:{} m}){BeastBalance.Health(m,r);}}}
[HarmonyPatch] internal static class LoadedBalance{static MethodBase TargetMethod()=>AccessTools.Method(typeof(BodyFactory).Assembly.GetType("Meitou.Simulation.Bodies.CharacterAssembly",true),"AttachSaved");static void Postfix(CharacterCold cold,GameRecord? record,MedicalState medical,CharacterStats stats,RaceData race){if(record?.StringId!=Entry.Animal)return;
    // The pre-balance version stored triple-sized flesh and blood. Detect the old scale only where the original limits prove it.
    float cap=race.MinBlood+(race.MaxBlood-race.MinBlood)*medical.ScaleK*medical.ScaleZ;
    if(!BalanceSave.Marked.TryGetValue(medical,out _) && (medical.Parts.Any(p=>p.Flesh>p.MaxHp*1.03f)||medical.Blood>cap*1.03f)){foreach(var p in medical.Parts)BeastBalance.Scale(p,1f/3f);medical.Blood/=3;}
    BeastBalance.Apply(stats);BeastBalance.Health(medical,race);}}
[HarmonyPatch] internal static class BalanceSave {
 internal const string Tag="cb32 native hp";internal static readonly ConditionalWeakTable<MedicalState,object> Marked=new();
 static MethodBase TargetMethod()=>typeof(MedicalState).GetMethods().Single(x=>x.Name=="WriteSave"&&x.GetParameters().Length==4);
 static void Postfix(MedicalState __instance,IDictionary<string,float> floats,IDictionary<string,bool> bools){if(!BeastBalance.Bound.TryGetValue(__instance,out _))return;bools[Tag]=true;for(int i=0;i<__instance.Parts.Count;i++){var p=__instance.Parts[i];if(p.Limb!=LimbState.Original||p.BaseHp<=0)continue;float f=200f/p.BaseHp;if(f==1)continue;foreach(var k in new[]{"flesh","stun","bandage","rig","wear"})floats[k+i]*=f;}}}
[HarmonyPatch] internal static class BalanceLoad{static MethodBase TargetMethod()=>typeof(MedicalState).GetMethods().Single(x=>x.Name=="ReadSave"&&x.GetParameters().Length==6);static void Postfix(IReadOnlyDictionary<string,bool> bools,MedicalState __result){if(bools.ContainsKey(BalanceSave.Tag))BalanceSave.Marked.GetValue(__result,_=>new object());}}
