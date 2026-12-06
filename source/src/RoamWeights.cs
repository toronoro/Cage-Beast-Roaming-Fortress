using System;
using System.Collections.Generic;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Population;
namespace CageBeastMobile;
// Weight the four entries before the native living-count correction, not after it (which would leave their population targets unchanged).
[HarmonyPatch(typeof(PopulationSystem),nameof(PopulationSystem.HomelessWeights))]
internal static class RoamWeights {
 internal static bool Own(string id)=>Seats.CaravanKind(id)||id=="37-CageBeastMobile.mod";
 static bool Prefix(BiomeGroupData group,float populationMultiplier,IReadOnlyList<int> counts,Func<string,bool> usable,int zones,ref float[] __result){var cfg=BalanceOptions.Current;int pct=cfg.Encounters?cfg.Frequency:0;if(pct==100)return true;
 var links=group.HomelessSpawns;bool has=false;for(int i=0;i<links.Count&&!has;i++)has=Own(links[i].Id);if(!has)return true;
 var w=__result=new float[links.Count];int n=PopulationSystem.HomelessCount(group,populationMultiplier);if(n<=0)return false;float sum=0;for(int i=0;i<w.Length;i++){w[i]=Math.Max(0,links[i].V0)*(Own(links[i].Id)?pct*.01f:1f);sum+=w[i];}float k=sum/(n*Math.Max(1,zones));for(int i=0;i<w.Length;i++)w[i]=w[i]>0&&usable(links[i].Id)?MathF.Max(0,w[i]-k*counts[i]):0;return false;}}
