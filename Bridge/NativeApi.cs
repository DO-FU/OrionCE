using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace OrionCE.Bridge
{
    [StructLayout(LayoutKind.Sequential)]
    public struct ExtNative
    {
        public IntPtr Id;
        public IntPtr Name;
        public IntPtr Version;
        public int Type;
        public sbyte IsEnabled;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DlNative
    {
        public long Id;
        public long ProfileId;
        public IntPtr Name;
        public IntPtr Path;
        public int OpState;
        public long Timestamp;
        public long TotalSize;
        public long CurSize;
        public IntPtr OriginUri;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HistNative
    {
        public long Id;
        public long ProfileId;
        public long VisitedAt;
        public IntPtr Website;
        public IntPtr Address;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BookmarkFolderNative
    {
        public long Id;
        public long ProfileId;
        public IntPtr Name;
        public sbyte IsInternal;
        public long ParentFolderId;
        public double SeqNum;
        public int Type;
        public sbyte IsExpanded;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BookmarkNative
    {
        public long Id;
        public long ProfileId;
        public IntPtr Name;
        public IntPtr Address;
        public IntPtr Keyword;
        public long FolderId;
        public double SeqNum;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ProfNative
    {
        public long Id;
        public IntPtr Name;
        public IntPtr IconName;
        public sbyte ShowAddr;
        public sbyte ShowBadge;
        public IntPtr Shortcut;
        public sbyte IsInternal;
        public sbyte IsDefault;
        public IntPtr Engine;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PwdNative
    {
        public long Id;
        public long ProfileId;
        public IntPtr Url;
        public IntPtr User;
        public IntPtr Pass;
        public IntPtr VerKey;
        public IntPtr VerCode;
    }

    public enum OpenDisp
    {
        NewFgTab = 0,
        NewBgTab = 1,
        NewWin = 2
    }

    public static class NativeApi
    {
        private const string DllName = "OrionBackend.dll";

        [DllImport(DllName)]
        internal static extern long CreateOrionWindowEntry(long profile, sbyte group, sbyte visible);
        [DllImport(DllName)]
        internal static extern void CloseOrionWindowEntry(long window);
        [DllImport(DllName)]
        internal static extern long CreateTab(long window, [MarshalAs(UnmanagedType.LPUTF8Str)] string url,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string title, sbyte pinned, long parent);
        [DllImport(DllName)]
        internal static extern void UpdateTabUri(long tab, [MarshalAs(UnmanagedType.LPUTF8Str)] string url);
        [DllImport(DllName)]
        internal static extern void UpdateTabName(long tab, [MarshalAs(UnmanagedType.LPUTF8Str)] string title);
        [DllImport(DllName)]
        internal static extern void DeleteTabs(long[] tabs, int count);
        [DllImport(DllName)]
        internal static extern int NotifyExtensionNavigation(IntPtr hwnd, long profile, [MarshalAs(UnmanagedType.LPUTF8Str)] string id);
        [DllImport(DllName)]
        internal static extern void BindExtensionTab(IntPtr hwnd, long window, long tab, sbyte selected);
        private static bool isInit;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void ProgressCb(double progress);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void LoadingCb(int isLoading);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void UrlCb([MarshalAs(UnmanagedType.LPWStr)] string url);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void TitleCb([MarshalAs(UnmanagedType.LPWStr)] string title);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int KeyCb(uint vkCode, uint modifiers);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void FaviconCb(
            [MarshalAs(UnmanagedType.LPWStr)] string pageUrl,
            [MarshalAs(UnmanagedType.LPWStr)] string iconUrls);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.LPWStr)]
        public delegate string? NavErrCb(
            int category,
            int rawCode,
            [MarshalAs(UnmanagedType.LPWStr)] string failingUrl,
            [MarshalAs(UnmanagedType.LPWStr)] string desc);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void ProcExitCb(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string procName,
            uint reason,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string reasonStr);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void JsonCb([MarshalAs(UnmanagedType.LPUTF8Str)] string json);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void FullscreenCb(int isFull);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int CtxMenuCb(IntPtr req);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void FindCb(int matchCount, int ordinal);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void SnapCb(IntPtr data, int size);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void MediaPermCb(
            [MarshalAs(UnmanagedType.LPWStr)] string pageUrl,
            int perms,
            long reqId);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void NavStateCb(int canBack, int canFwd);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void DevToolsCb(IntPtr devToolsHwnd);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void CloseCb();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void AuthCb(
            [MarshalAs(UnmanagedType.LPWStr)] string host,
            int port,
            int isProxy,
            [MarshalAs(UnmanagedType.LPWStr)] string realm,
            long reqId);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void DlChangedCb(IntPtr entry);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void DlDeletedCb(long dlId);

        [StructLayout(LayoutKind.Sequential)]
        public struct BrowserCallbacks
        {
            public ProgressCb? ProgressChanged;
            public LoadingCb? LoadingStateChanged;
            public UrlCb? ActiveURLChanged;
            public TitleCb? TitleChanged;
            public KeyCb? UnhandledKeyEvent;
            public KeyCb? ReservedKeyEvent;
            public FaviconCb? FaviconUrlChanged;
            public NavErrCb? NavigationError;
            public ProcExitCb? WebProcessTerminated;
            public JsonCb? InputFocus;
            public JsonCb? FormSubmit;
            public FullscreenCb? ElementFullscreenChanged;
            public CtxMenuCb? ContextMenuRequested;
            public FindCb? FindResult;
            public SnapCb? SnapshotTaken;
            public MediaPermCb? MediaAccessPermissionRequested;
            public NavStateCb? NavigationStateChanged;
            public DevToolsCb? DevToolsViewChanged;
            public CloseCb? CloseRequested;
            public AuthCb? AuthCredentialsRequested;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PopupCreateResult
        {
            public IntPtr ParentHwnd;
            public BrowserCallbacks Callbacks;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate PopupCreateResult CreatePopupCb(
            int reqW,
            int reqH,
            int reqX,
            int reqY,
            sbyte wantBar,
            sbyte wantResize,
            sbyte wantsPopup,
            sbyte userGest,
            IntPtr origHwnd,
            [MarshalAs(UnmanagedType.LPWStr)] string targetUrl);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void PopupReadyCb(IntPtr parentHwnd, IntPtr viewHwnd);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void OpenUrlCb(
            IntPtr origHwnd,
            [MarshalAs(UnmanagedType.LPWStr)] string targetUrl,
            int disposition);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void RepaintFn(IntPtr hwnd);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void InjectScriptFn(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string source);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetFontFn([MarshalAs(UnmanagedType.LPWStr)] string name);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetWebFontsFn(
            [MarshalAs(UnmanagedType.LPWStr)] string stdFont,
            [MarshalAs(UnmanagedType.LPWStr)] string serifFont,
            [MarshalAs(UnmanagedType.LPWStr)] string sansFont,
            [MarshalAs(UnmanagedType.LPWStr)] string fixedFont);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ApplyRulesFn(
            [MarshalAs(UnmanagedType.LPWStr)] string ruleId,
            [MarshalAs(UnmanagedType.LPWStr)] string jsonRules,
            int enabled);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void PageReplyCb(UIntPtr token, [MarshalAs(UnmanagedType.LPWStr)] string text);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool ReadPageFn(IntPtr hwnd, UIntPtr token, int query, PageReplyCb reply);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr EngVerFn();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void Block3pFn([MarshalAs(UnmanagedType.I1)] bool block);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ClearDataFn(
            [MarshalAs(UnmanagedType.I1)] bool cookies,
            [MarshalAs(UnmanagedType.I1)] bool caches,
            [MarshalAs(UnmanagedType.I1)] bool storage);

        public static void Init()
        {
            if (isInit) return;
            isInit = true;
            // REGISTER APP BASE DIRECTORY FOR NATIVE DLL RESOLUTION
            _ = Win32Api.SetDllDirectory(AppContext.BaseDirectory);
        }

        [DllImport(DllName)]
        public static extern void SetupLogging();

        [DllImport(DllName)]
        public static extern void OrionLog(byte level, [MarshalAs(UnmanagedType.LPUTF8Str)] string msg);

        [DllImport(DllName)]
        [return: MarshalAs(UnmanagedType.LPUTF8Str)]
        public static extern string InitOrionCore(long profileId);

        [DllImport(DllName)]
        public static extern void ShutdownOrionCore();

        [DllImport(DllName, EntryPoint = "TickOrionCore")]
        private static extern int TickCoreRaw();

        public static bool TickOrionCore() => TickCoreRaw() != 0;

        [DllImport(DllName)]
        public static extern IntPtr GetWakeupEventHandle();

        [DllImport(DllName)]
        [return: MarshalAs(UnmanagedType.LPUTF8Str)]
        public static extern string LoadBrowserEngine([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(DllName)]
        public static extern long ResolveStartupProfile(long requestedId);

        [DllImport(DllName)]
        [return: MarshalAs(UnmanagedType.LPUTF8Str)]
        public static extern string GetOrionVersion();

        [DllImport(DllName)]
        public static extern void SetDefaultProfile(long profileId);

        [DllImport(DllName)]
        private static extern IntPtr GetProfiles(out int outCount);

        [DllImport(DllName)]
        private static extern void FreeProfiles(IntPtr ptr);

        [DllImport(DllName)]
        public static extern long CreateProfile(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string icon,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string engine);

        [DllImport(DllName)]
        public static extern void UpdateProfile(
            long id,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string icon,
            sbyte showAddr,
            sbyte showBadge,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string shortcut,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string engine);

        [DllImport(DllName)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool DeleteProfile(long id);

        [DllImport(DllName)]
        private static extern IntPtr GetPasswordItemIds(
            long profileId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string search,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string auth,
            out int outCount);

        [DllImport(DllName)]
        private static extern void FreePasswordItemIds(IntPtr ptr);

        [DllImport(DllName)]
        private static extern IntPtr GetPasswordItemsByIds(long[] ids, int count, out int outCount);

        [DllImport(DllName)]
        private static extern void FreePasswordItems(IntPtr ptr, int count);

        [DllImport(DllName)]
        public static extern long CreatePasswordItem(
            long profileId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string url,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string user,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string pass,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string verKey,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string verCode,
            [MarshalAs(UnmanagedType.I1)] bool update);

        [DllImport(DllName)]
        public static extern void DeletePasswordItems(long[] ids, int count);

        [DllImport(DllName)]
        public static extern long GetCurrentProfileId();

        [DllImport(DllName)]
        public static extern IntPtr CreateOrionWindow(IntPtr parentHwnd, BrowserCallbacks callbacks, long profileId);

        [DllImport(DllName)]
        public static extern IntPtr CreateOrionWindowWithUrl(
            IntPtr parentHwnd,
            BrowserCallbacks callbacks,
            long profileId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string url);

        [DllImport(DllName)]
        public static extern void DestroyOrionWindow(IntPtr hwnd);

        [DllImport(DllName)]
        public static extern void ResizeOrionWindow(IntPtr hwnd, int width, int height);

        [DllImport(DllName)]
        public static extern void RequestExitElementFullscreen(IntPtr hwnd);

        [DllImport(DllName)]
        public static extern void SetCreatePopupCallback(CreatePopupCb? cb);

        [DllImport(DllName)]
        public static extern void SetPopupReadyCallback(PopupReadyCb? cb);

        [DllImport(DllName)]
        public static extern void SetOpenURLCallback(OpenUrlCb? cb);

        [DllImport(DllName)]
        public static extern int LoadURL(IntPtr hwnd, [MarshalAs(UnmanagedType.LPUTF8Str)] string url);

        [DllImport(DllName)]
        public static extern void Reload(IntPtr hwnd);

        [DllImport(DllName)]
        public static extern void ReloadBypassingCache(IntPtr hwnd);

        [DllImport(DllName)]
        public static extern void Forward(IntPtr hwnd);

        [DllImport(DllName)]
        public static extern void Backward(IntPtr hwnd);

        [DllImport(DllName)]
        public static extern void SetCustomUserAgent(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string userAgent);

        [DllImport(DllName)]
        public static extern void SetDefaultUserAgent([MarshalAs(UnmanagedType.LPWStr)] string userAgent);

        [DllImport(DllName)]
        public static extern void SetUseDarkAppearance([MarshalAs(UnmanagedType.Bool)] bool useDark);

        [DllImport(DllName)]
        public static extern void FindInPage(
            IntPtr hwnd,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string text,
            [MarshalAs(UnmanagedType.Bool)] bool forward,
            [MarshalAs(UnmanagedType.Bool)] bool findNext);

        [DllImport(DllName)]
        public static extern void StopFindInPage(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool clearSel);

        [DllImport(DllName)]
        public static extern void RequestTabSnapshot(IntPtr hwnd, int maxPixelWidth);

        [DllImport(DllName)]
        [return: MarshalAs(UnmanagedType.LPUTF8Str)]
        public static extern string GetSetting(
            long profileId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string key,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string realm,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string keyName,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string type,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string defVal);

        [DllImport(DllName)]
        public static extern void SetSetting(
            long profileId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string key,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string realm,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string keyName,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string type,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string val,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string defVal);

        [DllImport(DllName)]
        [return: MarshalAs(UnmanagedType.LPUTF8Str)]
        public static extern string InstallExtension(
            long profileId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string displayName,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string info,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string installUrl,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string webExtType,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string webExtId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string geckoId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string iconUrl,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string version,
            sbyte orionHosted,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string? filePath);

        [DllImport(DllName)]
        private static extern IntPtr GetInstalledExtensions(long profileId, out int outCount);

        [DllImport(DllName)]
        private static extern void FreeInstalledExtensions(IntPtr ptr);

        [DllImport(DllName)]
        public static extern void UninstallExtension([MarshalAs(UnmanagedType.LPUTF8Str)] string extId);

        [DllImport(DllName)]
        public static extern void SetExtensionEnabled([MarshalAs(UnmanagedType.LPUTF8Str)] string extId, sbyte enabled);

        [DllImport(DllName)]
        public static extern void ConfigureWebViewExtensions(IntPtr hwnd, long profileId);

        [DllImport(DllName)]
        public static extern void SetDownloadCallbacks(
            DlChangedCb? createdCb,
            DlChangedCb? updatedCb,
            DlDeletedCb? deletedCb);

        [DllImport(DllName)]
        private static extern IntPtr GetDownloads(long profileId, out int outCount);

        [DllImport(DllName)]
        private static extern void FreeDownloads(IntPtr ptr);

        [DllImport(DllName)]
        public static extern void CancelDownload(long dlId);

        [DllImport(DllName)]
        public static extern void ShowDevTools(IntPtr hwnd, int x, int y);

        [DllImport(DllName)]
        public static extern void SetJavaScriptEnabled(int enabled);

        [DllImport(DllName)]
        public static extern void SetMinimumFontSize(int size);

        [DllImport(DllName)]
        public static extern void AddHistoryEntry(
            long profileId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string url,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string title);

        [DllImport(DllName)]
        private static extern IntPtr GetRecentHistory(long profileId, out int outCount);

        [DllImport(DllName)]
        private static extern void FreeHistoryEntries(IntPtr entries);

        [DllImport(DllName)]
        public static extern void ClearHistory(long profileId);

        [DllImport(DllName)]
        private static extern IntPtr GetBookmarkFolders(long profileId, out int outCount);

        [DllImport(DllName)]
        private static extern void FreeBookmarkFolders(IntPtr folders);

        [DllImport(DllName)]
        public static extern long CreateBookmarkFolder(
            long profileId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
            long parentFolderId);

        [DllImport(DllName)]
        public static extern void DeleteBookmarkFolder(long id);

        [DllImport(DllName)]
        private static extern IntPtr GetBookmarks(long profileId, out int outCount);

        [DllImport(DllName)]
        private static extern void FreeBookmarks(IntPtr bookmarks);

        [DllImport(DllName)]
        public static extern long CreateBookmark(
            long profileId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string address,
            long parentFolderId);

        [DllImport(DllName)]
        public static extern void DeleteBookmark(long id);

        [DllImport(DllName)]
        public static extern void DeleteHistoryEntries(long[] ids, int count);

        [DllImport(DllName)]
        public static extern void DeleteDownloads(long[] ids, int count);

        public static List<(long Id, string Title, string Url, long Time)> ReadHistory(long profileId)
        {
            IntPtr ptr = GetRecentHistory(profileId, out int count);
            var list = new List<(long, string, string, long)>(Math.Max(0, count));
            if (ptr == IntPtr.Zero) return list;

            int size = Marshal.SizeOf<HistNative>();
            for (int i = 0; i < count; i++)
            {
                HistNative raw = Marshal.PtrToStructure<HistNative>(ptr + (i * size));
                string title = Marshal.PtrToStringUTF8(raw.Website) ?? string.Empty;
                string url = Marshal.PtrToStringUTF8(raw.Address) ?? string.Empty;
                list.Add((raw.Id, title, url, raw.VisitedAt));
            }
            FreeHistoryEntries(ptr);
            return list;
        }

        public static List<(long Id, string Name, long ParentId, bool IsInternal)> ReadBookmarkFolders(long profileId)
        {
            IntPtr ptr = GetBookmarkFolders(profileId, out int count);
            var list = new List<(long, string, long, bool)>(Math.Max(0, count));
            if (ptr == IntPtr.Zero) return list;

            int size = Marshal.SizeOf<BookmarkFolderNative>();
            for (int i = 0; i < count; i++)
            {
                BookmarkFolderNative raw = Marshal.PtrToStructure<BookmarkFolderNative>(ptr + (i * size));
                string name = Marshal.PtrToStringUTF8(raw.Name) ?? string.Empty;
                list.Add((raw.Id, name, raw.ParentFolderId, raw.IsInternal != 0));
            }
            FreeBookmarkFolders(ptr);
            return list;
        }

        public static List<(long Id, string Name, string Url, long FolderId)> ReadBookmarksWithFolders(long profileId)
        {
            IntPtr ptr = GetBookmarks(profileId, out int count);
            var list = new List<(long, string, string, long)>(Math.Max(0, count));
            if (ptr == IntPtr.Zero) return list;

            int size = Marshal.SizeOf<BookmarkNative>();
            for (int i = 0; i < count; i++)
            {
                BookmarkNative raw = Marshal.PtrToStructure<BookmarkNative>(ptr + (i * size));
                string name = Marshal.PtrToStringUTF8(raw.Name) ?? string.Empty;
                string url = Marshal.PtrToStringUTF8(raw.Address) ?? string.Empty;
                list.Add((raw.Id, name, url, raw.FolderId));
            }
            FreeBookmarks(ptr);
            return list;
        }

        public static List<(long Id, string Name, string Url)> ReadBookmarks(long profileId)
        {
            var raw = ReadBookmarksWithFolders(profileId);
            var list = new List<(long, string, string)>(raw.Count);
            foreach (var b in raw) list.Add((b.Id, b.Name, b.Url));
            return list;
        }

        public static List<(string Id, string Name, string Version, int Type, bool Enabled)> ReadExtensions(long profileId)
        {
            IntPtr ptr = GetInstalledExtensions(profileId, out int count);
            var list = new List<(string, string, string, int, bool)>(Math.Max(0, count));
            if (ptr == IntPtr.Zero) return list;

            int size = Marshal.SizeOf<ExtNative>();
            for (int i = 0; i < count; i++)
            {
                ExtNative item = Marshal.PtrToStructure<ExtNative>(ptr + (i * size));
                string id = Marshal.PtrToStringUTF8(item.Id) ?? string.Empty;
                string name = Marshal.PtrToStringUTF8(item.Name) ?? string.Empty;
                string ver = Marshal.PtrToStringUTF8(item.Version) ?? string.Empty;
                list.Add((id, name, ver, item.Type, item.IsEnabled != 0));
            }
            FreeInstalledExtensions(ptr);
            return list;
        }

        public static List<DlNative> ReadDownloads(long profileId)
        {
            IntPtr ptr = GetDownloads(profileId, out int count);
            var list = new List<DlNative>(Math.Max(0, count));
            if (ptr == IntPtr.Zero) return list;

            int size = Marshal.SizeOf<DlNative>();
            for (int i = 0; i < count; i++)
                list.Add(Marshal.PtrToStructure<DlNative>(ptr + (i * size)));
            FreeDownloads(ptr);
            return list;
        }

        public static void RepaintEngineView(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            IntPtr mod = Win32Api.GetModuleHandle("OrionEngineWK.dll");
            if (mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "OrionCERepaint", out IntPtr proc))
                Marshal.GetDelegateForFunctionPointer<RepaintFn>(proc)(hwnd);
        }

        public static void InjectScript(IntPtr hwnd, string source)
        {
            if (hwnd == IntPtr.Zero || string.IsNullOrWhiteSpace(source)) return;
            IntPtr mod = Win32Api.GetModuleHandle("OrionEngineWK.dll");
            if (mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "OrionCEInjectScript", out IntPtr proc))
                Marshal.GetDelegateForFunctionPointer<InjectScriptFn>(proc)(hwnd, source);
        }

        public static void SetStandardFont(string family)
        {
            if (string.IsNullOrWhiteSpace(family)) return;
            IntPtr mod = Win32Api.GetModuleHandle("OrionEngineWK.dll");
            if (mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "OrionCESetStandardFont", out IntPtr proc))
                Marshal.GetDelegateForFunctionPointer<SetFontFn>(proc)(family);
        }

        public static void SetWebFonts(string stdFont, string serifFont, string sansFont, string fixedFont)
        {
            IntPtr mod = Win32Api.GetModuleHandle("OrionEngineWK.dll");
            if (mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "OrionCESetWebFonts", out IntPtr proc))
                Marshal.GetDelegateForFunctionPointer<SetWebFontsFn>(proc)(stdFont, serifFont, sansFont, fixedFont);
        }

        public static bool ReadPage(IntPtr hwnd, UIntPtr token, int query, PageReplyCb reply)
        {
            if (hwnd == IntPtr.Zero) return false;
            IntPtr mod = Win32Api.GetModuleHandle("OrionEngineWK.dll");
            if (mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "OrionCEReadPage", out IntPtr proc))
                return Marshal.GetDelegateForFunctionPointer<ReadPageFn>(proc)(hwnd, token, query, reply);
            return false;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int PendingFiltersFn();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int BlockedCountFn(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string id);

        public static int BlockedCount(IntPtr hwnd, string id)
        {
            IntPtr mod = Win32Api.GetModuleHandle("OrionEngineWK.dll");
            return mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "OrionCEBlockedCount", out IntPtr proc)
                ? Marshal.GetDelegateForFunctionPointer<BlockedCountFn>(proc)(hwnd, "ext-" + id) : -1;
        }

        public static bool FiltersCompiling()
        {
            IntPtr mod = Win32Api.GetModuleHandle("OrionEngineWK.dll");
            return mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "OrionCEPendingFilters", out IntPtr proc)
                && Marshal.GetDelegateForFunctionPointer<PendingFiltersFn>(proc)() > 0;
        }

        public static void ApplyContentRules(string ruleId, string jsonRules, int enabled)
        {
            if (string.IsNullOrWhiteSpace(ruleId)) return;
            IntPtr mod = Win32Api.GetModuleHandle("OrionEngineWK.dll");
            if (mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "OrionCEApplyContentRules", out IntPtr proc))
                Marshal.GetDelegateForFunctionPointer<ApplyRulesFn>(proc)(ruleId, jsonRules, enabled);
        }

        public static void SetBlock3pCookies(bool block)
        {
            IntPtr mod = Win32Api.GetModuleHandle("OrionEngineWK.dll");
            if (mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "OrionCESetBlockThirdPartyCookies", out IntPtr proc))
                Marshal.GetDelegateForFunctionPointer<Block3pFn>(proc)(block);
        }

        public static void ClearBrowsingData(bool cookies, bool caches, bool storage)
        {
            IntPtr mod = Win32Api.GetModuleHandle("OrionEngineWK.dll");
            if (mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "OrionCEClearBrowsingData", out IntPtr proc))
                Marshal.GetDelegateForFunctionPointer<ClearDataFn>(proc)(cookies, caches, storage);
        }

        public static string GetEngineVersion()
        {
            try
            {
                IntPtr mod = Win32Api.GetModuleHandle("WebKit2.dll");
                if (mod != IntPtr.Zero && NativeLibrary.TryGetExport(mod, "NebulaEngineVersion", out IntPtr proc))
                {
                    IntPtr ptr = Marshal.GetDelegateForFunctionPointer<EngVerFn>(proc)();
                    string? ver = Marshal.PtrToStringUTF8(ptr);
                    if (!string.IsNullOrWhiteSpace(ver)) return ver;
                }
            }
            catch
            {
                // FALL BACK TO PINNED VERSION WHEN ENGINE EXPORT IS NOT YET LOADED
            }
            return "0.3.0-dev";
        }

        public static List<(long Id, string Name, string Icon, bool IsDef, string Engine)> ReadProfiles()
        {
            IntPtr ptr = GetProfiles(out int cnt);
            var list = new List<(long, string, string, bool, string)>(Math.Max(0, cnt));
            if (ptr == IntPtr.Zero) return list;

            int sz = Marshal.SizeOf<ProfNative>();
            for (int i = 0; i < cnt; i++)
            {
                ProfNative raw = Marshal.PtrToStructure<ProfNative>(ptr + (i * sz));
                string nm = Marshal.PtrToStringUTF8(raw.Name) ?? "Default";
                string ic = Marshal.PtrToStringUTF8(raw.IconName) ?? "blue";
                string eng = Marshal.PtrToStringUTF8(raw.Engine) ?? "webkit";
                list.Add((raw.Id, nm, ic, raw.IsDefault != 0, eng));
            }
            FreeProfiles(ptr);
            return list;
        }

        public static List<(long Id, string Url, string User, string Pass)> ReadPasswords(long profileId, string search = "")
        {
            IntPtr idsPtr = GetPasswordItemIds(profileId, search ?? string.Empty, string.Empty, out int cnt);
            var list = new List<(long, string, string, string)>();
            if (idsPtr == IntPtr.Zero || cnt <= 0)
            {
                if (idsPtr != IntPtr.Zero) FreePasswordItemIds(idsPtr);
                return list;
            }

            var ids = new long[cnt];
            Marshal.Copy(idsPtr, ids, 0, cnt);
            FreePasswordItemIds(idsPtr);

            IntPtr pPtr = GetPasswordItemsByIds(ids, cnt, out int itemCnt);
            if (pPtr == IntPtr.Zero) return list;

            int sz = Marshal.SizeOf<PwdNative>();
            for (int i = 0; i < itemCnt; i++)
            {
                PwdNative raw = Marshal.PtrToStructure<PwdNative>(pPtr + (i * sz));
                string url = Marshal.PtrToStringUTF8(raw.Url) ?? string.Empty;
                string usr = Marshal.PtrToStringUTF8(raw.User) ?? string.Empty;
                string pwd = Marshal.PtrToStringUTF8(raw.Pass) ?? string.Empty;
                list.Add((raw.Id, url, usr, pwd));
            }
            FreePasswordItems(pPtr, itemCnt);
            return list;
        }

        public static long SavePassword(long profileId, string url, string user, string pass)
        {
            if (profileId <= 0 || string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(user))
                return 0;
            return CreatePasswordItem(profileId, url, user, pass, string.Empty, string.Empty, true);
        }

        public static void DeletePassword(long id)
        {
            if (id > 0)
                DeletePasswordItems(new[] { id }, 1);
        }
    }
}
