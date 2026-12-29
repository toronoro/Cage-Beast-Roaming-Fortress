using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using System.Text.Json;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Player;
using Meitou.Simulation.Population;
namespace CageBeastMobile;
internal sealed partial class Seats
{
    const string Bow="66169-Newwworld.mod", Ammo="95781-rebirth.mod", Bandit="510-gamedata.base";
    readonly List<(LastingId Beast,LastingId Gunner,int Pad)> crew=[];
    readonly DeckLanding landing = new();
    // At End the ragdoll system may already have replaced Next by the body root. Sample
    // the live feet once per beast per tick. The cache is transient; a committed loss is not.
    readonly Dictionary<LastingId, Vector3> deckGround = [];
    readonly Dictionary<LastingId, Vector3?> sampled = [];
    Vector3? Footing(World w, int b, CharacterCold c)
    {
        if (sampled.TryGetValue(c.LastingId, out var point)) return point;
        if (Living(c) && HasPack(c) && !c.Medical!.Incapacitated && c.CarriedBy.IsNone &&
            w.SystemOf<Meitou.Simulation.Ragdolls.RagdollSystem>()?.WasWhole(w.Characters.IdOf(b)) != true &&
            DeckLanding.Support(w, Pos(w,b), out var feet)) point = feet;
        return sampled[c.LastingId] = point;
    }
    void ExitTrace(World w, LastingId beast, LastingId who, string phase, string source, Vector3 point) =>
        log(FormattableString.Invariant($"EXIT tick={w.Tick} beast={beast} occupant={who} {phase}=({point.X:R},{point.Y:R},{point.Z:R}) source={source}"));
    // Exit intent is persistent; retry timers are transient. A lost platform may vanish before its people or navigation return.
    readonly Dictionary<(LastingId Beast,LastingId Gunner,int Pad),long> pendingLanding = [];
    readonly Dictionary<(LastingId Beast,LastingId Gunner,int Pad),Vector3> lostPlatform = [];
    void DropDeckAt(int i) {
        var row=crew[i]; lostPlatform.Remove(row); pendingLanding.Remove(row); crew.RemoveAt(i);
        if (!crew.Exists(other=>other.Beast==row.Beast)) deckGround.Remove(row.Beast);
    }
    bool started;
    bool MissingOrigin((LastingId Beast,LastingId Gunner,int Pad) row) =>
        pendingLanding.TryGetValue(row, out var due) && due == long.MaxValue;

