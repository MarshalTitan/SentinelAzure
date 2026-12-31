using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace SentinelAzure;

internal sealed record AzureSpell
{
    public int Number { get; init; }
    public string Name { get; init; } = "";
    public string Type { get; init; } = "";
    public string Element { get; init; } = "";
    public int Rank { get; init; }
    public uint Icon { get; init; }
    public uint ActionId { get; init; }
    public AzureSource[] Sources { get; init; } = [];
}
internal sealed record AzureSource
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Enemy { get; init; } = "";
    public string Location { get; init; } = "";
    public float X { get; init; }
    public float Y { get; init; }
    public int Level { get; init; }
    public string Condition { get; init; } = "";
    public string Ability { get; init; } = "";
    public int Stage { get; init; }
    public int RequiredSpells { get; init; }
    public int[] Prerequisites { get; init; } = [];
    public uint TerritoryId { get; init; }
    public uint EnemyId { get; init; }
    public uint ActionId { get; init; }
    public uint DutyId { get; init; }
    public uint ItemId { get; init; }
    public int ItemLevel { get; init; }
    public bool Unrestricted { get; init; }
    public int Players { get; init; }
    public bool World => Kind is "World" or "Special" or "Fate";
}
internal sealed record Services(IDalamudPluginInterface Pi, ICommandManager Commands, IFramework Framework,
    IClientState Client, IPlayerState Player, IObjectTable Objects, ICondition Condition, IGameGui Gui,
    IDataManager Data, ITextureProvider Textures, ITargetManager Targets, IPartyList Party, IPluginLog Log,
    IUnlockState Unlock, IAetheryteList Aetherytes, IDutyState Duty, IFateTable Fates)
{
    internal SentinelCore.Navigation.MtrNavigation Nav { get; } = new(Pi,"SentinelAzure",
        ()=>Client.TerritoryType,()=>Objects.LocalPlayer?.Position,"Blue Mage",70);
}

internal sealed partial class Progress
{
    public bool Valid, OnBlue;
    public int Level, MaxLevel, ItemLevel, Durability=-1;
    public uint Territory;
    public Vector2? MapPosition;
    public HashSet<int> Learned = [], Equipped = [], Cleared = [], Totems = [];
    public Dictionary<int,uint> ActionIds = [], Icons = [];
    public Dictionary<int,string> Names = [];
    public Dictionary<uint,bool> Duties = [];
    public Dictionary<uint,int> TeleportGil=[], DutyLevels=[], DutyItems=[];
    public int PartySize=1;
    public List<string> Equipment = [];
    public List<Objective> Quests = [], Weekly = [], Achievements = [], Log = [];
}
internal sealed record Objective(string Name, bool? Done, string Hint="", uint Id=0);

internal enum Activity { Running, Learned, Attempt, Unavailable, Blocked, Paused }
internal sealed record HuntResult(Activity State, string Message);
