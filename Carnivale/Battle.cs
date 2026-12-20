using System.Numerics;

namespace SentinelAzure;

// World X/Z coordinates. Percentages are 0..100. Times on casts and
// statuses are seconds, timestamps and elapsed times are milliseconds.
internal sealed record Foe
{
    public ulong Id {get;init;}
    public uint BaseId {get;init;}
    public uint NameId {get;init;}
    public string Name {get;init;}="";
    public Vector2 Pos {get;init;}
    public float Radius {get;init;}=1;
    public float Rotation {get;init;}
    public Vector2 Forward=>new(MathF.Sin(Rotation),MathF.Cos(Rotation));
    public int Hp {get;init;}=100;
    public uint CurrentHp {get;init;}
    public uint MaxHp {get;init;}
    public bool Targetable {get;init;}=true;
    public uint Cast {get;init;}
    public string CastName {get;init;}="";
    public bool Interruptible {get;init;}
    public float Left {get;init;}
    public Vector2? CastPos {get;init;}
    public ulong CastTarget {get;init;}
    public int Shape {get;init;}
    public float Range {get;init;}
    public float Width {get;init;}
    public Dictionary<uint,float> Status {get;init;}=[];
    public bool Has(params uint[] ids)=>ids.Any(Status.ContainsKey);
    public bool Is(params uint[] ids)=>ids.Contains(BaseId);
    public bool Casting(params uint[] ids)=>Cast!=0 && ids.Contains(Cast);
    public bool Named(string part)=>Name.Contains(part,StringComparison.OrdinalIgnoreCase);
    public bool Casting(string part)=>Cast!=0 && CastName.Contains(part,StringComparison.OrdinalIgnoreCase);
}
internal sealed record Battle
{
    public int Stage {get;init;}
    public int Act {get;init;}=1;
    public long Now {get;init;}
    public long Elapsed {get;init;}
    public Vector2 Pos {get;init;}=new(100,100);
    public ulong PlayerId {get;init;}
    public int Hp {get;init;}=100;
    public int Mp {get;init;}=10000;
    public bool InCombat {get;init;}
    public Foe[] Enemies {get;init;}=[];
    public Foe[] Targets=>Enemies.Where(e=>e.Targetable).ToArray();
    public Foe? Boss=>Targets.OrderByDescending(e=>e.MaxHp).ThenBy(e=>e.Id).FirstOrDefault();
    public Dictionary<uint,float> Status {get;init;}=[];
    public bool Has(params uint[] ids)=>ids.Any(Status.ContainsKey);
    public HashSet<int> Equipped {get;init;}=[];
    public HashSet<int> Ready {get;init;}=[];
    public Dictionary<int,long> LastUse {get;init;}=[];
    public long Since(int spell)=>LastUse.TryGetValue(spell,out var last)?Now-last:long.MaxValue;
    public float Distance(Foe target)=>Math.Max(0,Vector2.Distance(Pos,target.Pos)-target.Radius);
    public bool Can(int spell)=>Ready.Contains(spell);
    public int Pick(params int[] spells)=>spells.FirstOrDefault(Can);
}
internal enum Play { Wait, Cast, Move, Face, Pause }
internal readonly record struct Intent(Play Kind,string Reason,int Spell=0,ulong Target=0,Vector2? Point=null)
{
    public static Intent Wait(string why)=>new(Play.Wait,why);
    public static Intent Pause(string why)=>new(Play.Pause,why);
    public static Intent Move(Vector2 to,string why)=>new(Play.Move,why,Point:to);
    public static Intent Face(Vector2 to,string why)=>new(Play.Face,why,Point:to);
    // A null target casts on self. A point supplies a ground target (e.g. Loom).
    public static Intent Cast(int spell,Foe? target,string why,Vector2? point=null)=>
        spell>0?new(Play.Cast,why,spell,target?.Id??0,point):Wait(why);
}
