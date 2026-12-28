# Overlay y checklist de coleccionables: diseño

## Intención
Que el jugador vea sus logros pendientes y la guía **encima de su juego**, en una ventana que se acomode a su pantalla, y que una IA le arme una **checklist de coleccionables** (diarios, objetos, etc.) para saber qué lleva y qué le falta.

## Alcance
- **Fase 1: Overlay ligero.**
- **Fase 2: Checklist de coleccionables con IA.** Se empieza cuando la Fase 1 pase sus pruebas preliminares.
- **Fuera de alcance por ahora:** adaptadores por juego (lectura de partidas guardadas) y captura de pantalla con IA de visión. Se retoman más adelante.

## Metas, no metas y antimetas
- **Metas:** overlay flexible y cómodo; checklist generada por IA con fuentes; funciona sin API key.
- **No metas:** leer el estado interno del juego; guía conversacional en vivo; soporte de Wayland.
- **Antimetas:** inyectarse en el juego (riesgo de baneo por VAC/EAC/BattlEye); mostrar como hecho algo que la IA solo dedujo; romper la regla "toda guía conserva sus fuentes".

## Restricciones (de `AGENTS.md`)
- Avalonia es la única dependencia NuGet.
- Nada específico del sistema operativo fuera de `Services/Platform/`.
- Textos en `L.T(...)` más `Translations.cs`.
- Iconos con `ctrl:Icon`, y `AutomationProperties.Name` en controles sin texto.
- Cada parser nuevo lleva su prueba.
- Las claves se guardan solo con `ISecretProtector`.

## Enfoques considerados
| | Qué es | Pros | Contras |
|---|---|---|---|
| A | Overlay ligero sobre el modo mini | Seguro, barato | La IA no ve el progreso |
| B | A + checklist con IA | Genérico | El marcado depende del jugador |
| C | B + adaptadores y captura | Muy potente | Caro de mantener |

**Elegido: A y luego B (decisión del usuario).** C queda para después.

## Fase 1: Overlay
Una ventana nueva `OverlayWindow`, sin bordes, transparente y siempre encima. Reutiliza `MainViewModel` y el contenido del modo mini.

**Comportamiento**
- Movible arrastrando y redimensionable desde los bordes.
- Opacidad ajustable (30–100 %).
- **Click-through:** los clics atraviesan hacia el juego.
- **Atajo global** para mostrar/ocultar y para activar/desactivar click-through. Por defecto `Ctrl+Alt+O` y `Ctrl+Alt+P`, configurables.
- Tres modos de contenido:
  - Solo el logro anclado.
  - Lista de pendientes.
  - Guía del logro.
- Posición, tamaño, opacidad, modo y atajos se guardan en `AppSettings`.
- Se muestra con un botón en la ventana principal y con el atajo.

**Plataforma**
- Nueva interfaz `IOverlayInterop` en `Services/Platform/`:
  - `SetClickThrough(window, bool)`.
  - `RegisterHotkey(...)`.
- Windows: P/Invoke (`WS_EX_TRANSPARENT`, `RegisterHotKey`), sin `unsafe`.
- Linux: X11 si está disponible. Si no hay soporte, el atajo global y el click-through se desactivan y se avisa en pantalla. En Wayland, el overlay funciona como ventana normal.
- Si el juego usa **pantalla completa exclusiva**, el overlay no se verá. La interfaz lo avisa y recomienda "pantalla completa sin bordes".

**Pruebas preliminares**
- Pruebas de lógica: clamp de posición/tamaño a la pantalla, serialización de ajustes, selección de modo.
- Pruebas headless de la vista (`Avalonia.Headless`) en el runner existente.
- Verificación manual en Windows con un juego en ventana sin bordes.
- Se corre `dotnet run --project tests/AchievementHelper.Tests`.

## Fase 2: Checklist de coleccionables
**Flujo**
1. En un logro de tipo coleccionable (por ejemplo "encuentra los 20 diarios"), el botón **Generar checklist** pide a la IA una lista de ítems.
2. La IA parte **solo de las fuentes de la guía** (textos de Steam Community y web). Cada ítem lleva nombre, ubicación breve y enlace a la fuente. Si no hay fuentes, no se genera nada.
3. El jugador marca lo recogido. El progreso se guarda por juego y por logro, junto a las notas existentes en `SettingsService`.
4. Se muestra "7/20" en el overlay y en la ventana principal.
5. **Marcado automático solo cuando hay datos reales:** si Steam publica un contador del juego, se usa como pista ("Steam indica 7/20") y se compara con los ítems marcados. No se adivina cuáles faltan.
6. Si el logro ya está desbloqueado, la checklist se marca completa.

**Honestidad de los datos**
- Cada ítem muestra su origen: "de la fuente X" (enlace).
- La IA puede equivocarse. Esto se avisa en pantalla igual que hoy.
- Si hay pocas fuentes, la lista puede quedar incompleta, y se indica.

**Modelo:** `CollectibleChecklist { appId, achievementId, items[], generatedAt }` y `ChecklistItem { name, hint, sourceUrl, done }`.
**Servicio nuevo:** `ChecklistGenerator`, que reutiliza el cliente de IA de `AiGuideSummarizer`, con una prueba para el parser de la respuesta de la IA (JSON).

## Decisiones del builder
- Mi decisión: atajos por defecto `Ctrl+Alt+O` y `Ctrl+Alt+P`.
- Mi decisión: el overlay sale a partir del modo mini en vez de reescribirlo.
- Mi decisión: el formato de respuesta de la IA para la checklist es JSON validado, con reintento una sola vez.

## Pendiente para el builder
Detalles visuales (colores, iconos del overlay) con el tema `Themes/` existente. Los detalles de P/Invoke en Windows.
