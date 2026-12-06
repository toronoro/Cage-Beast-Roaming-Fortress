using System;
using System.Collections.Generic;
using Meitou.Modding;
namespace CageBeastMobile;
public sealed class BalanceOptions
{
    internal static readonly BalanceOptions Current=new();
    internal static ModSettingsGroup Group=null!;
    const string SkillHint="100% = vanilla. Age and training still count. With tuning, effective level is capped at 100.";
    const string HpHint="100% = vanilla (200 base HP per part). Age still counts; tuned maximum is 1,000 per part. Wounds scale with it.";
    const string RoamHint="Affects new slaver, mercenary and noble convoys and wild herds. Existing squads and traders stay.";
    const string RateHint="Relative weight in native encounter rolls. 100% = usual. Does not change other mods or global population settings.";
    const string CargoHint="Applies to both packs when created or loaded. Empty or rearrange items outside a smaller grid before saving and reloading.";
    volatile int skills=100,tough=100,hp=100,freq=100,pack; volatile bool roaming=true;
    [Setting("Skills (%)",Min=50,Max=300,Step=10,Hint=SkillHint)] public int Skills {get=>skills;set=>skills=Math.Clamp(value,50,300);}
    [Setting("Toughness (%)",Min=50,Max=300,Step=10,Hint=SkillHint)] public int Toughness {get=>tough;set=>tough=Math.Clamp(value,50,300);}
    [Setting("Health per body part (%)",Min=50,Max=500,Step=25,Hint=HpHint)] public int Health {get=>hp;set=>hp=Math.Clamp(value,50,500);}
    [Setting("Roaming NPC squads",Hint=RoamHint)] public bool Encounters {get=>roaming;set=>roaming=value;}
    [Setting("Encounter frequency (%)",Min=25,Max=300,Step=25,VisibleWhen=nameof(Encounters),Hint=RateHint)] public int Frequency {get=>freq;set=>freq=Math.Clamp(value,25,300);}
    internal static readonly string[] Labels=["400 (20 x 20, Garru)","480 (24 x 20)","576 (24 x 24)","648 (27 x 24)","720 (30 x 24)"];
    [Setting("Pack capacity (cells)",Options=["400 (20 x 20, Garru)","480 (24 x 20)","576 (24 x 24)","648 (27 x 24)","720 (30 x 24)"],Hint=CargoHint)] public string Cargo {get=>Labels[pack];set{int n=Array.IndexOf(Labels,value);if(n>=0)pack=n;}}
    internal (int w,int h) Size => pack switch {1=>(24,20),2=>(24,24),3=>(27,24),4=>(30,24),_=>(20,20)};
    internal static void Register(ModContext c){c.AddTranslations("ru",new Dictionary<string,string>{["Skills (%)"]="Навыки (%)",["Toughness (%)"]="Стойкость (%)",["Health per body part (%)"]="Здоровье частей тела (%)",["Roaming NPC squads"]="Странствующие отряды NPC",["Encounter frequency (%)"]="Частота встреч (%)",["Pack capacity (cells)"]="Вместимость рюкзаков (ячейки)",[Labels[0]]="400 (20 × 20, как у гарру)",[SkillHint]="100% — как в ванили. Возраст и тренировки учитываются. При настройке предел с учётом возраста — 100.",[HpHint]="100% — ванильные 200 базовых HP на часть тела. Возраст учитывается, максимум при настройке — 1000 HP. Доля ран сохраняется.",[RoamHint]="Только новые караваны работорговцев, наёмников, знать и дикие стада. Уже созданные отряды и торговцы останутся.",[RateHint]="Вес отрядов в обычном розыгрыше встреч. 100% — обычная частота. Общая численность населения не меняется.",[CargoHint]="Для обоих рюкзаков при создании или загрузке. Если груз за краем новой сетки, перед сохранением и загрузкой переложите его."});Group=c.AddSettings(Current);}
}
