using System;

namespace OrionCE.Models
{
    public enum ChatMode
    {
        Api,
        Local
    }

    public sealed record ChatMsg(string Role, string Text, DateTime Time)
    {
        public bool IsUser => string.Equals(Role, "Usuario", StringComparison.OrdinalIgnoreCase);
        public string TimeText => Time.ToString("HH:mm");
    }

    public sealed class ChatCfg
    {
        // SEPARATE LOCAL AND API SETTINGS TO AVOID MIXED CONFIGURATION
        public ChatMode Mode { get; set; } = ChatMode.Local;
        public string LocalProv { get; set; } = "Ollama";
        public string Endpoint { get; set; } = "http://127.0.0.1:11434";
        public string LocalModel { get; set; } = "llama3.2";
        public string ApiProv { get; set; } = "OpenAI";
        public string ApiModel { get; set; } = "gpt-4o-mini";
        public string ApiKey { get; set; } = string.Empty;
    }
}
