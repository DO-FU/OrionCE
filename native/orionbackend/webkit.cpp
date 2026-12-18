#include "pch.h"
#include "engine_impl.h"

#include <commctrl.h>
#include <atomic>
#include <WebKit/WKPage.h>
#include <WebKit/WKPageConfigurationRef.h>
#include <WebKit/WKUserContentControllerRef.h>
#include <WebKit/WKUserContentExtensionStoreRef.h>
#include <WebKit/WKUserScriptRef.h>
#include <WebKit/WKMutableArray.h>
#include <WebKit/WKString.h>
#include <filesystem>
#include <fstream>
#include <sstream>
#include <iomanip>
#include <unordered_map>
#pragma comment(lib, "comctl32.lib")

#include "webkit/WKPtr.h"
#include "webkit/BrowserWindow.h"
#include "webkit/WebKitBrowserWindow.h"
#include "utils.h"
#include <src/log.h>

int checkBrowserSubprocess() { return -1; }
HANDLE getCefWakeupEventHandle() { return nullptr; }
void pumpCefMessageLoop() {}

class BrowserTabContainer : public BrowserWindowClient
{
private:
	HWND m_hwnd = 0;
	BrowserCallbacks m_callbacks = { 0 };
	int64_t m_profileId = 0;
public:
    BrowserTabContainer() {};
    ~BrowserTabContainer() {};

    void progressChanged(double) override;
    void loadingStateChanged(bool isLoading) override;
    void activeURLChanged(std::wstring url) override;
    void titleChanged(std::wstring title) override;
    bool unhandledKeyEvent(uint32_t vkCode, uint32_t modifiers) override;
    bool reservedKeyEvent(uint32_t vkCode, uint32_t modifiers) override;
    void faviconUrlChanged(std::wstring pageUrl, std::wstring iconUrls) override;
    std::wstring navigationError(int32_t category, int32_t rawCode,
        std::wstring failingUrl, std::wstring description) override;
    void webProcessTerminated(const char* processName, uint32_t reason, const char* reasonString) override;
    void inputFocus(std::string json) override;
    void formSubmit(std::string json) override;
    void elementFullscreenChanged(bool isFullscreen) override;
    int32_t contextMenuRequested(const ContextMenuRequest& request) override;
    void findResult(int32_t matchCount, int32_t activeMatchOrdinal) override;
    void snapshotTaken(const uint8_t* data, int32_t size) override;
    void closeRequested() override;
    bool authCredentialsRequested(std::wstring host, int32_t port,
        bool isProxy, std::wstring realm, int64_t requestId) override;
    void navigationStateChanged(bool canGoBack, bool canGoForward) override;
    void devToolsViewChanged(HWND devToolsHwnd) override;

	void setHwnd(HWND hwnd) { m_hwnd = hwnd; }
	void setCallbacks(BrowserCallbacks callbacks) { m_callbacks = callbacks; }
	void setProfileId(int64_t id) { m_profileId = id; }
	int64_t profileId() const { return m_profileId; }
};

void BrowserTabContainer::progressChanged(double progress)
{
    if (m_callbacks.progressChanged)
		m_callbacks.progressChanged(progress);
}
void BrowserTabContainer::loadingStateChanged(bool isLoading)
{
    if (m_callbacks.loadingStateChanged)
        m_callbacks.loadingStateChanged(isLoading ? 1 : 0);
}
void BrowserTabContainer::activeURLChanged(std::wstring url)
{
    if (m_callbacks.activeURLChanged)
        m_callbacks.activeURLChanged(url.c_str());
}

void BrowserTabContainer::titleChanged(std::wstring title)
{
    if (m_callbacks.titleChanged)
        m_callbacks.titleChanged(title.c_str());
}

bool BrowserTabContainer::unhandledKeyEvent(uint32_t vkCode, uint32_t modifiers)
{
    if (m_callbacks.unhandledKeyEvent)
        return m_callbacks.unhandledKeyEvent(vkCode, modifiers) != 0;
    return false;
}

bool BrowserTabContainer::reservedKeyEvent(uint32_t vkCode, uint32_t modifiers)
{
    if (m_callbacks.reservedKeyEvent)
        return m_callbacks.reservedKeyEvent(vkCode, modifiers) != 0;
    return false;
}

