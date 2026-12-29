using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Text.Json;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Game.Ui;

namespace CageBeastMobile;
public sealed record Request(string Verb, int Side, CharacterId Beast, CharacterId[] Actors) : SimCommand
{
    public LastingId ExpectedCarrier { get; init; }
    public LastingId[] ExpectedDeck { get; init; } = [];
    public bool CheckCage { get; init; }
    public long Ticket { get; init; }
    public CharacterId ExpectedCargo { get; init; } = CharacterId.None;
    public LastingId ExpectedOccupant { get; init; }
}
public sealed record DeckPlace(LastingId Stable, CharacterId Who, string Name) { public DeckCondition Condition {get;init;} public bool Liftable {get;init;} }
public sealed record DeckActor(CharacterId Id, string Name, Vector3 Position, bool Ready) { public bool CanLift {get;init;} public bool CageHandler {get;init;} public bool CanPickUp {get;init;} public CharacterId Cargo {get;init;}=CharacterId.None; public CharacterId Patient {get;init;}=CharacterId.None; }
public sealed record Rig(CharacterId Id, bool Player, bool SaddleEligible, string[] Occupants, LastingId Stable, Vector3 Position, bool Awake, DeckPlace[] Deck, LastingId[] Cages) { public CharacterId[] Alongside {get;init;}=[]; public CharacterId[] CareFeet {get;init;}=[]; public CageIssue[] CageIssues {get;init;}=[]; public bool LegacyExit {get;init;} }
public sealed record Rider(CharacterId Actor, CharacterId Carrier, LastingId StableCarrier, int Side, bool Awake) {public LastingId Occupant {get;init;} public bool Locked {get;init;}}
public sealed record View(Rig[] Rigs, Rider[] CapturedPlayers, DeckActor[] Players) { public CageReply? Reply {get;init;} }
public sealed class Entry : IMod, IUiExtension, IModDataPhase
{
    public const string Owner = "project.cagebeast.mobile", Animal = "42067-small_changes_otto.mod", Bag = "1-CageBeastMobile.mod";
    public string Id => Owner;

    string skin = "not initialized";
    public void EditData(ModDataContext c)
    {
        // 0.25 writes spawn-at's Dust Bandit under this exact template key. Without a real template
        // LoadWildPlatoon leaves the existing native platoon file on disk but never materializes its member.
        // Empty and unreferenced: enables loading saved members, never spawns or replaces a character.
        const string dust = "sandbox 510-gamedata.base";
        if (c.Data.Find("510-gamedata.base") != null && c.Data.Find(dust) == null)
            c.Add(dust, Meitou.Data.Fcs.FcsRecordType.SquadTemplate, "Dust Bandit (console save template)");
        MarketRules.EditShops(c);
        skin = StockSaddle.Attach(c);
        NomadPanniers.Attach(c);
    }

    View? latest;
    SaddleWindow window = null!;
    // Stock 1280-wide HUD gives each verb only 192 px. Keep the side and the action visible.
    public void Initialize(ModContext c)
    {
        Seats.CheckCarryLink();
        BalanceOptions.Register(c);
        c.Harmony.PatchAll(typeof(Entry).Assembly);
        StockSaddle.Prioritize(c);
        c.AddSystem("seats", w => new Seats(c.Log, new PackPose(w.Find<Meitou.Simulation.Movement.AnimationSystem>())), SystemAnchor.End);
        c.AddUi(this);
        window = new SaddleWindow(c.Interface);
        c.AddWindow(SaddleWindow.Id, SaddleWindow.Layout(), window.Bind, window.Click);
        c.AddFrame(f => {
            var v = f.Snapshot.Extra<View>();
            Volatile.Write(ref latest, v);
            window.Frame(f.WorldNumber, v, f.Selected, f.UiVisible);
        });
        foreach (var verb in new[]
        {
            "spawn",
            "load",
            "pickup",
            "free",
            "inspect",
            "escape"
        }

        )
        {
            string v = verb;
            c.AddConsoleCommand("cb" + v, "cb" + v + (v is "load" or "free" or "pickup" ? " left-rear|right-rear|left-mid|right-mid|left-front|right-front" : ""), "Cage Beast: " + v, q =>
            {
                int side = 0;
                if (v is "load" or "free" or "pickup")
                {
                    if (q.Arguments.Count != 1 || !SeatLayout.Valid(side = SeatLayout.Parse(q.Arguments[0])))
                        return "Use left-rear, right-rear, left-mid, right-mid, left-front or right-front.";
                }

                q.Enqueue(new Request(v, side, CharacterId.None, q.Selected.ToArray()) { Tick = q.Tick + 1 });
                return "Cage Beast: queued " + v;
            });
        }

        c.Log("Cage Beast Mobile 0.4.42 initialized; " + skin);
    }

    internal static UiMenuVerb[] PrisonerVerbs(UiMenuContext menu,Rider r) {
        UiMenuVerb Verb(string caption,string verb,bool live) => new(caption,()=>menu.Enqueue(new Request(verb,r.Side,r.Carrier,[r.Actor])
            {Tick=menu.Tick+1,ExpectedCarrier=r.StableCarrier,ExpectedOccupant=r.Occupant})) {Unavailable=!live};
        return [Verb(SaddleText.T("Pick Cage Lock","Взломать клетку"),"pick-cage",r.Awake && r.Locked && !r.Carrier.IsNone),
            Verb(SaddleText.T("Escape Cage","Покинуть клетку"),"escape",r.Awake && !r.Locked && !r.Carrier.IsNone)];
    }

    public void Register(UiRegistration ui) => ui.AddCharacterMenuVerbs(Menu);
    IEnumerable<UiMenuVerb> Menu(UiMenuContext q)
    {
        var view = Volatile.Read(ref latest);
        if (view is null) return [];
        // Address one selected prisoner, never an arbitrary occupant of a neutral rig.
        var rider = view.CapturedPlayers.FirstOrDefault(r => q.Selected.Count==1 && q.Selected[0]==r.Actor &&
            (q.Target.Id == r.Actor || q.Target.Id == r.Carrier));
        if (rider != null)
            return PrisonerVerbs(q,rider);
        if (q.Target.RecordId != Animal) return [];
        var rig = view.Rigs.FirstOrDefault(r => r.Id == q.Target.Id);
        if (rig == null || !rig.Player && !rig.Cages.Any(id=>!id.IsNone))
            return[];
        return [window.MenuRow(q, rig)];
    }

}
