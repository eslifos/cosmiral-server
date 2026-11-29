---
name: aplicar-mejoras
description: Aplica en el servidor (repositorio jellyfin) las mejoras de los informes de revisión de Jellyfin Cosmic, una por una - toma la siguiente pendiente para el servidor, la implementa, la comprueba con dotnet build y dotnet test, hace commit y la marca como hecha. Úsalo con /aplicar-mejoras, opcionalmente seguido del informe y de qué mejoras hacer (por ejemplo "/aplicar-mejoras musica MC1" o "/aplicar-mejoras tv").
---

Aplica en el servidor de Jellyfin Cosmic las mejoras de los informes de revisión.

Lo que pidió el usuario: $ARGUMENTS

## 1. Conseguir el informe y el avance

Los informes y el avance viven en el repositorio de la web (`eslifos/jellyfin-web`, rama `feature/cosmic-dark-v12.4`, carpeta `ux-review/`), no en este.

1. **Si existe `../jellyfin-web`:** haz `git -C ../jellyfin-web pull` y léelos de ahí.
2. **Si no existe:** descárgalos a la carpeta temporal (el repositorio es público):
   ```bash
   B=https://raw.githubusercontent.com/eslifos/jellyfin-web/feature/cosmic-dark-v12.4/ux-review
   curl -fsSL $B/progreso.md -o /tmp/progreso.md
   curl -fsSL https://api.github.com/repos/eslifos/jellyfin-web/contents/ux-review/informes?ref=feature/cosmic-dark-v12.4
   ```
   y luego el informe que corresponda con `curl -fsSL $B/informes/<archivo>.md`.
3. **Informe:** si el usuario nombró uno ("musica", "tv", "auditoria"), usa el archivo cuyo nombre lo contenga; si no, el más reciente.
4. **Avance de este repositorio:** está en `.claude/progreso-servidor.md`. Si no existe, créalo con una tabla por informe que liste solo las mejoras que tocan el servidor (repositorio `jellyfin`), con las columnas Mejora, Estado y Commit.
5. **Qué ya está hecho:** revisa `git log --oneline -30` por si alguna mejora del servidor ya se hizo y márcala.

## 2. Elegir qué hacer

- Si el usuario nombró una mejora (`MC1`) o una fase, haz esa.
- Si no, toma la primera mejora pendiente del informe que diga `jellyfin` en su repositorio.
- Si un prompt toca servidor y web, haz la parte del servidor: endpoints, datos y tareas programadas. Deja anotado qué necesita la web (nombres de endpoints y forma de la respuesta) para hacerlo después con `/aplicar-mejoras` en `jellyfin-web`.
- Las mejoras solo de web o de la app de TV no se hacen aquí; si son las siguientes, díselo al usuario.

## 3. Hacerla

0. **Lee la matriz de dispositivos** (`ux-review/matriz-dispositivos.md` de `jellyfin-web`, o `curl -fsSL $B/matriz-dispositivos.md`): la fila de la mejora en la sección 6 dice qué comprobar y en qué aparatos.
   - Lo que hace el servidor lo consumen todos los aparatos: celulares, iPhone, tabletas, navegadores, la app de TV y aparatos sin servicios de Google (Fire TV).
   - Por eso las respuestas de la API deben funcionar con todos los clientes: formatos de audio y video según el perfil de cada dispositivo, imágenes al tamaño pedido, y tiempos de respuesta de 1.5 s o menos en bibliotecas grandes.
1. **Lee el prompt completo** del informe y trátalo como la instrucción principal. Si el código cambió desde que se escribió, adáptate al código actual y anota la diferencia.
2. **Sigue el estilo del proyecto:**
   - C# con la configuración de análisis del repositorio (`jellyfin.ruleset`, `.editorconfig`): documentación XML en lo público, `CultureInfo.InvariantCulture` donde corresponda, `async` con `CancellationToken`.
   - Lo de Cosmic va junto a lo existente, por ejemplo `Emby.Server.Implementations/MusicHub/` y `Jellyfin.Api/Controllers/MusicHubController.cs`.
   - Endpoints nuevos bajo rutas que ya usa Cosmic (`/MusicHub/...`, `/Discovery/...`), con `[Authorize]` y documentados para OpenAPI.
3. **Pruebas:** agrega pruebas unitarias para la lógica nueva en el proyecto de `tests/` que corresponda (por ejemplo `Jellyfin.Server.Implementations.Tests`).
4. **Tamaño:** un cambio del tamaño del prompt. Si ves otra cosa, anótala para el usuario.

## 4. Comprobarla

No la des por hecha si algo falla. Si una prueba falla por algo que no tocaste, dilo con la salida.

1. **Compilación y pruebas:**
   ```bash
   dotnet build Jellyfin.sln
   dotnet test Jellyfin.sln --no-build
   ```
   Si `dotnet` no está instalado, dilo y no marques la mejora como hecha.
2. **Tiempos y forma de la API:** con un servidor de prueba que tenga el cambio desplegado (`COSMIC_URL`, `COSMIC_USER`, `COSMIC_PASS`), llama a los endpoints nuevos o cambiados con `curl -w '%{time_total}'`. Mide el tiempo (≤ 1.5 s en la biblioteca real) y muestra un ejemplo de la respuesta.
3. **Verificación por dispositivo:** una vez desplegado, desde `jellyfin-web` corre las áreas de la fila de la matriz. Por ejemplo:
   - `node ux-review/scripts/verificar.cjs --area musica` para radios y mezclas;
   - `--area recorrido` para consultas lentas.

   Las metas deben quedar ✅. Si todavía no está desplegado, di que la verificación queda pendiente y qué áreas correr después.
4. **Clientes diferentes:** si el cambio afecta la reproducción (perfiles, transcodificación, subtítulos, audio), deja la lista de pruebas manuales de la sección 7 para Chrome, Edge, Firefox, Safari en iPhone y la app de TV, porque cada uno reproduce formatos distintos.

## 5. Cerrar

1. **Commit** en la rama actual, con un mensaje en español que diga qué cambia y que mencione la mejora (por ejemplo "Radios infinitas por canción, artista y biblioteca (informe música, MC1)").
2. **Avance:** marca la mejora en `.claude/progreso-servidor.md` con los estados de la sección 8 de la matriz:
   - **"Hecho en simulación":** compila y pasa las pruebas, pero falta desplegar y verificar en los aparatos;
   - **"Hecho":** desplegado y verificado;
   - **"Hecho (falta X)":** solo falta el aparato X;
   - **"Parcial":** falta parte, con el motivo.

   Agrega el hash del commit, en el mismo commit o en uno inmediato.
3. **Push:** sube la rama solo si el usuario lo pidió en esta sesión.
4. **Responde al usuario con:**
   - qué cambió;
   - qué comprobaste y el resultado;
   - lo que necesita la web para usarlo (para pegar en `/aplicar-mejoras` de `jellyfin-web`);
   - recuerda que el servidor hay que recompilarlo y reiniciarlo para ver el cambio;
   - cuál es la siguiente mejora del servidor.

Haz **una mejora por vez** salvo que el usuario pida varias, con un commit por mejora.
