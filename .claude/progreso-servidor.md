# Avance de las mejoras del servidor

Lo actualiza `/aplicar-mejoras` en este repositorio. Los informes están en `eslifos/jellyfin-web` → `ux-review/informes/`, y el avance de la web en `ux-review/progreso.md` de ese repositorio.

## Música (`2026-11-28-musica.md`)

| Mejora | Estado | Commit |
|---|---|---|
| MA4 · Arranque más rápido (parte del servidor: reproducción directa en `/Audio/{id}/universal`) | Parcial (ya reproduce directo; faltan las consultas lentas justo después de abrir la app, de hasta 4 s) | |
| MB1 · Tipos de lanzamiento y versiones (parte del servidor) | Hecho (desplegado; 14,807 álbumes clasificados; tarea "Tipos de lanzamiento") | 5edf47309c, 6001342a7c, 7236cbcd83, d2bd3e68db |
| MB2 · Géneros, artistas invitados y biografías | Hecho (falta: correr "Unificar géneros" o esperar al 3 de diciembre; collages tras el próximo escaneo; sección de la web para /LibraryHealth/MixedArtistAlbums). Desplegado: 5,114 invitados en 10,137 canciones. Biografías: ya se pedían a Last.fm con lang= y Wikipedia de respaldo | 11ba3ac639, 8feb84c653, df79fba777, e7b6c27017 |
| MC1 · Motor de radios | Hecho en simulación (pruebas ✅ con biblioteca de ejemplo; 13–360 ms con 70,000 canciones; desplegado; falta llamarlo desde la web, MC2) | 7ce1d3bbcf |
| MC3 · Mezclas personalizadas (tarea programada y `/MusicHub/Mixes`) | Hecho (desplegado; 5 usuarios en 18 s; la web las muestra en el Inicio) | a0c7f4b570 |
| MC4 · Listas inteligentes (parte del servidor) | Hecho (desplegado; /MusicHub/SmartLists con 4 ejemplos por usuario; se eligen al abrirlas) | 440e06d485 |
| ME2 · Tu año en música (parte del servidor) | Hecho (desplegado; GET /MusicHub/Year, guardado 6 h por usuario; 4 pruebas ✅, 1192 del proyecto ✅) | b831d9d895, eafcfed6a6 |
| ME3 · Radio en vivo (parte del servidor) | Hecho (desplegado; /MusicHub/LiveRadio: búsqueda en radio-browser.info guardada 1 h, favoritas por usuario en live-radio-favorites.json, sonido y logo a través del servidor sin abrir direcciones de la red de la casa; 14 pruebas ✅, 1206 del proyecto ✅) | efdf6e7b9a |
| ME4 · Búsqueda por letra (parte del servidor) | Hecho (desplegado; GET /MusicHub/Lyrics/Search sobre ~7,000 letras guardadas; índice en memoria, se renueva cada 30 min y se prepara 5 min tras arrancar; 12 pruebas ✅, 1220 del proyecto ✅) | 68ed395cd3, dd356d65ee |
| ME5 · «No me gusta» (parte del servidor) | Hecho (desplegado; calificación baja del usuario = fuera de radios, mezclas y listas inteligentes; integración 129 ✅) | 59f1c3d7eb |
| MA4 · Consultas lentas (parte del servidor) | Diagnosticado, sin cambio de código: la base (2.9 GB) vive en el RAID5 /mnt/respaldos compartido con Plex, Sonarr y Radarr; arreglo al 100 %, 48 % de espera de disco y 3.6 GB en swap. El usuario decidió no moverla al SSD. Borrado el respaldo jellyfin.db.antes-releasetype (2.8 GB) | — |
| Error visto en MD2 · Artistas "By <compositor> - <intérpretes>" | Hecho (desplegado; la tarea de artistas invitados los separó al arrancar; 621 pruebas de proveedores ✅) | 976f771416 |
| MD1 · Página de artista (parte del servidor) | Hecho (desplegado; /MusicHub/Artists/{id}/Popular suma las reproducciones de todos; integración 129 ✅) | 762455e831 |
| ME2 · Tu año en música (datos) | Pendiente | |

## TV (`2026-11-26-tv.md`)

| Mejora | Estado | Commit |
|---|---|---|
| P6 · Tráileres que no se descargan (yt-dlp "Requested format is not available") | Hecho (desplegado; tráileres descargándose otra vez) | db6abeb8ed |
| P7 · BackdropTag/LogoTag en las filas (opcional) | Pendiente | |

## Auditoría (`2026-11-25-auditoria.md`)

| Mejora | Estado | Commit |
|---|---|---|
| A4 · Subtítulos con error 504 (extraer al escanear) | Revisar (974b07e2aa "Subtítulos internos como en Plex") | |
| A6 · Consultas lentas (Videos caseros 8.2 s, Actividad, Salud) | Pendiente | |
| M7 · Detección de GPU, respaldos automáticos y limpieza de dispositivos | Pendiente | |
