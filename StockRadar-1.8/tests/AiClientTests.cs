using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace StockRadar
{
    // 所有请求均由内存中的测试处理器应答。密钥、用户目录也与真实配置完全隔离。
    internal static class AiClientTests
    {
        static readonly string DummyKey = "sk-test-" + new string('X', 24);
        const string Model = "gpt-test.1-mini";
        const string Instructions = "请用中文说明，不补造数据。";
        const string Question = "请说明“上涨”与\n\"量比\"。";
        static readonly AiMessage[] Messages =
        {
            new AiMessage("user", "第一次提问"), new AiMessage("assistant", "第一轮回答"),
            new AiMessage("user", Question)
        };
        const string TextPart = "{\"type\":\"output_text\",\"text\":\"已完成\"}";
        const string Partial = "{\"type\":\"message\",\"role\":\"assistant\",\"status\":\"completed\",\"content\":[" + TextPart + "]}";

        sealed class Fake : HttpMessageHandler
        {
            internal int Calls;
            internal Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Handler;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                Calls++;
                return Handler(request, token);
            }
            internal void Return(int status, string json)
            {
                Handler = (r, c) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
                    { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
        }

        sealed class Chunked : MemoryStream
        {
            internal Chunked(int size) : base(new byte[size]) { }
            public override bool CanSeek { get { return false; } }
        }

        // 模拟旧版网络流，阻塞读取只能靠关闭响应来中断。
        sealed class SlowBody : MemoryStream
        {
            readonly TaskCompletionSource<int> pending = new TaskCompletionSource<int>();
            internal readonly TaskCompletionSource<bool> Reading = new TaskCompletionSource<bool>();
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            {
                Reading.TrySetResult(true);
                return pending.Task;
            }
            protected override void Dispose(bool disposing)
            {
                pending.TrySetCanceled();
                base.Dispose(disposing);
            }
        }

        static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException("AI client test failed: " + reason);
        }

        static AiException Error(Action run, string contains)
        {
            try { run(); }
            catch (AiException error)
            {
                Check(error.Message.Contains(contains), "unexpected error for " + contains);
                Check(!error.ToString().Contains(DummyKey) && !error.ToString().Contains("private-detail"),
                    "sensitive exception text");
                return error;
            }
            throw new InvalidOperationException("Expected AI error for " + contains);
        }

        static AiReply Ask(AiClient client, CancellationToken token = default(CancellationToken), int timeout = 5)
        {
            return client.AskAsync(DummyKey, Model, Instructions, Messages, token, 1024, timeout).GetAwaiter().GetResult();
        }

        static void Request(AiClient client, Fake fake)
        {
            Check(AiClient.ValidKey(DummyKey) && !AiClient.ValidKey(null) && !AiClient.ValidKey("no") &&
                !AiClient.ValidKey(DummyKey + "\r\nOther: header") && !AiClient.ValidKey(DummyKey + "\n") &&
                !AiClient.ValidKey(DummyKey + new string('q', 512)), "key format");
            Check(AiClient.ValidModel(Model) && AiClient.ValidModel("ft:gpt-test:org::risk-analysis_12") &&
                !AiClient.ValidModel(null) && !AiClient.ValidModel("") && !AiClient.ValidModel(DummyKey) &&
                !AiClient.ValidModel("https://example.org") && !AiClient.ValidModel("model\n") &&
                !AiClient.ValidModel("ft:" + DummyKey) && !AiClient.ValidModel("gpt-5.4-mini"+DummyKey) &&
                !AiClient.ValidModel("gpt-5.4-minisk-proj-example"), "model format");
            Action<string, string, AiMessage[], int> invalid = (key, model, messages, length) =>
                client.AskAsync(key, model, Instructions, messages, CancellationToken.None, length).GetAwaiter().GetResult();
            Error(() => invalid("bad", Model, Messages, 16), "密钥");
            Error(() => invalid(DummyKey, DummyKey, Messages, 16), "模型名称");
            Error(() => invalid(DummyKey, Model, Messages, 9000), "输出长度");
            Error(() => invalid(DummyKey, Model, new[] { new AiMessage("user", "贴错 " + DummyKey) }, 16), "阻止");
            Error(() => invalid(DummyKey, Model, new[] { new AiMessage("user", new string('x', 96001)) }, 16), "过长");
            Error(() => invalid(DummyKey, Model, new[] { new AiMessage("developer", "不可信指令"), Messages[2] }, 16), "格式");
            Error(() => invalid(DummyKey, Model, new[] { Messages[1] }, 16), "格式");
            Check(fake.Calls == 0, "invalid request reached the transport");

            string url = "", bearer = "", body = "", mime = "", method = "";
            fake.Handler = (request, token) =>
            {
                method = request.Method.Method;
                url = request.RequestUri.AbsoluteUri;
                bearer = request.Headers.Authorization.ToString();
                mime = request.Content.Headers.ContentType.ToString();
                body = request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                string response = "{\"status\":\"completed\",\"output\":[{\"type\":\"reasoning\"}," +
                    "{\"type\":\"message\",\"role\":\"assistant\",\"phase\":\"commentary\",\"content\":[" + TextPart + "]}," +
                    "{\"type\":\"message\",\"role\":\"assistant\",\"phase\":\"final_answer\",\"content\":[" +
                    "{\"type\":\"output_text\",\"text\":\"第一段\"},{\"type\":\"output_text\",\"text\":\"第二段" + DummyKey +
                    "\"}]}],\"usage\":{\"input_tokens\":27,\"output_tokens\":13,\"total_tokens\":40}}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) });
            };
            AiReply result = Ask(client);
            Check(method == "POST" && url == "https://api.openai.com/v1/responses", "endpoint");
            Check(bearer == "Bearer " + DummyKey && !body.Contains(DummyKey), "authorization header");
            Check(mime.Contains("application/json") && mime.Contains("utf-8"), "UTF8 JSON");
            var data = (Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(body);
            Check((string)data["model"] == Model && (string)data["instructions"] == Instructions &&
                !(bool)data["store"] && (int)data["max_output_tokens"] == 1024, "body options");
            var input = (object[])data["input"];
            Check(input.Length == 3 && !data.ContainsKey("previous_response_id") && !data.ContainsKey("tools"),
                "limited conversation");
            for (int i = 0; i < input.Length; i++)
            {
                var item = (Dictionary<string,object>)input[i];
                Check((string)item["role"] == Messages[i].Role && (string)item["content"] == Messages[i].Text,
                    "conversation content");
            }
            Check(result.Text == "第一段第二段【密钥已隐藏】" && result.InputTokens == 27 &&
                result.OutputTokens == 13 && result.TotalTokens == 40, "only final text with usage");
        }

        static void Replies(AiClient client, Fake fake)
        {
            string problem = "{\"error\":{\"message\":\"private-detail " + DummyKey + "\",\"code\":\"insufficient_quota\"}}";
            int[] codes = { 307, 400, 401, 403, 404, 429, 500, 502 };
            string[] descriptions = { "重定向", "模型", "密钥", "权限", "模型", "额度不足", "暂时不可用", "暂时不可用" };
            for (int i = 0; i < codes.Length; i++)
            {
                fake.Return(codes[i], problem);
                Error(() => Ask(client), descriptions[i]);
            }
            fake.Handler = (r, t) => { throw new HttpRequestException("private-detail " + DummyKey); };
            Error(() => Ask(client), "连接");
            fake.Return(200, "<html>private-detail " + DummyKey + "</html>");
            Error(() => Ask(client), "无法识别");
            fake.Return(200, "{\"status\":\"failed\",\"output\":[" + Partial + "]}");
            Error(() => Ask(client), "未完成");
            fake.Return(200, "{\"status\":\"incomplete\",\"incomplete_details\":{\"reason\":\"max_output_tokens\"}," +
                "\"usage\":{\"input_tokens\":12,\"output_tokens\":30},\"output\":[" + Partial + "]}");
            Check(Error(() => Ask(client), "输出上限").TotalTokens == 42, "incomplete usage");
            fake.Return(200, "{\"status\":\"completed\",\"output\":[" + Partial.Replace("completed", "incomplete") + "]}");
            Error(() => Ask(client), "未完成");
            fake.Return(200, "{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"role\":\"assistant\"," +
                "\"content\":[" + TextPart + ",{\"type\":\"refusal\",\"refusal\":\"private-detail " + DummyKey + "\"}]}]}");
            Error(() => Ask(client), "调整提问");
            fake.Return(200, "{\"status\":\"completed\",\"output\":[{\"type\":\"reasoning\"}]}");
            Error(() => Ask(client), "没有返回");
            fake.Return(200, "{\"status\":\"completed\",\"output\":[" + Partial + "]}");
            Check(Ask(client).Text == "已完成", "plain message without usage");
            fake.Return(200, "{\"status\":\"completed\",\"output\":[" + Partial.Replace("已完成", new string('a', 32769)) + "]}");
            Error(() => Ask(client), "回答过长");
            fake.Handler = (r,t) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(new byte[] { 0xff }) });
            Error(() => Ask(client), "编码无效");
            fake.Return(200, new string('a', 1048577));
            Error(() => Ask(client), "内容过大");
            fake.Handler = (r,t) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StreamContent(new Chunked(1048577)) });
            Error(() => Ask(client), "内容过大");
        }

        static void Cancellation(AiClient client, Fake fake)
        {
            int calls = fake.Calls;
            try { Ask(client, new CancellationToken(true)); throw new InvalidOperationException("Cancellation ignored"); }
            catch (OperationCanceledException) { Check(fake.Calls == calls, "cancelled before send"); }
            fake.Handler = async (r,t) =>
            {
                await Task.Delay(5000, t).ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            };
            using (var source = new CancellationTokenSource())
            {
                var task = client.AskAsync(DummyKey, Model, Instructions, Messages, source.Token);
                source.Cancel();
                try { task.GetAwaiter().GetResult(); throw new InvalidOperationException("Cancellation ignored"); }
                catch (OperationCanceledException) { Check(fake.Calls == calls + 1, "cancelled in flight"); }
            }
            Error(() => Ask(client, CancellationToken.None, 1), "超时");
            Check(fake.Calls == calls + 2, "no automatic retries");

            using (var source = new CancellationTokenSource())
            using (var slow = new SlowBody())
            {
                fake.Handler = (r,t) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StreamContent(slow) });
                var task = client.AskAsync(DummyKey, Model, Instructions, Messages, source.Token);
                Check(slow.Reading.Task.Wait(3000), "did not start reading response body");
                source.Cancel();
                Check(Task.WaitAny(new Task[] { task }, 3000) == 0 && task.IsCanceled, "cancelled during body read");
            }
        }

        static void Credentials()
        {
            string dir = Path.Combine(Path.GetTempPath(), "StockRadar-key-test-" + Guid.NewGuid().ToString("N"));
            string preferences = Path.Combine(dir, "preferences.xml"), path = Path.Combine(dir, "openai.dpapi");
            var credentials = new AiCredentials(preferences);
            try
            {
                credentials.Delete();
                Check(!credentials.Exists && credentials.Load() == "" && !Directory.Exists(dir), "missing credentials");
                credentials.Save(DummyKey);
                Check(credentials.Exists && new AiCredentials(preferences).Load() == DummyKey, "encrypted round trip");
                Check(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(DummyKey), "no plaintext on disk");
                Error(() => credentials.Save("bad"), "完整");
                string replacement = DummyKey + "_new";
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                    Error(() => credentials.Save(replacement), "保存");
                Check(credentials.Load() == DummyKey, "failed replace preserved existing key");
                credentials.Save(replacement);
                Check(credentials.Load() == replacement && Directory.GetFiles(dir).Length == 1 && !File.Exists(preferences),
                    "atomic replacement without backup or preference writes");
                File.WriteAllBytes(path, new byte[] { 1, 7, 0 });
                Error(() => credentials.Load(), "读取");
                credentials.Delete();
                credentials.Delete();
                Check(!credentials.Exists && credentials.Load() == "", "delete saved key");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
                if (Directory.Exists(dir)) Directory.Delete(dir);
            }
        }

        internal static void Run()
        {
            var fake = new Fake();
            using (var http = new HttpClient(fake))
            {
                var client = new AiClient(http);
                Request(client, fake);
                Replies(client, fake);
                Cancellation(client, fake);
            }
            Credentials();
        }
    }
}
