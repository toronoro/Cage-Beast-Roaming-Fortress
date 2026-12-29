using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using HarmonyLib;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Aggro;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Perception;
using Meitou.Simulation.Player;
using Meitou.Simulation.Ragdolls;

namespace CageBeastMobile;

// 0.25.0 supplies AttackEnemies to an idle player via a job or their own HOLD toggle.
// Offer the same goal for a deck archer. Never change Orders, a job list, or the beast's target.
[HarmonyPatch(typeof(AiSystem), "HoldGoalOf")]
internal static class DeckWatch
{
    static readonly AiGoal Goal = (AiGoal)AccessTools.Field(typeof(AiSystem), "HoldAttackGoal").GetValue(null)!;
    static readonly uint Owner = CarrierId.OwnerOf(Entry.Owner);
    internal static bool IsStation(CharacterHold hold) => hold.By.Owner == Owner && hold.By.Number != 0;
    internal static bool OnDeck(CharacterCold? c) => c is { Animal:null, IsImprisoned:false,
        CarriedBy.IsNone:true, InSomething:HeldState.None, ModHold:{} h, Fighter:{IsAnimal:false, Crossbow:not null} } && IsStation(h);
    internal static bool StandingOrder(CharacterOrders orders, bool fighting) =>
        (orders & (CharacterOrders.Ranged | CharacterOrders.Passive)) == CharacterOrders.Ranged &&
        ((orders & CharacterOrders.Sneak) == 0 || fighting);
    static void Postfix(CharacterCold cold, AiMind mind, ref AiGoal? __result)
    {
        if (__result is null && OnDeck(cold) && StandingOrder(cold.Orders,cold.InCombat) &&
            !mind.RaceGoals.Any(g => g.Task.Type == TaskType.AttackEnemies)) __result = Goal;
    }

    internal static bool HostileContact(in SenseEntry e, int generation) => e.Now && e.Generation == generation &&
        (e.Tags & (SenseTag.Enemy | SenseTag.Ally | SenseTag.Neutral | SenseTag.Imprisoned | SenseTag.Ko)) == SenseTag.Enemy;
    internal static bool InReach(Vector3 from, Vector3 to, float range) => range > 0 && RangedFormulas.InRange(
        Vector3.DistanceSquared(from,to),range,RangedFormulas.HeightFactor(from.Y + RangedTuning.BarrelHeight,to.Y));
    // All reads are published/previous tick. No global targets, no per-world or per-seat cache to restore.
    internal static CharacterId Pick(World world, int slot, CharacterCold c, AggroSystem look, CombatSystem combat, int prefer = -1)
    {
        if (!look.Settings.AttackOnSight || look.SensesOf(slot) is not {} senses || !look.Relations.Contains(c.Faction)) return CharacterId.None;
        var table=world.Characters;
        return Select(table,slot,c,senses.Entries,combat.StateOf(table.IdOf(slot)),prefer,
            owner => AggroSystem.IsEnemy(look.Relations,c.Faction,owner),
            (t,from,at,velocity,range,speed) => DeckLane.Clear(combat,world,slot,t,from,at,velocity,c.Faction,speed));
    }

    internal static bool TryShot(CharacterCold c, in CombatSlot state, out float range, out float speed)
    {
        range = speed = 0;
        if (!StandingOrder(c.Orders,c.InCombat) || c.SlaveState==1 || c.Fleeing || c.WaterState==3 ||
            c.Medical is not { Incapacitated:false, Prone:false, BothArmsWork:true } || c.Fighter?.Crossbow is not {} bow) return false;
        int carried = state.Loaded > 0 ? -1 : Ammunition.FirstCarried(c.Inventory,bow.Data);
        if (state.Loaded<=0 && !bow.InfiniteAmmo && carried<0) return false;
        var kind=state.Loaded>0 ? state.LoadedKind : bow.Data.KindAt(Math.Max(0,carried));
        range=bow.Stats.Range*(kind?.RangeMult??1);
        speed=bow.Stats.ShotSpeed*(kind?.SpeedMult??1);
        return range > 0;
    }

    internal static bool CanTarget(CharacterCold c, CharacterCold other) =>
        other is { Medical.Incapacitated:false, IsImprisoned:false, CarriedBy.IsNone:true } &&
        !(c.IsPlayer && other.IsPlayer) && other.Faction!=c.Faction && other.WaterState!=3;

