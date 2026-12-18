using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using OrionCE.Bridge;
using OrionCE.Models;

namespace OrionCE.Services
{
    public sealed class ChatSvc : IDisposable
    {
        private readonly HttpClient http;
        private readonly Dictionary<UIntPtr, TaskCompletionSource<string>> pending = new();
        private readonly NativeApi.PageReplyCb replyCb;
        private ulong nextTok = 1;

        public ChatSvc()
        {
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            replyCb = OnPageReply;
        }

        private void OnPageReply(UIntPtr tok, string text)
        {
            if (pending.TryGetValue(tok, out TaskCompletionSource<string>? tcs))
            {
                _ = pending.Remove(tok);
                _ = tcs.TrySetResult(text ?? string.Empty);
            }
        }

        public Task<string> ReadPageAsync(IntPtr hwnd, int query = 0)
        {
            if (hwnd == IntPtr.Zero) return Task.FromResult(string.Empty);
            var tok = new UIntPtr(nextTok++);
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending[tok] = tcs;

            if (!NativeApi.ReadPage(hwnd, tok, query, replyCb))
            {
                _ = pending.Remove(tok);
                return Task.FromResult(string.Empty);
            }
            return tcs.Task;
        }

        public async Task<string> SendAsync(ChatCfg cfg, string prompt, string pageCtx)
        {
            string sysTxt = string.IsNullOrWhiteSpace(pageCtx)
                ? "Eres el asistente nativo de OrionCE. Responde de forma clara y concisa en español."
                : $"Eres el asistente nativo de OrionCE. Contexto de la página activa:\n{pageCtx}";

            if (cfg.Mode == ChatMode.Local)
                return await SendLocalAsync(cfg, sysTxt, prompt);

            return await SendApiAsync(cfg, sysTxt, prompt);
        }

        private async Task<string> SendLocalAsync(ChatCfg cfg, string sysTxt, string prompt)
        {
            // ROUTE ONLY TO LOCAL OLLAMA OR LM STUDIO ENDPOINT
            string baseUrl = cfg.Endpoint.TrimEnd('/');
            string model = string.IsNullOrWhiteSpace(cfg.LocalModel) ? "llama3.2" : cfg.LocalModel;
            bool isLm = string.Equals(cfg.LocalProv, "LM Studio", StringComparison.OrdinalIgnoreCase);

            if (isLm)
            {
                string url = baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
                    ? $"{baseUrl}/chat/completions"
                    : $"{baseUrl}/v1/chat/completions";
                return await PostOpenAiAsync(url, string.Empty, model, sysTxt, prompt);
            }

            string ollamaUrl = $"{baseUrl}/api/chat";
            var payload = new
            {
                model,
                stream = false,
                messages = new[]
                {
                    new { role = "system", content = sysTxt },
                    new { role = "user", content = prompt }
                }
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, ollamaUrl)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            using HttpResponseMessage rsp = await http.SendAsync(req);
            string body = await rsp.Content.ReadAsStringAsync();
            if (!rsp.IsSuccessStatusCode) return $"Error Local ({(int)rsp.StatusCode}): {body}";

            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out JsonElement msg)
                && msg.TryGetProperty("content", out JsonElement cnt))
                return cnt.GetString() ?? string.Empty;
            return body;
        }

        private async Task<string> SendApiAsync(ChatCfg cfg, string sysTxt, string prompt)
        {
            // ROUTE ONLY TO CLOUD API PROVIDERS
            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
                return "Configura tu API Key en Ajustes -> Chat IA (modo API).";

            string prov = cfg.ApiProv;
            if (string.Equals(prov, "Anthropic", StringComparison.OrdinalIgnoreCase))
            {
                var payload = new
                {
                    model = string.IsNullOrWhiteSpace(cfg.ApiModel) ? "claude-3-5-sonnet-latest" : cfg.ApiModel,
                    max_tokens = 1024,
                    system = sysTxt,
                    messages = new[] { new { role = "user", content = prompt } }
                };
                using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages")
                {
                    Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
                };
                req.Headers.Add("x-api-key", cfg.ApiKey);
                req.Headers.Add("anthropic-version", "2023-06-01");
                using HttpResponseMessage rsp = await http.SendAsync(req);
                string body = await rsp.Content.ReadAsStringAsync();
                if (!rsp.IsSuccessStatusCode) return $"Error Anthropic ({(int)rsp.StatusCode}): {body}";

                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("content", out JsonElement arr) && arr.GetArrayLength() > 0)
                    return arr[0].TryGetProperty("text", out JsonElement t) ? (t.GetString() ?? string.Empty) : body;
                return body;
            }

            if (string.Equals(prov, "Gemini", StringComparison.OrdinalIgnoreCase))
            {
                string model = string.IsNullOrWhiteSpace(cfg.ApiModel) ? "gemini-2.5-flash" : cfg.ApiModel;
                string url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={Uri.EscapeDataString(cfg.ApiKey)}";
                var payload = new
                {
                    contents = new[]
                    {
                        new { parts = new[] { new { text = $"{sysTxt}\n\nUsuario: {prompt}" } } }
                    }
                };
                using var req = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
                };
                using HttpResponseMessage rsp = await http.SendAsync(req);
                string body = await rsp.Content.ReadAsStringAsync();
                if (!rsp.IsSuccessStatusCode) return $"Error Gemini ({(int)rsp.StatusCode}): {body}";

                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("candidates", out JsonElement cands) && cands.GetArrayLength() > 0)
                {
                    JsonElement parts = cands[0].GetProperty("content").GetProperty("parts");
                    if (parts.GetArrayLength() > 0)
                        return parts[0].GetProperty("text").GetString() ?? string.Empty;
                }
                return body;
            }

            string ep = string.Equals(prov, "xAI", StringComparison.OrdinalIgnoreCase)
                ? "https://api.x.ai/v1/chat/completions"
                : "https://api.openai.com/v1/chat/completions";
            return await PostOpenAiAsync(ep, cfg.ApiKey, cfg.ApiModel, sysTxt, prompt);
        }

        private async Task<string> PostOpenAiAsync(string url, string apiKey, string model, string sysTxt, string prompt)
        {
            var payload = new
            {
                model = string.IsNullOrWhiteSpace(model) ? "gpt-4o-mini" : model,
                messages = new[]
                {
                    new { role = "system", content = sysTxt },
                    new { role = "user", content = prompt }
                }
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrEmpty(apiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            using HttpResponseMessage rsp = await http.SendAsync(req);
            string body = await rsp.Content.ReadAsStringAsync();
            if (!rsp.IsSuccessStatusCode) return $"Error API ({(int)rsp.StatusCode}): {body}";

            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("choices", out JsonElement ch) && ch.GetArrayLength() > 0)
                return ch[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
            return body;
        }

        public void Dispose()
        {
            http.Dispose();
        }
    }
}