void BrowserTabContainer::faviconUrlChanged(std::wstring pageUrl, std::wstring iconUrls)
{
    if (m_callbacks.faviconUrlChanged)
        m_callbacks.faviconUrlChanged(pageUrl.c_str(), iconUrls.c_str());
}

std::wstring BrowserTabContainer::navigationError(int32_t category, int32_t rawCode,
    std::wstring failingUrl, std::wstring description)
{
    if (!m_callbacks.navigationError)
        return {};
    wchar_t* html = m_callbacks.navigationError(category, rawCode,
        failingUrl.c_str(), description.c_str());
    if (!html)
        return {};
    std::wstring result(html);
    CoTaskMemFree(html);
    return result;
}

void BrowserTabContainer::webProcessTerminated(const char* processName, uint32_t reason, const char* reasonString)
{
    if (m_callbacks.webProcessTerminated)
        m_callbacks.webProcessTerminated(processName, reason, reasonString);
}

void BrowserTabContainer::inputFocus(std::string json)
{
    if (m_callbacks.inputFocus)
        m_callbacks.inputFocus(json.c_str());
}

void BrowserTabContainer::formSubmit(std::string json)
{
    if (m_callbacks.formSubmit)
        m_callbacks.formSubmit(json.c_str());
}

void BrowserTabContainer::elementFullscreenChanged(bool isFullscreen)
{
    if (m_callbacks.elementFullscreenChanged)
        m_callbacks.elementFullscreenChanged(isFullscreen ? 1 : 0);
}

int32_t BrowserTabContainer::contextMenuRequested(const ContextMenuRequest& request)
{
    if (m_callbacks.contextMenuRequested)
        return m_callbacks.contextMenuRequested(&request);
    return 0;
}

void BrowserTabContainer::findResult(int32_t matchCount, int32_t activeMatchOrdinal)
{
    if (m_callbacks.findResult)
        m_callbacks.findResult(matchCount, activeMatchOrdinal);
}

void BrowserTabContainer::snapshotTaken(const uint8_t* data, int32_t size)
{
    if (m_callbacks.snapshotTaken)
        m_callbacks.snapshotTaken(data, size);
}

void BrowserTabContainer::navigationStateChanged(bool canGoBack, bool canGoForward)
{
    if (m_callbacks.navigationStateChanged)
        m_callbacks.navigationStateChanged(canGoBack ? 1 : 0, canGoForward ? 1 : 0);
}

void BrowserTabContainer::devToolsViewChanged(HWND devToolsHwnd)
{
    if (m_callbacks.devToolsViewChanged)
        m_callbacks.devToolsViewChanged(devToolsHwnd);
}

void BrowserTabContainer::closeRequested()
{
    if (m_callbacks.closeRequested)
        m_callbacks.closeRequested();
    else
        orion::log_warning("closeRequested: no callback wired; window.close() ignored");
}

bool BrowserTabContainer::authCredentialsRequested(std::wstring host, int32_t port,
    bool isProxy, std::wstring realm, int64_t requestId)
{
    if (!m_callbacks.authCredentialsRequested)
        return false;
    m_callbacks.authCredentialsRequested(
        host.c_str(), port, isProxy ? 1 : 0, realm.c_str(), requestId);
    return true;
}


// Subclass proc that intercepts reserved browser shortcuts before WebKit processes them.
// Reserved keys (e.g. Ctrl+T, Ctrl+W) are handled directly by the browser and never
// forwarded to the web page, matching Chromium's PreHandleKeyboardEvent pattern.
static LRESULT CALLBACK ReservedKeySubclassProc(
    HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam,
    UINT_PTR uIdSubclass, DWORD_PTR dwRefData)
{
    if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
    {
        auto* container = reinterpret_cast<BrowserTabContainer*>(dwRefData);
        uint32_t vkCode = static_cast<uint32_t>(wParam);
        uint32_t modifiers = toVirtualKeyModifiers(
            GetKeyState(VK_CONTROL) & 0x8000,
            GetKeyState(VK_MENU)    & 0x8000,
            GetKeyState(VK_SHIFT)   & 0x8000);
        if (container->reservedKeyEvent(vkCode, modifiers))
            return 0;
    }
    if (msg == WM_NCDESTROY)
        RemoveWindowSubclass(hwnd, ReservedKeySubclassProc, uIdSubclass);
    return DefSubclassProc(hwnd, msg, wParam, lParam);
}


