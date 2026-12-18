using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace OrionCE.Models
{
    public sealed class DownItem : INotifyPropertyChanged
    {
        private long curBytes;
        private long totBytes;
        private int state;
        private string path = string.Empty;
        private string speed = string.Empty;

        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public bool IsAccel { get; set; }
        public int Segments { get; set; } = 1;
        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public string Category => ClassifyCategory(Name);
        public string DateText => CreatedAt.ToString("dd MMM yyyy · HH:mm");

        public string FilePath
        {
            get => path;
            set { if (path != value) { path = value; Notify(); } }
        }

        public long CurrentBytes
        {
            get => curBytes;
            set
            {
                if (curBytes != value)
                {
                    curBytes = value;
                    Notify();
                    Notify(nameof(StatusText));
                    Notify(nameof(Progress));
                    Notify(nameof(SizeText));
                }
            }
        }

        public long TotalBytes
        {
            get => totBytes;
            set
            {
                if (totBytes != value)
                {
                    totBytes = value;
                    Notify();
                    Notify(nameof(StatusText));
                    Notify(nameof(Progress));
                    Notify(nameof(SizeText));
                }
            }
        }

        public int State
        {
            get => state;
            set
            {
                if (state != value)
                {
                    state = value;
                    Notify();
                    Notify(nameof(StatusText));
                    Notify(nameof(IsActive));
                    Notify(nameof(IsDone));
                    Notify(nameof(IsPaused));
                }
            }
        }

        public string SpeedText
        {
            get => speed;
            set { if (speed != value) { speed = value; Notify(); Notify(nameof(StatusText)); } }
        }

        public bool IsActive => state is 0 or 1;
        public bool IsDone => state == 2;
        public bool IsPaused => state == 5;

        public double Progress => totBytes > 0 ? Math.Clamp(curBytes * 100.0 / totBytes, 0, 100) : (IsDone ? 100 : 0);

        public string SizeText => totBytes > 0
            ? $"{FmtBytes(curBytes)} / {FmtBytes(totBytes)}"
            : FmtBytes(curBytes);

        public string StatusText
        {
            get
            {
                if (state == 2) return $"Completada · {FmtBytes(Math.Max(totBytes, curBytes))}";
                if (state == 3) return "Cancelada";
                if (state == 4) return "Error en descarga";
                if (state == 5) return $"Pausada · {Progress:0}%";
                string tag = IsAccel ? $"IDM {Segments}x" : "Directa";
                string spd = string.IsNullOrEmpty(speed) ? string.Empty : $" · {speed}";
                if (totBytes > 0)
                    return $"{tag} · {Progress:0}%{spd}";
                return $"{tag} · {FmtBytes(curBytes)}{spd}";
            }
        }

        public static string ClassifyCategory(string fileName)
        {
            string ext = Path.GetExtension(fileName).ToLowerInvariant();
            return ext switch
            {
                ".pdf" => "PDF",
                ".doc" or ".docx" or ".txt" or ".rtf" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".csv" or ".md" => "Documentos",
                ".exe" or ".msi" or ".msix" or ".bat" or ".cmd" or ".ps1" => "Aplicaciones",
                ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" or ".bmp" or ".ico" => "Imágenes",
                ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".xz" or ".xpi" => "Archivos comprimidos",
                ".mp4" or ".mkv" or ".webm" or ".avi" or ".mov" => "Videos",
                ".mp3" or ".wav" or ".flac" or ".ogg" or ".m4a" or ".aac" => "Audio",
                _ => "Otros"
            };
        }

        private static string FmtBytes(long bytes)
        {
            if (bytes >= 1073741824) return $"{bytes / 1073741824.0:0.00} GB";
            if (bytes >= 1048576) return $"{bytes / 1048576.0:0.0} MB";
            if (bytes >= 1024) return $"{bytes / 1024.0:0} KB";
            return $"{bytes} B";
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Notify([CallerMemberName] string? prop = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
        }
    }
}
