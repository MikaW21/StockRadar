using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StockRadar
{
    internal partial class Radar
    {
        sealed partial class AiDesk
        {
            bool customStatus;
            void PlotRange()
            {
                var a=Data;
                var range=Part<StackPanel>("Range");
                if (a==null || !a.HasPrice || !(a.Low>0 && a.Low<=a.Price && a.Price<=a.High && a.Low<a.High)
                    || double.IsInfinity(a.High))
                {
                    range.Visibility=Visibility.Collapsed;
                    return;
                }
                range.Visibility=Visibility.Visible;
                double fraction=(a.Price-a.Low)/(a.High-a.Low);
                double x=Math.Max(0,range.ActualWidth-8)*fraction;
                Part<Border>("PriceBand").Width=x;
                var point=Part<System.Windows.Shapes.Ellipse>("PricePoint");
                point.Margin=new Thickness(x-5,0,0,0);
                point.Fill=B(Sign(a.Change));
                Label("RangeLow").Text="低 "+Number(a.Low);
                Label("RangeHigh").Text="高 "+Number(a.High);
                Label("RangeValue").Text="区间位置 "+fraction.ToString("0%");
                range.ToolTip="（报价 − 日内最低价）÷（日内最高价 − 日内最低价）";
            }
            void Notify(string text,bool warn=false)
            {
                customStatus=!string.IsNullOrEmpty(text);
                var label=Label("Status");
                label.Text=text;
                label.ToolTip=text;
                label.Foreground=B(warn?"#A34C0E":"#435F84");
            }
            void Paint()
            {
                var a=Data;
                if (a==null) return;
                bool key=Keys.Exists;
                Panel.Title="StockRadar · AI 看盘 · "+a.Name;
                Label("Code").Text=symbol.ToUpperInvariant();
                Label("StockTitle").Text=a.Name;
                Label("StockTitle").ToolTip=a.Name;
                Label("Quote").Text=a.HasPrice?Number(a.Price)+"   "+Pct(a.Change):"暂无报价";
                Label("Quote").Foreground=B(a.HasPrice?Sign(a.Change):Muted);
                Label("AsOf").Text=a.Status+"  ·  "+a.Source+(a.HasPrice?"  ·  "+a.At:"");
                Label("AsOf").Foreground=B(a.Delayed || !a.Live?"#965019":"#526884");
                Label("AsOf").ToolTip=Label("AsOf").Text;
                Label("Brief").Text=a.Brief;
                PlotRange();
                Label("MA").Text=a.MA20>0?Number(a.MA20):"—";
                Label("Ratio").Text=a.Ratio>0?Number(a.Ratio):"—";
                Label("Net").Text=a.Net.HasValue?Amount(a.Net.Value):"—";
                Label("Net").Foreground=B(a.Net.HasValue?Sign(a.Net.Value):Ink);
                Label("Net").ToolTip=a.Net.HasValue?"东方财富估算主力净流入，时间请见「查看数据」":"暂无可核实的资金数据";
                Label("LastAlert").Text=string.IsNullOrEmpty(a.Alert)?"暂无可用的历史预警":(a.SelectedEvent?"选中预警   ":"最近预警   ")+a.Alert;
                Label("LastAlert").ToolTip=Label("LastAlert").Text;
                Key("Official").Visibility=Visible(a.Live);
                Key("Explain").IsEnabled=!string.IsNullOrEmpty(a.Alert);
                Part<Border>("Welcome").Visibility=Visible(chat.Children.Count==0);
                Label("WelcomeTitle").Text=!a.Live?"离线模拟，不调用 API":!key?"连接 OpenAI 后可以追问":
                    !string.IsNullOrEmpty(chart)?"已带入图表快照":"关于 "+a.Name+"，想了解什么？";
                Label("WelcomeNote").Text=!a.Live?"上方是本地生成的模拟行情摘要。切到腾讯行情后，可用真实快照提问。":
                    !key?"点右上角「AI 设置」填入自己的 API 密钥。上方速览由本地计算，查看数据不收费。":
                    (string.IsNullOrEmpty(chart)?"":"查看数据可核对 K 线周期和日期。")+
                    "快捷问题只填入输入框。点击发送后，OpenAI 会收到当前单股数据、问题和最近最多 3 轮对话。";
                Part<System.Windows.Controls.Primitives.UniformGrid>("Suggestions").Visibility=Visible(a.Live);
                Part<Border>("Composer").Visibility=Visible(a.Live);
                Label("Placeholder").Text=key?"问问当前股票…  Ctrl + Enter 发送":"可以先拟好问题，再设置密钥";
                Label("Placeholder").Visibility=Visible(question.Text.Length==0);
                if (!Busy && !customStatus)
                {
                    Notify(!a.Live?"模拟数据仅供体验，不能用于交易。":
                        previewed?"快照已固定，点「刷新」恢复自动更新。":
                        key?"发送至 OpenAI，按 API 用量计费。切换股票会清空对话。":
                        "本地速览免费。未设置密钥，不会调用 OpenAI。");
                    customStatus=false;
                }
                PaintActions();
            }
            void PaintActions()
            {
                bool key=Keys.Exists;
                Key("Config").IsEnabled=!Busy;
                Key("Reload").IsEnabled=!Busy && !reading;
                Key("Evidence").IsEnabled=!Busy && (!reading || Data!=null && Data.Usable);
                Key("Reset").IsEnabled=!Busy && (chat.Children.Count!=0 || question.Text.Length!=0);
                question.IsReadOnly=Busy;
                send.Content=Busy?"取消":key?"发送":"去设置";
                send.ToolTip=Busy?"停止等待本次回复":key?"发送给 OpenAI（Ctrl + Enter）":"填写自己的 API 密钥";
                send.Background=B(Busy?"#A84537":"#5145CD");
                send.BorderBrush=send.Background;
                Part<System.Windows.Controls.Primitives.UniformGrid>("Suggestions").IsEnabled=!Busy;
                Budget.RefreshDay(ui.BeijingNow());
                Label("Usage").Text=(ui.Real && key ? "今日 "+Budget.Count+"/"+Budget.DailyLimit+" 次  ·  "+
                    Budget.Tokens.ToString("N0")+" tokens  ·  ":"")+"仅供参考，请核实数据";
                Label("Usage").ToolTip=Budget.Model+" · 仅统计本机发起的请求和 API 返回的已知用量，按北京时间重置。";
            }

            void Review()
            {
                if (Busy || Data==null) return;
                // Freeze the snapshot so the exact evidence reviewed stays attached to this question.
                previewed=true;
                Part<TextBox>("DataText").Text=Data.Facts;
                Part<TextBox>("DataText").ScrollToHome();
                Label("DataScope").Text=Data.Live?"以下单股快照已固定。发送时还会附上问题与本股最近最多 3 轮对话。若需更新，请返回后点击「刷新」。":
                    "这是本机生成的模拟数据，不会发送。";
                desk.Visibility=Visibility.Collapsed;
                details.Visibility=Visibility.Visible;
                customStatus=false;
            }

            void Suggest(string prompt)
            {
                if (Busy || !ui.Real) return;
                question.Text=prompt;
                question.Focus(); question.CaretIndex=prompt.Length;
                Key("Reset").IsEnabled=true;
            }

            void Reset()
            {
                Cancel();
                chat.Children.Clear(); history.Clear(); question.Clear();
                Part<ScrollViewer>("Scroll").ScrollToTop();
                customStatus=false;
                if (Data!=null) Paint();
            }

            void Cancel()
            {
                var job=pending;
                pending=null;
                if (job!=null) job.Cancel();
            }
            void Stop()
            {
                Cancel();
                Notify("已停止等待。已提交的请求仍可能计费。",true);
                if (Data!=null) Paint();
            }
            void Bubble(string ask,string answer,string stamp,string model)
            {
                var column=new StackPanel();
                var user=Txt(ask,14,"#253D89",true);
                user.TextWrapping=TextWrapping.Wrap;
                user.LineHeight=22;
                column.Children.Add(user);
                var by=Txt(model+(stamp==""?"":"   ·   报价 "+stamp),12,"#6152AC");
                by.ToolTip=by.Text;
                by.TextTrimming=TextTrimming.CharacterEllipsis;
                by.Margin=new Thickness(0,8,0,7); column.Children.Add(by);
                var response=new TextBox { IsReadOnly=true, TextWrapping=TextWrapping.Wrap, Text=answer, IsUndoEnabled=false,
                    FontSize=14, BorderThickness=new Thickness(0), Background=Brushes.Transparent,
                    VerticalContentAlignment=VerticalAlignment.Top,Padding=new Thickness(0) };
                TextBlock.SetLineHeight(response,23);
                column.Children.Add(response);
                var card=new Border { Padding=new Thickness(13,12,13,13), Background=Brushes.White, Child=column,
                    CornerRadius=new CornerRadius(8),BorderBrush=B("#DBE4EF"),BorderThickness=new Thickness(1),Margin=new Thickness(0,10,0,0) };
                chat.Children.Add(card);
                while (chat.Children.Count>12) chat.Children.RemoveAt(0);
                Part<Border>("Welcome").Visibility=Visibility.Collapsed;
                var scroll=Part<ScrollViewer>("Scroll");
                scroll.UpdateLayout();
                scroll.ScrollToVerticalOffset(card.TranslatePoint(new Point(0,0),Part<StackPanel>("Transcript")).Y-8);
            }

            async void Ask()
            {
                if (expired || Busy || !ui.Real || !desk.IsVisible || Data==null) return;
                if (reading && !Data.Usable) { Notify("正在读取行情，请稍后再发送。"); return; }
                var now=ui.BeijingNow();
                if (Data.NeedsReview(now,ui.paused))
                {
                    previewed=false;
                    Refresh(true);
                    Notify("行情状态已变化。请核对更新后的数据，再点击发送。",true);
                    return;
                }
                var snapshot=Data;
                string ask=question.Text.Trim(),model=Budget.Model;
                var job=new CancellationTokenSource();
                int ticket=selection;
                string requestDay=null;
                int used=0;
                try
                {
                    var messages=AiConversation.Compose(snapshot,history,ask);
                    string key=Keys.Load();
                    if (!AiClient.ValidKey(key)) throw new AiException("请先在 AI 设置中保存 API 密钥。");
                    if (messages.Any(x=>x.Text.Contains(key))) throw new AiException("问题或快照含有密钥，已拦截。");
                    var client=ui.aiClient??(ui.aiClient=new AiClient());
                    requestDay=Budget.Reserve(ui.BeijingNow());
                    pending=job;
                    Notify("正在解读 "+snapshot.Name+"，可随时取消…");
                    PaintActions();
                    var reply=await client.AskAsync(key,model,AiConversation.Instructions+
                        "请求时间为北京时间 "+now.ToString("yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture)+"。",
                        messages,job.Token,2000,60);
                    used=reply.TotalTokens;
                    if (expired || pending!=job || ticket!=selection) return;
                    history.Add(new AiMessage("user","当时的报价时间 "+(snapshot.HasPrice?snapshot.At:"未知")+"，问题 "+ask));
                    history.Add(new AiMessage("assistant",reply.Text));
                    if (history.Count>6) history.RemoveRange(0,history.Count-6);
                    Bubble(ask,reply.Text,snapshot.At,model);
                    question.Clear();
                    previewed=false;
                    Notify("仅供参考。下一轮会发送本股最近最多 3 轮对话和新快照。");
                }
                catch (OperationCanceledException)
                {
                    if (!expired && pending==job) Notify("请求已取消。",true);
                }
                catch (AiException e)
                {
                    used=e.TotalTokens;
                    if (!expired && ticket==selection && !job.IsCancellationRequested) Notify(e.Message,true);
                }
                catch (Exception)
                {
                    if (!expired && ticket==selection && !job.IsCancellationRequested)
                        Notify("本次解读未完成。请检查设置和网络。",true);
                }
                finally
                {
                    bool same=pending==job;
                    if (same) pending=null;
                    job.Dispose();
                    if (used>0 && requestDay!=null)
                    {
                        try { Budget.Record(requestDay,used); }
                        catch (AiException) { if (!expired && same) Notify("本次用量未能保存，实际账单请在 OpenAI 核对。",true); }
                    }
                    if (!expired && same) { PaintActions(); question.Focus(); }
                }
            }
        }
    }
}