    // DLN1 records KO intent, not a floor. DLS1 means irrevocable loss. Keep the
    // living carrier’s last step only in its own native tag until the KO exit is settled.
    const string KoPrefix = "ko1:";
    readonly HashSet<LastingId> koTags = [];
    void MarkKo(World w, int b, LastingId beast)
    {
        if (!koTags.Add(beast) || !deckGround.TryGetValue(beast,out var p) ||
            w.Characters.Cold(b)?.LastingId != beast || w.CharacterTags.Get(beast, Entry.Owner) != null) return;
        w.CharacterTags.Set(w.Characters.IdOf(b), Entry.Owner, FormattableString.Invariant($"{KoPrefix}{p.X:R}:{p.Y:R}:{p.Z:R}"));
    }
    static bool KoPoint(string? tag, out Vector3 p)
    {
        p = default;
        if (tag == null || tag.Length > 96 || !tag.StartsWith(KoPrefix,StringComparison.Ordinal)) return false;
        var fields = tag[KoPrefix.Length..].Split(':');
        static bool Value(string s, out float f) => float.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out f);
        return fields.Length == 3 && Value(fields[0],out p.X) && Value(fields[1],out p.Y) &&
            Value(fields[2],out p.Z) && float.IsFinite(p.LengthSquared());
    }
    bool ClearKo(World w, LastingId beast)
    {
        if (w.CharacterTags.Get(beast, Entry.Owner) is not {} tag || !tag.StartsWith(KoPrefix,StringComparison.Ordinal)) return true;
        var id = w.LastingIds.Find(beast);
        if (!Try(w,id,out int b) || w.Characters.Cold(b) is not {} c || c.LastingId != beast) return GoneFromStorage(w,beast);
        if (Living(c) && HasPack(c) && crew.Exists(r=>r.Beast==beast && !lostPlatform.ContainsKey(r))) {
            // Wake may precede a usable floor. Keep the tag across another load until
            // a supported step replaces it, the last passenger leaves, or loss commits.
            if (c.Medical!.Unconscious || Footing(w,b,c) == null) return false;
        }
        return w.CharacterTags.Set(id,Entry.Owner,null);
    }

    void LoseDeck(World w, int b, CharacterCold? bc, (LastingId Beast,LastingId Gunner,int Pad) row)
    {
        string source = "deck-support";
        if (!deckGround.TryGetValue(row.Beast, out var origin))
        {
            // A load during KO may leave Previous high above ground. An occupied cage on
            // this same rig has the last standing point in its existing save field.
            if (seats.Find(s => s.Beast == row.Beast && !s.Releasing) is {} cage)
            {
                origin = cage.Ground; source = cage.GroundSource;
            }
            else if (pendingLanding.ContainsKey(row) && KoPoint(w.CharacterTags.Get(row.Beast,Entry.Owner),out origin))
            {
                source = "ko-tag";
            }
            else
            {
                var t = w.Characters;
                // First-tick loss only: a parked, recycled or already fallen body proves no floor.
                if (bc == null || pendingLanding.ContainsKey(row) || bc.DiedTick >= 0 && bc.DiedTick != w.Tick ||
                    !t.Previous[b].Alive || t.Previous[b].Generation != t.Next[b].Generation ||
                    !float.IsFinite(t.Previous[b].Position.LengthSquared())) {
                    // No trusted origin. Do not grant a firing station or sample a later body.
                    pendingLanding[row]=long.MaxValue;
                    log($"EXIT tick={w.Tick} beast={row.Beast} occupant={row.Gunner} origin=unknown source=none");
                    return;
                }
                // Capture the request even if navigation is absent. TryFind rechecks it on every attempt.
                origin=t.Previous[b].Position;
                source = "previous";
            }
        }
        lostPlatform.Add(row,origin); pendingLanding[row]=0;
        ExitTrace(w,row.Beast,row.Gunner,"origin",source,origin);
    }
    void DeckTick(World w)
    {
        var t=w.Characters;
        if (!started && w.SystemOf<PopulationSystem>() is {} pop)
        {
            // Private to the new game's template. Old saves and other starts never receive extra animals or archers.
            var team = w.Squads.All.FirstOrDefault(s => s.TemplateId == "38-CageBeastMobile.mod" && !s.Restored && s.Members.Count == 8 &&
                s.Members.All(id => Try(w,id,out int slot) && t.Cold(slot)!.IsPlayer));
            if (team != null)
            {
                var beast = team.Members.Single(id => t.Cold(id.Slot)!.RecordId == Entry.Animal);
                var carrier = t.Cold(beast.Slot)!;
                BodySystem.SetAnimalAge(carrier,SaddleAge.Minimum,true);
                if (!SaddleAge.Allowed(carrier) || !MarketRules.DressCarrier(pop.Data,carrier))
                    throw new InvalidOperationException("New caravan cannot equip the age-100 saddle");
                var stable = w.LastingIds.GetOrGive(beast); int pad = 0;
                foreach (var id in team.Members.Where(id => id != beast))
                {
                    Arm(pop,t.Cold(id.Slot)!);
                    crew.Add((stable,w.LastingIds.GetOrGive(id),pad++));
                }
                team.Name = "Saddle Caravan"; carrier.Name = "Cage Beast"; started = true;
                log("Saddle Caravan initialized: growth 100, seven mounted archers, no starting prisoners");
            }
        }
        ReturnEscorts(w);
        for(int i=crew.Count-1;i>=0;i--){var row=crew[i];var (beast,id,k)=row;
            bool gotBeast=Try(w,w.LastingIds.Find(beast),out int b);
            var bc=gotBeast?t.Cold(b):null;
            bool intact=bc!=null && HasPack(bc) && Living(bc);
            if (!lostPlatform.ContainsKey(row) && !MissingOrigin(row)) {
                if (intact && bc!=null) {
                    if (Footing(w,b,bc) is {} support) deckGround[beast]=support;
                    if (bc.Medical!.Unconscious && pendingLanding.TryAdd(row,0)) MarkKo(w,b,beast);
                } else if (bc != null || GoneFromStorage(w,beast)) LoseDeck(w,b,bc,row);
            }
            if(!Try(w,w.LastingIds.Find(id),out int n)) {
                if(GoneFromStorage(w,id)) DropDeckAt(i);
                continue; // A parked rider keeps this seat until it returns or really disappears.
            }
            var c=t.Cold(n)!;
            if (lostPlatform.TryGetValue(row,out var feet) || MissingOrigin(row)) {
                if (EvacuateDeck(w,n,bc==null?-1:b,row,feet)) DropDeckAt(i);
                continue;
            }
            var by=CarrierId.Of(Entry.Owner,unchecked((int)beast.Value));
            if(c.ModHold is {} other && other.By!=by) { DropDeckAt(i); continue; }
            if(!c.CarriedBy.IsNone || c.InSomething!=HeldState.None){if(c.ModHold?.By==by){c.ModHold=null;c.ModClip=null;}DropDeckAt(i);continue;}
            if (!intact || bc==null) continue; // No confirmed floor: never project a rider onto another storey.
            if (pendingLanding.TryGetValue(row,out long due) && w.Tick>=due)
            {
                // A living KO might overlap the roof above. Only use a current position on
                // the same connected surface; once awake use the new verified feet instead.
                bool supported = bc.Medical!.Unconscious
                    ? deckGround.TryGetValue(beast,out var step) && LocalExit(step,Pos(w,b)) &&
                        DeckLanding.Support(w,Pos(w,b),out var hereKo) && w.Walkability.LineOfSight(step,hereKo)
                    : Footing(w,b,bc) != null;
                if (supported && LandCrew(w,n,b,k)) { RememberEscort(w,b,n,row); DropDeckAt(i); continue; }
                pendingLanding[row]=w.Tick+15; // No guessed ground. Keep following the pad while navigation loads.
            }
            var loc=Vector3.Transform(DeckLayout.Pads[k],pack!.At(w,b,bc));float facing=Yaw(w,b);var here=Pos(w,b)+Rot(loc*Scale(bc),facing);if(c.ModHold?.By!=by)c.ModHold=new CharacterHold(by);
            ref var hot=ref t.Next[n];hot.Position=here;hot.Velocity=Vector3.Zero;
            if (Condition(c)!=DeckCondition.Awake) { hot.Yaw=facing;c.ModClip=new ModClip("sleeponfloor",long.MaxValue);continue; }
            bool fight=c.InCombat || c.RangedCombatMode;
            if(fight){c.ModClip=null;
                // Mounted movement cannot turn a shooter. Face its own actual target, not the beast's.
                if (c.RangedCombatMode && w.SystemOf<CombatSystem>()?.TargetOf(n,hot.Generation) is { Slot: >=0 } aim &&
                    Try(w,new CharacterId(aim.Slot,aim.Generation),out int target)) {
                    var dir=Pos(w,target)-here;if(dir.X*dir.X+dir.Z*dir.Z>1e-6f)hot.Yaw=MathF.Atan2(dir.X,dir.Z);
                }
            }
            else{hot.Yaw=facing+(k==0?0:(DeckLayout.Pads[k].X>0?1:-1)*MathF.PI/2);c.ModClip=new ModClip(Sit,long.MaxValue);}
            if(c.Animation is {} a){a.DrawYaw=hot.Yaw;a.HasDrawYaw=true;}
        }
        if (koTags.Count!=0) koTags.RemoveWhere(beast=>ClearKo(w,beast));
    }
    // Unlike a living KO, loss evacuates everyone (including bodies) and stays committed even if the bag is put back.
    // Meitou starts the low counter of LastingIds at one. Reserve zero while awaiting safe ground:
    // a non-combat hold still owned by the manifest, so StoppedModHolds can release it on failure.
    internal static readonly CarrierId LandingHold = CarrierId.Of(Entry.Owner, 0);
    bool EvacuateDeck(World w,int n,int b,(LastingId Beast,LastingId Gunner,int Pad) row,Vector3 feet)
    {
        var t=w.Characters; var c=t.Cold(n)!;
        var mine=DeckOwner(row.Beast); var waiting=LandingHold;
        if (c.ModHold is {} h && h.By!=mine && h.By!=waiting) return true;
        if (!c.CarriedBy.IsNone || c.InSomething!=HeldState.None) {
            if (c.ModHold!=null) { c.ModHold=null; c.ModClip=null; }
            return true; // Carry, bed, prison or another platform has authority. Never move the new occupant.
        }
        ref var body=ref t.Next[n];
        float yaw=b<0?0:Yaw(w,b);
        if (!MissingOrigin(row) && w.Tick>=pendingLanding[row]) {
            if (LocalExit(feet,body.Position) && landing.TryFind(w,feet,yaw,row.Pad,out var at,compact:true)) {
                c.ModHold=null; c.ModClip=null; body.Position=at; body.Velocity=Vector3.Zero;
                ExitTrace(w,row.Beast,row.Gunner,"landing","deck",at);
                return true;
            }
            pendingLanding[row]=w.Tick+15;
        }
        // Still the original person. Do not offer a mounted combat station while waiting for support.
        if (c.ModHold?.By!=waiting) c.ModHold=new CharacterHold(waiting);
        c.ModClip=null; body.Velocity=Vector3.Zero;
        return false;
    }
    static bool LocalExit(Vector3 feet,Vector3 actor) =>
        Vector2.DistanceSquared(new(feet.X,feet.Z),new(actor.X,actor.Z))<=120*120;

    // Dedicated living-KO/voluntary legacy exit.
    bool LandCrew(World w,int n,int b,int pad)
    {
        var c=w.Characters.Cold(n)!;
        var by=CarrierId.Of(Entry.Owner,unchecked((int)w.Characters.Cold(b)!.LastingId.Value));
        if (!c.CarriedBy.IsNone || c.InSomething!=HeldState.None || c.ModHold is {} h && h.By!=by ||
            !TryDeckLanding(w,b,pad,out var p)) return false;
        SetDown(w,n,p); return true;
    }

    static void SetDown(World w,int n,Vector3 p)
    {
        var c=w.Characters.Cold(n)!; c.ModHold=null; c.ModClip=null;
        ref var body=ref w.Characters.Next[n]; body.Position=p; body.Velocity=Vector3.Zero;
    }

    static void Arm(PopulationSystem p,CharacterCold c){var inv=c.Inventory!;inv.Items.RemoveAll(v=>v.Section is "back" or "hip");if(!InventoryCommands.TryEquip(inv,p.Data.Items.Create(Bow,1,.55f)!,c))throw new InvalidOperationException("Cannot equip Ranger");for(int j=0;j<3;j++)if(!inv.Add(p.Data.Items.Create(Ammo)!))throw new InvalidOperationException("Cannot give bolts");c.Stats![StatsEnumerated.Crossbows]=35;c.Stats[StatsEnumerated.Perception]=30;c.Stats[StatsEnumerated.FriendlyFire]=30;c.Stats[StatsEnumerated.Dexterity]=25;c.Orders|=CharacterOrders.Ranged;CharacterRefresh.Refresh(p.Data,c,CharacterRefreshKind.Equipment);}
    void WriteDeck(BinaryWriter wr)
    {
        wr.Write(started);wr.Write(crew.Count);
        foreach(var (b,id,k) in crew){wr.Write(b.Value);wr.Write(id.Value);wr.Write(k);}
        if (pendingLanding.Count==0 && returning.Count==0) return; // Ordinary saves stay byte-compatible with the original MCB1 deck.
        wr.Write(0x314e4c44); wr.Write(pendingLanding.Count); // DLN1: indices into the deck rows just written.
        for (int i=0;i<crew.Count;++i) if(pendingLanding.ContainsKey(crew[i])) wr.Write(i);
        if (lostPlatform.Count==0 && returning.Count==0) return; // Ordinary saves without any extras keep their old length.
        wr.Write(0x31534c44); wr.Write(lostPlatform.Count);
        for (int i=0;i<crew.Count;++i) if(lostPlatform.TryGetValue(crew[i],out var p)) { wr.Write(i); wr.Write(p.X); wr.Write(p.Y); wr.Write(p.Z); }
        WriteReturns(wr);
    }
    void ReadDeck(BinaryReader br)
    {
        started=br.ReadBoolean();int n=br.ReadInt32();if((uint)n>10000) throw new InvalidDataException();
        for(int i=0;i<n;i++){var b=new LastingId(br.ReadUInt64());var id=new LastingId(br.ReadUInt64());int k=br.ReadInt32();
            if(b.IsNone||id.IsNone||(uint)k>=7) throw new InvalidDataException();crew.Add((b,id,k));}
        if (br.BaseStream.Position==br.BaseStream.Length) return;
        if (br.ReadInt32()!=0x314e4c44) throw new InvalidDataException("Invalid deck landing extension");
        int count=br.ReadInt32(); if ((uint)count>(uint)n) throw new InvalidDataException("Invalid deck landing count");
        for(int i=0;i<count;i++){int index=br.ReadInt32();if((uint)index>=(uint)n || !pendingLanding.TryAdd(crew[index],0)) throw new InvalidDataException("Invalid pending deck place");}
        if (br.BaseStream.Position==br.BaseStream.Length) return;
        if (br.ReadInt32()!=0x31534c44) throw new InvalidDataException("Invalid lost-platform extension");
        int lost=br.ReadInt32(); if ((uint)lost>(uint)count) throw new InvalidDataException("Invalid lost-platform count");
        for(int i=0;i<lost;++i){int index=br.ReadInt32();var p=new Vector3(br.ReadSingle(),br.ReadSingle(),br.ReadSingle());
            if ((uint)index>=(uint)n || !pendingLanding.ContainsKey(crew[index]) || !float.IsFinite(p.LengthSquared()) || !lostPlatform.TryAdd(crew[index],p))
                throw new InvalidDataException("Invalid lost platform");}
        ReadReturns(br);
        if (br.BaseStream.Position!=br.BaseStream.Length) throw new InvalidDataException("Invalid deck landing length");
    }
    void DeckAudit(World w){var t=w.Characters;log("DECK "+JsonSerializer.Serialize(new {tick=w.Tick,started,waiting=0,cages=seats.Count,occupied=seats.Count(s=>Try(w,w.LastingIds.Find(s.Npc),out int n)&&t.Cold(n) is {} c&&c.IsImprisoned&&c.InWhat==s.Key&&c.ModHold!=null),perBeast=crew.Select(q=>q.Beast).Distinct().Select(b=>new{gunners=crew.Count(q=>q.Beast==b),prisoners=seats.Count(s=>s.Beast==b)}),shots=w.SystemOf<CombatSystem>()?.ProjectilesFired,teams=w.Squads.All.Where(s=>s.Members.Any(id=>Try(w,id,out int n)&&t.Cold(n)!.IsPlayer)).Select(s=>new{s.TemplateId,s.Name,count=s.Members.Count}),beasts=crew.Select(q=>q.Beast).Distinct().Where(b=>Try(w,w.LastingIds.Find(b),out _)).Select(b=>{var id=w.LastingIds.Find(b);var c=t.Cold(id.Slot)!;return new{id=id.ToString(),age=c.Stats?.Scale,scale=c.Medical?.ScaleK,bag=c.Inventory?.Backpack?.Record,cargoWidth=c.Inventory?.Backpack?.Contents?.Width,cargoHeight=c.Inventory?.Backpack?.Contents?.Height};}),riders=crew.Where(q=>Try(w,w.LastingIds.Find(q.Gunner),out _)).Select(q=>{var id=w.LastingIds.Find(q.Gunner);var c=t.Cold(id.Slot)!;var h=t.Next[id.Slot];var cs=w.SystemOf<CombatSystem>()!.StateOf(id);return new{id=id.ToString(),cs.Shots,cs.ShotTick,cs.TargetSlot,cs.RangedState,cs.Loaded,q.Pad,held=c.ModHold!=null,bow=c.Fighter?.Crossbow?.Data.StringId,ammo=c.Inventory!.All().Where(v=>v.Record==Ammo).Sum(v=>v.Charges*v.Quantity),aim=c.RangedCombatMode,crossbows=c.Stats![StatsEnumerated.Crossbows],combat=c.InCombat,x=h.Position.X,y=h.Position.Y,z=h.Position.Z};})}));}
}
