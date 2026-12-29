using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Player;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace CageBeastMobile;
// One instance per simulation world. No live CharacterId, object reference or mutable static crosses a save.
internal sealed partial class Seats(Action<string> log, PackPose? pack) : ITickSystem, IModSaveData, ISnapshotSource
{
    sealed class Seat(LastingId beast, int side, LastingId npc, Vector3 floor)
    {
        public readonly LastingId Beast = beast, Npc = npc;
        public readonly int Side = side;
        public Vector3 Ground = floor;
        public string GroundSource = "boarding";
        public bool Releasing;
        public LockState? Door;
        public Fixture? Fixture;
        public long RetryExit; // Transient; a restored committed release can retry immediately.
        public string Key => Entry.Owner + ":" + Beast + ":" + Side;
    }

    readonly List<Seat> seats = [];
    const float Reach = 64;
    const string Sit = "sitting idle";
    static readonly CageClips Clips = new(Sit, Sit, Sit);
    static bool Living(CharacterCold c) => c.DiedTick < 0 && c.Medical is { Dead: false };
    static bool HasPack(CharacterCold c) => c.RecordId == Entry.Animal && c.Inventory?.Backpack?.Record == Entry.Bag;
    static bool Try(World w, CharacterId id, out int slot) => w.Characters.TryResolveNext(id, out slot);
    static Vector3 Pos(World w, int s) => w.Characters.Next[s].Position;
    static float Dist(Vector3 a, Vector3 b) => Vector3.DistanceSquared(a, b);
    static float Yaw(World w, int s) => w.Characters.Cold(s)?.Animation is { HasDrawYaw: true } a ? a.DrawYaw : w.Characters.Next[s].Yaw;
    static float Scale(CharacterCold c) => c.Animal?.Scale(c.ShownAge) ?? 1;
    static Vector3 Rot(Vector3 a, float yaw) => Vector3.Transform(a, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw));
    Vector3 Anchor(World w, int b, int side)
    {
        var beast = w.Characters.Cold(b)!;
        var local = pack == null ? SeatLayout.FallbackOrigin(side) : Vector3.Transform(DeckLayout.Cages[side], pack.At(w, b, beast));
        return Pos(w, b) + Rot(local * Scale(beast), Yaw(w, b));
    }
    void Say(World w, string s)
    {
        w.Post(s);
        log(s);
    }

    public void Inputs(World w, IReadOnlyList<SimCommand> commands)
    {
        foreach (var q in commands.OfType<Request>())
            Act(w, q);
    }

    void Act(World w, Request q)
    {
        var t = w.Characters;
        var actors = q.Actors.Where(id => Try(w, id, out var s) && t.Cold(s)is { IsPlayer: true } c && Living(c)).ToArray();
        if (q.Verb == "inspect")
        {
            DeckAudit(w); Inspect(w, actors);
            return;
        }

        if (actors.Length == 0)
        {
            if (IsCageCommand(q.Verb)) CageDone(w,q,CageIssue.NoHandler); else Say(w, "Select a living member of your squad.");
            return;
        }

        if (q.Verb is "deck-aid" or "cage-aid" or "cage-talk") { StartService(w,q); return; }
        if (q.Verb is "escape" or "pick-cage") { EscapeSelected(w, q, actors); return; }

        int first = actors[0].Slot;
        if (q.Verb == "spawn")
        {
            var pt = Pos(w, first);
            var pop = w.SystemOf<PopulationSystem>();
            var made = CharacterId.None;
            for (int i = 0; i < 12 && made.IsNone && pop != null; i++)
            {
                var offset = Rot(new Vector3(34, 0, 0), i * MathF.PI / 6);
                made = pop.SpawnIntoPlayerSquad(w, t.Cold(first)!.SquadId, Entry.Animal, new Vector2(pt.X + offset.X, pt.Z + offset.Z), 1f);
            }

            if (!made.IsNone && pop != null && t.Cold(made.Slot) is { } spawned) MarketRules.DressCarrier(pop.Data, spawned);
            Say(w, made.IsNone ? "No clear ground nearby, or the squad is full." : "Cage Beast joined your squad (" + made + ").");
            return;
        }

        int b = -1;
        float best = Reach * Reach;
        if (!q.Beast.IsNone)
        {
            if (Try(w, q.Beast, out int x))
                b = x;
        }
        else
        {
            for (int i = 0; i < t.HighWater; i++)
                if (t.Cold(i)is { IsPlayer: true } c && HasPack(c) && Living(c))
                {
                    float d = actors.Min(a => Dist(Pos(w, a.Slot), Pos(w, i)));
                    if (d <= best)
                    {
                        b = i;
                        best = d;
                    }
                }
        }

        if (b < 0 || t.Cold(b)is not { } beast || !beast.IsPlayer || !HasPack(beast) || !Living(beast))
        {
            if (IsCageCommand(q.Verb)) CageDone(w,q,CageIssue.NoBeast); else Say(w, "No living, saddled Cage Beast from your squad is nearby.");
            return;
        }

        if (!q.ExpectedCarrier.IsNone && q.ExpectedCarrier != beast.LastingId) {
            if (IsCageCommand(q.Verb)) CageDone(w,q,CageIssue.Changed);
            return;
        }
        if (q.Verb=="deck-patient") { CageDone(w,q,BoardPatient(w,q,b,beast)); return; }
        if (q.Verb=="deck-off-all") { CageDone(w,q,DisembarkAll(w,q,b,beast)); return; }
        if (q.Verb is "deck-rescue" or "deck-body") { PlayerLift(w,q,b); return; }
        if (q.Verb is "deck-on" or "deck-off") { DeckAction(w,q,b,beast); return; }
        if (IsCageCommand(q.Verb)) CageDone(w,q,Transfer(w,q,b,actors));
    }

    bool Board(World w, int b, LastingId beast, int side, CharacterId actor, int n)
    {
        var t=w.Characters;var npc=t.Cold(n)!;var a=t.Cold(actor.Slot)!;
        var id=t.IdOf(n);var lasting=w.LastingIds.GetOrGive(id);
        if (lasting.IsNone) return false;
        var s = new Seat(beast, side, lasting, Pos(w, b));
        var fixture = new Fixture
        {
            Id = s.Key,
            Building = s.Key,
            Kind = FixtureKind.Cage,
            Position = Anchor(w, b, side),
            Yaw = Yaw(w, b),
            Clips = Clips,
            Restrains = true
        };
        if (!FinishLift(w,actor.Slot,id)) return false;
        bool awake = npc.CarriedAwake;
        var relink = npc.CarryRelink;
        var ar = a.CarryRelink;
        a.Carrying = CharacterId.None;
        npc.CarriedBy = CharacterId.None;
        npc.CarriedAwake = false;
        npc.CarryRelink = null;
        a.CarryRelink = null;
        // Imprison ends the actor's old task and splits a multi-member captive's platoon by the engine's own rules.
        if (!w.Fixtures.Imprison(w, id, fixture, carrier: actor))
        {
            a.Carrying = id;
            npc.CarriedBy = actor;
            npc.CarriedAwake = awake;
            npc.CarryRelink = relink;
            a.CarryRelink = ar;
            return false;
        }

        seats.Add(s);
        Hold(w, b, n, s);
        Say(w, SeatLayout.Name(side) + " cage: boarded " + npc.Name + " [" + lasting + "].");
        return true;
    }

    public void SlowWorld(World w)
    {
        if (identityStart < 0) identityStart = w.Tick;
        sampled.Clear();
        PruneService(w); DeckTick(w); if (w.Tick % 12 == 0) { BeastBalance.Refresh(w); DiscoverConvoys(w); AnnounceRider(w); }
        for (int i = seats.Count - 1; i >= 0; i--)
            Update(w, seats[i]);
    }

    void Update(World w, Seat s)
    {
        var t = w.Characters;
        var bc = w.LastingIds.Find(s.Beast);
        var pc = w.LastingIds.Find(s.Npc);
        bool gotB = Try(w, bc, out var b), gotN = Try(w, pc, out var n);
        if (!s.Releasing)
        {
            // Absence is not a loss while the carrier is parked or loading. A KO retains the cage.
            if (gotB && HasPack(t.Cold(b)!) && Living(t.Cold(b)!)) {
                if (Footing(w,b,t.Cold(b)!) is {} support) { s.Ground=support; s.GroundSource="cage-support"; }
            } else if (gotB || GoneFromStorage(w,s.Beast)) {
                s.Releasing = true;
                ExitTrace(w,s.Beast,s.Npc,"origin",s.GroundSource,s.Ground);
            }
        }
        if (!gotB || !gotN) UnbindLock(s);
        if (!gotN)
        {
            if (GoneFromStorage(w, s.Npc))
                seats.Remove(s);
            return;
        }

        if (!gotB && !s.Releasing) return; // Retain IDs and slot; do not follow a recycled live handle.
        var npc = t.Cold(n)!;
        if (s.Releasing) {
            EvacuateCage(w,gotB?b:-1,n,s);
            return;
        }
        if (!Living(npc) || convoys.Contains(s.Beast) && !(gotB && w.Squads.Find(t.Cold(b)!.SquadId)?.TemplateId == Merc) && (npc.SlaveState != 1 || npc.Freed || npc.ObedienceLost ||
            gotB && t.Cold(b) is {} owner && (npc.SlaveOwner >= 0 && npc.SlaveOwner != owner.Faction || npc.SlaveMaster >= 0 && npc.SlaveMaster != owner.SquadId)))
        {
            Release(w, gotB ? b : -1, n, s);
            return;
        }

        // Respect a native exit or transfer. A missing player hold is never permission to cage the player again.
        if (npc.IsPlayer && convoys.Contains(s.Beast) && npc.InWhat != s.Key)
        {
            bool nativeExit = npc.InSomething == HeldState.None && npc.CarriedBy.IsNone &&
                npc.ModHold?.By == CarrierId.Of(Entry.Owner, unchecked((int)s.Beast.Value));
            if (nativeExit) MarkMobileEscape(w, n, npc);
            Release(w, gotB ? b : -1, n, s);
            return;
        }

        if (npc.InWhat != s.Key && npc.InSomething != HeldState.None || !npc.CarriedBy.IsNone ||
            npc.ModHold is {} current && current.By != CarrierId.Of(Entry.Owner, unchecked((int)s.Beast.Value)))
        {
            Release(w, gotB ? b : -1, n, s);
            return;
        }

        Hold(w, b, n, s);
    }

    void Hold(World w, int b, int n, Seat s)
    {
        var t = w.Characters;
        var npc = t.Cold(n)!;
        var anchor = Anchor(w, b, s.Side);
        var outward = pack == null ? (SeatLayout.Left(s.Side) ? -Vector3.UnitX : Vector3.UnitX) : CageMount.Facing(s.Side);
        if (pack != null) outward = Vector3.TransformNormal(outward, pack.At(w, b, t.Cold(b)!));
        float yaw = Yaw(w, b) + MathF.Atan2(outward.X, outward.Z);
        BindLock(w,s,b,n,anchor,yaw);
        npc.InSomething = HeldState.Imprisoned;
        npc.InWhat = s.Key;
        npc.CageClips = Clips;
        var by = CarrierId.Of(Entry.Owner, unchecked((int)s.Beast.Value));
        if (npc.ModHold?.By != by)
            npc.ModHold = new CharacterHold(by);
        if(pack!=null && w.SystemOf<Meitou.Simulation.Ragdolls.RagdollSystem>()?.Publish(t.IdOf(b))!=null && Matrix4x4.Decompose(pack.At(w,b,t.Cold(b)!),out _,out var spine,out _)){
            var dir=CageMount.Facing(s.Side);var q0=Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(dir.X,dir.Z));var qb=Quaternion.CreateFromAxisAngle(Vector3.UnitY,Yaw(w,b));var qy=Quaternion.CreateFromAxisAngle(Vector3.UnitY,yaw);npc.ModHold.Lean=Quaternion.Normalize(qb*spine*q0*Quaternion.Inverse(qy));
        } else npc.ModHold.Lean=null;
        float localYaw = SeatLayout.Left(s.Side) ? -MathF.PI / 2 : MathF.PI / 2;
        npc.DrawAnchor = pack?.DrawAt(w, b, DeckLayout.Cages[s.Side], Quaternion.CreateFromAxisAngle(Vector3.UnitY, localYaw));
        npc.ModClip = new ModClip(Sit, long.MaxValue);
        ref var hot = ref t.Next[n];
        hot.Position = anchor;
        hot.Velocity = Vector3.Zero;
        hot.Yaw = yaw;
        if (npc.Animation is { } anim)
        {
            anim.DrawYaw = yaw;
            anim.HasDrawYaw = true;
        }
    }

    static Vector3 Exit(World w, int b, Seat s)
    {
        var start = b < 0 ? s.Ground : Pos(w, b);
        var yaw = b < 0 ? 0 : Yaw(w, b);
        for (int i = 0; i < 16; i++)
        {
            float angle = (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * MathF.PI / 8;
            var p = start + Rot(new Vector3(SeatLayout.Left(s.Side) ? -43 : 43, 0, (s.Side / 2 - 1) * 13), yaw + angle);
            if (w.Walkability.IsWalkable(p.X, p.Z, start.Y))
                return new(p.X, w.Walkability.GroundHeight(p.X, p.Z, start.Y), p.Z);
        }

        return new(start.X, w.Walkability.GroundHeight(start.X, start.Z, start.Y), start.Z);
    }

    void EvacuateCage(World w,int b,int n,Seat s)
    {
        var npc=w.Characters.Cold(n)!;
        var mine=CarrierId.Of(Entry.Owner,unchecked((int)s.Beast.Value));
        if (npc.ModHold is {} h && h.By!=mine || !npc.CarriedBy.IsNone ||
            npc.InSomething!=HeldState.None && !(npc.IsImprisoned && npc.InWhat==s.Key)) {
            Release(w,b,n,s); // Native transfer: only clear our marks; never place on the ground.
            return;
        }
        if (w.Tick>=s.RetryExit) {
            var feet=s.Ground;
            float yaw=(b<0?0:Yaw(w,b))+MathF.Atan2(SeatLayout.Left(s.Side)?-43:43,(s.Side/2-1)*13);
            if (LocalExit(feet,Pos(w,n)) && landing.TryFind(w,feet,yaw,0,out var p,compact:true)) {
                Release(w,b,n,s,p); ExitTrace(w,s.Beast,s.Npc,"landing","cage",p); return;
            }
            s.RetryExit=w.Tick+15;
        }
        // Keep the original native cage until there is somewhere to stand. Don't undo an independent native exit.
        if (npc.IsImprisoned && npc.InWhat==s.Key) {
            npc.DrawAnchor=null;
            npc.ModHold??=new CharacterHold(mine); npc.ModHold.Lean=null;
            npc.ModClip=new ModClip(Sit,long.MaxValue); w.Characters.Next[n].Velocity=Vector3.Zero;
        }
    }

    void Release(World w, int b, int n, Seat s,Vector3? verified=null)
    {
        var t = w.Characters;
        var npc = t.Cold(n)!;
        var mine = CarrierId.Of(Entry.Owner, unchecked((int)s.Beast.Value));
        bool otherHold = npc.ModHold is {} h && h.By != mine;
        if (npc.ModHold?.By == mine)
        {
            npc.DrawAnchor = null;
            npc.ModHold = null;
            npc.ModClip = null;
        }

        if (npc.InWhat == s.Key && npc.IsImprisoned) {
            w.Fixtures.Release(w, t.IdOf(n)); // Only our native cage mark; does not unset another ModHold.
            npc.CageClips = default;
        }
        if (!otherHold && npc.InSomething == HeldState.None && npc.CarriedBy.IsNone)
        {
            npc.CageClips = default;
            ref var hot = ref t.Next[n];
            if (verified==null && b < 0 && npc.IsPlayer) s.Ground = hot.Position;
            hot.Position = verified ?? Exit(w, b, s);
            hot.Velocity = Vector3.Zero;
        }

        UnbindLock(s);seats.Remove(s);
        Say(w, SeatLayout.Name(s.Side) + " cage: released " + npc.Name + " [" + s.Npc + "].");
    }

    public object Publish(World w)
    {
        var t = w.Characters;
        var rigs = new List<Rig>();
        var players = new List<DeckActor>();
        for (int i = 0; i < t.HighWater; i++)
        {
            if (t.Cold(i) is not {} c) continue;
            {
                var actor=t.IdOf(i);bool handler=CageHandler(c);
                players.Add(new(actor,c.Name,Pos(w,i),ReadyToBoard(c) && (c.LastingId.IsNone || !crew.Exists(x=>x.Gunner==c.LastingId))) {
                    CanLift=Handler(w,i,true),CageHandler=handler,CanPickUp=handler && FreeShoulder(w,i,c),Cargo=handler ? Cargo(w,actor,c) : CharacterId.None,
                    Patient=handler && !c.Carrying.IsNone ? Patient(w,actor,c) : CharacterId.None
                });
            }
            if (HasPack(c) && Living(c))
            {
                var occupants=new string[SeatLayout.Count];var ids=new LastingId[SeatLayout.Count];var issues=new CageIssue[SeatLayout.Count];
                for (int k=0;k<SeatLayout.Count;k++) {
                    var seat=seats.Find(s=>s.Beast==c.LastingId && s.Side==k);
                    if (seat==null) { occupants[k]="";continue; }
                    ids[k]=seat.Npc;occupants[k]=Try(w,w.LastingIds.Find(seat.Npc),out int n) ? t.Cold(n)!.Name : "";
                    issues[k]=Captive(w,seat,out _);
                }

                var slots = Enumerable.Range(0,7).Select(k => {
                    var row = crew.Find(v=>v.Beast==c.LastingId && v.Pad==k);
                    var who = row.Gunner.IsNone ? CharacterId.None : w.LastingIds.Find(row.Gunner);
                    if (!Try(w,who,out int n)) return new DeckPlace(row.Gunner,who,"");
                    var passenger=t.Cold(n)!;
                    return new DeckPlace(row.Gunner,who,passenger.Name){Condition=Condition(passenger),Liftable=!pendingLanding.ContainsKey(row) &&
                        passenger.Race?.Carriable==true && passenger.Carrying.IsNone && FreeOfOtherHolds(passenger,row.Beast)};
                }).ToArray();
                bool eligible=SaddleAge.Allowed(c);
                rigs.Add(new(t.IdOf(i),c.IsPlayer,eligible,occupants,c.LastingId,Pos(w,i),c.Medical?.Incapacitated==false,slots,ids) {
                    CageIssues=issues, LegacyExit=c.IsPlayer && !eligible && slots.Any(p=>!p.Stable.IsNone) && LegacyExitAvailable(w,i,c.LastingId)
                });
            }

        }
        for(int j=0;j<rigs.Count;j++) {
            var rig=rigs[j];
            if(rig.Cages.Any(id=>!id.IsNone)) rigs[j]=rig=rig with {CareFeet=players.Where(p=>p.CageHandler && t.Cold(p.Id.Slot) is {ModHold:null,DrawAnchor:null,Carrying.IsNone:true} && Alongside(w,p.Id.Slot,rig.Id.Slot)).Select(p=>p.Id).ToArray()};
            if(!rig.Player || !rig.Awake || (!rig.Deck.Any(p=>p.Liftable && p.Condition!=DeckCondition.Awake) && !players.Any(p=>!p.Patient.IsNone))) continue;
            rigs[j]=rig with {Alongside=players.Where(p=>(p.CanLift || !p.Patient.IsNone) && Alongside(w,p.Id.Slot,rig.Id.Slot)).Select(p=>p.Id).ToArray()};
        }
        return new View(rigs.ToArray(), PlayerRiders(w), players.ToArray()) { Reply=cageReply };
    }

    public void Write(Stream stream)
    {
        using var wr = new BinaryWriter(stream, Encoding.UTF8, true);
        wr.Write(0x3242434d); // MCB2: a lock is stored in its own (beast, slot, occupant) row.
        wr.Write(seats.Count);
        foreach (var s in seats)
        {
            wr.Write(s.Beast.Value);
            wr.Write(s.Side);
            wr.Write(s.Npc.Value);
            wr.Write(s.Ground.X);
            wr.Write(s.Ground.Y);
            wr.Write(s.Ground.Z);
            wr.Write(s.Releasing);WriteDoor(wr,s.Door);
        }
        wr.Write(convoys.Count); foreach (var id in convoys.OrderBy(id => id.Value)) wr.Write(id.Value); WriteDeck(wr);
    }

    public void Read(Stream stream)
    {
        using var br = new BinaryReader(stream, Encoding.UTF8, true);
        int magic=br.ReadInt32();
        if (magic is not (0x3142434d or 0x3242434d))
            throw new InvalidDataException("Unsupported cage save");
        int count = br.ReadInt32();
        if (count < 0 || count > 10000)
            throw new InvalidDataException("Invalid seat count");
        var restored = new List<Seat>();
        for (int i = 0; i < count; i++)
        {
            var s = new Seat(new(br.ReadUInt64()), br.ReadInt32(), new(br.ReadUInt64()), new(br.ReadSingle(), br.ReadSingle(), br.ReadSingle()))
            {
                Releasing = br.ReadBoolean(), GroundSource = "saved"
            };
            if(magic==0x3242434d) s.Door=ReadDoor(br);
            if (s.Beast.IsNone || s.Npc.IsNone || !SeatLayout.Valid(s.Side) || !float.IsFinite(s.Ground.LengthSquared()) || restored.Exists(x => x.Npc == s.Npc || x.Beast == s.Beast && x.Side == s.Side))
                throw new InvalidDataException("Invalid cage assignment");
            restored.Add(s);
        }

        identityStart = scanned = -1; liveOrParked = null;
        convoys.Clear();
        if (stream.Position < stream.Length) { int used = br.ReadInt32(); if ((uint)used > 100000) throw new InvalidDataException("Invalid caravan count"); for (int i=0; i<used; ++i) convoys.Add(new(br.ReadUInt64())); }
        foreach(var old in seats) UnbindLock(old); registry=null;service.Clear();
        seats.Clear();
        seats.AddRange(restored); crew.Clear(); pendingLanding.Clear(); lostPlatform.Clear(); returning.Clear(); landing.Reset(); started=false;
        sampled.Clear(); deckGround.Clear(); koTags.Clear();
        if(stream.Position < stream.Length) ReadDeck(br);
        foreach (var row in pendingLanding.Keys) koTags.Add(row.Beast);
        log("restored seats=" + seats.Count);
    }

    void Inspect(World w, CharacterId[] actors)
    {
        var t = w.Characters;
        var chars = new List<object>();
        for (int n = 0; n < t.HighWater; n++)
            if (t.Cold(n)is { } c && (c.IsPlayer || actors.Contains(t.IdOf(n)) || w.Squads.Find(c.SquadId)?.TemplateId == Caravan || c.RecordId == Entry.Animal || seats.Exists(s => s.Npc == c.LastingId) || !c.CarriedBy.IsNone))
            {
                var p = Pos(w, n);
                chars.Add(new { id = t.IdOf(n).ToString(), stable = c.LastingId.ToString(), c.RecordId, c.Name, c.IsPlayer, c.SquadId, c.Faction, template = w.Squads.Find(c.SquadId)?.TemplateId, c.SlaveState, c.SlaveOwner, c.SlaveMaster, c.CarriedAwake, x = p.X, y = p.Y, z = p.Z, yaw = Yaw(w, n), pack = c.Inventory?.Backpack?.Record, lookBag = c.Appearance?.AnimalBackpack?.StringId, lookParts = c.RecordId == Entry.Animal ? c.Appearance?.Parts.Select(part => new { part.Field, part.Mesh, exists = File.Exists(part.Mesh), resolved = w.SystemOf<Meitou.Simulation.Movement.AnimationSystem>()?.Rigs?.FindMesh(part.Mesh) }).ToArray() : null, items = c.Inventory?.All().Select(x => new { x.Record, x.Section, x.Quantity }).ToArray(), held = c.InWhat, carry = c.Carrying.ToString(), carriedBy = c.CarriedBy.ToString(), age=c.Age,modHold=c.ModHold?.By.ToString(),lean=c.ModHold?.Lean?.ToString(),ragdoll=w.SystemOf<Meitou.Simulation.Ragdolls.RagdollSystem>()?.Publish(t.IdOf(n))!=null,ground=w.Walkability.GroundHeight(p.X,p.Z), dead = c.Medical?.Dead, blood = c.Medical?.Blood, ko = c.Medical?.Incapacitated, clip = c.ModClip?.Name });
            }

        log("AUDIT " + JsonSerializer.Serialize(new { tick = w.Tick, chars, seats = seats.Select(s => new { beast = s.Beast.ToString(), side = s.Side, npc = s.Npc.ToString() }) }));
    }
}
