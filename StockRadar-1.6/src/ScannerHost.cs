using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace StockRadar
{
    // A single writer preserves command order. Responses can return independently.
    internal sealed class ScannerHost : IDisposable
    {
        const string Image = "MarketCore.exe";
        const int ReplyLimit = 16 * 1024 * 1024;
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        readonly string root;
        readonly bool importLegacy;
        readonly object lifecycle = new object();
        readonly SemaphoreSlim serial = new SemaphoreSlim(1, 1);
        readonly ConcurrentDictionary<int,TaskCompletionSource<string>> pending = new ConcurrentDictionary<int,TaskCompletionSource<string>>();
        int requestId;
        internal string DataPath { get { return root; } }
        internal Action AlertsReady;
        Process child;
        bool disposed;

        internal ScannerHost(string dataDir = null)
        {
            if (dataDir == null)
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(home)) throw new IOException("无法定位本机应用数据目录。");
                dataDir = Path.Combine(home, "StockRadar", "Market16");
                importLegacy = true;
            }
            root = Path.GetFullPath(dataDir);
        }

        static string Digest(Stream stream)
        {
            using (var algorithm = SHA256.Create())
                return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", "");
        }

        static void RequireLocalEntry(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("扫描引擎路径不能使用重解析点。");
        }

        static string DirectoryFor(string parent, string name)
        {
            string path = Path.Combine(parent, name);
            Directory.CreateDirectory(path);
            RequireLocalEntry(path);
            return path;
        }

        // Never execute a partially written image. Use the whole resource digest as
        // the version key, then deny writes and deletes from verification through Start.
        FileStream VerifiedImage()
        {
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(Image))
            {
                if (source == null || source.Length == 0) throw new IOException("缺少内嵌市场扫描引擎。");
                string hash = Digest(source);
                Directory.CreateDirectory(root);
                RequireLocalEntry(root);
                DirectoryFor(root, "bars");
                string folder = DirectoryFor(DirectoryFor(root, "bin"), hash);
                string target = Path.Combine(folder, Image);
                if (!File.Exists(target))
                {
                    string stage = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            source.Position = 0;
                            source.CopyTo(output);
                            output.Flush(true);
                        }
                        try { File.Move(stage, target); }
                        catch (IOException) { if (!File.Exists(target)) throw; }
                    }
                    finally { if (File.Exists(stage)) File.Delete(stage); }
                }
                RequireLocalEntry(target);
                var image = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);
                try
                {
                    if (image.Length != source.Length || Digest(image) != hash)
                        throw new IOException("扫描引擎文件校验失败，请关闭程序并移除本机缓存中的 MarketCore.exe。");
                    return image;
                }
                catch { image.Dispose(); throw; }
            }
        }

        Process Start()
        {
            lock (lifecycle)
            {
                if (disposed) return null;
                if (child != null && !child.HasExited) return child;
                Stop(false);
            }
            using (var file = VerifiedImage())
            {
                var info = new ProcessStartInfo {
                    FileName = file.Name, WorkingDirectory = root, CreateNoWindow = true,
                    UseShellExecute = false, RedirectStandardInput = true,
                    RedirectStandardOutput = true, StandardOutputEncoding = Utf8,
                    RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8
                };
                info.EnvironmentVariables["STOCKRADAR_MARKET_DIR"] = root;
                // Do not inherit another launcher's cache list into an isolated test directory.
                info.EnvironmentVariables.Remove("STOCKRADAR_PRIOR_MARKETS");
                if (importLegacy) info.EnvironmentVariables["STOCKRADAR_PRIOR_MARKETS"] = MarketMigration.Import(root);
                info.EnvironmentVariables["STOCKRADAR_PUSH"] = "1";
                lock (lifecycle)
                {
                    if (disposed) return null;
                    LastExitCode = null;
                    child = Process.Start(info);
                    if (child == null) throw new IOException("无法启动市场扫描引擎。");
                    var instance=child;
                    instance.ErrorDataReceived+=(s,e)=>{
                        var callback=AlertsReady;
                        if (e.Data=="ALERTS" && callback!=null && instance==child) callback();
                    };
                    instance.BeginErrorReadLine();
                    var output=instance.StandardOutput;
                    Task.Factory.StartNew(()=>ReadReplies(instance,output),CancellationToken.None,
                        TaskCreationOptions.LongRunning,TaskScheduler.Default);
                    return child;
                }
            }
        }

        void ReadReplies(Process process,StreamReader stream)
        {
            try
            {
                string line;
                while ((line=stream.ReadLine())!=null)
                {
                    int tab=line.IndexOf('\t'), id;
                    if(tab<=0 || line.Length>ReplyLimit || !int.TryParse(line.Substring(0,tab),out id)) break;
                    TaskCompletionSource<string> answer;
                    if (pending.TryRemove(id,out answer)) answer.TrySetResult(line.Substring(tab+1));
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (DecoderFallbackException) { }
            finally { lock(lifecycle) if (process==child) Stop(false); }
        }

        internal async Task<MarketReport> Request(string action, string query = "", MarketConfig config = null)
        {
            int id=Interlocked.Increment(ref requestId);
            var json = new JavaScriptSerializer().Serialize(new { ID=id, Action = action, Query = query ?? "", Config = config });
            byte[] request = Utf8.GetBytes(json + "\n");
            Process process=null;
            var answer=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                await serial.WaitAsync().ConfigureAwait(false);
                try
                {
                    process=await Task.Run((Func<Process>)Start).ConfigureAwait(false);
                    if (process==null) return new MarketReport { Error="市场扫描引擎已关闭。" };
                    pending[id]=answer;
                    await process.StandardInput.BaseStream.WriteAsync(request,0,request.Length).ConfigureAwait(false);
                    await process.StandardInput.BaseStream.FlushAsync().ConfigureAwait(false);
                }
                finally { serial.Release(); }
                using (var timer = new CancellationTokenSource())
                {
                    var limit = Task.Delay(TimeSpan.FromSeconds(30), timer.Token);
                    if (await Task.WhenAny(answer.Task, limit).ConfigureAwait(false) != answer.Task)
                    {
                        lock (lifecycle) if (child==process) Stop(false);
                        return new MarketReport { Error = "市场扫描引擎响应超时，下次刷新将重新启动。" };
                    }
                    timer.Cancel();
                    var line=await answer.Task.ConfigureAwait(false);
                    if (line==null) throw new IOException("扫描引擎连接已关闭");
                    return new JavaScriptSerializer {MaxJsonLength=ReplyLimit}.Deserialize<MarketReport>(line);
                }
            }
            catch (Exception ex)
            {
                lock (lifecycle) if (child==process) Stop(false);
                return new MarketReport { Error = "市场扫描失败：" + ex.GetBaseException().Message };
            }
            finally { TaskCompletionSource<string> removed; pending.TryRemove(id,out removed); }
        }

        // Caller holds lifecycle. EOF lets the engine save before exiting.
        void Stop(bool graceful)
        {
            var process = child;
            child = null;
            foreach(var answer in pending.Values) answer.TrySetResult(null);
            if (process == null) return;
            try
            {
                if (process.HasExited) return;
                if (graceful)
                {
                    try { process.StandardInput.BaseStream.Close(); }
                    catch (IOException) { }
                    if (process.WaitForExit(3000)) return;
                }
                if (!process.HasExited) process.Kill();
                process.WaitForExit(2000);
            }
            catch (InvalidOperationException) { /* already exited */ }
            finally
            {
                try { if (process.HasExited) LastExitCode = process.ExitCode; }
                finally { process.Dispose(); }
            }
        }

        internal int ProcessId
        {
            get { lock (lifecycle) return child == null || child.HasExited ? 0 : child.Id; }
        }
        internal int? LastExitCode { get; private set; }

        public void Dispose()
        {
            lock (lifecycle)
            {
                if (disposed) return;
                disposed = true;
                AlertsReady=null;
                Stop(true);
            }
        }
    }
}
