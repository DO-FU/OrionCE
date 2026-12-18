# OrionCE (Orion Community Edition)

**OrionCE (Orion Community Edition)** es una edición comunitaria independiente de un navegador web para Windows (x64), construida sobre el núcleo abierto de Orion (`orion-gtk`), una interfaz nativa en **WPF (.NET 10, Material Design 3)** y el motor **Nebula WebKit** (mantenido en el repositorio hermano [DO-FU/nebula-webkit](https://github.com/DO-FU/nebula-webkit)).

> **Aviso de edición comunitaria:** OrionCE es un proyecto independiente mantenido por la comunidad. No es un producto oficial de Kagi ni cuenta con respaldo comercial de Kagi Inc. Parte del backend nativo deriva del código liberado bajo Apache 2.0 de Orion para Windows/Linux; consulta [Licencias y avisos de terceros](#licencias-y-avisos-de-terceros).

---

## Arquitectura

```text
┌──────────────────────────────────────────────────────────┐
│  OrionCE (C# / .NET 10 / WPF — Material Design 3)        │
│  MainWin, SettingsView, LibView, DownView, ExtMgrView    │
│  Services (Shield, Sync, Chat IA, Tabs, Downloads, etc.) │
│  HwndHost + WebSurface                                   │
└───────────────────────────┬──────────────────────────────┘
                            │ P/Invoke (NativeApi.cs)
                            ▼
┌──────────────────────────────────────────────────────────┐
│  OrionBackend.dll + orion_net.dll (C++ / fachada)        │
│  exports.cpp + engine_loader + host_shim + DPAPI         │
│  + native/external/orion-gtk (núcleo estático)           │
└───────────────────────────┬──────────────────────────────┘
                            │ LoadBrowserEngine (WebKit)
                            ▼
┌──────────────────────────────────────────────────────────┐
│  OrionEngineWK.dll + Nebula WebKit (WebKit2.dll)         │
│  WebKitWebProcess / WebKitNetworkProcess / GPUProcess    │
│  ANGLE + DirectComposition · FFmpeg Media · EME/CDM      │
└──────────────────────────────────────────────────────────┘
```

La aplicación se divide en tres capas principales:

- **`OrionCE` (C# / WPF / .NET 10):** Interfaz de usuario completa en Material Design 3 (ventanas, pestañas verticales/horizontales, configuración, biblioteca, descargas, extensiones, Chat IA y sincronización). Se comunica con la capa nativa mediante P/Invoke hacia `OrionBackend.dll` y aloja la superficie web en un `HwndHost` (`Controls/WebSurface.cs`).
- **`native/orionbackend` + `native/external/orion-gtk` (C++):** Fachada sin motor (`OrionBackend.dll`, `orion_net.dll`) que enlaza estáticamente el núcleo compartido `orion-gtk` (base de datos SQLite, perfiles, historial, marcadores, contraseñas protegidas con DPAPI, descargas y base de WebExtensions) y carga el plugin del motor en tiempo de ejecución.
- **`OrionEngineWK.dll` + Nebula WebKit (`sdk/`):** Plugin de WebKit 2 que carga la distribución local de **Nebula WebKit** (`WebKit2.dll` y sus procesos auxiliares `WebKitWebProcess.exe`, `WebKitNetworkProcess.exe`, `WebKitGPUProcess.exe`). El código y los parches del motor (`0001`–`0016`) viven en [DO-FU/nebula-webkit](https://github.com/DO-FU/nebula-webkit).

### Puntos clave de diseño

- **Aislamiento y bucle de eventos:** El núcleo nativo usa un bucle `libuv` bombeado desde el hilo de interfaz de WPF (`Core/CoreLoop.cs`), manteniendo separada la lógica de red/base de datos del renderizado web.
- **Perfil y modo portable:** El perfil predeterminado se guarda en `%LOCALAPPDATA%\OrionCE` (con soporte de rutas portables en `Core/PortableEnv.cs`). Cada perfil mantiene aislados su historial, marcadores, cookies y contraseñas. Para evitar escrituras simultáneas sobre el mismo perfil, ejecuta una sola instancia por perfil.
- **Memoria real por PID y suspensión inteligente:** `Bridge/SessionMemory.cs` mide la RAM privada residente del proceso web principal de cada pestaña y sus procesos hijos directos de Nebula (contando cada PID compartido una sola vez en el total de sesión). Antes de suspender una pestaña inactiva (`Bridge/PageLease.cs`), OrionCE comprueba actividad multimedia, campos de formulario editados y páginas protegidas.

---

## Estado de funciones

Muchas funciones de navegación diaria, privacidad y multimedia ya operan de forma estable, mientras que otras siguen en estado parcial o tienen restricciones técnicas conocidas.

### Qué funciona

- **Navegación y renderizado WebKit 2:** Renderizado acelerado con ANGLE / DirectComposition y opción de respaldo por software CPU.
- **Multimedia y streaming moderno:** Decodificación híbrida con FFmpeg (H.264, HEVC, VP9, AV1, AAC, HE-AAC, Opus), MSE fMP4, HLS y reproducción continua en segundo plano. Verificado en vivo en 1080p (por ejemplo Dailymotion a 1920×1080 con 0 fotogramas perdidos) y validado mediante `test-sdk.ps1` y `test-qa.ps1` en Nebula.
- **EME / DRM básico:** Soporte de API EME con ClearKey y PlayReady (requiere proveer externamente `Data\CDM\PlayReady`).
- **Gestión avanzada de pestañas:** Modo vertical colapsable (estilo Zen / Edge) y horizontal (estilo Firefox), grupos de pestañas con nombre y color, fijado con protección contra cierre accidental, reordenamiento por arrastre, vista previa al pasar el ratón con consumo de RAM por proceso, y suspensión automática por inactividad (*Sleep Tabs*).
- **OrionCE Shield (bloqueador integrado):** Compila y aplica reglas nativas de WebKit (`ContentRuleList`) combinando EasyList, uBlock filters, AdGuard y EasyPrivacy, más bloqueo de popunders/ventanas emergentes, sin depender de extensiones externas.
- **Privacidad y control de sitios:** Prevención inteligente de rastreo (ITP) con bloqueo de cookies de terceros, actualización automática a HTTPS, eliminación de parámetros de rastreo en URLs (`utm_*`, `fbclid`, `gclid`), User-Agent personalizado y limpieza de datos al salir.
- **Perfiles múltiples:** Creación, color identificativo, perfil predeterminado y lanzamiento en ventanas independientes.
- **Biblioteca y descargas:** Historial y marcadores (`orionce://history`, `orionce://bookmarks`) con lista virtualizada, paginación y borrado en lote; gestor de descargas (`orionce://downloads`) con acelerador multi-segmento HTTP Range (4 a 16 conexiones, estilo IDM).
- **Contraseñas (DPAPI):** Llavero local cifrado con Windows DPAPI, gestión manual, autocompletado e importación/exportación CSV.
- **Importador de navegadores:** Importación desde Microsoft Edge, Google Chrome, Brave y Mozilla Firefox (marcadores, historial reciente, buscador predeterminado y contraseñas desde CSV).
- **Chat IA nativo:** Panel integrado con separación limpia entre modo local (**Ollama / LM Studio**, sin API Key) y modo API en la nube (**OpenAI, Anthropic, Gemini, xAI**).
- **Sincronización DB propia (self-hosted):** Sincronización de marcadores e historial contra tu propia base de datos **SQLite, PostgreSQL o MySQL/MariaDB** con creación automática de la tabla `orionce_sync_v1` y cifrado de extremo a extremo **AES-256-GCM**.
- **Productividad y diagnóstico:** Atajos de teclado personalizables, formateador automático de documentos JSON, selector de idioma en Configuración (Español / Inglés en caliente) y visor/exportador de registros de diagnóstico locales (sin incluir URLs, historial ni contraseñas).

### Falencias y limitaciones actuales

- **DRM comercial (Netflix / Widevine VMP):** Nebula incluye ClearKey, soporte PlayReady (sin distribuir binarios propietarios) y un host Widevine sin CDM. Plataformas como Netflix exigen Widevine con firma VMP de Google; esto no puede resolverse sin licencia comercial ni redistribuyendo `widevinecdm.dll`.
- **Extensiones WebExtensions (`.crx` / `.xpi`):** El soporte heredado sobre WebKit sigue siendo parcial. Aunque existe gestor e instalación de paquetes `.crx`/`.xpi`, APIs complejas de fondo, ciertos scripts de contenido y algunos esquemas personalizados todavía presentan limitaciones frente a navegadores Chromium/Firefox.
- **Reglas cosméticas con Web Components:** Algunos selectores cosméticos sobre elementos personalizados (por ejemplo `ytd-ad-slot-renderer`) pueden no ocultarse aunque figuren en la lista compilada, debido a limitaciones del motor de selectores de `ContentRuleList` en WebKit.
- **Estabilidad en sesiones multimedia intensivas:** Se han registrado cierres ocasionales (`0xc0000409`) en sesiones prolongadas de YouTube; están pendientes de captura sistemática de volcados y correlación.
- **Traducción parcial de la interfaz:** El cambio de idioma Español/Inglés traduce en vivo toda la vista de Configuración (`Core/UiLang.cs`), pero los mensajes de estado generados en código y otras vistas secundarias siguen mayormente en español.
- **Estado JavaScript tras suspender pestañas:** Al reactivar una pestaña suspendida por *Sleep Tabs* se recarga el documento; el historial de WebKit no conserva todo el estado JavaScript en memoria de aplicaciones SPA complejas.
- **Solo Windows x64:** Tanto la capa WPF/`HwndHost`/DPAPI como el motor Nebula WebKit están construidos exclusivamente para Windows x64 (no existe compilación para Linux ni Android).

---

## Qué se hizo para resolver problemas clave

Sobre la base original de Orion para Windows/Linux y WebKit, en OrionCE se aplicaron las siguientes soluciones:

1. **Reescritura de la interfaz a WPF (.NET 10) Material Design 3:** Se reemplazó la capa WinUI 3 para simplificar el empaquetado en Windows, habilitar temas Material You en vivo, pestañas verticales/horizontales intercambiables y control directo del `HwndHost`.
2. **Motor propio Nebula WebKit (16 parches dedicados):** En `nebula-webkit` (`patches/0001`–`0016`) se integraron *content worlds* y respuestas JS, presenter Media Foundation/ANGLE, pantalla completa nativa, manejo de esquemas URL, decodificación híbrida FFmpeg (H.264/HEVC/VP9/AV1/AAC/Opus con fallback a CPU), audio, EME/CDM y backports de estabilidad desde WebKit `main`.
3. **Distribución equitativa en OrionCE Shield:** `ShieldSvc` reparte el límite de 15,000 reglas compiladas entre las 4 listas (EasyList, uBlock, AdGuard y EasyPrivacy) en lugar de agotar el cupo con la primera lista.
4. **Arrastre de pestañas sin parpadeo:** En el modo horizontal estilo Firefox, el arrastre dibuja una marca de inserción y reordena la pestaña una sola vez al soltar, evitando reordenamientos continuos en cada `DragOver`.
5. **Biblioteca sin congelamientos:** `LibView` migró a `ListBox` virtualizado con paginación de 1,500 elementos, selección múltiple y borrado en lote para soportar historiales y marcadores grandes.
6. **Corrección del ciclo de vida de descargas:** `DownSvc` corrigió el mapeo de estados nativos (descargando, terminada, pausada, fallida, cancelada) y elimina las filas nativas mediante `DeleteDownloads` para evitar que descargas viejas reaparezcan al reiniciar.
7. **Suspensión segura de pestañas:** Se añadió validación previa de reproducción multimedia, formularios modificados y sitios protegidos antes de liberar la vista WebKit.

---

## Ajustes y opciones agregadas

La pantalla de Configuración (`Views/SettingsView.xaml`, con buscador integrado) organiza todas las opciones añadidas en 13 secciones:

- **General:** Comportamiento al iniciar (página de inicio OrionCE, URL principal o última sesión), página de nueva pestaña, carpeta de descargas, preguntar dónde guardar, limpiar descargas completadas automáticamente, idioma (Español/Inglés), acceso a aplicaciones predeterminadas de Windows, confirmación al salir, importador de navegadores (Edge/Chrome/Brave/Firefox) y diagnósticos locales.
- **Perfiles:** Crear perfiles con nombre y color, abrir ventana por perfil, establecer predeterminado y eliminar perfiles.
- **Apariencia:** Modo Sistema / Claro / Oscuro con botón rápido, paletas de color Material You, disposición de pestañas (Vertical colapsable o Estándar horizontal), barra de marcadores, tipografía de interfaz (Roboto integrada, Segoe UI, etc.) y fuentes web (estándar, serif, sans-serif y monoespaciada).
- **Pestañas y rendimiento:** *Sleep Tabs* (desactivado o 5/15/30/60 min), reproducción continua en segundo plano, abrir nueva pestaña junto a la actual, aceleración gráfica por hardware GPU/FFmpeg, segmentos del acelerador de descargas (4/8/12/16), favicons en pestañas, foco al abrir enlaces, volver a última pestaña activa, proteger pestañas fijadas, cerrar ventana con la última pestaña, `Ctrl+Z`/`Ctrl+Shift+T`, `Ctrl+1..9`, grupos de pestañas, vista previa al pasar el ratón, indicador de RAM por pestaña y visor de compatibilidad de códecs/hardware.
- **Navegación:** Mostrar URL completa, abrir marcadores en pestaña nueva, evitar que `ESC` salga de pantalla completa (dejando `F11`) y tamaño mínimo de fuente en páginas (accesibilidad).
- **Contraseñas (DPAPI):** Ofrecer guardar contraseñas, autocompletar, alta manual, búsqueda, copia, eliminación e importación/exportación CSV.
- **Privacidad y sitios:** OrionCE Shield (bloqueo global + bloqueo de popunders + actualización de listas), bloqueador nativo WebKit (Desactivado/Estándar/Estricto), actualización automática a HTTPS, interruptor global de JavaScript, limpieza de rastreadores en URLs, User-Agent personalizado, desactivar registro de historial, bloqueo de cookies de terceros (ITP), borrado automático al salir y borrado manual / restablecimiento completo.
- **Buscador y autocompletado:** Selección de motor de búsqueda (Google, Bing y buscadores de privacidad) y filtros de sugerencias en la barra de direcciones (historial, marcadores y pestañas abiertas).
- **Chat IA nativo:** Selector entre Modo Local (Ollama / LM Studio, endpoint y modelo) y Modo API (OpenAI / Anthropic / Gemini / xAI, modelo y API Key).
- **Sincronización DB propia:** Conexión por URL o parámetros a SQLite, PostgreSQL o MySQL/MariaDB, soporte SSL/TLS, nombre de bóveda, clave de cifrado E2E (AES-256-GCM), prueba de conexión/creación de tabla y sincronización manual.
- **Atajos de teclado:** Captura y personalización de combinaciones (`Ctrl`/`Alt` + tecla o `F1`..`F12`) con restauración individual o global.
- **Avanzado:** Formateo automático de respuestas `application/json` e interruptores para permitir instalación de extensiones `.crx` (Chrome) y `.xpi` (Firefox).
- **Acerca de Orion CE:** Versión (SemVer), información del motor y arquitectura, con botón para copiar el resumen técnico.

---

## Compilación y desarrollo

### Requisitos

- Windows x64 con **Visual Studio** (herramientas x64 de MSVC, CMake, Ninja y Windows SDK).
- **.NET 10 SDK** (`net10.0-windows`, `win-x64`).
- Una distribución local del SDK de **Nebula WebKit** en `sdk\` (compilada desde [DO-FU/nebula-webkit](https://github.com/DO-FU/nebula-webkit)) o apuntada mediante la propiedad/variable `OrionPublicWebKit`.
- Dependencias nativas de terceros en `native\vcpkg_installed\` y DLLs auxiliares en `sdk\Orion\` (no se incluyen binarios compilados en el repositorio).

### Compilar

```powershell
# Compilación nativa (OrionBackend.dll, OrionEngineWK.dll, orion_net.dll)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Jobs 4

# Compilación de la aplicación WPF (.NET 10, x64)
dotnet build .\OrionCE.csproj -c Release -p:Platform=x64
```

El ejecutable resultante se genera en `bin\x64\Release\net10.0-windows\win-x64\OrionCE.exe`.

Para reconstruir desde cero con el navegador cerrado, elimina las carpetas `bin` y `obj` (tu perfil en `%LOCALAPPDATA%\OrionCE` no se ve afectado). El script `tools\wpf-media.js` solo se incrusta cuando se define la constante `MEDIA_QA`.

---

## Licencias y avisos de terceros

Este repositorio conserva intactas las licencias originales de todos los proyectos derivados y de terceros:

- **Código derivado de Orion / `orion-gtk`:** Copyright 2026 Kagi Inc., licenciado bajo **Apache License 2.0** (ver [LICENSE](LICENSE)). Las modificaciones realizadas sobre esa base permanecen bajo Apache 2.0.
- **Código original de OrionCE:** En la medida permitida por las licencias anteriores, el código original de OrionCE se distribuye bajo **Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International (CC BY-NC-SA 4.0)** (ver [LICENSE-CC-BY-NC-SA-4.0.txt](LICENSE-CC-BY-NC-SA-4.0.txt)).
- **Motor Nebula WebKit:** Distribuido por separado en [DO-FU/nebula-webkit](https://github.com/DO-FU/nebula-webkit) bajo las licencias originales de WebKit (LGPL-2.1, BSD y licencias asociadas).
- **Bibliotecas de terceros:** Detalladas en [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt) y con copias completas en `third_party/licenses/`.
