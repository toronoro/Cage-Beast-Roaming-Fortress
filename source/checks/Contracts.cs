// Run against the exact built assembly and its client libraries, never part of the runtime DLL.
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using CageBeastMobile;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Gameplay.Ai;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Combat;

internal static class Contracts
{
    static void Assert(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    static void Main(string[] args)
    {
        AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args.Single()));
        Run();
    }

    static Type Mod(string name) => typeof(Entry).Assembly.GetType("CageBeastMobile." + name, true)!;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var seats = Mod("Seats");
        AccessTools.Method(seats, "CheckCarryLink").Invoke(null, null);
        var link = (Delegate)AccessTools.Field(seats, "Shoulder").GetValue(null)!;
        Assert(!link.Method.IsStatic && link.Method.DeclaringType == typeof(CarrySystem) && link.Method.Name == "Link", "carry instance link");
        var harmony = new Harmony("local.cagebeast.contracts");
        harmony.PatchAll(typeof(Entry).Assembly);
        foreach (string name in new[] { "DeckLane", "DeckWatch", "MercCaptives", "CargoGrid", "SaddleDrop" })
            RuntimeHelpers.RunClassConstructor(Mod(name).TypeHandle);
        var content = typeof(ModContext).Assembly.GetType("Meitou.Game.Rendering.Characters.CharacterContent", true)!;
        var fetch = content.GetMethod("Fetched", [typeof(CharacterAppearance), typeof(bool), typeof(bool)]);
        Assert(fetch is { IsStatic: false } && fetch.ReturnType == typeof(bool) && fetch.GetParameters()[1].Name == "urgent", "character queue");
        var patches = harmony.GetPatchedMethods().ToArray();
        foreach (string method in new[] { "Engage", "CanEngage", "ChooseTarget" })
            Assert(patches.Contains(AccessTools.Method(typeof(CombatSystem), method)), "combat patch " + method);
        Assert(!patches.Any(m => m.Name == "PathImpossible"), "shared path check must remain native");
        Orders();
        Cleanup();
        Console.WriteLine($"PASS {patches.Length} automatic patches; carry link, deck guards, fetch queue and stopped holds");
    }

    static void Orders()
    {
        var type = Mod("DeckStart");
        var enter = AccessTools.Method(type, "Prefix");
        var leave = AccessTools.Method(type, "Finalizer");
        var active = AccessTools.Field(type, "current");
        var self = new CharacterId(0, 1);
        var order = new AttackOrder([self], new CharacterId(1, 1)) { Tick = 1, Source = TaskSource.Goal };
        // The prefix only forwards the world reference. No live world is needed for this scope test.
        object?[] outer = [null, self, order, null];
        enter.Invoke(null, outer);
        Assert(active.GetValue(null) != null, "automatic attack context");
        foreach (var other in new[] { order with { Picked = true }, order with { Defensive = true },
            order with { Unprovoked = true }, order with { Source = TaskSource.Order }, order with { Row = TaskType.JobMedic } })
        {
            object?[] nested = [null, self, other, null];
            enter.Invoke(null, nested);
            Assert(active.GetValue(null) == null, "unrelated order");
            leave.Invoke(null, [nested[3]]);
            Assert(active.GetValue(null) != null, "restore outer order");
        }
        leave.Invoke(null, [outer[3]]);
        Assert(active.GetValue(null) == null, "end attack scope");
    }

    static void Cleanup()
    {
        var stopped = typeof(World).Assembly.GetType("Meitou.Simulation.Carriers.StoppedModHolds", true)!;
        var drop = AccessTools.Method(stopped, "Drop");
        var station = AccessTools.Method(Mod("DeckWatch"), "IsStation");
        var waiting = (CarrierId)AccessTools.Field(Mod("Seats"), "LandingHold").GetValue(null)!;
        var owner = CarrierId.OwnerOf(Entry.Owner);
        foreach (var (id, combat, release) in new[] { (CarrierId.Of(Entry.Owner, 7), true, true),
            (waiting, false, true), (CarrierId.Of("some.other.mod", 7), false, false) })
        {
            var hold = new CharacterHold(id);
            Assert((bool)station.Invoke(null, [hold])! == combat, "combat station classification");
            var actor = new CharacterCold { ModHold = hold, ModClip = new ModClip("sitting idle", long.MaxValue) };
            object?[] args = [actor, owner, false];
            Assert((bool)drop.Invoke(null, args)! == release && (bool)args[2]! == release, "ownership of stopped hold");
            Assert((actor.ModHold == null) == release && (actor.ModClip == null) == release, "native emergency cleanup");
        }
    }
}
