# Overlay y checklist de coleccionables: plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Un overlay flexible sobre el juego que sigue solo al juego activo, y después una checklist de coleccionables generada por IA.

**Architecture:** `OverlayWindow` (Avalonia, sin bordes, transparente, siempre encima) comparte `MainViewModel`. Lo específico del sistema (click-through, atajo global, ventana en primer plano) vive tras interfaces en `Services/Platform/`. El juego activo sale de cruzar el ejecutable de la ventana en primer plano con las carpetas de juegos instalados de Steam. La checklist reutiliza el cliente de IA de `AiGuideSummarizer`.

**Tech Stack:** C# / .NET 11, Avalonia 12.2.2 (única dependencia NuGet), P/Invoke sin `unsafe`, runner de pruebas propio en `tests/AchievementHelper.Tests/Program.cs`.

**Spec:** `docs/superpowers/specs/2026-12-27-overlay-and-checklist-design.md`. Añadido después de aprobarlo: **si hay varios juegos abiertos, solo se reconoce el que está activo (en primer plano).**

## Global Constraints
- Avalonia es la única dependencia NuGet; no agregar otras.
- Nada de `OperatingSystem.Is...` en ViewModels, vistas o servicios de negocio; solo en `Services/Platform/PlatformServices.cs`.
- Textos en español dentro de `L.T("...")` o `{l:T '...'}`, y agregados a `Translations.cs` (en inglés y japonés); una prueba falla si falta alguno.
- Iconos con `ctrl:Icon.Data`, nunca emoji. `AutomationProperties.Name` en todo control sin texto.
- Estilos desde `Themes/`, no tamaños ni colores sueltos.
- Debe funcionar sin API key. Cada guía y cada ítem de checklist conserva el enlace a su fuente.
- Ninguna clave en texto plano; usar `ISecretProtector`.
- Cada parser o lógica nueva lleva su prueba. Comando de verificación: `dotnet run --project tests/AchievementHelper.Tests`.
- Atajos por defecto: `Ctrl+Alt+O` (mostrar/ocultar) y `Ctrl+Alt+P` (click-through). Opacidad 30–100 %.
- Commits con Conventional Commits (`feat:`, `test:`, `docs:`).

## Review Focus
1. **Foco en el propio overlay o en la app:** al hacer clic en el overlay o en Achievement Helper, el juego activo no debe cambiar a "ninguno".
2. **Ventana fuera de pantalla:** si se desconectó un monitor, el overlay guardado fuera de pantalla debe reaparecer dentro del área visible.
3. **Dos juegos abiertos o carpetas anidadas:** gana el que está en primer plano; si dos carpetas coinciden, gana la más específica.
4. **Respuesta de IA mal formada o vacía:** la checklist no se crea y se avisa; nunca queda una lista a medias.
5. **Atajo ya ocupado por otro programa:** no debe fallar en silencio; se muestra aviso y la app sigue funcionando.

---

## FASE 1: Overlay

### Task 1: Ajustes del overlay
**Files:**
- Modify: `src/AchievementHelper/Models/AppSettings.cs`
- Test: `tests/AchievementHelper.Tests/Program.cs`

**Interfaces:**
- Produces: en `AppSettings`: `OverlayX: int?`, `OverlayY: int?`, `OverlayWidth: int = 340`, `OverlayHeight: int = 420`, `OverlayOpacity: double = 0.85`, `OverlayMode: string = "Guía"` (valores guardados en español: `"Anclado"`, `"Pendientes"`, `"Guía"`), `OverlayClickThrough: bool = false`, `FollowActiveGame: bool = true`, `ToggleOverlayHotkey: string = "Ctrl+Alt+O"`, `ClickThroughHotkey: string = "Ctrl+Alt+P"`.

- [ ] **Step 1:** Prueba `AppSettings overlay fields round-trip through SettingsService`: guarda ajustes con valores no por defecto en un directorio temporal (`InTempDirectory`), recarga y verifica cada campo; y verifica los valores por defecto de arriba en `new AppSettings()`.
- [ ] **Step 2:** Ejecutar la prueba. Esperado: no compila (campos inexistentes).
- [ ] **Step 3:** Agregar los campos a `AppSettings`. Confirmar en `SettingsService` que serializa propiedades nuevas sin cambios.
- [ ] **Step 4:** Ejecutar. Esperado: PASS.
- [ ] **Step 5:** `git commit -m "feat: add overlay settings"`

