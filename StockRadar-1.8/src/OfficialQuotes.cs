using System;
using System.Diagnostics;
using System.Windows.Controls;

namespace StockRadar
{
    internal partial class Radar
    {
        // Never pass a window title, an imported URL or an arbitrary protocol to the shell.
        internal static string OfficialUrl(string symbol, int site)
        {
            if (!LinkOptions.ValidSymbol(symbol)) return null;
            var code = symbol.Substring(2);
            if (site == 0) return "https://quote.eastmoney.com/" +
                (symbol.StartsWith("bj", StringComparison.Ordinal) ? "bj/" + code : symbol) + ".html";
            if (site == 1) return "https://stockpage.10jqka.com.cn/" + code + "/";
            return null;
        }

        internal void ShowOfficial(Button anchor, string symbol)
        {
            if (!Real || OfficialUrl(symbol,0)==null) return;
            // Bind the menu to the symbol visible when it opened, even if the user switches charts.
            Menu(anchor, new[] { "东方财富  ·  个股行情", "同花顺  ·  个股资料", "复制六位代码" }, -1, i => {
                if (!Real || closed) return;
                if (i == 2) { CopyCode(new Stock { Code = symbol.Substring(2) }); return; }
                VisitQuote(symbol,i);
            },symbol.ToUpperInvariant()+"  ·  用浏览器打开");
        }

        void VisitQuote(string symbol,int site)
        {
            var url=OfficialUrl(symbol,site);
            if (!Real || closed || url==null)return;
            try { using (Process.Start(new ProcessStartInfo(url) { UseShellExecute=true })) { } }
            catch (Exception) { Say("无法打开浏览器，请检查默认浏览器设置"); }
        }

        Button OfficialButton(Func<string> symbol, string name)
        {
            Button button=null;
            button=ActionButton("官网行情",()=>ShowOfficial(button,symbol()),"Light");
            button.Name=name;
            button.ToolTip="在浏览器中查看东方财富或同花顺个股页，也可复制代码";
            return button;
        }
    }
}
