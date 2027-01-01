namespace BepInEx.CupheadPracticeMod.Components;

internal enum DiceGateLocation {
    Isle1,
    Isle2
}

internal enum DiceGatePassage {
    Blocked,
    Open
}

internal sealed class DiceGateLoadOptions {
    public DiceGateLocation Location = DiceGateLocation.Isle1;
    public DiceGatePassage Passage = DiceGatePassage.Open;
}

internal enum WinScreenVariant {
    Boss,
    RunNGun
}

#if v1_3
internal enum BakeryVisit {
    FirstVisit,
    ReturnVisit,
    TrapdoorOpen
}
#endif

internal enum HouseCutscene {
    Without,
    With
}

internal sealed class HouseLoadOptions {
    public HouseCutscene Cutscene = HouseCutscene.Without;
}

internal sealed class WinScreenLoadOptions {
    public WinScreenVariant Variant = WinScreenVariant.Boss;
    public int Time = 60;
    public int Health = 3;
    public int Parries = 3;
    public int SuperMeter = 6;
    public int GoldCoin = 5;
    public bool NewBest = true;
}

internal sealed class StageLoadOptions {
    public readonly DicePalaceLoadOptions DicePalace;
    public readonly DiceGateLoadOptions DiceGate;
    public readonly WinScreenLoadOptions Scoreboard;
    public readonly HouseLoadOptions House;
#if v1_3
    public BakeryVisit Bakery = BakeryVisit.FirstVisit;
#endif

    public StageLoadOptions() {
        DicePalace = new DicePalaceLoadOptions();
        DiceGate = new DiceGateLoadOptions();
        Scoreboard = new WinScreenLoadOptions();
        House = new HouseLoadOptions();
    }
}