### Task 2: Geometría del overlay
**Files:**
- Create: `src/AchievementHelper/Services/OverlayLayout.cs`
- Test: `tests/AchievementHelper.Tests/Program.cs`

**Interfaces:**
- Produces: `public static class OverlayLayout` con
  `public static (int X, int Y, int Width, int Height) Clamp(int? x, int? y, int width, int height, IReadOnlyList<(int X, int Y, int Width, int Height)> screens)`
  y `public static double ClampOpacity(double value)`.

- [ ] **Step 1:** Pruebas (nombres): `OverlayLayout keeps a visible window unchanged`, `OverlayLayout moves a window off every screen back onto the first screen`, `OverlayLayout enforces minimum size 240x120 and maximum of the screen`, `OverlayLayout with null position centers on the first screen`, `OverlayLayout opacity is clamped to 0.3..1.0`. Aserciones con valores concretos (pantalla 1920×1080; ventana en x=5000 vuelve a una posición con `X+Width <= 1920`).
- [ ] **Step 2:** Ejecutar. Esperado: no compila.
- [ ] **Step 3:** Implementar `Clamp` y `ClampOpacity`. Una ventana "visible" es la que tiene al menos 80×40 px dentro de alguna pantalla; si no, va a la primera pantalla. Con lista de pantallas vacía, usa 1920×1080.
- [ ] **Step 4:** Ejecutar. Esperado: PASS.
- [ ] **Step 5:** `git commit -m "feat: add overlay layout clamping"`

### Task 3: Juego activo (resolución y seguimiento)
**Files:**
- Create: `src/AchievementHelper/Services/ActiveGameTracker.cs`
- Modify: `src/AchievementHelper/Services/LocalSteamLibraryService.cs` (agregar `GetInstalledGameFolders`)
- Test: `tests/AchievementHelper.Tests/Program.cs`

**Interfaces:**
- Produces:
  - `LocalSteamLibraryService.ParseInstallDir(string acfContent): string?` (lee `installdir`) y `GetInstalledGameFolders(ISteamLocator locator): List<(int AppId, string FolderPath)>`, que combina cada biblioteca de `libraryfolders.vdf` con `steamapps/common/<installdir>`.
  - `public sealed class ActiveGameTracker` con constructor `(IReadOnlyList<(int AppId, string FolderPath)> installed, StringComparison comparison)`, propiedad `int? ActiveAppId`, y `int? Update(string? foregroundExePath, bool isOwnWindow)`. Devuelve el `ActiveAppId` vigente.
- Reglas de `Update`:
  - Si `isOwnWindow` es true (Achievement Helper u overlay en primer plano) o la ruta es null: conserva el actual.
  - Si la ruta cae dentro de una carpeta instalada (`FolderPath` + separador): fija ese `AppId`; si coinciden varias, gana la carpeta más larga.
  - Si es otra aplicación (navegador, escritorio, Steam): conserva el actual.

- [ ] **Step 1:** Pruebas: `LocalSteamLibraryService.ParseInstallDir reads installdir from an appmanifest`; `ActiveGameTracker picks the game whose folder contains the foreground exe`; `ActiveGameTracker keeps the last game when a browser or its own window is in front`; `ActiveGameTracker switches when another installed game takes the foreground`; `ActiveGameTracker prefers the longest matching folder`; `ActiveGameTracker does not match a sibling folder with the same prefix` (ej. `.../common/Hades` y `.../common/Hades II`); `ActiveGameTracker ignores case on Windows comparison`.
- [ ] **Step 2:** Ejecutar. Esperado: no compila.
- [ ] **Step 3:** Implementar. El tracker no accede a disco ni a procesos.
- [ ] **Step 4:** Ejecutar. Esperado: PASS.
- [ ] **Step 5:** `git commit -m "feat: detect the active game from the foreground window"`

### Task 4: Adaptadores de plataforma
**Files:**
- Create: `Services/Platform/IOverlayInterop.cs`, `IForegroundWindowInspector.cs`, `WindowsOverlayInterop.cs`, `WindowsForegroundWindowInspector.cs`, `LinuxOverlayInterop.cs`, `LinuxForegroundWindowInspector.cs` (todo bajo `src/AchievementHelper/Services/Platform/`)
- Modify: `Services/Platform/PlatformServices.cs`, `App.axaml.cs`
- Test: `tests/AchievementHelper.Tests/Program.cs`

