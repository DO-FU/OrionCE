using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OrionCE.Core
{
    // RUNTIME SPANISH/ENGLISH TRANSLATION FOR SETTINGS TEXT. UNKNOWN STRINGS STAY UNCHANGED.
    public static class UiLang
    {
        private static readonly Dictionary<string, string> Map = new(StringComparer.Ordinal)
        {
            ["Configuración"] = "Settings",
            ["General"] = "General",
            ["Perfiles"] = "Profiles",
            ["Apariencia"] = "Appearance",
            ["Pestañas"] = "Tabs",
            ["Navegación"] = "Browsing",
            ["Contraseñas"] = "Passwords",
            ["Privacidad"] = "Privacy",
            ["Buscador"] = "Search",
            ["Chat IA"] = "AI Chat",
            ["Sincronización DB"] = "DB Sync",
            ["Atajos"] = "Shortcuts",
            ["Avanzado"] = "Advanced",
            ["Acerca de"] = "About",
            ["Historial"] = "History",
            ["Descargas"] = "Downloads",
            ["Extensiones"] = "Extensions",
            ["Buscar en configuración..."] = "Search settings...",
            ["Orion CE se abre con"] = "Orion CE opens with",
            ["Ventanas o página inicial al iniciar el navegador"] = "Windows or start page when the browser launches",
            ["Página de inicio OrionCE"] = "OrionCE start page",
            ["Página principal (URL)"] = "Homepage (URL)",
            ["Pestañas de la última sesión"] = "Tabs from the last session",
            ["Las nuevas pestañas se abren con"] = "New tabs open with",
            ["Página inicial al abrir una pestaña nueva (Ctrl+T)"] = "Start page when opening a new tab (Ctrl+T)",
            ["Página principal"] = "Homepage",
            ["URL personalizada"] = "Custom URL",
            ["Ubicación de descargas"] = "Download location",
            ["Carpeta portable Downloads por defecto"] = "Default portable Downloads folder",
            ["Elegir carpeta..."] = "Choose folder...",
            ["Preguntar dónde guardar cada archivo antes de descargar"] = "Ask where to save each file before downloading",
            ["Quitar descargas completadas de la lista automáticamente"] = "Remove completed downloads from the list automatically",
            ["Idioma y navegador predeterminado"] = "Language and default browser",
            ["Configura idioma preferido o abre Aplicaciones predeterminadas de Windows"] = "Set the preferred language or open Windows Default Apps",
            ["Español"] = "Spanish",
            ["Predeterminado..."] = "Default apps...",
            ["Mostrar advertencia antes de salir"] = "Warn before exiting",
            ["Confirma antes de cerrar si hay varias pestañas abiertas"] = "Ask before closing when several tabs are open",
            ["Importar datos desde otro navegador"] = "Import data from another browser",
            ["Elige el navegador de origen y qué elementos deseas traer a tu perfil"] = "Choose the source browser and what to bring into your profile",
            ["Marcadores"] = "Bookmarks",
            ["Historial (reciente)"] = "History (recent)",
            ["Buscador predeterminado"] = "Default search engine",
            ["Contraseñas (CSV)"] = "Passwords (CSV)",
            ["Para traer contraseñas, selecciona el CSV exportado por tu navegador. Contiene contraseñas en texto claro. Elimínalo después de verificar la importación."] = "To bring passwords, select the CSV exported by your browser. It contains clear-text passwords. Delete it after verifying the import.",
            ["Importar seleccionados"] = "Import selected",
            ["Perfil de origen"] = "Source profile",
            ["Listo para importar marcadores, historial y configuración desde Windows."] = "Ready to import bookmarks, history and settings from Windows.",
            ["Diagnóstico y registros"] = "Diagnostics and logs",
            ["Se guardan eventos locales y códigos de error. Revisa el informe antes de compartirlo. Se excluyen direcciones, historial y contraseñas."] = "Local events and error codes are stored. Review the report before sharing it. Addresses, history and passwords are excluded.",
            ["Ver informe"] = "View report",
            ["Guardar informe…"] = "Save report…",
            ["Borrar registros"] = "Clear logs",
            ["Crear un perfil"] = "Create a profile",
            ["Nombre del perfil (ej. Trabajo)"] = "Profile name (e.g. Work)",
            ["Azul"] = "Blue",
            ["Lavanda"] = "Lavender",
            ["Esmeralda"] = "Emerald",
            ["Ámbar"] = "Amber",
            ["Rosa"] = "Rose",
            ["Crear perfil"] = "Create profile",
            ["Cada perfil guarda su historial, marcadores y contraseñas por separado."] = "Each profile stores its history, bookmarks and passwords separately.",
            ["Perfiles disponibles"] = "Available profiles",
            ["Abrir ventana"] = "Open window",
            ["Predeterminar"] = "Set default",
            ["Eliminar"] = "Delete",
            ["Aspecto general"] = "Overall appearance",
            ["Se aplica en vivo a las barras, tarjetas y sitios web"] = "Applied live to bars, cards and websites",
            ["Alternar Claro/Oscuro"] = "Toggle Light/Dark",
            ["Sistema"] = "System",
            ["Claro"] = "Light",
            ["Oscuro"] = "Dark",
            ["Tema de color (Material You)"] = "Color theme (Material You)",
            ["Elige la paleta tonal opaca del navegador"] = "Choose the browser opaque tonal palette",
            ["Disposición de pestañas"] = "Tab layout",
            ["Vertical colapsable (Zen / Edge) o estándar horizontal"] = "Collapsible vertical (Zen / Edge) or horizontal standard",
            ["Vertical (Zen / Edge)"] = "Vertical (Zen / Edge)",
            ["Estándar (horizontal)"] = "Standard (horizontal)",
            ["Mostrar barra de marcadores"] = "Show bookmarks bar",
            ["Muestra tus sitios guardados bajo la barra de direcciones"] = "Show saved sites below the address bar",
            ["Tipografía de la interfaz (UI)"] = "Interface typography (UI)",
            ["Aplicada en vivo a barras y menús de OrionCE"] = "Applied live to OrionCE bars and menus",
            ["Roboto (Integrada)"] = "Roboto (Built-in)",
            ["Fuentes web (estilo Microsoft Edge)"] = "Web fonts (Microsoft Edge style)",
            ["Las preferencias de fuente se aplican a sitios sin tipografía fija"] = "Font preferences apply to sites without fixed typography",
            ["Fuente estándar"] = "Standard font",
            ["Fuente serif"] = "Serif font",
            ["Fuente sans-serif"] = "Sans-serif font",
            ["Fuente de ancho fijo"] = "Fixed-width font",
            ["Pestañas y rendimiento"] = "Tabs and performance",
            ["Suspender pestañas inactivas (Sleep Tabs)"] = "Suspend inactive tabs (Sleep Tabs)",
            ["Libera memoria RAM suspendiendo pestañas en segundo plano tras inactividad"] = "Free RAM by suspending background tabs after inactivity",
            ["Desactivado"] = "Disabled",
            ["5 minutos"] = "5 minutes",
            ["15 minutos"] = "15 minutes",
            ["30 minutos"] = "30 minutes",
            ["60 minutos"] = "60 minutes",
            ["Reproducción continua en segundo plano"] = "Continuous background playback",
            ["Mantiene audio y video activos al cambiar de pestaña en WebKit"] = "Keeps audio and video active when switching tabs in WebKit",
            ["Abrir pestaña nueva junto a la actual"] = "Open new tab next to the current one",
            ["Inserta las nuevas pestañas justo después de la activa"] = "Inserts new tabs right after the active tab",
            ["Aceleración gráfica por hardware (GPU / FFmpeg)"] = "Hardware graphics acceleration (GPU / FFmpeg)",
            ["Desactívalo para usar renderizado y decodificación por software CPU (al reiniciar)"] = "Disable it to use CPU software rendering and decoding (after restart)",
            ["Conexiones acelerador de descargas (IDM)"] = "Download accelerator connections (IDM)",
            ["Segmentos paralelos HTTP Range para máxima velocidad"] = "Parallel HTTP Range segments for maximum speed",
            ["4 segmentos"] = "4 segments",
            ["8 segmentos (IDM)"] = "8 segments (IDM)",
            ["12 segmentos"] = "12 segments",
            ["16 segmentos"] = "16 segments",
            ["Mostrar favicons dentro de las pestañas"] = "Show favicons inside tabs",
            ["Oculta los íconos de sitio en la tira de pestañas si prefieres solo títulos"] = "Hide site icons in the tab strip if you prefer titles only",
            ["Activar nueva pestaña al abrir enlaces"] = "Activate new tab when opening links",
            ["Cambia el foco automáticamente cuando un sitio abre una pestaña nueva"] = "Automatically switch focus when a site opens a new tab",
            ["Volver a la última pestaña activa al cerrar"] = "Return to the last active tab when closing",
            ["Al cerrar la pestaña actual regresa a la visitada previamente"] = "Closing the current tab returns to the previously visited one",
            ["Evitar cerrar pestañas fijadas"] = "Prevent closing pinned tabs",
            ["Fija o desfija cualquier pestaña con clic derecho"] = "Pin or unpin any tab with right click",
            ["Cerrar ventana con la última pestaña"] = "Close window with the last tab",
            ["Cierra la ventana de OrionCE en lugar de abrir una pestaña nueva"] = "Close the OrionCE window instead of opening a new tab",
            ["Reabrir pestaña cerrada con Ctrl+Z / Ctrl+Shift+T"] = "Reopen closed tab with Ctrl+Z / Ctrl+Shift+T",
            ["Permite restaurar pestañas cerradas recientemente"] = "Allows restoring recently closed tabs",
            ["Usar Ctrl+1 a Ctrl+9 para cambiar de pestaña"] = "Use Ctrl+1 to Ctrl+9 to switch tabs",
            ["Atajos numéricos directos hacia las pestañas abiertas"] = "Direct numeric shortcuts to open tabs",
            ["Agrupación de pestañas por nombre y color"] = "Tab grouping by name and color",
            ["Permite organizar, etiquetar y contraer grupos desde clic derecho"] = "Organize, label and collapse groups from the right-click menu",
            ["Vista previa de pestañas al pasar el ratón"] = "Tab preview on hover",
            ["Muestra título completo, dominio, grupo y estado de la pestaña"] = "Shows full title, domain, group and tab state",
            ["Mostrar consumo de memoria RAM en pestañas"] = "Show RAM usage on tabs",
            ["Incluye memoria estimada por proceso dentro de la vista previa"] = "Includes estimated per-process memory in the preview",
            ["Compatibilidad de Códecs y Hardware"] = "Codec and Hardware Compatibility",
            ["Mostrar dirección web completa"] = "Show full web address",
            ["Muestra protocolo y ruta completa o solo el dominio cuando la barra no tiene foco"] = "Shows full protocol and path, or only the domain when the bar is unfocused",
            ["Abrir marcadores en pestaña nueva"] = "Open bookmarks in a new tab",
            ["Conserva tu pestaña actual al hacer clic en un marcador"] = "Keeps your current tab when clicking a bookmark",
            ["Evitar que ESC salga de pantalla completa"] = "Prevent ESC from exiting fullscreen",
            ["Mantén F11 como tecla dedicada para salir de pantalla completa"] = "Keep F11 as the dedicated key to exit fullscreen",
            ["Tamaño mínimo de fuente en páginas (Accesibilidad)"] = "Minimum font size on pages (Accessibility)",
            ["Aplica inmediatamente al motor Nebula-WebKit"] = "Applies immediately to the Nebula-WebKit engine",
            ["Sin mínimo"] = "No minimum",
            ["Contraseñas (Llavero DPAPI)"] = "Passwords (DPAPI Keyring)",
            ["Ofrecer guardar contraseñas al iniciar sesión"] = "Offer to save passwords when signing in",
            ["Autocompletar contraseñas guardadas al cargar sitios"] = "Autofill saved passwords when sites load",
            ["Agregar credencial manualmente"] = "Add credential manually",
            ["Usuario o correo"] = "Username or email",
            ["Guardar credencial"] = "Save credential",
            ["Contraseñas guardadas"] = "Saved passwords",
            ["Importar CSV"] = "Import CSV",
            ["Exportar CSV"] = "Export CSV",
            ["Filtrar..."] = "Filter...",
            ["Copiar clave"] = "Copy password",
            ["Privacidad y sitios"] = "Privacy and sites",
            ["OrionCE Shield (Bloqueador global uBlock / AdGuard / EasyList)"] = "OrionCE Shield (global uBlock / AdGuard / EasyList blocker)",
            ["Bloquea anuncios, rastreadores y ventanas emergentes (popunders) a nivel de motor WebKit sin depender de extensiones externas"] = "Blocks ads, trackers and popunders at the WebKit engine level without depending on external extensions",
            ["Activar bloqueador global de anuncios y rastreadores"] = "Enable global ad and tracker blocker",
            ["Bloquear ventanas emergentes / popunders publicitarios"] = "Block advertising popups / popunders",
            ["Actualizar listas (uBlock / AdGuard / EasyList)"] = "Update lists (uBlock / AdGuard / EasyList)",
            ["Bloqueador nativo de rastreadores y anuncios"] = "Native tracker and ad blocker",
            ["Activa el filtrado integrado de contenido y prevención de rastreo en WebKit"] = "Enables built-in content filtering and tracking prevention in WebKit",
            ["Estándar"] = "Standard",
            ["Estricto"] = "Strict",
            ["Actualizar conexiones a HTTPS automáticamente"] = "Automatically upgrade connections to HTTPS",
            ["Cifra las peticiones cuando el sitio soporta HTTPS"] = "Encrypts requests when the site supports HTTPS",
            ["Habilitar JavaScript"] = "Enable JavaScript",
            ["Se aplica desde la siguiente navegación en todas las pestañas"] = "Applies from the next navigation on all tabs",
            ["Eliminar rastreadores de las URLs"] = "Strip trackers from URLs",
            ["Quita parámetros utm_*, fbclid, gclid y enlaces de seguimiento al navegar"] = "Removes utm_*, fbclid, gclid parameters and tracking links while browsing",
            ["User-Agent personalizado"] = "Custom User-Agent",
            ["Dejar vacío para usar Chrome 152 Windows predeterminado"] = "Leave empty to use the default Chrome 152 Windows UA",
            ["Aplicar"] = "Apply",
            ["Restaurar"] = "Restore",
            ["Desactivar registro de historial"] = "Disable history recording",
            ["No guarda nuevas visitas en la base de datos local"] = "Does not save new visits to the local database",
            ["Bloquear cookies de terceros (ITP)"] = "Block third-party cookies (ITP)",
            ["Acepta cookies solo del dominio principal y habilita prevención inteligente de rastreo"] = "Accepts cookies only from the main domain and enables intelligent tracking prevention",
            ["Borrar cookies, caché y datos de sitios al salir"] = "Clear cookies, cache and site data on exit",
            ["Limpia cookies.db, localStorage, IndexedDB y caché al cerrar OrionCE"] = "Clears cookies.db, localStorage, IndexedDB and cache when OrionCE exits",
            ["Datos de navegación y restablecimiento"] = "Browsing data and reset",
            ["Limpia cookies, historial, caché o restablece la configuración"] = "Clear cookies, history, cache or reset settings",
            ["Borrar cookies y datos ahora"] = "Clear cookies and data now",
            ["Limpiar historial"] = "Clear history",
            ["Vaciar caché"] = "Empty cache",
            ["Restablecer OrionCE"] = "Reset OrionCE",
            ["Buscador y autocompletado"] = "Search and autocomplete",
            ["Motor de búsqueda en la barra de direcciones"] = "Search engine in the address bar",
            ["Google, Bing y buscadores de privacidad"] = "Google, Bing and privacy search engines",
            ["Sugerencias de autocompletado en barra URL"] = "Address bar autocomplete suggestions",
            ["Incluir historial de navegación"] = "Include browsing history",
            ["Incluir marcadores guardados"] = "Include saved bookmarks",
            ["Incluir pestañas abiertas"] = "Include open tabs",
            ["Chat IA nativo"] = "Native AI Chat",
            ["Elige cómo ejecutar el asistente sin mezclar credenciales:"] = "Choose how to run the assistant without mixing credentials:",
            ["Modo Local (Ollama / LM Studio)"] = "Local mode (Ollama / LM Studio)",
            ["Modo API (OpenAI / Anthropic / Gemini / xAI)"] = "API mode (OpenAI / Anthropic / Gemini / xAI)",
            ["Motor local (sin API Key, conectado a tu PC o red local)"] = "Local engine (no API key, connected to your PC or local network)",
            ["Servidor local"] = "Local server",
            ["Endpoint local"] = "Local endpoint",
            ["Modelo local"] = "Local model",
            ["API en la nube (usa tu propia clave sin servidor local)"] = "Cloud API (use your own key without a local server)",
            ["Proveedor API"] = "API provider",
            ["Modelo"] = "Model",
            ["Sincronización DB propia"] = "Own DB sync",
            ["Conecta tu propia base de datos SQLite, PostgreSQL o MySQL/MariaDB. Al conectar se ejecuta automáticamente CREATE TABLE IF NOT EXISTS orionce_sync_v1 y se cifran tus marcadores e historial con AES-256-GCM."] = "Connect your own SQLite, PostgreSQL or MySQL/MariaDB database. On connect it runs CREATE TABLE IF NOT EXISTS orionce_sync_v1 and encrypts your bookmarks and history with AES-256-GCM.",
            ["URL DB (opcional)"] = "DB URL (optional)",
            ["Motor de DB"] = "DB engine",
            ["SQLite (Archivo local portable)"] = "SQLite (portable local file)",
            ["Host y Puerto"] = "Host and Port",
            ["Archivo SQLite"] = "SQLite file",
            ["Ruta .db o nombre de la base de datos"] = ".db path or database name",
            ["Usuario y Clave DB"] = "DB user and password",
            ["Usuario DB"] = "DB user",
            ["Requerir SSL/TLS"] = "Require SSL/TLS",
            ["Nombre de bóveda"] = "Vault name",
            ["Clave de cifrado (E2E)"] = "Encryption key (E2E)",
            ["Probar conexión y crear tabla"] = "Test connection and create table",
            ["Sincronizar ahora"] = "Sync now",
            ["Listo para conectar y crear la tabla orionce_sync_v1."] = "Ready to connect and create the orionce_sync_v1 table.",
            ["Atajos de teclado"] = "Keyboard shortcuts",
            ["Combinaciones personalizables"] = "Customizable combinations",
            ["Haz clic en un atajo y presiona una nueva combinación (Ctrl/Alt + tecla o F1..F12). ESC cancela."] = "Click a shortcut and press a new combination (Ctrl/Alt + key or F1..F12). ESC cancels.",
            ["Restaurar predeterminados"] = "Restore defaults",
            ["Formatear documentos JSON"] = "Format JSON documents",
            ["Aplica sangría y vista legible al abrir respuestas application/json"] = "Applies indentation and readable view when opening application/json responses",
            ["Permitir instalar extensiones de Chrome (.crx)"] = "Allow installing Chrome extensions (.crx)",
            ["Permitir instalar extensiones de Firefox (.xpi)"] = "Allow installing Firefox extensions (.xpi)",
            ["Administrar extensiones..."] = "Manage extensions...",
            ["Acerca de Orion CE"] = "About Orion CE",
            ["Orion CE (Community Edition)"] = "Orion CE (Community Edition)",
            ["Copiar info"] = "Copy info",
            ["Arquitectura y motor"] = "Architecture and engine",
            ["• Interfaz: C# .NET 10 / WPF puro Material Design 3 con renderizado nativo HwndHost + ANGLE / DirectComposition."] = "• Interface: C# .NET 10 / pure WPF Material Design 3 with native HwndHost + ANGLE / DirectComposition rendering.",
            ["• Multimedia y DRM: Decodificación híbrida FFmpeg (H.264, HEVC, VP9, AV1, AAC, Opus) con fallback automático a CPU, soporte MSE fMP4 y EME V3 (PlayReady, ClearKey y CDM abierto)."] = "• Multimedia and DRM: hybrid FFmpeg decoding (H.264, HEVC, VP9, AV1, AAC, Opus) with automatic CPU fallback, fMP4 MSE support and EME V3 (PlayReady, ClearKey and open CDM).",
            ["• Privacidad: OrionCE Shield integrado (EasyList / uBlock / AdGuard + bloqueo de popunders) y llavero local cifrado DPAPI."] = "• Privacy: built-in OrionCE Shield (EasyList / uBlock / AdGuard + popunder blocking) and DPAPI-encrypted local keyring.",
            ["Esquema de versiones (SemVer)"] = "Version scheme (SemVer)",
            ["• v1.0.0 base: [Mayor].[Parche].[Fix] — El tercer dígito representa correcciones puntuales (fixes), el segundo mejoras/parches de funcionalidad, y el primero cambios mayores de arquitectura o interfaz."] = "• v1.0.0 base: [Major].[Patch].[Fix] — the third digit is hotfixes, the second is feature patches, and the first is major architecture or UI changes."
        };

        private static readonly Dictionary<string, string> Rev = BuildReverse();

        private static Dictionary<string, string> BuildReverse()
        {
            var rev = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in Map)
            {
                if (!rev.ContainsKey(kv.Value)) rev[kv.Value] = kv.Key;
            }
            return rev;
        }

        public static string T(string text, string? lang)
        {
            bool en = string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase);
            return en
                ? (Map.TryGetValue(text, out string? v) ? v : text)
                : (Rev.TryGetValue(text, out string? s) ? s : text);
        }

        public static void Apply(DependencyObject root, string? lang)
        {
            if (root == null) return;
            bool en = string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase);
            var seen = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
            Walk(root, en, seen, 0);
        }

        private static void Walk(DependencyObject node, bool en, HashSet<DependencyObject> seen, int depth)
        {
            if (node == null || depth > 80 || !seen.Add(node)) return;
            TranslateNode(node, en);
            // VISUAL TREE WALK IS ONLY VALID FOR VISUALS; DEFINITIONS ARE NOT VISUAL.
            if (node is Visual || node is System.Windows.Media.Media3D.Visual3D)
            {
                int n = VisualTreeHelper.GetChildrenCount(node);
                for (int i = 0; i < n; i++)
                    Walk(VisualTreeHelper.GetChild(node, i), en, seen, depth + 1);
            }
            // LOGICAL TREE REACHES SCROLLVIEWER CONTENT EVEN WHEN NOT YET REALIZED.
            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                if (child is DependencyObject dep && dep is not ColumnDefinition && dep is not RowDefinition)
                    Walk(dep, en, seen, depth + 1);
            }
        }

        private static string SwapText(string s, bool en)
        {
            if (en) return Map.TryGetValue(s, out string? eng) ? eng : s;
            return Rev.TryGetValue(s, out string? esp) ? esp : s;
        }

        private static void TranslateNode(DependencyObject node, bool en)
        {
            switch (node)
            {
                case TextBlock tb when !string.IsNullOrEmpty(tb.Text):
                    tb.Text = SwapText(tb.Text, en);
                    break;
                case ContentControl cc when cc.Content is string cs && !string.IsNullOrEmpty(cs):
                    cc.Content = SwapText(cs, en);
                    break;
                case TextBox box when !string.IsNullOrEmpty(box.Tag as string):
                    box.Tag = SwapText((string)box.Tag, en);
                    break;
                case FrameworkElement fe when fe.ToolTip is string tip && !string.IsNullOrEmpty(tip):
                    fe.ToolTip = SwapText(tip, en);
                    break;
            }
        }
    }
}
