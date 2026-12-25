# Achievement Helper para Steam

Aplicación de escritorio nativa para Windows (WPF / .NET 11) que comprueba tus logros de cualquier juego de Steam, separa automáticamente los **faltantes** de los **desbloqueados** y genera una **pequeña guía gratuita (sin APIs de pago)** con enlaces clicables a las fuentes originales.

## Características
- **Conexión flexible con Steam**:
  - Funciona **sin API Key** usando tu perfil público de Steam (URL, Vanity ID o SteamID64).
  - Soporta opcionalmente una **Steam Web API Key** (`https://steamcommunity.com/dev/apikey`) para cargar bibliotecas grandes más rápido.
- **Buscador de juegos**: Filtra tu biblioteca o busca cualquier juego directamente en la tienda de Steam por nombre o `AppID`.
- **Separación clara de logros**:
  - Pestañas dedicadas para **Faltantes**, **Desbloqueados** y **Todos**, con barra de progreso, rareza global (`%`), filtro por texto, filtro de logros ocultos y ordenación.
- **Pequeña guía + enlaces fuente**:
  - Al seleccionar un logro, busca automáticamente en **Guías de Steam Community** (en español e inglés) y en resultados web/wikis públicas, extrayendo los pasos relevantes y mostrando las **URLs exactas de donde salió la información**, además de accesos rápidos a Steam Guides, búsqueda web y YouTube.
  - **IA opcional**: En `⚙ Configurar Cuenta Steam` puedes activar opcionalmente **Google Gemini** (compatible con el nivel gratuito de Google AI Studio) o **Ollama Local** para resumir las guías en viñetas claras en español conservando siempre los enlaces fuente.
- **Exportación**: Exporta tus logros faltantes con sus guías y fuentes a un archivo Markdown (`.md`).

## Cómo ejecutar
```powershell
dotnet run --project src/AchievementHelper
```

## Cómo ejecutar las pruebas
```powershell
dotnet run --project tests/AchievementHelper.Tests
```
