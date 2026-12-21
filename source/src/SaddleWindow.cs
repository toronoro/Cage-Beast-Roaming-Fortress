using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Globalization;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Localisation;
using Meitou.Modding;
using Meitou.Simulation;

namespace CageBeastMobile;
internal static class SaddleText
{
    internal static string T(string en,string ru) => Loc.Language.Code.StartsWith("ru",StringComparison.OrdinalIgnoreCase) ? ru : en;
    static readonly string[] PadEn=["Centre", "Left front", "Left middle", "Left rear", "Right front", "Right middle", "Right rear"];
    static readonly string[] PadRu=["Центр", "Слева спереди", "Слева посередине", "Слева сзади", "Справа спереди", "Справа посередине", "Справа сзади"];
    internal static string Pad(int k) => T(PadEn[k],PadRu[k]);
    internal static string Cage(int k) => T(SeatLayout.Name(k),PadRu[new[]{3,6,2,5,1,4}[k]]);
    internal static string Issue(CageIssue issue) => issue switch {
        CageIssue.NoHandler=>T("Select an available squad member","Выбери боеспособного носильщика"),
        CageIssue.TooFar=>T("Move closer to the beast","Подойди ближе к зверю"),
        CageIssue.NoBeast=>T("Saddled beast unavailable","Оседланный зверь недоступен"),
        CageIssue.Changed=>T("The cage or captive changed. Choose again.","Клетка или пленник изменились. Выбери снова."),
        CageIssue.Age=>T("Age below 100: unload only","Возраст ниже 100: только высадка"),
        CageIssue.NoCargo=>T("Carry a living captive to load","Для посадки возьми живого пленника на плечо"),
        CageIssue.NoShoulder=>T("Pickup needs a free shoulder and usable left arm","Нужны свободное плечо и рабочая левая рука"),
        CageIssue.Leaving=>T("The captive is already leaving","Уже идёт высадка пленника"),
        CageIssue.Unavailable=>T("This captive is unavailable","Этого пленника сейчас нельзя забрать"),
        CageIssue.DeckChanged=>T("The deck changed. Choose again.","Состав палубы изменился. Нажми ещё раз."),
        CageIssue.DeckBlocked=>T("No safe group exit. Move the beast and retry.","Высадка небезопасна. Перемести зверя и повтори."),
        CageIssue.PatientChanged=>T("Check the injured squadmate on your shoulder.","Проверь раненого бойца на плече."),
        CageIssue.Landing=>T("No safe exit for the remaining riders","Для оставшихся пассажиров нет безопасного выхода"),
        _=>T("Transfer failed. Check the cage and try again.","Передача не удалась. Проверь клетку и повтори.")
    };
}
internal sealed class SaddleWindow
{
    internal const string Id="saddle";
    readonly Func<bool> open, isOpen;
    readonly Action close;
    internal SaddleWindow(ModInterface ui) : this(()=>ui.OpenWindow(Id),()=>ui.IsWindowOpen(Id),()=>ui.CloseWindow(Id)) { }
    internal SaddleWindow(Func<bool> open,Func<bool> isOpen,Action close) { this.open=open; this.isOpen=isOpen; this.close=close; }
    int world;
    View? latest;
    UiMenuContext? context;
    CharacterId target=CharacterId.None;
    LastingId stable;
    CharacterId[] selected=[];
    bool cages;
    string care="";
    long serial,pending;
    CageIssue refusal;
    readonly Dictionary<string,Request> shown=[];
    static string T(string en,string ru)=>SaddleText.T(en,ru);
    static string Short(string s) => s.Length>20 ? s[..19]+"…" : s;
    Rig? Current => latest?.Rigs.FirstOrDefault(r=>r.Id==target && (stable.IsNone || r.Stable==stable));
    internal void Frame(int number,View? view,IReadOnlyList<CharacterId> actors,bool visible)
    {
        latest=view;
        if(context!=null) {
            if(number!=world || !visible || !isOpen() || !cages && (Current==null || !actors.SequenceEqual(selected))) Close();
            else {
                // A pending transfer stays pinned to its original handler. New selection is only for the next click.
                if(cages && !actors.SequenceEqual(selected)) {selected=actors.ToArray();refusal=CageIssue.None;shown.Clear();}
                if(pending!=0 && view?.Reply is {} answer && answer.Ticket==pending) {
                    pending=0;refusal=answer.Issue;shown.Clear();
                    if(refusal==CageIssue.None) Close();
                }
            }
        }
        world=number;
    }
    void Close() { context=null;pending=0;refusal=CageIssue.None;shown.Clear();if(isOpen()) close(); }
    internal UiMenuVerb MenuRow(UiMenuContext q,Rig rig)
    {
        int origin=world;
        return new UiMenuVerb(T("Saddle…","Седло…"),()=>{
            if(origin!=world) return;
            selected=q.Selected.ToArray(); target=rig.Id; stable=rig.Stable; context=q; cages=false; care=rig.Player?"":"Aid"; pending=0; refusal=CageIssue.None; shown.Clear();
            if(Current==null || !open()) Close();
        });
    }
    internal static MyGuiLayout Layout()
    {
        static string Widget(string type,string skin,string key,string pos) => $"<Widget type='{type}' skin='{skin}' name='{key}' position_real='{pos}'>{(key=="Hint" ? "<Property key='WordWrap' value='true'/>" : "")}<Property key='TextAlign' value='Center'/></Widget>";
        static string Button(string id,string pos)=>Widget("Button","Kenshi_Button1",id,pos);
        string rows=string.Concat(Enumerable.Range(0,7).Select(i=>Button("Seat"+i,"0.04 "+(0.245+i*0.091).ToString("0.000",CultureInfo.InvariantCulture)+" 0.92 0.082")));
        return MyGuiReader.ParseLayout("<MyGUI type='Layout'><Widget type='Window' skin='Kenshi_WindowCX' name='Root' position='0 0 604 426' layer='Window'>"+
            "<Property key='Caption' value='Saddle'/>"+Button("Deck","0.02 0.02 0.20 0.09")+Button("Cages","0.23 0.02 0.21 0.09")+Button("Aid","0.45 0.02 0.29 0.09")+Button("Talk","0.75 0.02 0.23 0.09")+
            Widget("TextBox","Kenshi_TextboxStandardText","Hint","0.02 0.114 0.96 0.126")+rows+Button("Beast","0.03 0.90 0.46 0.08")+Button("OffAll","0.03 0.90 0.59 0.093")+Button("Done","0.64 0.90 0.33 0.093")+"</Widget></MyGUI>");
    }
    internal void Bind(UiWindowBind data)
    {
        var b=data.Bindings; shown.Clear();
        void Button(string key,string caption,bool live){ b.Text[key]=caption; b.Actions[key]=key; if(live)b.Disabled.Remove(key);else b.Disabled.Add(key); }
        Button("Done",T("Close","Закрыть"),true);Button("Deck",T("Deck","Палуба"),(cages || care.Length>0) && pending==0 && Current?.Player==true);Button("Cages",T("Cages","Клетки"),!cages && pending==0 && Current?.Player==true);
        Button("Aid",T("First Aid","Лечение"),care!="Aid" && pending==0 && Current!=null);Button("Talk",T("Talk","Разговор"),care!="Talk" && pending==0 && Current!=null); b.Hidden.Add("Beast"); b.Hidden.Add("OffAll");
        b.Text["Root"]=T("Cage Beast saddle","Седло Cage Beast");
        var r=Current;
        if(care.Length>0 && context!=null) {BindCare(b,r,Button);return;}
        if(cages && context!=null) { BindCages(b,r,Button);return; }
        if(context==null || r==null || latest==null) return;
        if(r.Player) {
            b.Hidden.Remove("OffAll");
            bool live=pending==0 && !r.Stable.IsNone && r.Deck.Any(p=>!p.Stable.IsNone);
            Button("OffAll",T("Disembark all","Высадить всех"),live);
            if(live) shown["OffAll"]=new Request("deck-off-all",-1,r.Id,[r.Id]){Tick=0,ExpectedCarrier=r.Stable,ExpectedDeck=r.Deck.Select(p=>p.Stable).ToArray()};
        }
        var a=selected.Length==1 ? latest.Players.FirstOrDefault(p=>p.Id==selected[0]) : null;
        bool mine=a!=null && r.Deck.Any(p=>!p.Stable.IsNone && p.Who==a.Id);
        bool near=a!=null && Vector3.DistanceSquared(a.Position,r.Position)<=64*64;
        bool rescue=!mine && near && a!=null && !a.Patient.IsNone && r.Player &&
            r.SaddleEligible && r.Awake && r.Alongside.Contains(a.Id);
        string hint=a==null ? T("Select one squad member","Выбери одного бойца") : mine ? T("Choose your seat to dismount","Нажми своё место для высадки") :
            !r.SaddleEligible ? T("Legacy saddle: exit only","Старое седло: только высадка") : !r.Awake ? T("Wait for the beast to wake","Дождись пробуждения зверя") :
            !near ? T("Move closer to the beast","Подойди ближе к зверю") : !a.Ready ? T("Fighter unavailable","Боец не готов к посадке") : T("Choose an empty seat","Выбери свободное место");
        if (!mine && near && a?.CanLift==true && r.Alongside.Contains(a.Id)) hint=T("Choose a passenger to lift or an empty seat","Выбери раненого, тело или свободное место");
        if (rescue) hint=r.Deck.Any(p=>p.Stable.IsNone) ? T("Choose a seat for the injured fighter","Выбери место для раненого") : T("Deck full","Палуба заполнена");
        b.Text["Hint"]=pending!=0 ? T("Waiting for a game tick…","Ожидание хода игры…") : refusal!=CageIssue.None ? SaddleText.Issue(refusal) : (a==null ? "" : Short(a.Name)+": ")+hint;
        void Row(int i,string text,string? verb,int slot,LastingId occupant)
        {
            string key="Seat"+i; Button(key,text,verb!=null && pending==0);
            if(verb!=null) shown[key]=new Request(verb,slot,r.Id,selected){Tick=0,ExpectedCarrier=r.Stable,ExpectedOccupant=occupant,
                ExpectedCargo=verb=="deck-patient" ? a!.Patient : CharacterId.None};
        }
        for(int i=0;i<7;i++)
        {
            var p=r.Deck[i]; bool empty=p.Stable.IsNone, own=!empty && a!=null && p.Who==a.Id;
            if(!empty && p.Condition!=DeckCondition.Awake) {
                bool dead=p.Condition==DeckCondition.Dead;
                bool enabled=!own && !mine && near && a!.CanLift && r.Awake && p.Liftable && r.Alongside.Contains(a.Id);
                string name=p.Name.Length==0?T("Occupied","Занято"):p.Name.Length>12?p.Name[..11]+"…":p.Name;
                string place=i==0?SaddleText.Pad(i):i<=3?T("L","Л")+i:T("R","П")+(i-3);
                string status=dead?T("dead","мёртв"):T("unconscious","без сознания");
                string act=dead?T("Take body","Забрать тело"):T("Lift","Взять на плечо");
                Row(i,place+" — "+name+" · "+status+(enabled?" · "+act:""),enabled?(dead?"deck-body":"deck-rescue"):null,i,p.Stable);
                continue;
            }
            if (empty && rescue) {
                Row(i,SaddleText.Pad(i)+T(" — Load injured"," — Уложить раненого"),"deck-patient",i,p.Stable);
                continue;
            }
            bool board=empty && r.SaddleEligible && r.Awake && near && a!.Ready && !mine;
            string state=empty ? (board ? T("Board","Сесть") : T("Empty","Свободно")) : (own ? T("Dismount · ","Спешиться · ") : "")+(p.Name.Length==0 ? T("Occupied","Занято") : Short(p.Name));
            Row(i,SaddleText.Pad(i)+" — "+state,own ? "deck-off" : board ? "deck-on" : null,i,p.Stable);
        }
    }
    void BindCare(UiBindings b,Rig? r,Action<string,string,bool> button) {
        var a=selected.Length==1?latest?.Players.FirstOrDefault(p=>p.Id==selected[0]):null;
        bool aid=care=="Aid", mounted=r?.Player==true && a!=null && r.Deck.Any(p=>p.Who==a.Id && !p.Stable.IsNone);
        bool deck=aid && mounted, ready=a?.CageHandler==true && (deck || r?.CareFeet.Contains(a.Id)==true);
        b.Text["Hint"]=a==null?T("Select one squad member","Выбери одного бойца"):deck?T("Treat a deck rider or your beast","Выбери пассажира или своего зверя"):
            ready?T("Choose the captive by cage","Выбери клетку нужного пленника"):T("Stand beside the beast on its floor","Встань рядом со зверем на том же этаже");
        void Offer(string key,string label,string verb,int side,LastingId who,bool valid) {
            bool live=ready && valid && r!=null && !who.IsNone;
            button(key,label,live);if(live) shown[key]=new Request(verb,side,r!.Id,[a!.Id]){Tick=0,ExpectedCarrier=r.Stable,ExpectedOccupant=who};
        }
        for(int i=0;i<7;i++) {
            string key="Seat"+i;
            if(r==null || !deck && i==6) {b.Hidden.Add(key);continue;}
            if(deck) {
                var p=r.Deck[i];Offer(key,SaddleText.Pad(i)+" — "+(p.Stable.IsNone?T("Empty","Свободно"):Short(p.Name)),"deck-aid",i,p.Stable,!p.Who.IsNone && p.Condition!=DeckCondition.Dead);
            } else {
                int k=SeatLayout.MenuOrder[i];var who=r.Cages[k];Offer(key,SaddleText.Cage(k)+" — "+(who.IsNone?T("Empty","Свободно"):Short(r.Occupants[k])),aid?"cage-aid":"cage-talk",k,who,r.CageIssues[k]==CageIssue.None);
            }
        }
        if(deck) {b.Hidden.Remove("Beast");Offer("Beast",T("Treat carrier","Лечить зверя"),"deck-aid",-1,r!.Stable,true);}
    }
    void BindCages(UiBindings b,Rig? r,Action<string,string,bool> button)
    {
        // Preserve group selection: pick the first qualified selected handler for each action, then pin them on click.
        DeckActor[] handlers=latest==null ? [] : selected.Select(id=>latest.Players.FirstOrDefault(p=>p.Id==id)).OfType<DeckActor>().Where(p=>p.CageHandler).ToArray();
        DeckActor[] near=r==null ? [] : handlers.Where(p=>Seats.InCageReach(p.Position,r.Position)).ToArray();
        var loader=near.FirstOrDefault(p=>!p.Cargo.IsNone);var picker=near.FirstOrDefault(p=>p.CanPickUp);
        string hint=pending!=0 ? T("Waiting for a game tick…","Ожидание хода игры…") : refusal!=CageIssue.None ? SaddleText.Issue(refusal) :
            r==null ? SaddleText.Issue(CageIssue.NoBeast) : handlers.Length==0 ? SaddleText.Issue(CageIssue.NoHandler) :
            near.Length==0 ? SaddleText.Issue(CageIssue.TooFar) : !r.SaddleEligible ? SaddleText.Issue(CageIssue.Age) :
            loader==null && r.Cages.Any(id=>!id.IsNone) && picker==null ? SaddleText.Issue(CageIssue.NoShoulder) :
            loader==null && r.Cages.All(id=>id.IsNone) ? SaddleText.Issue(CageIssue.NoCargo) :
            loader==null ? T("Pick up a captive; carry one to load","Забрать — на плечо. Для посадки нужен пленник.") :
            picker==null ? T("Choose an empty cage","Выбери свободную клетку") : T("Choose a cage","Выбери клетку");
        b.Text["Hint"]=hint;
        void Action(int row,string label,string verb,int k,DeckActor? actor,bool cage) {
            var key="Seat"+row;bool live=pending==0 && actor!=null && r!=null;
            button(key,label,live);
            if(live) shown[key]=new Request(verb,k,r!.Id,[actor!.Id]){Tick=0,ExpectedCarrier=r.Stable,CheckCage=cage,
                ExpectedOccupant=cage?r.Cages[k]:LastingId.None,ExpectedCargo=verb=="load"?actor.Cargo:CharacterId.None};
        }
        for(int i=0;i<SeatLayout.Count;i++) {
            int k=SeatLayout.MenuOrder[i];var place=SaddleText.Cage(k);
            if(r==null) {button("Seat"+i,place,false);continue;}
            bool empty=r.Cages[k].IsNone;var issue=r.CageIssues.Length>k?r.CageIssues[k]:CageIssue.Unavailable;
            var actor=empty ? (r.SaddleEligible?loader:null) : (issue==CageIssue.None?picker:null);
            string name=r.Occupants[k].Length==0?T("Occupied","Занято"):Short(r.Occupants[k]);
            string label=empty ? (actor==null ? place+" — "+T("Empty","Свободно") : T("Load: ","Посадить: ")+place) :
                (actor==null ? "" : T("Pick Up: ","Забрать: "))+place+" · "+name+(issue==CageIssue.Leaving?T(" · leaving"," · высадка"):"");
            Action(i,label,empty?"load":"pickup",k,actor,true);
        }
        if(r is {SaddleEligible:false} && r.Deck.Any(p=>!p.Stable.IsNone))
            Action(6,T("Legacy: dismount crew","Старое седло: высадить экипаж"),"uncrew",0,r.LegacyExit?near.FirstOrDefault():null,false);
        else b.Hidden.Add("Seat6");
    }
    internal void Click(MyGuiEvent e)
    {
        if(e.Widget=="Done" || e.Action.Equals("close",StringComparison.OrdinalIgnoreCase)){Close();return;}
        if(context==null || pending!=0 || Current==null) return;
        if(e.Widget is "Deck" or "Cages" or "Aid" or "Talk"){ if(!Current.Player && e.Widget is ("Deck" or "Cages")) return; cages=e.Widget=="Cages";care=e.Widget is ("Aid" or "Talk")?e.Widget:"";refusal=CageIssue.None;shown.Clear();return; }
        if(!shown.TryGetValue(e.Widget,out var req)) return;
        if(cages || req.Verb is "deck-off-all" or "deck-patient") {
            pending=++serial;refusal=CageIssue.None;shown.Clear();
            context.Enqueue(req with {Tick=context.Tick+1,Ticket=pending});
        } else { context.Enqueue(req with {Tick=context.Tick+1});Close(); }
    }
}
