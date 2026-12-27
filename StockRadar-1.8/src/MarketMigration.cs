using System;
using System.IO;
using System.Collections.Generic;

namespace StockRadar
{
    // Called only for the default market directory. Earlier versions stay read-only.
    internal static class MarketMigration
    {
        static readonly object gate = new object();
        static readonly string[] priorVersions = { "Market17", "Market16", "Market15", "Market14", "Market13", "Market12" };

        static bool PlainDirectory(string path)
        {
            return Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }

        static void Copy(string from, string to, string name, int maxSize)
        {
            string target = Path.Combine(to, name);
            string temporary = null;
            try
            {
                var source = new FileInfo(Path.Combine(from, name));
                if (File.Exists(target) || !source.Exists || (source.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    source.Length < 2 || source.Length > maxSize) return;

                // Previous versions publish complete files by rename. Allow that while reading.
                using (var input = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    int first = input.ReadByte();
                    if (input.Length > maxSize || first != (name == "events.json" ? '[' : '{')) return;
                    input.Position = 0;
                    string candidate = Path.Combine(to, Guid.NewGuid().ToString("N") + ".tmp");
                    using (var output = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        temporary = candidate;
                        input.CopyTo(output);
                    }
                }
                File.Move(temporary, target); // Never replace an existing file.
                temporary = null;
            }
            catch (IOException) { /* A missing or busy cache entry can be downloaded again. */ }
            catch (UnauthorizedAccessException) { }
            finally
            {
                if (temporary != null) File.Delete(temporary);
            }
        }

        // Copy just the three small metadata files once. Return a bounded list of
        // sibling names on every launch for the scanner's background cache reader.
        internal static string Import(string root)
        {
            // A quick switch to simulation and back can start a second worker during migration.
            lock (gate)
            {
                try
                {
                    string done = Path.Combine(root, ".imported-1.8");
                    if (!PlainDirectory(root)) return "";
                    string parent = Path.GetDirectoryName(root);
                    if (!PlainDirectory(parent)) return "";
                    var caches = new List<string>();
                    bool first = !File.Exists(done);
                    bool copy = first;
                    foreach (string version in priorVersions)
                    {
                        string old = Path.Combine(parent, version);
                        if (!PlainDirectory(old)) continue;
                        if (copy)
                        {
                            Copy(old, root, "scanner-settings.json", 256 * 1024);
                            Copy(old, root, "events.json", 16 * 1024 * 1024);
                            Copy(old, root, "roster.json", 2 * 1024 * 1024);
                            copy = false;
                        }
                        if (PlainDirectory(Path.Combine(old, "bars"))) caches.Add(version);
                    }
                    if (first)
                        using (new FileStream(done, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                    return string.Join(Path.PathSeparator.ToString(), caches);
                }
                catch (IOException) { /* Optional cache migration must not prevent the scanner from starting. */ }
                catch (UnauthorizedAccessException) { }
                return "";
            }
        }
    }
}