// Minimal child window procedure
LRESULT CALLBACK ChildWndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
{
    switch (msg)
    {
    case WM_DESTROY:
        return 0;
    default:
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }
}

std::unordered_map<HWND, std::shared_ptr<BrowserWindow>> temp_browserWindows;

// Effective UI appearance for prefers-color-scheme; swept over live views on
// change and applied to each new view at creation.
static bool g_useDarkAppearance = false;
static bool s_webkitReady = false;
static std::unordered_map<std::string, std::string> s_pendingRules;
static std::unordered_map<std::string, WKPtr<WKUserContentFilterRef>> s_extFilters;

static std::unordered_map<std::string, uint64_t> s_ruleVersions;
static uint64_t s_ruleSerial;
struct RuleCompileCtx { std::string id; std::string hash; std::string json; uint64_t version; };

static std::string hashRuleJson(const std::string& data)
{
    uint64_t h = 14695981039346656037ULL;
    for (unsigned char c : data) {
        h ^= c;
        h *= 1099511628211ULL;
    }
    std::ostringstream oss;
    oss << std::hex << std::setw(16) << std::setfill('0') << h;
    return oss.str();
}

static std::filesystem::path getExtRuleStoreDir()
{
    static std::filesystem::path s_dir;
    if (s_dir.empty())
    {
        wchar_t buf[MAX_PATH]{};
        DWORD len = GetEnvironmentVariableW(L"LOCALAPPDATA", buf, MAX_PATH);
        if (len > 0 && len < MAX_PATH)
        {
            s_dir = std::filesystem::path(buf) / L"ContentRules" / L"Compiled";
        }
        else
        {
            wchar_t exePath[MAX_PATH]{};
            GetModuleFileNameW(nullptr, exePath, MAX_PATH);
            s_dir = std::filesystem::path(exePath).parent_path() / L"Data" / L"ContentRules";
        }
        std::error_code ec;
        std::filesystem::create_directories(s_dir, ec);
    }
    return s_dir;
}

static std::filesystem::path ruleHashFile(const std::string& id)
{
    std::string safe;
    safe.reserve(id.size());
    for (char c : id)
        safe.push_back((isalnum(static_cast<unsigned char>(c)) || c == '-' || c == '_') ? c : '_');
    return getExtRuleStoreDir() / widen(safe + ".hash");
}

static std::string readRuleHash(const std::string& id)
{
    std::ifstream in(ruleHashFile(id));
    std::string val;
    if (in >> val) return val;
    return {};
}

static void writeRuleHash(const std::string& id, const std::string& hash)
{
    std::ofstream out(ruleHashFile(id), std::ios::trunc);
    if (out) out << hash;
}

static void applyFiltersToView(WKPageRef page)
{
    if (!page) return;
    auto cfg = adoptWK(WKPageCopyPageConfiguration(page));
    if (WKUserContentControllerRef ctrl = WKPageConfigurationGetUserContentController(cfg.get()))
    {
        WKUserContentControllerRemoveAllUserContentFilters(ctrl);
        for (const auto& [_, filter] : s_extFilters)
        {
            if (filter.get())
                WKUserContentControllerAddUserContentFilter(ctrl, filter.get());
        }
    }
}

static void syncAllViewsContentFilters()
{
    for (auto& [hwnd, window] : temp_browserWindows)
    {
        auto* wkbw = static_cast<WebKitBrowserWindow*>(window.get());
        applyFiltersToView(wkbw->pageRef());
    }
}

static WKUserContentExtensionStoreRef getExtRuleStore()
{
    static WKPtr<WKUserContentExtensionStoreRef> s_store;
    if (!s_store.get())
    {
        std::filesystem::path dir = getExtRuleStoreDir();
        auto wkDir = adoptWK(WKStringCreateWithUTF8CString(narrow(dir.wstring()).c_str()));
        s_store = adoptWK(WKUserContentExtensionStoreCreate(wkDir.get()));
    }
    return s_store.get();
}

