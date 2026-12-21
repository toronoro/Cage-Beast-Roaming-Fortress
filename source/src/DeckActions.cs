using System;
using System.Collections.Generic;
using System.Linq;
using Meitou.Data.Gameplay.Ai;
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Locks;

namespace CageBeastMobile;
internal sealed partial class Seats
{
    internal static bool ReadyToBoard(CharacterCold c) => c.IsPlayer && Living(c) && c.Medical!.Incapacitated == false &&
        c.Animal == null && c.Appearance?.Animal == null && c.Fighter?.IsAnimal != true && c.CarriedBy.IsNone && c.Carrying.IsNone &&
        c.InSomething == HeldState.None && c.ModHold == null && c.DrawAnchor == null;

    // The deck index is not a cage index: 0 = centre; 1..3 left; 4..6 right (front to rear).
    void DeckAction(World w, Request q, int b, CharacterCold beast)
    {
        if ((uint)q.Side >= DeckLayout.Pads.Length || q.Actors.Length != 1 || q.Beast != w.Characters.IdOf(b)) return;
        var actor = q.Actors[0];
        if (actor == q.Beast || !Try(w,actor,out int n) || w.Characters.Cold(n) is not { IsPlayer:true } c || !Living(c)) return;
        var carrier = w.LastingIds.GetOrGive(q.Beast);
        if (carrier.IsNone) return;
        int index = crew.FindIndex(x => x.Beast == carrier && x.Pad == q.Side);
        if (q.Verb == "deck-off")
        {
            // A delayed click must never dislodge the next occupant, even if names match.
            if (Condition(c)!=DeckCondition.Awake || index < 0 || lostPlatform.ContainsKey(crew[index]) || crew[index].Gunner != q.ExpectedOccupant || crew[index].Gunner != c.LastingId ||
                !c.CarriedBy.IsNone || c.IsImprisoned || c.ModHold is {} h && h.By != CarrierId.Of(Entry.Owner, unchecked((int)carrier.Value))) return;
            if (!TryDeckLanding(w,b,q.Side,out var ground))
            { Say(w,SaddleText.T("No clear landing. Move the beast first.","Рядом нет места для высадки. Перемести зверя.")); return; }
            DropDeckAt(index);
            c.ModHold=null; c.ModClip=null;
            ref var hot = ref w.Characters.Next[n]; hot.Position=ground; hot.Velocity=Vector3.Zero;
            Say(w,c.Name+SaddleText.T(" dismounted.",": на земле."));
            return;
        }
        if (index >= 0 || !SaddleAge.Allowed(beast) || beast.Medical?.Incapacitated != false || !ReadyToBoard(c) ||
            Dist(Pos(w,n),Pos(w,b)) > Reach*Reach || (!c.LastingId.IsNone && crew.Exists(x => x.Gunner == c.LastingId)))
        { Say(w,SaddleText.T("Cannot board this seat now.","Сейчас занять это место нельзя.")); return; }
        var member=w.LastingIds.GetOrGive(actor);
        if (member.IsNone) return;
        // End the boarder's old walking task only. Do not issue orders to the beast or grant gear.
        TaskStart.End(w,n,TaskEnd.Stopped); c.Path=[];
        crew.Add((carrier,member,q.Side));
        Say(w,c.Name+": "+SaddleText.Pad(q.Side));
    }
    // Notify once per NPC/rider pair while a native walk-up or follow-and-talk is active.
    // The same orders also serve other dialogue; never assert contraband, change orders or force a reply.
    readonly HashSet<(CharacterId Speaker,CharacterId Rider)> announced=[];
    readonly HashSet<(CharacterId Speaker,CharacterId Rider)> addressing=[];
    void AnnounceRider(World w) {
        var t=w.Characters; addressing.Clear();
        if (!crew.Exists(row=>Try(w,w.LastingIds.Find(row.Gunner),out int i) && t.Cold(i)?.IsPlayer==true)) {
            announced.Clear();
            return;
        }
        for (int s=0;s<t.HighWater;s++) {
            if (!t.Next[s].Alive || t.Cold(s) is not { IsPlayer:false, Running:{} action } npc ||
                action.Row is not (TaskType.SeekAndTalkAndSendSignal or TaskType.FollowWhileTalking) ||
                !Try(w,action.Target,out int n) || t.Cold(n) is not { IsPlayer:true, ModHold:{} hold } rider || rider.LastingId.IsNone) continue;
            var row=crew.Find(r=>r.Gunner==rider.LastingId);
            if (row.Beast.IsNone || hold.By!=DeckOwner(row.Beast) || lostPlatform.ContainsKey(row) ||
                !Try(w,w.LastingIds.Find(row.Beast),out int b) || t.Cold(b) is not {IsPlayer:true} beast || !HasPack(beast)) continue;
            var pair=(t.IdOf(s),action.Target); addressing.Add(pair);
            if (announced.Add(pair)) w.Post(npc.Name+SaddleText.T(" wants to speak to "," обращается к ")+
                rider.Name+" — "+beast.Name+", "+SaddleText.Pad(row.Pad)+".");
        }
        if (announced.Count!=0) announced.RemoveWhere(pair=>!addressing.Contains(pair));
    }

    // First reserve distinct reachable places for the entire shown deck. A refusal has no side effects.
    CageIssue DisembarkAll(World w, Request q, int b, CharacterCold beast)
    {
        var owner=beast.LastingId;
        if(!beast.IsPlayer || owner.IsNone || q.ExpectedCarrier!=owner || q.Beast!=w.Characters.IdOf(b) ||
            q.Actors.Length!=1 || q.Actors[0]!=q.Beast || q.ExpectedDeck.Length!=DeckLayout.Pads.Length) return CageIssue.DeckChanged;
        var rows=crew.Select((row,index)=>(row,index)).Where(x=>x.row.Beast==owner).OrderByDescending(x=>x.index).ToArray();
        if(rows.Length==0 || rows.Length!=q.ExpectedDeck.Count(id=>!id.IsNone) ||
            rows.Any(x=>q.ExpectedDeck[x.row.Pad]!=x.row.Gunner)) return CageIssue.DeckChanged;
        var planner=new DeckLanding();
        var exits=new (int slot,Vector3 at)[rows.Length];
        for(int i=0;i<rows.Length;i++) {
            var row=rows[i].row;
            if(lostPlatform.ContainsKey(row) || !Try(w,w.LastingIds.Find(row.Gunner),out int n) ||
                w.Characters.Cold(n) is not {IsPlayer:true} c || !FreeOfOtherHolds(c,owner) ||
                !planner.TryFind(w,Pos(w,b),Yaw(w,b),row.Pad,out var p)) return CageIssue.DeckBlocked;
            exits[i]=(n,p);
        }
        for(int i=0;i<rows.Length;i++) { SetDown(w,exits[i].slot,exits[i].at); DropDeckAt(rows[i].index); }
        // Other exits in this same tick must include the newly landed bodies.
        landing.Reset();
        return CageIssue.None;
    }

    bool TryDeckLanding(World w,int beast,int pad,out Vector3 p) => landing.TryFind(w,Pos(w,beast),Yaw(w,beast),pad,out p);
}