**Interfaces:**
- Produces:
  - `IOverlayInterop`: `bool SetClickThrough(IntPtr windowHandle, bool enabled)`; `bool TryRegisterHotkey(IntPtr windowHandle, int id, string gesture, Action onPressed)`; `void UnregisterAll(IntPtr windowHandle)`; `bool SupportsGlobalHotkeys { get; }`.
  - `IForegroundWindowInspector`: `string? GetForegroundExecutablePath()` y `bool IsCurrentProcess(string? exePath)`.
  - `PlatformServices` recibe dos parámetros nuevos al final, `IOverlayInterop Overlay` y `IForegroundWindowInspector Foreground`, y `For(...)` los construye por sistema.
  - `static OverlayHotkey.TryParse(string gesture, out (uint Modifiers, uint Key) parsed)` en `Services/Platform/OverlayHotkey.cs` (pura, probable).
- Windows: `user32` por P/Invoke (`SetWindowLongPtr` con `WS_EX_TRANSPARENT|WS_EX_LAYERED|WS_EX_TOOLWINDOW`, `RegisterHotKey`, `UnregisterHotKey`, `GetForegroundWindow`, `GetWindowThreadProcessId`) y `kernel32` (`OpenProcess` con `PROCESS_QUERY_LIMITED_INFORMATION`, `QueryFullProcessImageName`). Sin `unsafe`. Los atajos se reciben enganchando `WM_HOTKEY` en el `WndProc` de la ventana (hook de Avalonia `Win32Properties.AddWndProcHookCallback`).
- Linux: el inspector usa `xprop -root _NET_ACTIVE_WINDOW` y `xprop -id <id> _NET_WM_PID`, y lee `/proc/<pid>/exe`; si el ejecutable es de Wine/Proton, usa la ruta que aparezca en `/proc/<pid>/cmdline` bajo `steamapps/common`. Si `xprop` no existe o no hay X11, devuelve `null`. `LinuxOverlayInterop`: `SupportsGlobalHotkeys = false` y `SetClickThrough` devuelve `false`.

- [ ] **Step 1:** Pruebas: `OverlayHotkey parses Ctrl+Alt+O`, `OverlayHotkey rejects an empty gesture and a gesture without modifiers`, `PlatformServices exposes overlay adapters for Windows and Linux`, `Linux overlay interop reports no global hotkeys`.
- [ ] **Step 2:** Ejecutar. Esperado: no compila.
- [ ] **Step 3:** Implementar interfaces, `OverlayHotkey`, adaptadores y el cableado en `PlatformServices` y `App.axaml.cs` (el objeto `PlatformServices` pasa a la ventana del overlay en Task 5).
- [ ] **Step 4:** Ejecutar. Esperado: PASS. Después, `dotnet build` en Windows sin advertencias nuevas.
- [ ] **Step 5:** `git commit -m "feat: add platform adapters for overlay and foreground window"`

### Task 5: OverlayWindow y su comportamiento
**Files:**
- Create: `src/AchievementHelper/OverlayWindow.axaml`, `OverlayWindow.axaml.cs`
- Modify: `ViewModels/MainViewModel.cs`, `MainWindow.axaml` (botón para abrir/cerrar overlay), `App.axaml.cs`, `Themes/Icons.axaml` (icono del overlay), `Localization/Translations.cs`
- Test: `tests/AchievementHelper.Tests/Program.cs`