static void runContentRuleCompile(WKUserContentExtensionStoreRef store, RuleCompileCtx* ctx)
{
    auto wkId = adoptWK(WKStringCreateWithUTF8CString(ctx->id.c_str()));
    auto wkJson = adoptWK(WKStringCreateWithUTF8CString(ctx->json.c_str()));
    ctx->json.clear();
    ctx->json.shrink_to_fit();
    WKUserContentExtensionStoreCompile(store, wkId.get(), wkJson.get(), ctx,
        [](WKUserContentFilterRef filter, WKUserContentExtensionStoreResult result, void* opaque) {
            std::unique_ptr<RuleCompileCtx> state(static_cast<RuleCompileCtx*>(opaque));
            auto current = s_ruleVersions.find(state->id);
            if (current == s_ruleVersions.end() || current->second != state->version) {
                if (filter) WKRelease(filter);
                return;
            }
            s_ruleVersions.erase(current);
            if (result == kWKUserContentExtensionStoreSuccess && filter)
            {
                writeRuleHash(state->id, state->hash);
                s_extFilters[state->id] = adoptWK(filter);
                syncAllViewsContentFilters();
                orion::log_info("ContentRules> compiled '%s' (%zu active)", state->id.c_str(), s_extFilters.size());
            }
            else
            {
                orion::log_warning("ContentRules> compile failed for '%s' (result=%u)", state->id.c_str(), result);
            }
        });
}

static void compileContentRule(const std::string& id, const std::string& jsonUtf8)
{
    WKUserContentExtensionStoreRef store = getExtRuleStore();
    if (!store) return;
    std::string hash = hashRuleJson(jsonUtf8);
    auto* ctx = new RuleCompileCtx{ id, hash, jsonUtf8, s_ruleVersions[id] = ++s_ruleSerial };

    // USE CACHED COMPILED RULE LIST WHEN JSON HASH MATCHES TO APPLY IMMEDIATELY.
    if (readRuleHash(id) == hash)
    {
        auto wkId = adoptWK(WKStringCreateWithUTF8CString(id.c_str()));
        WKUserContentExtensionStoreLookup(store, wkId.get(), ctx,
            [](WKUserContentFilterRef filter, WKUserContentExtensionStoreResult result, void* opaque) {
                std::unique_ptr<RuleCompileCtx> state(static_cast<RuleCompileCtx*>(opaque));
                auto current = s_ruleVersions.find(state->id);
                if (current == s_ruleVersions.end() || current->second != state->version) {
                    if (filter) WKRelease(filter);
                    return;
                }
                if (result == kWKUserContentExtensionStoreSuccess && filter)
                {
                    s_ruleVersions.erase(current);
                    s_extFilters[state->id] = adoptWK(filter);
                    syncAllViewsContentFilters();
                    orion::log_info("ContentRules> loaded cached '%s' (%zu active)", state->id.c_str(), s_extFilters.size());
                    return;
                }
                WKUserContentExtensionStoreRef st = getExtRuleStore();
                if (st) runContentRuleCompile(st, state.release());
                else s_ruleVersions.erase(current);
            });
        return;
    }

    runContentRuleCompile(store, ctx);
}

static void flushPendingContentRules()
{
    s_webkitReady = true;
    if (s_pendingRules.empty()) return;
    auto queued = std::move(s_pendingRules);
    s_pendingRules.clear();
    for (const auto& [id, json] : queued)
        compileContentRule(id, json);
}

// Creates a WKView for a popup using the supplied WKPageConfiguration so
// window.opener linkage, same-origin, and the shared process pool survive.
// Registers the view in temp_browserWindows just like createBrowserView.
// Used by WebKitBrowserWindow::createNewPage.
HWND createBrowserViewFromPageConf(HWND parentHwnd, WKPageConfigurationRef pageConf, BrowserCallbacks callbacks)
{
    auto owner = std::make_shared<BrowserTabContainer>();
    auto& container = *owner;
    auto browserWindow = std::shared_ptr<BrowserWindow>(
        new WebKitBrowserWindow(container, pageConf, parentHwnd));
    static_cast<WebKitBrowserWindow*>(browserWindow.get())->ownClient(std::move(owner));
    HWND hwnd = browserWindow->hwnd();
    container.setHwnd(hwnd);
    container.setCallbacks(callbacks);
    temp_browserWindows.emplace(hwnd, browserWindow);
    SetWindowSubclass(hwnd, ReservedKeySubclassProc, 0, reinterpret_cast<DWORD_PTR>(&container));
    auto* wkbw = static_cast<WebKitBrowserWindow*>(browserWindow.get());
    wkbw->setUseDarkAppearance(g_useDarkAppearance);
    flushPendingContentRules();
    applyFiltersToView(wkbw->pageRef());
    return hwnd;
}

