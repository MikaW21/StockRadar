using System;
using System.Collections.Generic;
using System.Linq;
using System.Speech.Synthesis;

namespace StockRadar
{
    internal sealed class NoticeItem
    {
        internal readonly MarketEvent Hit;
        internal readonly NoticeOptions Options;
        internal readonly string[] Titles;

        internal NoticeItem(MarketEvent hit,NoticeOptions options,string[] titles=null)
        {
            Hit=hit; Options=options; Titles=titles??new[]{hit.Rule};
        }

        internal static NoticeItem[] Rows(IEnumerable<NoticeItem> all)
        {
            // Multiple strategies may fire for the same stock. Retain their titles.
            // A higher priority (then newer) signal determines the click action and styling.
            var ordered=all.OrderByDescending(x=>x.Options.Level).ThenByDescending(x=>x.Hit.Time,StringComparer.Ordinal);
            var groups=ordered.GroupBy(x=>x.Options.Merge?(object)x.Hit.Code:x);
            return groups.Take(3).Select(g=>{
                var item=g.First();
                return new NoticeItem(item.Hit,item.Options,g.SelectMany(x=>x.Titles).Distinct().Take(24).ToArray());
            }).ToArray();
        }
    }

    internal partial class Radar
    {
        readonly NoticeLedger noticeLedger=new NoticeLedger();
        DateTime retrySpeech;
        Prompt currentVoice;
        bool noticeStoreError;

        static bool WantsNotice(MarketRule rule)
        {
            if (!rule.Enabled) return false;
            if (rule.Popup) return true;
            if (string.IsNullOrEmpty(rule.Notice)) return false;
            var n=NoticeOptions.Read(rule.Notice);
            return n.Sound || n.Speech;
        }

        void StopNoticeVoice()
        {
            if (speech!=null && currentVoice!=null && !currentVoice.IsCompleted)
                try { speech.SpeakAsyncCancel(currentVoice); } catch (InvalidOperationException) { }
            currentVoice=null;
        }

        bool PlayNotices(IEnumerable<NoticeItem> items,bool preview)
        {
            var sounds=items.Where(x=>x.Options.Sound).OrderByDescending(x=>x.Options.Level).FirstOrDefault();
            if (sounds!=null)
            {
                if (sounds.Options.Level==2) System.Media.SystemSounds.Hand.Play();
                else if (sounds.Options.Level==1) System.Media.SystemSounds.Exclamation.Play();
                else System.Media.SystemSounds.Asterisk.Play();
            }
            var voices=items.Where(x=>x.Options.Speech).OrderByDescending(x=>x.Options.Level)
                .ThenByDescending(x=>x.Hit.Time,StringComparer.Ordinal).ToList();
            if (voices.Count==0) return true;
            if (!preview && DateTime.UtcNow<retrySpeech) return false;
            if (!CanSpeak()) {retrySpeech=DateTime.UtcNow.AddMinutes(1);return false;}
            retrySpeech=DateTime.MinValue;
            // Keep speech bounded during broad moves. Never enqueue hundreds of stale prompts.
            var parts=voices.Take(3).Select(x=>(x.Options.Level>0?noticeLevels[x.Options.Level]+"，":"")+x.Options.Words(x.Hit));
            string sentence=(preview?"模拟试听，":"全市场预警，") + string.Join("。",parts);
            if (voices.Count>3) sentence+="。共"+voices.Count+"条语音提醒";
            try
            {
                StopNoticeVoice();
                currentVoice=speech.SpeakAsync(sentence);
                return true;
            }
            catch (InvalidOperationException) { Say("语音播报暂时不可用");return false; }
        }

        internal void ReceiveMarketPopups(MarketReport batch)
        {
            if (!Real || closed || paused || scanner==null || report==null ||
                report.Config==null || batch==null || batch.Events==null || batch.Events.Length==0) return;
            var active=report.Config.Rules.Where(r=>r.Enabled).ToDictionary(r=>r.ID);
            var styles=new Dictionary<string,NoticeOptions>();
            var audio=new List<NoticeItem>();
            var visuals=new List<NoticeItem>();
            var now=BeijingNow();
            noticeLedger.Begin(now);
            foreach (var hit in batch.Events)
            {
                MarketRule rule;
                if (hit==null || string.IsNullOrEmpty(hit.ID) || !active.TryGetValue(hit.ID,out rule) ||
                    string.IsNullOrEmpty(hit.Code) || hit.Code.Length!=8) continue;
                NoticeOptions n;
                if (!styles.TryGetValue(hit.ID,out n)) styles[hit.ID]=n=NoticeOptions.Read(rule.Notice);
                bool show=prefs.Popup && rule.Popup;
                if (!(show || n.Sound || n.Speech)) continue;
                if (!noticeLedger.Admit(hit,n,now,scanner.DataPath)) continue;
                var item=new NoticeItem(hit,n);
                if (show) visuals.Add(item);
                if (n.Sound || n.Speech) audio.Add(item);
            }
            if (visuals.Count>0)
            {
                int extra=Math.Max(0,batch.PopupCount-batch.Events.Length);
                PresentMarketPopup(visuals,visuals.Count+extra,false);
            }
            if (audio.Count>0) PlayNotices(audio,false);
            if (!noticeLedger.Flush() && !noticeStoreError)
            {
                noticeStoreError=true;
                Say("每日提醒记录未保存，重启后可能重复提醒");
            }
        }

        NoticeItem SampleNotice(MarketRule rule,NoticeOptions n,int index)
        {
            string[] names={"星河科技","远山能源","青禾制造"};
            string[] codes={"sh600000","sz000001","bj920001"};
            double[] prices={18.36,26.58,11.72};
            return new NoticeItem(new MarketEvent {
                Name=names[index], Code=codes[index], ID=rule.ID, Rule=StrategyTitle(rule), Price=prices[index],
                Time=BeijingNow().AddSeconds(-index).ToString("yyyy-MM-dd HH:mm:ss")
            },n);
        }

        void PreviewMarketPopup(MarketConfig draft)
        {
            if (marketToast!=null && !previewing) { Say("当前有新的市场预警，请先查看或关闭弹窗"); return; }
            var chosen=draft.Rules.Where(r=>r.Enabled && r.Popup).OrderByDescending(r=>NoticeOptions.Read(r.Notice).Level).Take(3).ToArray();
            if (chosen.Length==0) chosen=draft.Rules.Where(r=>r.Enabled).Take(1).ToArray();
            if (chosen.Length==0) chosen=draft.Rules.Take(1).ToArray();
            if (chosen.Length==0) { Say("暂无可预览的扫描策略"); return; }
            var demo=chosen.Select((r,i)=>SampleNotice(r,NoticeOptions.Read(r.Notice),i)).ToArray();
            PresentMarketPopup(demo,demo.Length,true);
        }
    }
}
