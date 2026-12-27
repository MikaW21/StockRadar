using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace StockRadar
{
    // Only non-sensitive counters and model preferences. No symbols, prompts, answers or API keys.
    // A request is reserved before the network call. A timeout/cancellation may still incur a charge.
    internal sealed class AiBudget
    {
        internal const string DefaultModel = "gpt-5.4-mini";
        internal const int DefaultLimit = 20;
        internal string Model { get; private set; }
        internal int DailyLimit { get; private set; }
        internal int Count { get; private set; }
        internal long Tokens { get; private set; }
        internal string Day { get; private set; }
        internal bool Invalid { get; private set; }
        readonly string file;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal AiBudget(string settingsFile, DateTime beijing)
        {
            string dir=Path.GetDirectoryName(Path.GetFullPath(settingsFile));
            file=Path.Combine(dir,"ai-usage-1.8.txt");
            Model=DefaultModel; DailyLimit=DefaultLimit;
            Day=DateKey(beijing);
            try
            {
                // Keep today's counter when upgrading without writing to 1.7.
                string readFrom=File.Exists(file)?file:Path.Combine(dir,"ai-usage-1.7.txt");
                if (!File.Exists(readFrom)) return;
                if (new FileInfo(readFrom).Length>1024) throw new InvalidDataException();
                string[] fields=File.ReadAllLines(readFrom, Encoding.UTF8);
                int limit, count;
                DateTime day;
                long tokens;
                if (fields.Length!=5 || !AiClient.ValidModel(fields[0]) ||
                    !int.TryParse(fields[1],NumberStyles.None,Inv,out limit) || limit<1 || limit>500 ||
                    !DateTime.TryParseExact(fields[2],"yyyy-MM-dd",Inv,DateTimeStyles.None,out day) ||
                    !int.TryParse(fields[3],NumberStyles.None,Inv,out count) || count<0 || count>500 ||
                    !long.TryParse(fields[4],NumberStyles.None,Inv,out tokens) || tokens<0 || tokens>(long)500*int.MaxValue)
                    throw new InvalidDataException();
                Model=fields[0]; DailyLimit=limit;
                if (fields[2]==Day) { Count=count; Tokens=tokens; }
            }
            catch (Exception) { Invalid=true; }
        }
        static string DateKey(DateTime value) { return value.ToString("yyyy-MM-dd",Inv); }

        internal void RefreshDay(DateTime beijing)
        {
            string now=DateKey(beijing);
            if (now!=Day) { Day=now; Count=0; Tokens=0; }
        }

        void Commit(string model,int limit,int count,long tokens)
        {
            string temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using (var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using (var text=new StreamWriter(stream,new UTF8Encoding(false)))
                {
                    text.WriteLine(model);
                    text.WriteLine(limit.ToString(Inv));
                    text.WriteLine(Day);
                    text.WriteLine(count.ToString(Inv));
                    text.WriteLine(tokens.ToString(Inv));
                    text.Flush(); stream.Flush(true);
                }
                if (File.Exists(file)) File.Replace(temporary,file,null);
                else File.Move(temporary,file);
                Model=model; DailyLimit=limit; Count=count; Tokens=tokens; Invalid=false;
            }
            catch (Exception) { throw new AiException("无法保存本机用量，请检查文件夹权限。"); }
            finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch (Exception) {} }
        }

        internal void Set(string model,int limit)
        {
            if (!AiClient.ValidModel(model)) throw new AiException("请检查模型名称。不要在模型栏粘贴密钥。");
            if (limit<1 || limit>500) throw new AiException("每日请求上限应为 1 至 500 的整数。");
            Commit(model,limit,Count,Tokens);
        }
        internal string Reserve(DateTime beijing)
        {
            if (Invalid) throw new AiException("本机用量记录损坏。请在 AI 设置中核对并重新保存。");
            RefreshDay(beijing);
            if (Count>=DailyLimit) throw new AiException("已达今日请求上限。明天再试，或在 AI 设置中调整。");
            Commit(Model,DailyLimit,Count+1,Tokens);
            return Day;
        }
        internal void Record(string requestDay,int total)
        {
            if (total>0 && requestDay==Day) Commit(Model,DailyLimit,Count,Tokens+total);
        }
    }
}