HWND createBrowserView(HWND hwndParent, BrowserCallbacks callbacks, int64_t profileId, const char* /*initialUrl*/)
{
    std::filesystem::path profilePath;
    if (profileId < 0)
        profilePath = std::filesystem::path(L"__orionce_ephemeral__");
    else if (profileId > 0)
        profilePath = getProfileDataPath(profileId, EngineId::WebKit);

    orion::log_info("WebKit createBrowserView: profileId=%lld, profilePath=%s",
        (long long)profileId, profilePath.empty() ? "(default)" : profilePath.string().c_str());

    auto owner = std::make_shared<BrowserTabContainer>();
    auto& container = *owner;
    auto browserWindow = WebKitBrowserWindow::create(container, hwndParent, false, profilePath);
    static_cast<WebKitBrowserWindow*>(browserWindow.get())->ownClient(std::move(owner));
    HWND hwnd = browserWindow->hwnd();
    container.setHwnd(hwnd);
    container.setCallbacks(callbacks);
    container.setProfileId(profileId);
    temp_browserWindows.emplace(hwnd, browserWindow);

    // Intercept reserved shortcuts before WebKit processes them.
    SetWindowSubclass(hwnd, ReservedKeySubclassProc, 0, reinterpret_cast<DWORD_PTR>(&container));

    auto* wkbw = static_cast<WebKitBrowserWindow*>(browserWindow.get());
    wkbw->setUseDarkAppearance(g_useDarkAppearance);
    flushPendingContentRules();
    applyFiltersToView(wkbw->pageRef());

    return hwnd;
}

// Look up a WKPageRef from a registered view HWND (used by createNewPage
// to hand the page back to WebKit).  Returns a +1-retained WKPageRef or
// nullptr if the HWND isn't known.  Caller takes ownership of the retain.
WKPageRef retainPageFromViewHwnd(HWND hwnd)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) return nullptr;
    // webkit.cpp only registers WebKitBrowserWindow instances in
    // temp_browserWindows, so the static cast is safe.
    auto* wkbw = static_cast<WebKitBrowserWindow*>(it->second.get());
    WKPageRef page = wkbw->pageRef();
    if (page) WKRetain(page);
    return page;
}

// Redrawing the host HWND alone cannot refresh the WebProcess backing store.
extern "C" __declspec(dllexport) void __cdecl OrionCERepaint(HWND hwnd)
{
    auto page = retainPageFromViewHwnd(hwnd);
    if (!page) return;
    WKPageForceRepaint(page, nullptr, [](WKErrorRef, void*) { });
    WKRelease(page);
}

extern "C" __declspec(dllexport) void __cdecl OrionCEInjectScript(HWND hwnd, const wchar_t* source)
{
    if (!source || !*source) return;
    auto page = retainPageFromViewHwnd(hwnd);
    if (!page) return;

    std::string utf8 = narrow(std::wstring(source));
    auto wkSrc = adoptWK(WKStringCreateWithUTF8CString(utf8.c_str()));
    // Per-document operations (including autofill) must never become user
    // scripts on the controller, which survives cross-origin navigations.
    WKPageEvaluateJavaScriptInMainFrame(page, wkSrc.get(), nullptr, [](WKTypeRef, WKErrorRef, void*) {});
    WKRelease(page);
}

// Fixed, read-only queries. No script source or privileged channel from web content.
// Caller previews the result and confirms before sharing it with a provider.
using PageReply = void(__cdecl*)(uintptr_t, const wchar_t*);
struct PageQuery { uintptr_t token; PageReply reply; };