**Interfaces:**
- Consumes: Task 1 (ajustes), Task 2 (`OverlayLayout`), Task 3 (`ActiveGameTracker`), Task 4 (`IOverlayInterop`, `IForegroundWindowInspector`).
- Produces en `MainViewModel`: `bool IsOverlayVisible`, `string OverlayMode`, `double OverlayOpacity`, `bool IsOverlayClickThrough`, `bool FollowActiveGame`, `RelayCommand ToggleOverlayCommand`, `RelayCommand ToggleClickThroughCommand`, `RelayCommand SetOverlayModeCommand` (parámetro: el modo en español), `string? OverlayNotice` (avisos: sin atajos globales, pantalla completa exclusiva, atajo ocupado), y un método `void OnActiveGameChanged(int appId)` que selecciona ese juego igual que `SelectGameCommand` cuando `FollowActiveGame` está activo.
- Ventana: `Topmost=true`, `ShowInTaskbar=false`, `SystemDecorations=None`, `TransparencyLevelHint=Transparent`, `CanResize=true` con un asa de arrastre y un asa de tamaño visibles, `ShowActivated=false`. Barra superior con: selector de modo, control de opacidad, botón click-through, botón cerrar. Tres modos de contenido (spec): logro anclado, lista de pendientes, guía.
- Seguimiento: un `DispatcherTimer` de 2 s llama `Foreground.GetForegroundExecutablePath()` y `tracker.Update(path, Foreground.IsCurrentProcess(path))`; si cambia el `ActiveAppId`, llama `OnActiveGameChanged`. Se pausa si `FollowActiveGame` es false o el overlay está oculto.
- Al abrir: `OverlayLayout.Clamp` con `Screens` de Avalonia. Al mover/redimensionar/cerrar: guarda en `AppSettings`.
- Si `TryRegisterHotkey` falla, `OverlayNotice` explica qué atajo no se pudo registrar. Sin `SupportsGlobalHotkeys`, el overlay se controla solo con sus botones y lo avisa.
- Aviso permanente corto: "En pantalla completa exclusiva el overlay no se ve; usa ventana sin bordes."

- [ ] **Step 1:** Pruebas headless: `OverlayWindow opens with saved size and clamps an off-screen position`, `OverlayWindow mode buttons switch the visible content`, `OverlayWindow opacity is applied and persisted`, `MainViewModel.OnActiveGameChanged selects the game only when FollowActiveGame is on`, `OverlayWindow controls have AutomationProperties.Name`, `Translations cover the overlay texts` (la prueba existente de traducciones debe seguir en verde).
- [ ] **Step 2:** Ejecutar. Esperado: no compila.
- [ ] **Step 3:** Implementar ventana, propiedades y comandos de `MainViewModel`, botón en `MainWindow.axaml`, icono, y textos con sus traducciones.
- [ ] **Step 4:** Ejecutar. Esperado: PASS.
- [ ] **Step 5:** `git commit -m "feat: add the overlay window that follows the active game"`

### Task 6: Verificación de la Fase 1 (punto de control)
- [ ] **Step 1:** `dotnet run --project tests/AchievementHelper.Tests`. Esperado: todo `[PASS]`, 0 `[FAIL]`.
- [ ] **Step 2:** Prueba manual en Windows, con un juego en ventana sin bordes y un segundo juego abierto: el overlay se arrastra, se redimensiona, cambia opacidad; `Ctrl+Alt+O` lo oculta y muestra; `Ctrl+Alt+P` deja pasar los clics; al cambiar de juego con Alt+Tab, el overlay cambia al juego activo; al hacer clic en el navegador, no cambia.
- [ ] **Step 3:** Informar el resultado al usuario y **esperar su visto bueno antes de la Fase 2**.

---

## FASE 2: Checklist de coleccionables (solo después del visto bueno)

### Task 7: Modelo y almacenamiento
**Files:**
- Create: `Models/CollectibleChecklist.cs`
- Modify: `Services/SettingsService.cs`
- Test: `tests/AchievementHelper.Tests/Program.cs`

**Interfaces:**
- Produces: `ChecklistItem { string Name; string Hint; string SourceUrl; bool Done }`; `CollectibleChecklist { int AppId; string AchievementApiName; List<ChecklistItem> Items; DateTimeOffset GeneratedAt; int? SteamCounter; int? SteamCounterTarget }` con `int DoneCount`. En `SettingsService`: `Task<Dictionary<string, CollectibleChecklist>> LoadChecklistsAsync(ct)` y `Task SaveChecklistAsync(CollectibleChecklist list, ct)`, con la clave de `BuildCacheKey(appId, apiName)`.

- [ ] **Step 1:** Prueba `Checklists persist per game and achievement and keep Done flags`.
- [ ] **Step 2:** Ejecutar. Esperado: falla.
- [ ] **Step 3:** Implementar siguiendo el patrón de `LoadNotesAsync`/`SaveNoteAsync`.
- [ ] **Step 4:** Ejecutar. Esperado: PASS.
- [ ] **Step 5:** `git commit -m "feat: persist collectible checklists"`

### Task 8: Generador con IA
**Files:**
- Create: `Services/ChecklistGenerator.cs`
- Modify: `Services/AiGuideSummarizer.cs` (exponer lo mínimo para reutilizar el envío de mensajes a cada proveedor, sin cambiar su comportamiento actual)
- Test: `tests/AchievementHelper.Tests/Program.cs`

