using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;
using OrionCE.Bridge;

namespace OrionCE.Models
{
    public sealed class TabItem : INotifyPropertyChanged
    {
        private string title = "Nueva pestaña";
        private string url = "orionce://newtab";
        private bool isLoad;
        private double prog;
        private bool canBack;
        private bool canFwd;
        private bool isSel;
        private bool isSleep;
        private bool isPin;
        private bool showFav = true;
        private bool showPrev = true;
        private bool showMem = true;
        private bool showGrp = true;
        private bool grpHide;
        private bool dropHint;
        private string grpName = string.Empty;
        private string grpCol = "#8AB4F8";
        private string memTxt = string.Empty;
        private BitmapSource? icon;
        private BitmapSource? prevBmp;
        private string iconUrl = string.Empty;

        public long Id { get; }
        public WebViewHost? Host { get; set; }
        public DateTime LastActive { get; set; } = DateTime.UtcNow;

        public bool IsInternal => Url.StartsWith("orionce://", StringComparison.OrdinalIgnoreCase);

        public string Title
        {
            get => title;
            set { if (title != value) { title = value; Notify(); } }
        }

        public string Url
        {
            get => url;
            set
            {
                if (url != value)
                {
                    url = value;
                    Notify();
                    Notify(nameof(IsInternal));
                    Notify(nameof(DomainText));
                }
            }
        }

        public bool IsLoading
        {
            get => isLoad;
            set { if (isLoad != value) { isLoad = value; Notify(); } }
        }

        public double Progress
        {
            get => prog;
            set { if (Math.Abs(prog - value) > 0.001) { prog = value; Notify(); } }
        }

        public bool CanBack
        {
            get => canBack;
            set { if (canBack != value) { canBack = value; Notify(); } }
        }

        public bool CanForward
        {
            get => canFwd;
            set { if (canFwd != value) { canFwd = value; Notify(); } }
        }

        public bool IsSelected
        {
            get => isSel;
            set { if (isSel != value) { isSel = value; Notify(); } }
        }

        public bool IsSleeping
        {
            get => isSleep;
            set
            {
                if (isSleep != value)
                {
                    isSleep = value;
                    Notify();
                    Notify(nameof(TabOpacity));
                    Notify(nameof(StateText));
                }
            }
        }

        public double TabOpacity => isSleep ? 0.52 : 1.0;

        public bool IsPinned
        {
            get => isPin;
            set
            {
                if (isPin != value)
                {
                    isPin = value;
                    Notify();
                    Notify(nameof(StateText));
                }
            }
        }

        public bool ShowFav
        {
            get => showFav;
            set { if (showFav != value) { showFav = value; Notify(); } }
        }

        public bool ShowPrev
        {
            get => showPrev;
            set { if (showPrev != value) { showPrev = value; Notify(); } }
        }

        public bool ShowMem
        {
            get => showMem;
            set { if (showMem != value) { showMem = value; Notify(); } }
        }

        public bool ShowGroup
        {
            get => showGrp;
            set { if (showGrp != value) { showGrp = value; Notify(); Notify(nameof(HasGroup)); } }
        }

        public bool IsGroupHide
        {
            get => grpHide;
            set { if (grpHide != value) { grpHide = value; Notify(); } }
        }

        public bool IsDropHint
        {
            get => dropHint;
            set { if (dropHint != value) { dropHint = value; Notify(); } }
        }

        public string GroupName
        {
            get => grpName;
            set
            {
                if (grpName != value)
                {
                    grpName = value;
                    Notify();
                    Notify(nameof(HasGroup));
                }
            }
        }

        public string GroupColor
        {
            get => grpCol;
            set { if (grpCol != value) { grpCol = value; Notify(); } }
        }

        public bool HasGroup => showGrp && !string.IsNullOrEmpty(grpName);

        internal PageLease.Session? Saved { get; set; }
        internal bool Checking { get; set; }
        private string memDetail = string.Empty;
        public string MemDetail
        {
            get => memDetail;
            set { if (memDetail != value) { memDetail = value; Notify(); } }
        }

        public string MemText
        {
            get => memTxt;
            set { if (memTxt != value) { memTxt = value; Notify(); } }
        }

        public string DomainText
        {
            get
            {
                if (IsInternal) return "OrionCE (Interna)";
                return Uri.TryCreate(url, UriKind.Absolute, out Uri? u) && !string.IsNullOrEmpty(u.Host) ? u.Host : url;
            }
        }

        public string StateText => isSleep ? "Suspendida" : (isPin ? "Fijada" : "Activa");

        public BitmapSource? Favicon
        {
            get => icon;
            set
            {
                if (icon != value)
                {
                    icon = value;
                    Notify();
                    Notify(nameof(HasIcon));
                }
            }
        }

        public bool HasIcon => icon != null;

        public BitmapSource? PreviewBmp
        {
            get => prevBmp;
            set
            {
                if (prevBmp != value)
                {
                    prevBmp = value;
                    Notify();
                    Notify(nameof(HasPreview));
                }
            }
        }

        public bool HasPreview => prevBmp != null;

        public string IconUrl
        {
            get => iconUrl;
            set { iconUrl = value; }
        }

        public TabItem(long id)
        {
            Id = id;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Notify([CallerMemberName] string? prop = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
        }
    }
}