extern "C" __declspec(dllexport) bool __cdecl OrionCEReadPage(HWND hwnd, uintptr_t token, int query, PageReply reply)
{
    if (!reply || query < 0 || query > 2) return false;
    auto page = retainPageFromViewHwnd(hwnd);
    if (!page) return false;
    const char* script = query == 2 ? R"JS((() => {
        if (!['moz-extension:', 'chrome-extension:'].includes(location.protocol) || !document.body) return '';
        const main = document.querySelector('#panes > #main');
        const box = main?.parentElement || document.body;
        const visible = [...box.children].map(e => e.getBoundingClientRect()).filter(r => r.width && r.height);
        if (!visible.length) return '';
        const width = main ? Math.max(...visible.map(r => r.right)) - Math.min(...visible.map(r => r.left))
                           : Math.max(box.offsetWidth, box.scrollWidth);
        const height = Math.max(box.offsetHeight, box.scrollHeight, ...visible.map(r => r.bottom));
        return Math.ceil(width) + ',' + Math.ceil(height);
    })())JS" : query == 0 ? R"JS((() => {
        if (!['http:', 'https:'].includes(location.protocol)) return '';
        if (document.querySelector('input[type=password]') || location.hostname === 'accounts.google.com') return '';
        const selected = window.getSelection()?.toString().trim();
        if (selected) return selected.slice(0, 65536);
        const root = document.body;
        return (root?.innerText || '').trim().slice(0, 65536);
    })())JS" : R"JS((() => {
        const v = document.querySelector('video') || document.createElement('video');
        const q = v.getVideoPlaybackQuality?.();
        return JSON.stringify({ua:navigator.userAgent, visibility:document.visibilityState,
            ready:document.readyState, scrollY:window.scrollY, scrollHeight:document.scrollingElement?.scrollHeight,
            viewport:innerHeight, fullscreen:!!document.fullscreenElement, canFullscreen:document.fullscreenEnabled,
            overflow:getComputedStyle(document.documentElement).overflowY, bodyOverflow:document.body && getComputedStyle(document.body).overflowY,
            mediaState:v.readyState, mediaError:v.error?.code,
            time:v.currentTime, paused:v.paused, videos:document.querySelectorAll('video').length,
            size:[v.videoWidth,v.videoHeight], display:[v.clientWidth,v.clientHeight], frames:q?.totalVideoFrames,
            dropped:q?.droppedVideoFrames, mse:!!window.MediaSource, eme:typeof navigator.requestMediaKeySystemAccess === 'function',
            webAudio:!!window.AudioContext,
            capabilities:!!navigator.mediaCapabilities, dark:matchMedia('(prefers-color-scheme: dark)').matches,
            fonts:document.fonts.status, failedFonts:[...document.fonts].filter(f=>f.status==='error').length,
            mp4:v.canPlayType('video/mp4; codecs="avc1.42E01E, mp4a.40.2"'),
            webm:v.canPlayType('video/webm; codecs="vp9, opus"'), mp3:v.canPlayType('audio/mpeg'),
            hls:v.canPlayType('application/vnd.apple.mpegurl'), mkv:v.canPlayType('video/x-matroska')});
    })())JS";
    auto source = WKStringCreateWithUTF8CString(script);
    WKPageEvaluateJavaScriptInMainFrame(page, source, new PageQuery{token, reply},
        [](WKTypeRef result, WKErrorRef error, void* opaque) {
            std::unique_ptr<PageQuery> context(static_cast<PageQuery*>(opaque));
            std::wstring output;
            if (!error && result && WKGetTypeID(result) == WKStringGetTypeID()) {
                auto string = static_cast<WKStringRef>(result);
                size_t n = WKStringGetLength(string);
                if (n && n <= 65536) {
                    output.resize(n);
                    output.resize(WKStringGetCharacters(string, reinterpret_cast<WKChar*>(output.data()), n));
                }
            }
            context->reply(context->token, output.c_str());
        });
    WKRelease(source);
    WKRelease(page);
    return true;
}

extern "C" __declspec(dllexport) int __cdecl OrionCEBlockedCount(HWND hwnd, const wchar_t* ruleId)
{
    auto it = temp_browserWindows.find(hwnd);
    if (!ruleId || it == temp_browserWindows.end()) return -1;
    auto id = narrow(std::wstring(ruleId));
    if (!s_extFilters.contains(id)) return -1;
    return static_cast<WebKitBrowserWindow*>(it->second.get())->blockedCount(id);
}

