using System;
using System.Reflection;
using HarmonyLib;

using Meitou.Simulation;
using Meitou.Simulation.Items;
namespace CageBeastMobile;
internal static class SaddleAge {
 // Native Age is biological age × 100 in the character window, independent of the life-stage label.
 internal const float Minimum = 1.00f;
 internal static bool Allowed(CharacterCold? c) => c is { RecordId: Entry.Animal, Stats: not null } && float.IsFinite(c.Age) && c.Age >= Minimum;
}
// Right-click and equipment transfer. Never strip a bag already worn or restrict moving cargo into a grid.
[HarmonyPatch(typeof(InventoryCommands), "WearableBy")]
internal static class SaddleWear { static void Postfix(ItemInstance item,CharacterCold? wearer,ref bool __result){if(item.Record==Entry.Bag && !SaddleAge.Allowed(wearer))__result=false;} }
// Dragging a held item into a particular window uses its own refusal path, including a slot swap.
[HarmonyPatch]
internal static class SaddleDrop {
 static readonly Type Held=typeof(InventoryCommands).Assembly.GetType("Meitou.Simulation.Player.HeldItems",true)!;
 static readonly Type Target=Held.GetNestedType("Target",BindingFlags.NonPublic)!;
 static readonly PropertyInfo Section=Target.GetProperty("Section")!,Owner=Target.GetProperty("Owner")!;
 static MethodBase TargetMethod()=>AccessTools.Method(Held,"Refusal");
 static void Postfix(object __0, ItemInstance item,ref string? __result){if(__result==null && item.Record==Entry.Bag && (string?)Section.GetValue(__0)=="backpack_attach" && !SaddleAge.Allowed((CharacterCold?)Owner.GetValue(__0)))__result=SaddleText.T("Requires a Cage Beast of age 100 or higher.","Требуется Cage Beast возраста 100 или старше.");}
}
