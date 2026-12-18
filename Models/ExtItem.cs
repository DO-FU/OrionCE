using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace OrionCE.Models
{
    public sealed class ExtPermCfg
    {
        public string SiteAccess { get; set; } = "all";
        public bool UserScripts { get; set; }
        public bool AllowPrivate { get; set; } = true;
        public bool AllowFiles { get; set; }
    }

    public sealed class ExtItem : INotifyPropertyChanged
    {
        private bool isEn = true;
        private bool isInst;
        private bool isBusy;
        private bool isPin;
        private BitmapImage? iconBmp;
        private string siteAcc = "all";
        private bool usrScripts;
        private bool allowPriv = true;
        private bool allowFiles;

        public string Id { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public string IconUrl { get; set; } = string.Empty;
        public string XpiUrl { get; set; } = string.Empty;
        public string TypeLabel { get; set; } = "Firefox";
        public string Scheme { get; set; } = "moz-extension";
        public string SizeText { get; set; } = "—";
        public string UnpackDir { get; set; } = string.Empty;
        public string PopupPath { get; set; } = string.Empty;
        public string OptionsPath { get; set; } = string.Empty;
        public string PopupRel { get; set; } = string.Empty;
        public string OptionsRel { get; set; } = string.Empty;
        public List<string> Permissions { get; set; } = new();

        public string PopupUrl => BuildUrl(PopupRel, PopupPath);
        public string OptionsUrl => BuildUrl(OptionsRel, OptionsPath);
        public string ShortTag => string.IsNullOrWhiteSpace(Name) ? "EX" : Name.Trim()[..1].ToUpperInvariant();
        public bool HasIconBmp => iconBmp != null;
        public bool HasPopup => !string.IsNullOrEmpty(PopupUrl);
        public bool HasOptions => !string.IsNullOrEmpty(OptionsUrl);

        private string BuildUrl(string rel, string disk)
        {
            if (!string.IsNullOrEmpty(Id) && !string.IsNullOrEmpty(rel))
                return $"{Scheme}://{Id}/{rel.TrimStart('/', '\\').Replace('\\', '/')}";
            return string.IsNullOrEmpty(disk) ? string.Empty : new System.Uri(disk).AbsoluteUri;
        }

        public BitmapImage? IconBmp
        {
            get => iconBmp;
            set
            {
                if (iconBmp != value)
                {
                    iconBmp = value;
                    Notify();
                    Notify(nameof(HasIconBmp));
                }
            }
        }

        public bool IsEnabled
        {
            get => isEn;
            set { if (isEn != value) { isEn = value; Notify(); } }
        }

        public bool IsInstalled
        {
            get => isInst;
            set { if (isInst != value) { isInst = value; Notify(); } }
        }

        public bool IsBusy
        {
            get => isBusy;
            set { if (isBusy != value) { isBusy = value; Notify(); } }
        }

        public bool IsPinned
        {
            get => isPin;
            set { if (isPin != value) { isPin = value; Notify(); } }
        }

        public string SiteAccess
        {
            get => siteAcc;
            set { if (siteAcc != value) { siteAcc = value; Notify(); } }
        }

        public bool AllowUserScripts
        {
            get => usrScripts;
            set { if (usrScripts != value) { usrScripts = value; Notify(); } }
        }

        public bool AllowPrivate
        {
            get => allowPriv;
            set { if (allowPriv != value) { allowPriv = value; Notify(); } }
        }

        public bool AllowFileUrls
        {
            get => allowFiles;
            set { if (allowFiles != value) { allowFiles = value; Notify(); } }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Notify([CallerMemberName] string? prop = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
        }
    }
}