    internal static CharacterId Select(CharacterTable table,int slot,CharacterCold c,System.Collections.Generic.IReadOnlyList<SenseEntry> contacts,
        CombatSlot state,int prefer,Func<int,bool> hostileOwner,Func<int,Vector3,Vector3,Vector3,float,float,bool> clear)
    {
        if (!TryShot(c, state, out float range, out float speed)) return CharacterId.None;
        var prev=table.Previous;
        var from=prev[slot].Position; float best=float.PositiveInfinity; var pick=CharacterId.None;
        foreach (var e in contacts)
        {
            int t=e.Target;
            if (t==slot || (uint)t>=(uint)prev.Length || !prev[t].Alive || !HostileContact(e,prev[t].Generation)) continue;
            var other=table.Cold(t);
            if (other is null || !CanTarget(c,other) || other.SlaveState==1 && !hostileOwner(other.SlaveOwner)) continue;
            var id=new CharacterId(t,e.Generation); var at=prev[t].Position;
            // From this station the bolt needs a clear lane, not a walking route to the target.
            if (!InReach(from,at,range)) continue;
            float d=Vector3.DistanceSquared(from,at);
            if (t!=prefer && (d>best || d==best && t>=pick.Slot)) continue;
            if (!clear(t,from,at,prev[t].Velocity,range,speed)) continue;
            if (t==prefer) return id;
            best=d; pick=id;
        }
        return pick;
    }
}

// Attack All also calls FindFoe, but checks the walking route independently. Leave the shared
// finder alone; only the automatic goal and job may replace it with a search for a clear shot.
[HarmonyPatch]
internal static class DeckAcquire
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(AiSystem), "FightPick");
        var job = AccessTools.Inner(typeof(AggroSystem), "AttackJob");
        yield return AccessTools.Method(job, "CanRun");
        yield return AccessTools.Method(job, "Start");
    }

    static CharacterId Find(AggroSystem aggro, World world, int slot, AggroSystem.FoeFinder finder, IReadOnlyDictionary<int, int>? pending)
    {
        if (finder == AggroSystem.FoeFinder.Enemies && (uint)slot < (uint)world.Characters.HighWater &&
            world.Characters.Cold(slot) is {} cold && DeckWatch.OnDeck(cold) && Orders.RangedMode(cold) &&
            world.SystemOf<CombatSystem>() is {} combat)
            return DeckWatch.Pick(world,slot,cold,aggro,combat);
        return aggro.FindFoe(world,slot,finder,pending);
    }

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var find = AccessTools.Method(typeof(AggroSystem), nameof(AggroSystem.FindFoe));
        var scoped = AccessTools.Method(typeof(DeckAcquire), nameof(Find));
        int matches = 0;
        foreach (var op in instructions)
        {
            if (!op.Calls(find)) { yield return op; continue; }
            // The receiver already on the stack becomes argument zero; preserve the caller’s null guard.
            yield return new CodeInstruction(OpCodes.Call, scoped).MoveLabelsFrom(op).MoveBlocksFrom(op);
            matches++;
        }
        if (matches != (original.DeclaringType == typeof(AiSystem) ? 5 : 1))
            throw new InvalidOperationException($"Unexpected FindFoe count in {original.Name}: {matches}");
    }
}

// Never choose on behalf of the game during a fight. Remember just this automatic shooter’s
// ballistics for one native choice, including its engaged, threat and fallback candidate passes.
[HarmonyPatch(typeof(CombatSystem), "ChooseTarget")]
internal static class DeckRepick
{
    internal readonly record struct Scope(World World, int Slot, CharacterCold Archer, AggroSystem? Look,
        SenseBlock? Senses, float Range, float Speed);
    [ThreadStatic] static Scope? current;

    static void Prefix(World world, int i, in CombatSlot s, CharacterCold cold, out Scope? __state)
    {
        __state = current;
        current = null;
        if (s.Picked || cold.Running is not {Row:TaskType.AttackEnemies,Source:TaskSource.Goal or TaskSource.Job} ||
            !DeckWatch.OnDeck(cold) || !Orders.RangedMode(cold)) return;
        var look = world.SystemOf<AggroSystem>();
        var senses = look != null && look.Settings.AttackOnSight && look.Relations.Contains(cold.Faction) ? look.SensesOf(i) : null;
        if (!DeckWatch.TryShot(cold, s, out float range, out float speed)) senses = null;
        current = new Scope(world, i, cold, look, senses, range, speed);
    }

    static void Finalizer(Scope? __state) => current = __state;

