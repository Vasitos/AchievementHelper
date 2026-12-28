<div align="center">

<img src="docs/web/assets/icon.png" width="96" alt="Icono de Achievement Helper">

# Achievement Helper

**Los logros de Steam que te faltan, con su guía al lado.**

[![Versión](https://img.shields.io/github/v/release/Vasitos/AchievementHelper?label=versi%C3%B3n&color=ffae1a)](https://github.com/Vasitos/AchievementHelper/releases/latest)
[![Release](https://github.com/Vasitos/AchievementHelper/actions/workflows/release.yml/badge.svg)](https://github.com/Vasitos/AchievementHelper/actions/workflows/release.yml)
[![semantic-release](https://img.shields.io/badge/semantic--release-conventional-e10079)](https://semantic-release.gitbook.io)

[English](README.md) · **Español** · [日本語](README.ja.md)

[Sitio web](https://vasitos.github.io/AchievementHelper/) · [Descargas](https://github.com/Vasitos/AchievementHelper/releases/latest) · [Informar de un fallo](https://github.com/Vasitos/AchievementHelper/issues)

</div>

Achievement Helper es una app gratuita para Windows y Linux. Lee tu perfil de Steam, separa los logros pendientes de los conseguidos y busca cómo obtener cada uno, siempre con enlaces a las fuentes.

<div align="center">
<img src="docs/media/demo-es.webp" width="960" alt="La app abre Hollow Knight, muestra los 14 logros que faltan y enseña la guía de uno con sus fuentes">
</div>

## Descarga

| Archivo | Para quién |
| --- | --- |
| [Instalador](https://github.com/Vasitos/AchievementHelper/releases/latest/download/AchievementHelper-Setup-x64.exe) | Uso habitual. Crea el acceso en el menú Inicio y no pide permisos de administrador. |
| [Portable](https://github.com/Vasitos/AchievementHelper/releases/latest/download/AchievementHelper-Portable-x64.exe) | Un solo `.exe` que se ejecuta sin instalar. |
| [Linux](https://github.com/Vasitos/AchievementHelper/releases/latest/download/AchievementHelper-Linux-x64.tar.gz) | Un `.tar.gz` con un solo ejecutable. |

No hace falta instalar .NET.

- **Windows:** 10 u 11 de 64 bits. Los datos se guardan en `%LOCALAPPDATA%\AchievementHelper`.
- **Linux:** x64 con glibc y escritorio X11 o Wayland (con XWayland). Necesita `libx11`, `libice`, `libsm`, `fontconfig` e ICU, que casi todos los escritorios ya incluyen. Los datos se guardan en `~/.local/share/AchievementHelper`.

```bash
tar xzf AchievementHelper-Linux-x64.tar.gz
./AchievementHelper
```

> [!NOTE]
> Los ejecutables aún no están firmados, así que SmartScreen de Windows puede mostrar un aviso. Cada versión incluye `SHA256SUMS.txt` para comprobar la descarga. Consulta la [política de firma del código](#política-de-firma-del-código).

## Funciones

- **Sin API key obligatoria.** Si juegas en este PC, la app lee tus juegos y logros de los archivos de Steam, aunque tu perfil sea privado. La Steam Web API key es opcional y sirve para ver la biblioteca completa: [cómo obtenerla](https://vasitos.github.io/AchievementHelper/#api-key).
- **Logros separados.** Pestañas de faltantes, desbloqueados y todos, con progreso, rareza global, filtros y orden.
- **Guías con fuentes.** Busca en las guías de Steam Community, en el idioma de la app y en inglés, y en webs públicas.
- **Modo Mini.** Ventana compacta, siempre encima y con actualización cada 60 segundos.
- **Overlay sobre el juego.** Ventana sin bordes, transparente y siempre encima, que puedes mover, redimensionar, ajustar en opacidad y poner en modo click-through (`Ctrl+Alt+O` para mostrar u ocultar, `Ctrl+Alt+P` para dejar pasar los clics en Windows). Si tienes varios juegos abiertos, sigue solo al que está en primer plano. En pantalla completa exclusiva el overlay no se ve: usa ventana sin bordes.
- **Checklist de coleccionables (IA opcional).** Para logros de coleccionables, la IA crea una lista solo a partir de las fuentes de la guía (con enlace por ítem) para marcar lo que llevas y ver tu avance tanto en la ventana principal como en el overlay. Muestra el contador de Steam como pista cuando el juego lo publica.
- **Organización.** Fija logros y márcalos como perdibles, multijugador o DLC.
- **Comparación con amigos.** Muestra qué logros tiene cada uno y cuáles les faltan a ambos.
- **Exportación a Markdown** de los logros pendientes, con sus guías y fuentes.
- **Resumen con IA opcional.** Viene con Pollinations, gratis y sin clave, que da una respuesta cada 45 segundos por red. Puedes desactivarlo o usar OpenRouter (tiene modelos gratis), cualquier servicio compatible con OpenAI, Google Gemini u Ollama en local. El modelo se elige de la lista del servicio o se escribe. Al guardar, la app comprueba que la conexión funciona. Resume solo lo que dicen las fuentes y, sin ellas, no hace resumen. La IA puede equivocarse: comprueba los pasos en las fuentes.
- **Español, inglés y japonés.** La app sigue el idioma del sistema y puedes cambiarlo en los ajustes.
- **Actualización automática.** Descarga la versión nueva, comprueba su SHA-256 y la instala al cerrar la app. Se puede desactivar en los ajustes.

<div align="center">
<img src="docs/media/mini-es.webp" width="720" alt="El modo Mini, una ventana pequeña con la guía, sobre una imagen de Hollow Knight">
</div>

## Primeros pasos

1. Abre la app y pulsa **Usar** junto a tu cuenta, si Steam está instalado en ese PC. Si no, pega la URL de tu perfil. Los ajustes se abren al pulsar tu perfil, arriba a la derecha.
2. Si tus juegos no cargan, añade una API key. La web explica [cómo obtenerla paso a paso](https://vasitos.github.io/AchievementHelper/#api-key).
3. Elige un juego y selecciona un logro para ver su guía.

## Privacidad

Para ofrecerte tu cuenta, la app lee en los archivos locales de Steam solo el SteamID, el nombre visible y la fecha del último inicio de sesión. Si Steam no entrega tus datos por internet, lee también ahí tus juegos, el tiempo jugado y los logros. El nombre y la foto de la cabecera son los públicos de tu perfil. Las claves de API se guardan en tu PC, cifradas. Windows usa DPAPI. Linux usa el llavero del escritorio (GNOME Keyring o KWallet); si no hay ninguno, la clave de cifrado queda en un archivo que solo tu usuario puede leer, que protege menos. La app consulta Steam, DuckDuckGo y GitHub (para buscar y descargar versiones nuevas). Para resumir las guías envía el nombre del juego, el logro y los textos de la guía al servicio de IA elegido en los ajustes, que al principio es Pollinations. No envía tu cuenta ni tu perfil. Con «Ninguno» no envía nada a ninguna IA.

Políticas de privacidad de estos servicios: [Steam](https://store.steampowered.com/privacy_agreement/), [DuckDuckGo](https://duckduckgo.com/privacy), [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) y [Pollinations](https://pollinations.ai/privacy). Si eliges otro servicio de IA, se aplica la suya.

## Política de firma del código

Estamos solicitando la firma gratuita de SignPath Foundation. **Hasta que acepten el proyecto, las descargas no están firmadas.** Las versiones firmadas usarán:

> Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)

- **Autores y revisores:** los [colaboradores con permiso de escritura](https://github.com/Vasitos/AchievementHelper/graphs/contributors). Cada cambio llega a `main` en un pull request revisado.
- **Aprobador:** [Daves2126](https://github.com/Daves2126), que aprueba a mano cada solicitud de firma.
- **Origen:** solo se firman archivos compilados desde este repositorio con GitHub Actions.
- **Privacidad:** consulta [Privacidad](#privacidad).

## Desarrollo

Necesitas Windows o Linux y el SDK de .NET 11.

```bash
dotnet run --project src/AchievementHelper            # abrir la app
dotnet run --project tests/AchievementHelper.Tests    # pruebas
./scripts/check-linux.sh                              # Linux: publicar y abrir la app (requiere Xvfb)
./scripts/package.ps1 -Version 0.0.0                  # Windows: todas las descargas (requiere Inno Setup 6)
node scripts/check-web.mjs                            # comprobar la web
```

La web está en `docs/web` y no necesita compilación. La guía completa para colaborar está en [AGENTS.md](AGENTS.md).

### Versiones

[semantic-release](https://semantic-release.gitbook.io) calcula la versión, crea el tag y publica la release al llegar a `main`. Los commits siguen [Conventional Commits](https://www.conventionalcommits.org/es/):

| Commit | Versión |
| --- | --- |
| `fix:` o `perf:` | Parche (`1.3.2` → `1.3.3`) |
| `feat:` | Menor (`1.3.2` → `1.4.0`) |
| `feat!:` o pie `BREAKING CHANGE:` | Mayor (`1.3.2` → `2.0.0`) |
| `docs:`, `chore:`, `ci:`, `test:`, `refactor:` | No publica |

---

Código con [licencia MIT](LICENSE). Proyecto independiente, sin relación con Valve. Steam es una marca de Valve Corporation. Las demostraciones usan una cuenta de ejemplo; los nombres y las imágenes de los juegos pertenecen a sus dueños y no están cubiertos por la licencia.