**Interfaces:**
- Produces:
  - `public static class ChecklistParser`: `static List<ChecklistItem>? Parse(string aiResponse, IReadOnlyCollection<string> allowedSourceUrls)`. Acepta JSON `{"items":[{"name","hint","sourceUrl"}]}`, incluso dentro de bloque ```json. Devuelve `null` si el JSON es inválido, si no hay ítems, o si algún `sourceUrl` no está en las fuentes permitidas (se descarta ese ítem; si no queda ninguno, `null`).
  - `ChecklistGenerator.GenerateAsync(AchievementItem achievement, AchievementGuide guide, AppSettings ai, CancellationToken ct): Task<CollectibleChecklist?>`. Usa solo el texto y los enlaces de `guide`. Sin fuentes: devuelve `null` sin llamar a la IA. Un reintento si el parseo falla.
  - `static bool LooksCollectible(AchievementItem a)`: heurística de nombre/descripción ("todos", "recolecta", "encuentra", números como "20") para mostrar el botón.

- [ ] **Step 1:** Pruebas: `ChecklistParser reads plain JSON`, `ChecklistParser reads JSON inside a code fence`, `ChecklistParser returns null for malformed or empty JSON`, `ChecklistParser drops items whose source is not in the guide`, `ChecklistGenerator returns null and does not call the AI when the guide has no sources` (con un cliente falso), `ChecklistGenerator retries once on a malformed response`, `LooksCollectible detects 'Find all 20 journals'`.
- [ ] **Step 2:** Ejecutar. Esperado: no compila.
- [ ] **Step 3:** Implementar. El prompt exige JSON, solo ítems presentes en los textos de las fuentes, y un `sourceUrl` de la lista dada.
- [ ] **Step 4:** Ejecutar. Esperado: PASS.
- [ ] **Step 5:** `git commit -m "feat: generate collectible checklists with AI from guide sources"`

### Task 9: Interfaz de la checklist y pista de Steam
**Files:**
- Modify: `ViewModels/MainViewModel.cs`, `MainWindow.axaml`, `OverlayWindow.axaml`, `Localization/Translations.cs`
- Test: `tests/AchievementHelper.Tests/Program.cs`

**Interfaces:**
- Consumes: Tasks 7 y 8.
- Produces en `MainViewModel`: `CollectibleChecklist? CurrentChecklist`, `AsyncRelayCommand GenerateChecklistCommand`, `RelayCommand ToggleChecklistItemCommand`, `string ChecklistProgressText` ("7/20"), `string? ChecklistSteamHint` ("Steam indica 7/20" solo si hay contador real), `bool CanGenerateChecklist`.
- Reglas: el botón aparece solo si `LooksCollectible` y hay guía con fuentes. Si el logro está desbloqueado, la checklist se muestra completa. Cada ítem muestra su fuente con enlace. Texto fijo visible: "Generado por IA a partir de las fuentes; puede tener errores." El overlay muestra el progreso y los ítems pendientes.

- [ ] **Step 1:** Pruebas: `Checklist toggle updates DoneCount and persists`, `Checklist shows full when the achievement is unlocked`, `Generate button is hidden without sources`, `Steam hint appears only when a counter exists`, `Translations cover the checklist texts`.
- [ ] **Step 2:** Ejecutar. Esperado: falla.
- [ ] **Step 3:** Implementar propiedades, comandos y vistas con las clases de `Themes/`.
- [ ] **Step 4:** Ejecutar. Esperado: PASS.
- [ ] **Step 5:** `git commit -m "feat: show and track collectible checklists in the app and overlay"`

### Task 10: Verificación final y documentación
- [ ] **Step 1:** `dotnet run --project tests/AchievementHelper.Tests`. Esperado: 0 `[FAIL]`.
- [ ] **Step 2:** Prueba manual: generar una checklist en un juego con logro coleccionista, marcar ítems, verlos en el overlay.
- [ ] **Step 3:** Actualizar `README.md`, `README.es.md` y `README.ja.md` con overlay, juego activo y checklist, incluida la advertencia de pantalla completa exclusiva. Mantener las tres en paralelo.
- [ ] **Step 4:** `git commit -m "docs: document the overlay and collectible checklist"`
