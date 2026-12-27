using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace StockRadar
{
    // The caller selects offline mode before starting these isolated scanner instances.
    internal static class ScannerHostTests
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        static void Validate(MarketReport report)
        {
            Check(report != null, "No market report");
            Check(string.IsNullOrEmpty(report.Error), "Market scanner returned: " + report.Error);
            Check(report.Total >= 5000, "Incomplete market: " + report.Total);
            Check(report.Rows != null && report.Rows.Length > 0 &&
                !string.IsNullOrWhiteSpace(report.Rows[0].Code), "Market scanner returned no rows");
        }

        static void TestUpgrade(string dir)
        {
            string current = Path.Combine(dir, "preferences-1.8.xml");
            string previous = Path.Combine(dir, "preferences-1.7.xml");
            var engine = new Engine();
            Check(Preferences.SettingsToRead(current) == current, "No-settings fallback");
            foreach (string name in new[] { "preferences.xml", "preferences-1.1.xml", "preferences-1.5.xml", "preferences-1.6.xml", "preferences-1.7.xml" })
            {
                string path = Path.Combine(dir, name);
                Check(new Preferences(path) { Seconds = 15 }.Save(engine), "Create earlier settings");
                Check(Preferences.SettingsToRead(current) == path, "Wrong fallback priority");
            }
            var prefs = new Preferences(current);
            Check(prefs.Load(engine) && prefs.Seconds == 10, "Custom preference path leaked legacy settings");
            Check(prefs.Save(engine) && Preferences.SettingsToRead(current) == current, "New settings should win");
            var oldPrefs = new Preferences(previous);
            Check(oldPrefs.Load(engine) && oldPrefs.Seconds == 15, "Earlier preferences changed");

            string old = Directory.CreateDirectory(Path.Combine(dir, "Market17")).FullName;
            string root = Directory.CreateDirectory(Path.Combine(dir, "Market18")).FullName;
            string oldBars = Directory.CreateDirectory(Path.Combine(old, "bars")).FullName;
            string newBars = Directory.CreateDirectory(Path.Combine(root, "bars")).FullName;
            string config = @"{""Period"":60,""Source"":""自动"",""Rules"":[{""ID"":""legacy"",""Kind"":""up"",""N"":20,""Scope"":""全部A股"",""Enabled"":true}]}";
            string events = @"[{""ID"":""legacy"",""Code"":""sz000001"",""Time"":""2026-12-18 09:32:00""}]";
            File.WriteAllText(Path.Combine(old, "scanner-settings.json"), config);
            File.WriteAllText(Path.Combine(old, "events.json"), events);
            File.WriteAllText(Path.Combine(old, "roster.json"), @"{""Stocks"":[]}");
            File.WriteAllText(Path.Combine(old, "other.json"), "{}");
            Directory.CreateDirectory(Path.Combine(old, "bin"));
            foreach (string name in new[] { "sz000001.json", "sh600000.json", "bj920001.json", "bad.json", "sh600000.tmp" })
                File.WriteAllText(Path.Combine(oldBars, name), @"{""Bars"":[]}");
            File.WriteAllText(Path.Combine(newBars, "sz000001.json"), "current");
            Check(MarketMigration.Import(root)=="Market17", "Earlier bar cache not advertised");
            Check(!Directory.Exists(Path.Combine(root, "bin")) && !File.Exists(Path.Combine(root, "other.json")),
                "Imported unrecognized data");
            Check(Directory.GetFiles(newBars).Length == 1 && File.ReadAllText(Path.Combine(newBars, "sz000001.json")) == "current",
                "Startup copied bar files or overwrote current data");
            Check(File.Exists(Path.Combine(root, "roster.json")) && File.ReadAllText(Path.Combine(root, "events.json")) == events,
                "Missing legacy data");
            File.WriteAllText(Path.Combine(oldBars, "sz000002.json"), "{}");
            File.WriteAllText(Path.Combine(old, "events.json"), "[]");
            Check(MarketMigration.Import(root)=="Market17" && !File.Exists(Path.Combine(newBars, "sz000002.json")) &&
                File.ReadAllText(Path.Combine(root, "events.json")) == events, "Repeated migration");
            string skip = Directory.CreateDirectory(Path.Combine(dir, "skip")).FullName;
            string earlier = Directory.CreateDirectory(Path.Combine(skip, "Market12", "bars")).Parent.FullName;
            string latest = Directory.CreateDirectory(Path.Combine(skip, "Market18")).FullName;
            File.WriteAllText(Path.Combine(earlier, "scanner-settings.json"), config);
            Check(MarketMigration.Import(latest)=="Market12" && File.ReadAllText(Path.Combine(latest, "scanner-settings.json"))==config,
                "Skipped version lost previous settings");
            using (var upgraded = new ScannerHost(root))
            {
                var state = upgraded.Request("state").Result;
                Validate(state);
                var rule = state.Config.Rules[0];
                Check(rule.ID == "legacy" && rule.Enabled && !rule.Popup && state.Config.Period == 60, "Legacy rule not preserved");
                Check(state.Events.Length == 1 && state.Events[0].ID == rule.ID, "Missing historical event");
                var alerts = upgraded.Request("popups").Result;
                Check(alerts.Error == null && alerts.PopupCount == 0, "History triggered an alert");
                rule.Popup = true;
                Check(upgraded.Request("configure", "", state.Config).Result.Error == null, "Saving upgraded rule");
            }
            Check(File.ReadAllText(Path.Combine(old, "scanner-settings.json")) == config, "Previous scanner settings changed");
            Console.WriteLine("1.8 settings and scanner migration passed.");
        }

        public static void Run()
        {
            string temp = Path.GetFullPath(Path.GetTempPath());
            string id = "StockRadar 市场测试 " + Guid.NewGuid().ToString("N");
            string dir = Path.GetFullPath(Path.Combine(temp, id));
            string custom = Path.Combine(dir, "custom");
            var host = new ScannerHost(custom);
            try
            {
                Check(host.ProcessId == 0 && !Directory.Exists(dir), "Scanner should start lazily");
                TestUpgrade(dir);
                var first = host.Request("state", "hot=amount").GetAwaiter().GetResult();
                Validate(first);
                Check(!File.Exists(Path.Combine(custom, "scanner-settings.json")) && first.Config.Rules[0].ID != "legacy",
                    "Custom scanner imported user settings");
                using (var process = Process.GetProcessById(host.ProcessId))
                {
                    string binary = Path.GetFullPath(process.MainModule.FileName);
                    Check(binary.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                        "Scanner executable outside test directory");
                    var second = host.Request("state");
                    var third = host.Request("state", "hot=amount");
                    Task.WaitAll(second, third);
                    Validate(second.Result);
                    Validate(third.Result);
                    Check(process.Id == host.ProcessId, "Request restarted the scanner");
                    host.Dispose();
                    Check(process.WaitForExit(2000) && host.LastExitCode == 0, "Scanner did not exit cleanly on EOF");
                    Check(host.ProcessId == 0, "Scanner process retained after disposal");
                    Check(!string.IsNullOrEmpty(host.Request("state").Result.Error) && host.ProcessId == 0,
                        "Disposed host restarted the scanner");
                    Console.WriteLine("Scanner host passed. Market size {0}, returned {1} rows; child exited normally.",
                        first.Total, first.Rows.Length);
                }
            }
            finally
            {
                host.Dispose();
                if (Directory.Exists(dir) && Path.GetFileName(dir) == id &&
                    string.Equals(Path.GetDirectoryName(dir), temp.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                    Directory.Delete(dir, true);
            }
        }
    }
}