extern "C" __declspec(dllexport) int __cdecl OrionCEPendingFilters()
{
    return static_cast<int>(s_ruleVersions.size() + s_pendingRules.size());
}

extern "C" __declspec(dllexport) void __cdecl OrionCEApplyContentRules(const wchar_t* ruleId, const wchar_t* jsonRules, int enabled)
{
    if (!ruleId || !*ruleId) return;
    std::string id = narrow(std::wstring(ruleId));
    if (!enabled || !jsonRules || !*jsonRules)
    {
        s_ruleVersions.erase(id);
        s_pendingRules.erase(id);
        if (s_extFilters.erase(id) > 0 && s_webkitReady)
            syncAllViewsContentFilters();
        return;
    }

    std::string jsonUtf8 = narrow(std::wstring(jsonRules));
    if (!s_webkitReady)
    {
        s_pendingRules[id] = std::move(jsonUtf8);
        return;
    }

    compileContentRule(id, jsonUtf8);
}

// Reverse lookup: the registered window that owns a WKPageRef. Returns
// nullptr when no live window matches (e.g. a script message from a window
// destroyed while the message was in flight). Used by script message
// handlers on a user content controller shared between windows (window.open
// popups share their opener's), which therefore cannot bake a window pointer
// into their registration context — see onInputFocusMessage.
WebKitBrowserWindow* browserWindowForPage(WKPageRef page)
{
    if (!page)
        return nullptr;
    for (auto& [hwnd, window] : temp_browserWindows) {
        auto* wkbw = static_cast<WebKitBrowserWindow*>(window.get());
        if (wkbw->pageRef() == page)
            return wkbw;
    }
    return nullptr;
}


void destroyBrowserView(HWND hwnd)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it != temp_browserWindows.end())
    {
        // Continue (credential-less) any auth challenge still waiting on a
        // dialog for this view, so its network request resolves.
        cancelWebKitAuthChallengesForView(hwnd);
        auto view = temp_browserWindows.extract(it);
        DestroyWindow(hwnd);
    }
}


void cleanBrowserEngine()
{
    cancelAllWebKitAuthChallenges();
    for (auto& [hwnd, browserWindow] : temp_browserWindows)
    {
        DestroyWindow(hwnd);
    }
    temp_browserWindows.clear();
    clearWebKitProfileCache();
}

HRESULT loadURL(HWND hwnd, const std::string& url)
{
    if (auto* win = get_if(temp_browserWindows, hwnd))
    {
        return (*win)->loadURL(widen(url));
    }
    return E_HANDLE;
}

void loadHTMLString(HWND hwnd, const std::string& html, const std::string& unreachableUrl)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) return;
    auto* wkbw = static_cast<WebKitBrowserWindow*>(it->second.get());
    wkbw->loadHTMLString(widen(html), widen(unreachableUrl));
}

void reload(HWND hwnd)
{
    if (auto* win = get_if(temp_browserWindows, hwnd))
    {
        (*win)->reload();
    }
}

void reloadBypassingCache(HWND hwnd)
{
    if (auto* win = get_if(temp_browserWindows, hwnd))
    {
        (*win)->reloadBypassingCache();
    }
}

void forward(HWND hwnd)
{
    if (auto* win = get_if(temp_browserWindows, hwnd))
    {
        (*win)->navigateForwardOrBackward(true);
    }
}

void backward(HWND hwnd)
{
    if (auto* win = get_if(temp_browserWindows, hwnd))
    {
        (*win)->navigateForwardOrBackward(false);
    }
}

void setMinimumFontSize(int32_t size)
{
    setWebKitMinimumFontSize(size > 0 ? static_cast<uint32_t>(size) : 0);
}

void setJavaScriptEnabled(bool enabled)
{
    setWebKitJavaScriptEnabled(enabled);
}

void setNativePopupBlocking(bool /*enabled*/)
{
    // WebKit has no built-in popup blocker — every window.open already
    // reaches the CreatePopupCallback gate.
}

