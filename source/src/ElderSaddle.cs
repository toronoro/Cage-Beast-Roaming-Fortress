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
 // 0.26: Refusal(Target, ItemInstance); 0.27: Refusal(World, HeldItem, Target).
 // 0.33 adds ItemOwner into. The target and held item keep their positions.
 // Resolve once. An unknown signature must fail initialization, not silently lose the age gate.
 static readonly Type HeldItemType=Held.Assembly.GetType("Meitou.Simulation.Items.HeldItem",true)!;
 static readonly PropertyInfo Item=HeldItemType.GetProperty("Item")!;
 static MethodBase TargetMethod() {
  var method=AccessTools.Method(Held,"Refusal");
  var args=method.GetParameters();
  if (method.ReturnType!=typeof(string)) throw new MissingMethodException("Unsupported HeldItems.Refusal: "+method);
  if (args.Length==2 && args[0].ParameterType==Target && args[1].ParameterType==typeof(ItemInstance)) return method;
  bool knownShape=args.Length==3 || (args.Length==4 &&
      args[3].ParameterType==Held.Assembly.GetType("Meitou.Simulation.Items.ItemOwner",true));
  if (knownShape && args[0].ParameterType==typeof(World) && args[1].ParameterType==HeldItemType &&
      args[2].ParameterType==Target && Item?.PropertyType==typeof(ItemInstance)) return method;
  throw new MissingMethodException("Unsupported HeldItems.Refusal: "+method);
 }
 static void Postfix(object[] __args,ref string? __result) {
  if (__result!=null) return;
  var target=__args.Length==2 ? __args[0] : __args[2];
  if ((string?)Section.GetValue(target)!="backpack_attach") return;
  var item=(ItemInstance)(__args.Length==2 ? __args[1] : Item.GetValue(__args[1])!);
  if (item.Record==Entry.Bag && !SaddleAge.Allowed((CharacterCold?)Owner.GetValue(target)))
   __result=SaddleText.T("Requires a Cage Beast of age 100 or higher.","Требуется Cage Beast возраста 100 или старше.");
 }
}
