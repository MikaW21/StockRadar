using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace StockRadar
{
    internal partial class Radar
    {
        // 前六个图标的下标和 pages 相同，最后一个是智能联动设置的直达入口。
        static readonly string[] NavigationIcons = {
            "M3,3 V21 H22 M6,15 L11,10 15,13 21,5",
            "M3,7 H7 M11,7 H21 M3,17 H13 M17,17 H21 M7,4 H11 V10 H7 Z M13,14 H17 V20 H13 Z",
            "M3,10 A9,9 0 1 1 4,17 M2,5 V10 H7 M12,7 V12 L16,14",
            "M9,3 L10,1.8 H14 L15,4 18,5 20,5 22,9 20,11 V13 L22,15 20,19 17,19 15,20 14,22 H10 L9,20 6,19 4,19 2,15 4,13 V11 L2,9 4,5 7,5 Z M16,12 A4,4 0 1 1 8,12 A4,4 0 1 1 16,12",
            "M12,3 A9,9 0 1 0 21,12 M12,7 A5,5 0 1 0 17,12 M12,12 L21,3 M11,12 H13",
            "M4,20 V12 H8 V20 Z M10,20 V4 H14 V20 Z M16,20 V8 H20 V20 Z",
            "M10,14 L14,10 M8.5,10.5 L5,14 A3.55,3.55 0 0 0 10,19 L13.5,15.5 M15.5,13.5 L19,10 A3.55,3.55 0 0 0 14,5 L10.5,8.5"
        };
        static readonly string[] RailLabels = { "行情", "策略", "预警", "设置", "扫描", "热门", "联动" };
        Button linkNav;
        int paintedPage = -1;

        void AddNavigationSection(int section, string title, params Button[] buttons)
        {
            var nav = Stack("Nav");
            if(section>0)
                nav.Children.Add(new Border {Height=1,Background=B("#2B3B54"),Margin=new Thickness(9,6,9,6)});
            foreach (var btn in buttons)
            {
                nav.Children.Add(btn);
            }
        }

        void PaintNavigation()
        {
            if (linkNav == null)
            {
                linkNav = ActionButton(null, OpenLinkSettings);
                linkNav.Name = "LinkNavigation";
                AddNavigationSection(0,"市场",tabs[0],tabs[4],tabs[5]);
                AddNavigationSection(1,"提醒",tabs[1],tabs[2]);
                AddNavigationSection(2,"工具",linkNav,tabs[3]);
            }
            int selected = page == 3 && settingsTab == 4 ? pages.Length : page;
            var h=(Window.ActualHeight>1 ? Window.ActualHeight : Window.Height)/appliedScale;
            bool narrow=h<655;
            if (paintedPage == selected && compactNav == narrow) return;
            paintedPage = selected;
            compactNav = narrow;
            for (int i = 0; i <= pages.Length; i++)
            {
                bool isLink = i == pages.Length;
                var tab = isLink ? linkNav : tabs[i];
                string label = isLink ? "看盘联动" : pages[i];
                bool active = i == selected;
                string ink = active ? "#EEF5FF" : "#A4B7D0";
                string icon = active ? "#79B7FF" : "#A4B7D0";
                tab.Background = active ? B("#1E3D68") : Brushes.Transparent;
                tab.Foreground = B(ink);
                tab.FontWeight = active ? FontWeights.DemiBold : FontWeights.Normal;
                tab.Height = narrow ? 54 : 61;
                tab.Margin = new Thickness(0,1,0,2);
                tab.Padding = new Thickness(0);
                tab.HorizontalContentAlignment = HorizontalAlignment.Center;
                tab.ToolTip = isLink ? "看盘联动 · 识别股票、跟随看盘和快捷键" : label;
                AutomationProperties.SetName(tab,label);
                var glyph = Icon(NavigationIcons[i],icon,21);
                var caption = Txt(RailLabels[i],12.5,ink,active);
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                caption.Margin = new Thickness(0,3,0,0);
                tab.Content = new StackPanel { Children={ glyph,caption } };
            }
        }
    }
}