void setCustomUserAgent(HWND hwnd, const wchar_t* userAgent)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) {
        orion::log_info("setCustomUserAgent: hwnd=%p NOT FOUND in temp_browserWindows (size=%zu)",
            hwnd, temp_browserWindows.size());
        return;
    }
    orion::log_info("setCustomUserAgent: hwnd=%p ua='%ls'",
        hwnd, userAgent ? userAgent : L"(null)");
    it->second->setUserAgent(userAgent ? userAgent : L"");
}

void setDefaultUserAgent(const wchar_t* userAgent)
{
    setWebKitDefaultUserAgent(userAgent ? userAgent : L"");
}

void startDownload(const char* url)
{
    for (auto& [hwnd, window] : temp_browserWindows) {
        auto* wkbw = static_cast<WebKitBrowserWindow*>(window.get());
        auto wkUrl = adoptWK(WKURLCreateWithUTF8CString(url));
        WKPageLoadURL(wkbw->pageRef(), wkUrl.get());
        return;
    }
}

void setUseDarkAppearance(bool useDarkAppearance)
{
    g_useDarkAppearance = useDarkAppearance;
    for (auto& [hwnd, window] : temp_browserWindows)
        static_cast<WebKitBrowserWindow*>(window.get())->setUseDarkAppearance(useDarkAppearance);
}

// The Windows WebKit build has ENABLE_MEDIA_STREAM off (no capture backend),
// so no view ever raises mediaAccessPermissionRequested — nothing to resolve.
void respondToMediaAccessPermission(int64_t /*requestId*/, bool /*allow*/) {}

void respondToAuthCredentials(int64_t requestId, bool allow,
    const wchar_t* username, const wchar_t* password)
{
    respondToWebKitAuthChallenge(requestId, allow, username, password);
}

void executeJavaScript(HWND hwnd, const char* script)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) return;
    auto* wkbw = static_cast<WebKitBrowserWindow*>(it->second.get());
    auto wkScript = adoptWK(WKStringCreateWithUTF8CString(script));
    WKPageEvaluateJavaScriptInMainFrame(wkbw->pageRef(), wkScript.get(), nullptr, nullptr);
}

void requestExitElementFullscreen(HWND hwnd)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) return;
    auto* wkbw = static_cast<WebKitBrowserWindow*>(it->second.get());
    if (WKPageRef page = wkbw->pageRef())
        WKPageRequestExitFullScreen(page);
}

void executeContextMenuCommand(HWND hwnd, WebContextMenuCommand command, const char* arg, int32_t /*x*/, int32_t /*y*/)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) return;
    static_cast<WebKitBrowserWindow*>(it->second.get())->executeContextMenuCommand(command, arg);
}

// The C API opens the inspector as a whole; there is no inspect-at-point.
void showDevTools(HWND hwnd, int32_t /*x*/, int32_t /*y*/)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) return;
    it->second->launchInspector();
}

void closeDevTools(HWND hwnd)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) return;
    static_cast<WebKitBrowserWindow*>(it->second.get())->closeInspector();
}

void findInPage(HWND hwnd, const char* text, bool forward, bool findNext)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) return;
    static_cast<WebKitBrowserWindow*>(it->second.get())->findInPage(text, forward, findNext);
}

void stopFindInPage(HWND hwnd, bool /*clearSelection*/)
{
    // WKPageHideFindUI has no clear-selection knob; like macOS, the selection
    // stays at the last match.
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) return;
    static_cast<WebKitBrowserWindow*>(it->second.get())->stopFindInPage();
}

void requestTabSnapshot(HWND hwnd, int32_t maxPixelWidth)
{
    auto it = temp_browserWindows.find(hwnd);
    if (it == temp_browserWindows.end()) return;
    static_cast<WebKitBrowserWindow*>(it->second.get())->takeSnapshot(maxPixelWidth);
}

extern "C" __declspec(dllexport) void OrionCESetBlockThirdPartyCookies(bool block)
{
    setWebKitBlockThirdPartyCookies(block);
}

extern "C" __declspec(dllexport) void OrionCEClearBrowsingData(bool cookies, bool caches, bool storage)
{
    clearWebKitBrowsingData(cookies, caches, storage);
}

extern "C" __declspec(dllexport) WKPageRef OrionCERetainPage(HWND hwnd)
{
    return retainPageFromViewHwnd(hwnd);
}
