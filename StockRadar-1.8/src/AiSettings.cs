using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace StockRadar
{
    internal partial class Radar
    {
        sealed partial class AiDesk
        {
            bool deleting;
            PasswordBox Secret { get { return Part<PasswordBox>("Key"); } }
            void SetupSettings()
            {
                On("Back",Back); On("Save",SaveConfiguration); On("Delete",Forget);
                DataObjectPastingEventHandler safePaste=delegate(object sender,DataObjectPastingEventArgs e){
                    if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText)) return;
                    var content=e.DataObject.GetData(DataFormats.UnicodeText) as string;
                    if (!AiClient.LooksLikeSecret(content)) return;
                    e.CancelCommand();
                    if (sender==question) Notify("不能把密钥放入问题，请到 AI 设置中填写。",true);
                    else NotifySettings("已阻止将密钥粘贴到模型名称。请使用上方的密钥栏。");
                };
                DataObject.AddPastingHandler(Part<TextBox>("Model"),safePaste);
                DataObject.AddPastingHandler(question,safePaste);
                On("GetKey",delegate{
                    try
                    {
                        using (Process.Start(new ProcessStartInfo("https://platform.openai.com/api-keys") { UseShellExecute=true })) {}
                    }
                    catch(Exception) { NotifySettings("无法打开浏览器。请访问 platform.openai.com/api-keys。"); }
                });
                Secret.PasswordChanged+=delegate{
                    using (var password=Secret.SecurePassword)
                        Label("KeyHint").Visibility=Visible(password.Length==0);
                    StopDelete();
                };
            }
            void StopDelete()
            {
                deleting=false;
                Key("Delete").Content="删除密钥";
            }
            void NotifySettings(string message)
            {
                Label("SettingsNotice").Text=message;
                Label("SettingsNotice").Visibility=Visible(!string.IsNullOrEmpty(message));
            }
            internal void Configure()
            {
                if (expired || Busy || settings.IsVisible) return;
                StopDelete();
                Secret.Clear();
                Label("KeyHint").Text=Keys.Exists?"已加密保存，留空即可沿用":"粘贴以 sk- 开头的密钥";
                Key("Delete").Visibility=Visible(Keys.Exists);
                Part<TextBox>("Model").Text=Budget.Model;
                Part<TextBox>("Limit").Text=Budget.DailyLimit.ToString(CultureInfo.InvariantCulture);
                Budget.RefreshDay(ui.BeijingNow());
                Label("Meter").Text="今天已发起 "+Budget.Count+" 次，已知用量 "+Budget.Tokens.ToString("N0")+
                    " tokens。按北京时间零点重置。超时或取消也计次，这不是金额上限。";
                desk.Visibility=details.Visibility=Visibility.Collapsed;
                settings.Visibility=Visibility.Visible;
                Key("Config").Content="返回看盘";
                NotifySettings(Budget.Invalid?"用量记录损坏，保存会重建计数。请先核对额度。":"");
                Part<ScrollViewer>("SettingsScroll").ScrollToTop();
                if (!Keys.Exists) Secret.Focus();
            }
            void Back()
            {
                Secret.Clear();
                settings.Visibility=details.Visibility=Visibility.Collapsed;
                desk.Visibility=Visibility.Visible;
                Key("Config").Content="AI 设置";
                Part<TextBox>("DataText").Clear();
                if (Data!=null) Paint();
            }
            void SaveConfiguration()
            {
                if (Busy) return;
                string model=Part<TextBox>("Model").Text.Trim();
                string key=Secret.Password.Trim();
                int limit;
                if (!int.TryParse(Part<TextBox>("Limit").Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out limit) ||
                    limit<1 || limit>500) { NotifySettings("每日请求上限应为 1 至 500 的整数。"); return; }
                if (!AiClient.ValidModel(model)) { NotifySettings("请填写有效的模型名称。"); return; }
                if (key!="" && !AiClient.ValidKey(key)) { NotifySettings("请粘贴完整的 OpenAI API 密钥，或留空以沿用现有密钥。"); return; }
                bool replaced=key!="" || model!=Budget.Model;
                try
                {
                    var last=Budget.Model; int previous=Budget.DailyLimit;
                    Budget.Set(model,limit);
                    try { if (key!="") Keys.Save(key); }
                    catch (AiException)
                    {
                        Budget.Set(last,previous);
                        throw;
                    }
                    if (replaced)
                    {
                        var draft=question.Text;
                        Reset();
                        question.Text=draft;
                    }
                    Back();
                    Notify(Keys.Exists?"已保存。点击发送才会请求 OpenAI。":"设置已保存。添加密钥后才能提问。");
                }
                catch (AiException ex) { NotifySettings(ex.Message); }
                finally { Secret.Clear(); }
            }
            void Forget()
            {
                if (Busy) return;
                if (!deleting)
                {
                    deleting=true;
                    Key("Delete").Content="确认删除";
                    NotifySettings("再次点击可删除本机密钥并清空当前对话，不会撤销平台密钥。");
                    return;
                }
                try
                {
                    Keys.Delete(); Reset(); Secret.Clear();
                    Key("Delete").Visibility=Visibility.Collapsed;
                    Label("KeyHint").Text="粘贴以 sk- 开头的密钥";
                    NotifySettings("已删除本机密钥，当前对话已清空。");
                }
                catch (AiException ex) { NotifySettings(ex.Message); }
                StopDelete();
            }
        }
    }
}
