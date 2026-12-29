// Run against the exact built assembly and its client libraries, never part of the runtime DLL.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using CageBeastMobile;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Gameplay.Ai;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Aggro;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;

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
        var job = AccessTools.Inner(typeof(AggroSystem), "AttackJob");
        var find = AccessTools.Method(typeof(AggroSystem), nameof(AggroSystem.FindFoe));
        var manual = AccessTools.Method(typeof(AggroSystem), "AttackEntryPick");
        Assert(!patches.Contains(find) && !patches.Contains(manual) &&
            PatchProcessor.GetCurrentInstructions(manual).Count(op => op.Calls(find)) == 1, "Attack All uses the native finder");
        var scoped = AccessTools.Method(Mod("DeckAcquire"), "Find");
        foreach (var site in new[] { AccessTools.Method(typeof(AiSystem), "FightPick"), AccessTools.Method(job, "CanRun"), AccessTools.Method(job, "Start") })
        {
            var body = PatchProcessor.GetCurrentInstructions(site);
            Assert(patches.Contains(site) && !body.Any(op => op.Calls(find)) &&
                body.Count(op => op.Calls(scoped)) == (site.DeclaringType == typeof(AiSystem) ? 5 : 1), "scoped automatic finder: " + site.Name);
        }
        var canCarry = AccessTools.Method(typeof(CarrySystem), nameof(CarrySystem.CanCarry));
        var free = PatchProcessor.GetCurrentInstructions(AccessTools.Method(seats, "FreeShoulder"));
        int check = free.FindIndex(op => op.Calls(canCarry));
        Assert(check > 0 && free[check - 1].LoadsConstant(0), "no ordered lift exception for an active fighter");
        Orders();
        Cleanup();
        LandingVeto();
        Console.WriteLine($"PASS {patches.Length} automatic patches; carry link, automatic vs manual attacks, fetch queue, stopped holds and landing veto");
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

    static void LandingVeto()
    {
        var seats = Mod("Seats");
        var mod = (IRemovalVeto)Activator.CreateInstance(seats, new object?[] { (Action<string>)(_ => {}), null })!;
        var crew = (List<(LastingId,LastingId,int)>)AccessTools.Field(seats, "crew").GetValue(mod)!;
        var lost = (Dictionary<(LastingId,LastingId,int),Vector3>)AccessTools.Field(seats, "lostPlatform").GetValue(mod)!;
        var waiting = (CarrierId)AccessTools.Field(seats, "LandingHold").GetValue(null)!;
        var active = AccessTools.Method(seats, "Patient", [typeof(CharacterCold)]);
        var row = (new LastingId(2), new LastingId(3), 4);
        foreach (bool dead in new[] { false, true })
        {
            var squad = new StoredSquad { Name = "Caravan", SquadId = 7 };
            squad.Members.Add(new StoredMember(new CharacterCold(), default, 0, true));
            var actor = new CharacterCold { DiedTick = dead ? 1 : -1, Medical = new MedicalState([]), ModHold = new CharacterHold(waiting) };
            AccessTools.Property(typeof(CharacterCold), "LastingId").SetValue(actor, row.Item2);
            if (!dead) actor.Medical.KnockOut(250);
            (dead ? squad.Dead : squad.Members).Add(new StoredMember(actor, default, 0, false));
            void Verify(bool expected, string reason)
            {
                Assert((bool)active.Invoke(mod, [actor])! == expected, "active: " + reason);
                // The stored branch of Keep reads only the parked members, not a live world.
                var ask = new RemovalAsk(1, CharacterId.None, RemovalKind.WildSquadDropped) { Stored = squad };
                Assert(mod.Keep(null!, ask) == expected, "parked: " + reason);
            }
            crew.Add(row);
            Verify(false, "not a lost deck");
            lost.Add(row, default);
            Verify(true, "awaiting a safe landing");
            actor.ModHold = new CharacterHold(CarrierId.Of("some.other.mod", 0));
            Verify(false, "another mod");
            actor.ModHold = new CharacterHold(waiting);
            actor.CarriedBy = new CharacterId(5, 1);
            Verify(false, "taken to a shoulder");
            actor.CarriedBy = CharacterId.None;
            actor.InSomething = HeldState.Imprisoned;
            Verify(false, "already imprisoned");
            actor.InSomething = HeldState.None;
            crew.Clear(); lost.Clear(); actor.ModHold = null;
            Verify(false, "landed");
        }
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
