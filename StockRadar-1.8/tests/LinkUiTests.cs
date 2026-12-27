using System;
using System.Linq;
using System.Windows.Controls;

namespace StockRadar
{
    internal static partial class UiTests
    {
        // Uses the existing isolated preferences and disabled desktop integration.
        static void CheckLinkWorkspace(Radar ui,Preferences prefs)
        {
            var main=ui.Window;
            int count=prefs.Library.Count,tracked=prefs.LiveStocks.Count;
            Check(!prefs.View.Advanced && !prefs.Links.THS && !prefs.Links.TDX,"Link upgrade opted in");
            PressMarket(main,"LinkNavigation");
            Layout(main);
            Check(!prefs.View.Advanced && Visuals<Button>(main).Any(x=>x.Name=="TestLink"),"Simple link settings missing");
            PressMarket(main,"AllowTHS");
            PressMarket(main,"AllowTDX");
            var read=new Preferences(prefs.LocalFile);
            Check(prefs.Links.THS && prefs.Links.TDX && read.Load(new Engine()) && read.Links.THS && read.Links.TDX &&
                !read.Links.Auto && !read.Links.Follow,"Link source persistence");
            PressMarket(main,"TestLink");
            Check(Visuals<TextBlock>(main).Any(x=>x.Name=="LinkStatusNote" && x.Text.Contains("测试配置")) &&
                count==prefs.Library.Count && tracked==prefs.LiveStocks.Count && ui.linkWindow==null,
                "Link diagnostics must not read a real desktop or change lists");
            PressMarket(main,"AllowTHS");
            PressMarket(main,"AllowTDX");
            Check(!prefs.Links.THS && !prefs.Links.TDX && !prefs.View.Advanced,"Link settings not restored");
            Console.WriteLine("Simple link entry, source opt-in, preferences and read-only diagnostic checks passed.");
        }
    }
}
