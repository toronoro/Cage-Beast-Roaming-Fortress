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
using Meitou.Data.Gameplay;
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
using Meitou.Simulation.Perception;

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
        Repick();
        Cleanup();
        LandingVeto();
        Console.WriteLine($"PASS {patches.Length} automatic patches; carry link, automatic vs manual attacks, native Choice and TargetScore, fetch queue, stopped holds and landing veto");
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

    // A has gone down. B is vetoed by Choice, C is reachable only by a shot, and D loses
    // to C through the native score hook. Exercise the real patched Consider on an empty map.
    sealed class Restrictions : ICombatEngageFilter, ITargetScoreFilter
    {
        internal CharacterId Refused, Preferred;
        internal int Asked, Scored;
        public bool Allows(World world, in EngageAsk ask)
        {
            if (ask.Kind != EngageKind.Choice) return true;
            Asked++;
            return ask.Target != Refused;
        }
        public float Score(World world, in TargetScoreAsk ask)
        {
            Scored++;
            return ask.Target == Preferred ? 100 : 1;
        }
    }

    static void Repick()
    {
        var consider = AccessTools.Method(typeof(CombatSystem), "Consider");
        var il = PatchProcessor.GetCurrentInstructions(consider);
        var scoped = AccessTools.Method(Mod("DeckRepick"), "Blocked");
        Assert(il.Count(op => op.Calls(scoped)) == 1, "one per-candidate shot gate");
        string[] Calls(IEnumerable<CodeInstruction> body) => body.Where(i => i.operand is System.Reflection.MethodInfo)
            .Select(i => (System.Reflection.MethodInfo)i.operand).Select(m => m.DeclaringType!.Name + "." + m.Name).ToArray();
        var before = Calls(PatchProcessor.GetOriginalInstructions(consider));
        var after = Calls(il);
        Assert(before.Select(x => x == "PursuitSystem.PathImpossible" ? "DeckRepick.Blocked" : x).SequenceEqual(after),
            "preserve every other native check, including leash, allies, Choice and TargetScore");
        Assert(AccessTools.Method(Mod("DeckRepick"), "Prefix").ReturnType == typeof(void), "native ChooseTarget must run");
        var filters = new Restrictions();
        var combat = new CombatSystem([], new(), new(), new(), new());
        using var world = new World(new WorldSettings { Seed = 409, Threads = 1, PublishSnapshots = false },
            new OpenGroundWalkability((_, _) => 0), [filters], new CharacterTable(8));
        var table = world.Characters;
        var actors = new CharacterCold[5];
        var ids = new CharacterId[5];
        var senses = new SenseBlock();
        var entries = (List<SenseEntry>)AccessTools.Field(typeof(SenseBlock), "EntryList").GetValue(senses)!;
        for (int i = 0; i < ids.Length; ++i)
        {
            actors[i] = new CharacterCold { Medical = new MedicalState([]), Faction = i == 0 ? 1 : 2, SquadId = i };
            ids[i] = table.Spawn(new CharacterHot { Position = new Vector3(i * 40, 0, 0) }, actors[i], 0);
            if (i != 0) entries.Add(new SenseEntry { Target = ids[i].Slot, Generation = ids[i].Generation, Seen = true, Tags = SenseTag.Enemy });
        }
        actors[1].Medical!.KnockOut(100);
        filters.Refused = ids[2]; filters.Preferred = ids[3];
        AccessTools.Method(typeof(CharacterTable), "EndTick").Invoke(table, null);
        combat.Schedule(world);
        var q = AccessTools.Inner(typeof(CombatSystem), "Choice");
        object choice = Activator.CreateInstance(q)!;
        void Set(string field, object value) => AccessTools.Field(q, field).SetValue(choice, value);
        Set("Self", ids[0].Slot); Set("Cold", actors[0]); Set("Current", ids[1].Slot); Set("Kind", TargetChoiceKind.Fight);
        Set("Best", -1); Set("BestScore", -100f); Set("Protectee", -1);
        var active = AccessTools.Field(Mod("DeckRepick"), "current");
        var scope = AccessTools.Inner(Mod("DeckRepick"), "Scope");
        var look = new AggroSystem(FactionRelations.Build(Array.Empty<FactionData>()));
        object Scope(SenseBlock? contacts, float range = 500f) => Activator.CreateInstance(scope, world, ids[0].Slot, actors[0], look, contacts, range, 400f)!;
        void Consider(int i)
        {
            object[] input = [world, choice, ids[i].Slot, false];
            consider.Invoke(combat, input);
            choice = input[1];
        }
        actors[0].Ignore(IgnoreKey.Of(ids[3]), 100);
        try
        {
            Consider(3);
            Assert(filters.Asked == 0, "outside deck scope the path is blocked");
            active.SetValue(null, Scope(null));
            Consider(2);
            Assert(filters.Asked == 0, "no ammunition or senses must not fall back to walking");
            active.SetValue(null, Scope(senses, 1f));
            Consider(2);
            Assert(filters.Asked == 0, "reachable on foot but outside crossbow range");
            active.SetValue(null, Scope(senses));
            var seen = entries[1];
            entries[1] = seen with { Generation = seen.Generation + 1 }; Consider(2);
            entries[1] = seen with { Tags = SenseTag.Enemy | SenseTag.Ally }; Consider(2);
            entries[1] = seen with { Seen = false }; Consider(2);
            entries[1] = seen;
            Assert(filters.Asked == 0, "recycled target, ally or stale contact");
            Set("Kind", TargetChoiceKind.Join); Consider(3);
            Assert(filters.Asked == 0, "joining a fight still needs the walking route");
            Set("Kind", TargetChoiceKind.Fight);
            for (int i = 1; i <= 4; i++) Consider(i);
            Assert(filters.Asked == 3 && filters.Scored == 2 && (int)AccessTools.Field(q, "Best").GetValue(choice)! == ids[3].Slot,
                $"Choice and TargetScore: asked {filters.Asked}, scored {filters.Scored}");
            // Same geometry and order, now favour the farther D: a closest-only chooser must fail.
            filters.Preferred = ids[4];
            Set("Best", -1); Set("BestScore", -100f);
            for (int i = 1; i <= 4; i++) Consider(i);
            Assert(filters.Asked == 6 && filters.Scored == 4 && (int)AccessTools.Field(q, "Best").GetValue(choice)! == ids[4].Slot,
                "the stock ranking uses a changed filter score, not just the nearest candidate");
        }
        finally { active.SetValue(null, null); }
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