    internal static bool Blocked(CharacterCold cold, CharacterId target, long tick, CombatSystem combat, World world,
        int slot, TargetChoiceKind kind)
    {
        if (kind != TargetChoiceKind.Fight || current is not {} q || q.World != world || q.Slot != slot || q.Archer != cold)
            return PursuitSystem.PathImpossible(cold,target,tick);

        // TryGet uses the native binary search by slot and generation. Never rescan all contacts
        // for one candidate. A walkable path is no substitute for a clear shot.
        if (q.Look is null || q.Senses is null || !q.Senses.TryGet(target, out var e) || !DeckWatch.HostileContact(e,target.Generation)) return true;
        var table = world.Characters;
        int t = target.Slot;
        var prev = table.Previous;
        if (t == slot || (uint)t >= (uint)prev.Length || !prev[t].Alive || prev[t].Generation != target.Generation ||
            table.Cold(t) is not {} other || !DeckWatch.CanTarget(cold,other) ||
            other.SlaveState == 1 && !AggroSystem.IsEnemy(q.Look.Relations,cold.Faction,other.SlaveOwner)) return true;
        var from = prev[slot].Position;
        var to = prev[t].Position;
        return !DeckWatch.InReach(from,to,q.Range) || !DeckLane.Clear(combat,world,slot,t,from,to,prev[t].Velocity,cold.Faction,q.Speed);
    }
}

// Consider is also used for joining a fight. Pass the actual choice kind and slot; leave
// leash, friendly-fire rules, Choice vetoes and the final TargetScore entirely native.
[HarmonyPatch(typeof(CombatSystem), "Consider")]
internal static class DeckRepickPath
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var choice = AccessTools.Inner(typeof(CombatSystem), "Choice");
        var slot = AccessTools.Field(choice, "Self");
        var kind = AccessTools.Field(choice, "Kind");
        var path = AccessTools.Method(typeof(PursuitSystem), nameof(PursuitSystem.PathImpossible));
        var scoped = AccessTools.Method(typeof(DeckRepick), nameof(DeckRepick.Blocked));
        int matches = 0;
        foreach (var op in instructions)
        {
            if (!op.Calls(path)) { yield return op; continue; }
            matches++;
            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op).MoveBlocksFrom(op); // combat
            yield return new CodeInstruction(OpCodes.Ldarg_1); // world
            yield return new CodeInstruction(OpCodes.Ldarg_2); // ref Choice
            yield return new CodeInstruction(OpCodes.Ldfld, slot);
            yield return new CodeInstruction(OpCodes.Ldarg_2);
            yield return new CodeInstruction(OpCodes.Ldfld, kind);
            yield return new CodeInstruction(OpCodes.Call, scoped);
        }
        if (matches != 1) throw new InvalidOperationException("Unexpected Consider path check count: " + matches);
    }
}

// 0.57 shares CanEngage with order planning. Only an actual Engage has an AttackOrder;
// lend that order to its matching path check once, never to another world, slot or nested order.
[HarmonyPatch(typeof(CombatSystem), "Engage")]
internal static class DeckStart
{
    internal readonly record struct Attempt(World World, CharacterId Self, AttackOrder Order);
    [ThreadStatic] static Attempt? current;

    static void Prefix(World world, CharacterId attacker, AttackOrder order, out Attempt? __state)
    {
        __state = current;
        current = !order.Picked && !order.Defensive && !order.Unprovoked && (order.Row is null or TaskType.AttackEnemies) &&
            (order.Source is TaskSource.Goal or TaskSource.Job) ? new Attempt(world, attacker, order) : null;
    }

    // Harmony finalizers also run on an exception. Do not retain a world or change the exception.
    static void Finalizer(Attempt? __state) => current = __state;

    internal static bool Blocked(CharacterCold cold, CharacterId target, long tick, World world, int slot)
    {
        bool blocked = PursuitSystem.PathImpossible(cold, target, tick);
        if (current is not { } a || a.World != world || a.Self.Slot != slot || a.Order.Target != target ||
            world.Characters.IdOf(slot) != a.Self) return blocked;
        current = null;
        if (!blocked || !DeckWatch.OnDeck(cold) || !Orders.RangedMode(cold)) return blocked;
        var order = a.Order;
        bool ownAttack = order.Source switch {
            TaskSource.Goal => cold.Ai?.FightGoal == TaskType.AttackEnemies,
            TaskSource.Job => (uint)order.Job < (uint)cold.Jobs.Count && cold.Jobs[order.Job].Type == TaskType.AttackEnemies,
            _ => false
        };
        // Orders can outlive a seat, a sighting, or an open lane. Revalidate the exact target & generation.
        return !ownAttack || world.SystemOf<AggroSystem>() is not {} look || world.SystemOf<CombatSystem>() is not {} combat ||
            DeckWatch.Pick(world,slot,cold,look,combat,target.Slot) != target;
    }
}

