using System.Numerics;
using static SentinelAzure.DutyNavigation;

namespace SentinelAzure;

internal static class DutyNavigationTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool condition,string label)
        {
            if (!condition) throw new InvalidDataException("Duty navigation "+label);
            checks++;
        }
        var overrides=Options();
        Check(overrides["Meta.LoopTimes"]=="1" && overrides["Meta.AutoDutyModeEnum"]=="Looping" &&
            overrides["Meta.DutyModeEnum"]=="Regular" && overrides["Meta.Unsynced"]=="True","single unrestricted path");
        Check(overrides["DutyConfig.UsingAlternativeRotationPlugin"]=="True" &&
            overrides["DutyConfig.AutoManageRotationPluginState"]=="False" &&
            overrides["DutyConfig.AutoManageBossModAISettings"]=="False","combat handoff");
        Check(overrides["DutyConfig.W2WJobs"]=="None" && overrides["DutyConfig.TreatUnsyncAsW2W"]=="False" &&
            overrides["DutyConfig.AutoExitDuty"]=="False","no wall-to-wall, no exit");
        Check(Matches(k=>overrides[k].ToLowerInvariant()),"GetConfig values are case insensitive");
        foreach (string key in overrides.Keys)
            Check(!Matches(k=>k==key?"":overrides[k]),"do not claim changed setting "+key);

        static string PathWith(string step)=>"""{"Actions":[{"Name":"MoveTo"},"""+step+""",{"Name":"Boss"}]}""";
        Check(RouteSafe(PathWith("""{"Name":"Revival","Tag":"Revival","Arguments":[]}""")),"revival marker");
        string jump=PathWith("""{"Name":"ModifyIndex","Arguments":["-1"],"Conditions":[{"$type":"AutoDuty.Data.PathActionConditionItemCount, AutoDuty","itemId":2001071,"quantity":3,"operatorValue":"<"}]}""");
        Check(RouteSafe(jump),"conditional item branch");
        Check(!RouteSafe(jump.Replace("-1","-2")) && !RouteSafe(jump.Replace("-1","+2")) &&
            !RouteSafe(jump.Replace("-1","+0")),"branch stays inside the route and advances");
        Check(!RouteSafe(PathWith("""{"Name":"ModifyIndex","Arguments":["-1"],"Conditions":[]}""")),
            "no unconditional loops");
        string target=PathWith("""{"Name":"Target","Arguments":["247"]}""");
        Check(RouteSafe(target,350) && !RouteSafe(target,159) && !RouteSafe(target.Replace("247","2341"),350),
            "only Haukke Manor Hard sentry reset");
        Check(RouteSafe(PathWith("""{"Name":"KillInRange","Arguments":["50"]}""")) &&
            !RouteSafe(PathWith("""{"Name":"KillInRange","Arguments":["500"]}""")),"bounded pull radius");
        Check(!RouteSafe("{") && !RouteSafe("""{"Actions":[]}""") && !RouteSafe("""{"Actions":[null]}"""),
            "malformed routes fail closed");
        Check(!RouteSafe(PathWith("""{"Name":"MoveTo","Name":"Boss"}""")) &&
            !RouteSafe(PathWith("""{"Name":"MoveTo","name":"ChatCommand"}""")) &&
            !RouteSafe(jump.Replace("ItemCount","Unknown")) &&
            !RouteSafe(PathWith("""{"Name":"MoveTo","$ref":"1"}""")),"ambiguous bindings");
        foreach (string blocked in new[]{"Action","BLULoad","Rotation","ChatCommand","ConditionAction",
            "ForceAttack","AutoMoveFor","SelectYesno","BossMod","ExitDuty","DutySpecificCode"})
            Check(!RouteSafe(PathWith("{\"Tag\":\"Synced\",\"Name\":\""+blocked+"\"}")),"reject "+blocked);

        Vector3 start=Vector3.Zero,end=new(30,0,0);
        var step=ShortPath(start,end,1,[start,end],[]);
        Check(step is [{X:7}] && Vector3.Distance(step[0],end)-1<=24.7f,"walk only into casting range");
        var bend=ShortPath(start,end,1,[new(0,0,3),new(12,0,3),end],[]);
        Check(bend is [{Z:3},{X:4,Z:3}],"follow corners instead of cutting diagonally");
        var near=new Vector3(15,0,0);
        Check(ShortPath(start,near,1,[near],[]) is [{X:>=3.9f and <=4.1f}],"small line-of-sight correction");
        Check(ShortPath(start,end,1,[end],[new(16,0,0)])==null,"avoid the teacher");
        Check(ShortPath(start,end,1,[new(0,8,0),end],[])==null &&
            ShortPath(start,end,1,[new(float.NaN,0,0),end],[])==null &&
            ShortPath(start,end,1,[near],[])==null && ShortPath(start,end,1,[],[])==null,"invalid or incomplete paths");
        Check(ShortPath(start,new(38,0,0),1,[new(38,0,0)],[])==null,"never chase");
        Check(OwnPath([start,near,end],[near,end]) && !OwnPath([start,near,end],[new(1,0,0),end]) &&
            !OwnPath(null,[end]) && !OwnPath([start,end],[]),"only stop a remaining suffix of our own route");
        Console.WriteLine($"Duty navigation checks passed {checks}");
    }
}
