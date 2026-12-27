using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace StockRadar
{
    internal sealed class AiMessage
    {
        internal string Role { get; private set; }
        internal string Text { get; private set; }
        internal AiMessage(string role, string text) { Role = role; Text = text; }
    }

    internal sealed class AiReply
    {
        internal string Text;
        internal int InputTokens, OutputTokens, TotalTokens;
    }

    // 允许直接显示给用户。不要把网络异常、响应原文或密钥放进异常链。
    internal sealed class AiException : Exception
    {
        internal int TotalTokens { get; private set; }
        internal AiException(string message, int totalTokens = 0) : base(message) { TotalTokens = totalTokens; }
    }

    internal sealed class AiClient
    {
        const string Endpoint = "https://api.openai.com/v1/responses";
        const int MaxResponseBytes = 1024 * 1024;
        const int MaxInputChars = 96000;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly Lazy<HttpClient> Shared = new Lazy<HttpClient>(() => new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, SslProtocols = SslProtocols.Tls12,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { Timeout = Timeout.InfiniteTimeSpan });

        readonly HttpClient http;
        internal AiClient() : this(Shared.Value) { }
        internal AiClient(HttpClient http) { this.http = http; }

        internal static bool ValidKey(string key)
        {
            return key != null && key.Length >= 16 && key.Length <= 512 &&
                Regex.IsMatch(key, @"\Ask-[A-Za-z0-9_-]+\z");
        }

        internal static bool ValidModel(string model)
        {
            return model != null && model.Length <= 128 &&
                !LooksLikeSecret(model) &&
                !Regex.IsMatch(model, @"(?:\A|[-_.:])[Ss][Kk]-") &&
                Regex.IsMatch(model, @"\A[A-Za-z0-9][A-Za-z0-9._:\-]*\z");
        }

        // Also catch a credential pasted immediately after an existing model ID.
        internal static bool LooksLikeSecret(string value)
        {
            return value!=null && Regex.IsMatch(value,@"(?i)sk-(?:proj-|svcacct-|[a-z0-9_-]{12,})",
                RegexOptions.CultureInvariant);
        }

        static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer { RecursionLimit = 32, MaxJsonLength = MaxResponseBytes };
        }

        static string RequestBody(string key, string model, string instructions, IList<AiMessage> messages,
            int maxOutputTokens)
        {
            if (!ValidKey(key)) throw new AiException("请在 AI 设置中填写完整的 OpenAI API 密钥。");
            if (!ValidModel(model)) throw new AiException("请填写有效的 OpenAI 模型名称。");
            if (maxOutputTokens < 16 || maxOutputTokens > 8192)
                throw new AiException("AI 输出长度超出允许范围。");
            if (string.IsNullOrWhiteSpace(instructions) || messages == null || messages.Count == 0 ||
                messages.Any(m => m == null || (m.Role != "user" && m.Role != "assistant") ||
                    string.IsNullOrWhiteSpace(m.Text)) || messages[messages.Count - 1].Role != "user")
                throw new AiException("问题或对话格式有误，请重新输入。");
            if (messages.Count > 64 || messages.Sum(m => (long)m.Text.Length) + instructions.Length > MaxInputChars)
                throw new AiException("对话过长，请清空对话或缩短问题。");

            // 鉴权信息只准进入本次请求的 Authorization 头，也防止粘错输入框。
            if (model.Contains(key) || instructions.Contains(key) || messages.Any(m => m.Text.Contains(key)))
                throw new AiException("正文中包含 API 密钥，已阻止发送。请先移除密钥。");
            return Json().Serialize(new
            {
                model, instructions, store = false, max_output_tokens = maxOutputTokens,
                input = messages.Select(m => new { role = m.Role, content = m.Text }).ToArray()
            });
        }

        internal async Task<AiReply> AskAsync(string key, string model, string instructions,
            IList<AiMessage> messages, CancellationToken cancellation, int maxOutputTokens = 1600, int timeoutSeconds = 60)
        {
            cancellation.ThrowIfCancellationRequested();
            if (timeoutSeconds < 1 || timeoutSeconds > 300) throw new AiException("AI 请求超时时间无效。");
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            using (var request = new HttpRequestMessage(HttpMethod.Post, Endpoint))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                try
                {
                    string body = RequestBody(key, model, instructions, messages, maxOutputTokens);
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                    request.Content = new StringContent(body, Utf8, "application/json");
                    using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                        deadline.Token).ConfigureAwait(false))
                    {
                        int status = (int)response.StatusCode;
                        if (!response.IsSuccessStatusCode && status != 429 && status != 400)
                            throw HttpError(status, null);
                        string json = await ReadBody(response, deadline.Token).ConfigureAwait(false);
                        deadline.Token.ThrowIfCancellationRequested();
                        return Parse(json, status, key);
                    }
                }
                catch (Exception error)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (deadline.IsCancellationRequested || error is OperationCanceledException)
                        throw new AiException("AI 请求超时。请检查网络，稍后再试。");
                    if (error is AiException) throw;
                    if (error is EncoderFallbackException)
                        throw new AiException("输入包含无效字符，请检查后重试。");
                    throw new AiException("无法连接 OpenAI。请检查网络和系统时间，稍后再试。");
                }
            }
        }

        // 先限制声明的长度，再限制实际读取量，覆盖分块传输和压缩数据。
        static async Task<string> ReadBody(HttpResponseMessage response, CancellationToken token)
        {
            if (response.Content == null) return "";
            const string tooLarge = "AI 返回的内容过大，请缩短问题后重试。";
            if (response.Content.Headers.ContentLength > MaxResponseBytes) throw new AiException(tooLarge);
            using (token.Register(response.Dispose))
            using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var output = new MemoryStream())
            {
                var buffer = new byte[8192];
                int count;
                while ((count = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                {
                    if (output.Length + count > MaxResponseBytes) throw new AiException(tooLarge);
                    output.Write(buffer, 0, count);
                }
                try { return Utf8.GetString(output.GetBuffer(), 0, (int)output.Length); }
                catch (DecoderFallbackException) { throw new AiException("AI 返回的数据编码无效。"); }
            }
        }

        static AiException HttpError(int status, string code)
        {
            if (status == 401) return new AiException("API 密钥验证失败，请在 AI 设置中检查或更换密钥。");
            if (status == 403) return new AiException("当前项目或地区无法访问该服务，请确认 API 使用权限。");
            if (status == 404 || code == "model_not_found")
                return new AiException("模型不可用，请检查模型名称及项目权限。");
            if (status == 429)
                return new AiException(code == "insufficient_quota" ? "API 额度不足，请检查项目用量与计费设置。" :
                    "API 请求受限，请稍后再试或检查项目额度。");
            if (status == 400 && code == "context_length_exceeded")
                return new AiException("对话超过模型上下文长度，请清空对话或缩短问题。");
            if (status == 400) return new AiException("请求未被接受，请检查所选模型是否支持 Responses API。");
            if (status >= 500) return new AiException("OpenAI 服务暂时不可用，请稍后再试。");
            if (status >= 300 && status < 400) return new AiException("为保护密钥，已阻止 API 地址重定向。");
            return new AiException("AI 请求失败，HTTP " + status + "。");
        }

        // 仅提取需要的字段，忽略推理、工具调用等非正文条目。
        sealed class Result
        {
            public string status { get; set; }
            public Item[] output { get; set; }
            public Usage usage { get; set; }
            public Details error { get; set; }
            public Details incomplete_details { get; set; }
        }
        sealed class Details
        {
            public string reason { get; set; }
            public string code { get; set; }
        }
        sealed class Item
        {
            public string type { get; set; }
            public string role { get; set; }
            public string phase { get; set; }
            public string status { get; set; }
            public Part[] content { get; set; }
        }
        sealed class Part
        {
            public string type { get; set; }
            public string text { get; set; }
        }
        sealed class Usage
        {
            public int input_tokens { get; set; }
            public int output_tokens { get; set; }
            public int total_tokens { get; set; }
        }

        static AiReply Parse(string json, int status, string key)
        {
            Result data = null;
            try { data = Json().Deserialize<Result>(json); }
            catch (Exception) { /* 错误页可能为 HTML 或包含敏感内容。 */ }
            if (status < 200 || status >= 300)
                throw HttpError(status, data == null || data.error == null ? null : data.error.code);
            if (data == null) throw new AiException("无法识别 AI 返回的数据，请稍后再试。");
            var usage = data.usage ?? new Usage();
            int input = Math.Max(0, usage.input_tokens), output = Math.Max(0, usage.output_tokens);
            int total = usage.total_tokens > 0 ? usage.total_tokens : (int)Math.Min(int.MaxValue, (long)input + output);
            if (data.status == "incomplete" && data.incomplete_details != null &&
                data.incomplete_details.reason == "max_output_tokens")
                throw new AiException("达到输出上限，解读未完成。请缩短问题或换用其他模型。", total);
            if (data.status != "completed" || data.error != null || data.incomplete_details != null)
                throw new AiException("AI 未完成解读，请稍后再试。", total);
            var answer = new StringBuilder();
            foreach (var item in data.output ?? new Item[0])
            {
                if (item == null || item.type != "message" || item.role != "assistant") continue;
                if (item.status != null && item.status != "completed")
                    throw new AiException("AI 未完成解读，请稍后再试。", total);
                if (item.phase != null && item.phase != "final_answer") continue;
                if (answer.Length > 0) answer.AppendLine();
                foreach (var part in item.content ?? new Part[0])
                {
                    if (part == null) continue;
                    if (part.type == "refusal") throw new AiException("模型未能回答此问题，请调整提问方式。", total);
                    if (part.type == "output_text") answer.Append(part.text);
                    if (answer.Length > 32768) throw new AiException("AI 回答过长，请缩短问题后重试。", total);
                }
            }
            string text = answer.ToString().Trim().Replace(key, "【密钥已隐藏】");
            if (text.Length == 0) throw new AiException("AI 没有返回可显示的解读。", total);
            return new AiReply { Text = text, InputTokens = input, OutputTokens = output, TotalTokens = total };
        }
    }
}