// Only replace the foot-path test. Leave the leash, water, health and native mod filters intact.
[HarmonyPatch(typeof(CombatSystem), "CanEngage")]
internal static class DeckStartPath
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var footCheck=AccessTools.Method(typeof(PursuitSystem),nameof(PursuitSystem.PathImpossible));
        var scoped=AccessTools.Method(typeof(DeckStart),nameof(DeckStart.Blocked));
        int matches=0;
        foreach (var op in instructions) {
            if (!op.Calls(footCheck)) { yield return op; continue; }
            matches++;
            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op).MoveBlocksFrom(op); // static: world
            yield return new CodeInstruction(OpCodes.Ldarg_1); // attacker slot
            yield return new CodeInstruction(OpCodes.Call,scoped);
        }
        if (matches!=1) throw new InvalidOperationException("Unsupported CanEngage path check count: "+matches);
    }
}

// A deck archer cannot walk a pursuit path. Keep the native combat controller and its fire gates;
// skip only the foot pursuit, using the native paused branch's cleanup without changing a stored flag.
[HarmonyPatch(typeof(PursuitSystem), "Pursue")]
internal static class DeckPursuit
{
    static bool Prefix(CharacterTable table, int i)
    {
        var c = table.Cold(i);
        if (!DeckWatch.OnDeck(c) || !Orders.RangedMode(c!)) return true;
        c!.FaceSlot = -1;
        if (c.Steer is { ChaseTarget: >= 0 } steer) steer.ChaseTarget = -1;
        return false;
    }
}

internal static class DeckLane
{
    delegate int FireLine(CombatSystem fights, World world,int self,int target,Vector3 from,Vector3 to,int faction,float reach);
    delegate float Solid(IWalkability ground,IRagdollEnvironment? buildings,Vector3 from,Vector3 segment,float step,out bool building,out bool ready,bool roofs);
    static readonly FireLine Line=AccessTools.Method(typeof(CombatSystem),"LineOfFire").CreateDelegate<FireLine>();
    static readonly Func<CombatSystem,World,int,int,bool> Hidden=AccessTools.Method(typeof(CombatSystem),"HidesIndoorTarget").CreateDelegate<Func<CombatSystem,World,int,int,bool>>();
    delegate float SolidWithFoliage(IWalkability ground,IRagdollEnvironment? buildings,Vector3 from,Vector3 segment,float step,out bool building,out bool ready,bool roofs,bool foliage);
    static readonly Solid Trace = BindTrace();

    static Solid BindTrace()
    {
        // In 0.35 the eight-argument overload no longer reports readiness. Match both out parameters.
        var hits = typeof(CombatSystem).Assembly.GetType("Meitou.Simulation.Combat.SolidHits",true)!;
        var output = typeof(bool).MakeByRefType();
        Type[] signature = [typeof(IWalkability), typeof(IRagdollEnvironment), typeof(Vector3), typeof(Vector3),
                            typeof(float), output, output, typeof(bool)];
        if (hits.GetMethod("Hit",signature) is { } legacy) return legacy.CreateDelegate<Solid>();
        var current = hits.GetMethod("Hit", [.. signature, typeof(bool)])
                      ?? throw new MissingMethodException(hits.FullName,"Hit with building and ready outputs");
        var hit = current.CreateDelegate<SolidWithFoliage>();
        // The native aiming ray ignores foliage; only projectile flight enables it.
        return (IWalkability ground, IRagdollEnvironment? buildings, Vector3 from, Vector3 segment, float step,
                out bool building, out bool ready, bool roofs) =>
            hit(ground,buildings,from,segment,step,out building,out ready,roofs,foliage:false);
    }

    internal static bool Clear(CombatSystem combat,World world,int self,int target,Vector3 from,Vector3 to,Vector3 velocity,int faction,float speed)
    {
        if(Hidden(combat,world,self,target)) return false;
        var flat=new Vector3(to.X-from.X,0,to.Z-from.Z);
        var muzzle=from+Vector3.UnitY*RangedTuning.BarrelHeight+(flat.LengthSquared()>1e-6f?Vector3.Normalize(flat)*RangedTuning.BarrelForward:default);
        var spine=to+Vector3.UnitY*RangedTuning.AimHeight; var aim=spine+velocity*(Vector3.Distance(muzzle,spine)/MathF.Max(1,speed));
        return Unobstructed(world.Walkability,combat.Buildings,muzzle,aim) && Line(combat,world,self,target,muzzle,aim,faction,Vector3.Distance(muzzle,aim))==1;
    }

    internal static bool Unobstructed(IWalkability ground,IRagdollEnvironment? buildings,Vector3 from,Vector3 to)
    {
        float hit=Trace(ground,buildings,from,to-from,RangedTuning.TerrainStep,out _,out bool ready,false);
        return ready && (hit<0 || hit>=1);
    }
}
