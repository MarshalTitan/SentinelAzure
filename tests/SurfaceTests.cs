using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using SentinelCore.Navigation;

namespace SentinelAzure;

internal static class SurfaceTests
{
    public static unsafe void Run()
    {
        var ctx = ImGui.CreateContext();
        var count = 0;
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DeltaTime = 1 / 60f;
            io.Fonts.AddFontDefault();
            if (!io.Fonts.Build()) throw new InvalidOperationException("Font build");
            var options = new Settings();
            using var feature = new Feature(options,null,Program.Sample());
            using var panel = new SentinelPanel(options, "Sentinel Azure", feature.Pages, () => { }, feature.Draw) { Open = true };
            foreach (var (width, height, scale) in new[] { (1920, 1080, 1f), (2560, 1440, 1.25f), (3840, 2160, 2f) })
                foreach (var theme in new[] { 0, 1, 2, 3, 4, 5, ThemeSpec.LiquidCrystalIndex })
                    foreach (var size in new[] { .85f, 1f, 1.35f })
                    {
                        io.DisplaySize = new Vector2(width, height);
                        io.FontGlobalScale = scale;
                        panel.Open = false;
                        options.Width = size == 1f ? 1506 : 720;
                        options.Height = size == 1f ? 974 : 520;
                        options.Design.TextScale = size;
                        options.Theme = theme == ThemeSpec.LiquidCrystalIndex ? Obsidian.Theme : theme;
                        using Appearance.PreviewScope? prism = theme == ThemeSpec.LiquidCrystalIndex ? Appearance.Preview(ThemeSpec.LiquidCrystal) : null;
                        panel.Open = true;
                        for (int page = 0; page <= feature.Pages.Length + 1; page++)
                        {
                            options.Page = Math.Min(page, feature.Pages.Length);
                            options.Minimized = page > feature.Pages.Length;
                            for (int pass = 0; pass < 2; pass++)
                            {
                                ImGui.NewFrame();
                                var stacks = (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size);
                                panel.Draw();
                                if (stacks != (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size))
                                    throw new Exception($"Unbalanced page {page}");
                                ImGui.Render();
                                if (ImGui.GetDrawData().TotalVtxCount < 10) throw new Exception($"Empty window on {page}");
                            }
                            count++;
                        }
                    }

            // Change inventory without reopening Plugins. The queue's provider list is
            // deliberately empty: it is never authoritative for an installation action.
            const string copy="Copy Puni.sh repository", open="Open Settings";
            var absent=MtrDependency.Evaluate(true,false,false,null);
            (MtrDependency Install,string? Action,string Advice)[] transitions=
            [
                (absent,copy,"Install"),
                (MtrDependency.Evaluate(true,true,false,new Version(2,0)),open,"Enable"),
                (MtrDependency.Evaluate(true,true,true,new Version(1,0)),open,"Update"),
                (MtrDependency.Evaluate(true,true,true,new Version(2,0)),open,""),
                (MtrDependency.Evaluate(true,true,true,null),open,""),
                (default,null,""),
                (absent,copy,"Install")
            ];
            int cards=0;
            io.DisplaySize=new Vector2(1920,1080);
            io.FontGlobalScale=1f;
            foreach(var theme in ThemeSpec.BuiltIns)
            foreach(var width in new[]{720,1506})
            {
                using var active=Appearance.Preview(theme);
                var prefs=new Settings { Page=11,Theme=Appearance.Resolve(2),Width=width,Height=780 };
                using var view=new Feature(prefs,null,Program.Sample());
                using var plugins=new SentinelPanel(prefs,"Sentinel Azure",view.Pages,()=>{},view.Draw) { Open=true };
                foreach(var (install,action,advice) in transitions)
                {
                    view.NavigationInstall=install;
                    for(int pass=0;pass<3;pass++)
                    {
                        ImGui.NewFrame();
                        var before=(ctx.StyleVarStack.Size,ctx.ColorStack.Size,ctx.FontStack.Size,ctx.CurrentWindowStack.Size);
                        plugins.Draw();
                        if(before!=(ctx.StyleVarStack.Size,ctx.ColorStack.Size,ctx.FontStack.Size,ctx.CurrentWindowStack.Size))
                            throw new Exception("Unbalanced MTR card");
                        ImGui.Render();
                    }
                    if(prefs.Page!=11 || ImGui.GetDrawData().TotalVtxCount<10 || view.NavigationInstall.ActionLabel!=action ||
                        (advice.Length==0 ? install.Guidance.Length!=0 : !install.Guidance.Contains(advice)))
                        throw new Exception($"MTR transition {theme.Name} {width} {install.Status}");
                    cards++;
                }
            }
            Console.WriteLine($"PASS {cards} MappingTheRealm Plugins transitions in {ThemeSpec.BuiltIns.Count} themes.");

            // Exercise each first-uncleared detail card with the complete grid in view.
            // Vary spell availability to render both ready and deferred routes.
            io.DisplaySize = new Vector2(1920,1080);
            io.FontGlobalScale = 1f;
            var preview = Program.Sample();
            for (int number = 1; number <= 32; number++)
            {
                preview.Cleared = [..Enumerable.Range(1,number-1)];
                preview.Stages = AzureStages.All.Select(s => new Objective(s.Name,s.Number<number,
                    "Check the briefing.",(uint)s.Number)).ToList();
                preview.Learned = number%2==0 ? [..preview.LiveSpells.Select(s=>s.Number)] : [1,31];
                var stageOptions = new Settings { Page=3, Width=1506, Height=974 };
                using var stageFeature = new Feature(stageOptions,null,preview);
                using var stagePanel = new SentinelPanel(stageOptions, "Sentinel Azure", stageFeature.Pages,
                    () => { }, stageFeature.Draw) { Open = true };
                for (int pass = 0; pass < 2; pass++)
                {
                    ImGui.NewFrame();
                    var before = (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size);
                    stagePanel.Draw();
                    if (before != (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size))
                        throw new Exception($"Unbalanced stage {number}");
                    ImGui.Render();
                    if (ImGui.GetDrawData().TotalVtxCount < 10) throw new Exception($"Empty stage {number}");
                }
            }
            Console.WriteLine("PASS all 32 first-uncleared stage previews with full and limited spellbooks.");
        }
        finally { ImGui.DestroyContext(ctx); }
        Console.WriteLine($"PASS {count} native page, minimize, resolution, text and theme combinations.");
    }
}
