using System;using System.Reflection;using HarmonyLib;using Meitou.Data.Save;using Meitou.Simulation.Items;using Meitou.Simulation.Saving;
namespace CageBeastMobile;
internal static class CargoGrid {
 static readonly Action<ItemInstance,Inventory> Replace=AccessTools.PropertySetter(typeof(ItemInstance),nameof(ItemInstance.Contents)).CreateDelegate<Action<ItemInstance,Inventory>>();
 internal static void Prepare(ItemInstance item,int w,int h){if(item.Contents is not {} grid||grid.Width==w&&grid.Height==h)return;if(grid.Items.Count!=0)throw new InvalidOperationException("Cannot resize a materialized cargo inventory.");Replace(item,new Inventory(w,h){StackBonusMinimum=grid.StackBonusMinimum,StackBonusMult=grid.StackBonusMult,Limited=grid.Limited});}}
[HarmonyPatch(typeof(ItemFactory),nameof(ItemFactory.Create))] internal static class NewGrid{static void Postfix(ItemInstance? __result){if(__result!=null&&NomadPanniers.Saddlery(__result.Record)){var (w,h)=BalanceOptions.Current.Size;CargoGrid.Prepare(__result,w,h);}}}
[HarmonyPatch(typeof(SavedKit),"ItemOf")] internal static class LegacyCargo{static void Postfix(SaveItem s,ItemFactory factory,ItemInstance? __result){if(__result?.Contents is not {} g||!NomadPanniers.Saddlery(__result.Record)||s.Contents==null)return;
 // The native loader discards overflow after an unsuccessful auto-add. Grant room for the EXACT saved cells before it loads even the first item.
 int w=g.Width,h=g.Height;foreach(var a in s.Contents){if(factory.Info(a.BaseId) is not {} i)continue;w=Math.Max(w,a.X+Math.Max(1,a.Rotated?i.Height:i.Width));h=Math.Max(h,a.Y+Math.Max(1,a.Rotated?i.Width:i.Height));}CargoGrid.Prepare(__result,w,h);}}
