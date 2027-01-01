# Extensiones de Claupet

Sin extensiones, Claupet funciona igual que siempre. Una extensión es un paquete `.claupet` que puede:

- **ocupar una ranura exclusiva**: voz a texto, texto a voz o el asistente. Al ocuparla, lo que trae
  Claupet para esa ranura (Whisper, Supertonic y la voz de Windows, o `claude -p`) deja de cargarse;
  así no chocan dos modelos;
- **sumar** habilidades (comandos `/…` y eventos), mascotas, voces, estilos de sonido y herramientas MCP
  para los agentes de la Console.

Una habilidad o un proveedor puede estar escrito en cualquier lenguaje. Hay tres formas de correrlo:

| Forma | Qué es | Cómo habla |
|---|---|---|
| `process` | Un programa (del paquete o del sistema: `python`, `node`, `codex`…) | JSON-RPC por stdin/stdout, o texto plano (`protocol: "text"`, solo asistentes) |
| `native` | Una biblioteca con la ABI de C (`.dll`, `.so`, `.dylib`): C, C++, Rust, Go, Zig, .NET NativeAOT… | La ABI de [`claupet.h`](claupet.h), cargada en un proceso aparte |
| `http` | Un servidor | Los formatos de OpenAI (DeepSeek, Ollama, LM Studio, OpenRouter, Groq, vLLM…) o JSON-RPC por HTTP |

Hay ejemplos en [`ejemplos/`](ejemplos): [Python](ejemplos/python), [Node.js](ejemplos/node), [C](ejemplos/c) y un [servidor MCP](ejemplos/mcp).

> **Seguridad.** Un programa o una DLL corre con los permisos de Windows de la persona. Claupet
> controla lo que la extensión le pide a la app (la mascota, los avisos, el micrófono, Claude…), pero no lo
> que el programa hace por su cuenta. Por eso, al instalar, Claupet muestra quién firmó el paquete, los
> permisos y si corre código. Instale solo paquetes de quien confíe.

---

## 1. Ranuras

| Ranura (`provides`) | Exclusiva | Reemplaza a | Necesita `runtime` |
|---|---|---|---|
| `speech-to-text` | Sí | Whisper, en los idiomas que declara (`languages`) | Sí |
| `text-to-speech` | Sí | La voz de Claupet (Supertonic) y la de Windows, en los idiomas que declara (`languages`) | Sí |
| `assistant` | Sí | Claude Code (`claude -p`) en la mascota y la isla | Sí |
| `skill` | No | — | Sí |
| `pet` | No (se elige una mascota) | El chibi, si la persona elige la del paquete | No |
| `voice-style` | No | — | No |
| `sounds` | No (se elige un estilo) | — | No |
| `mcp` | No | — | No (el agente corre el servidor; [sección 11](#11-herramientas-para-los-agentes-mcp)) |
| `agent` | No | — | No (especialistas, experimental; [sección 11](#especialistas-agent)) |

Una extensión puede traer varias cosas a la vez (el ejemplo de Node trae `skill`, `speech-to-text`,
`text-to-speech` y `assistant`). Que la instale no significa que ocupe las ranuras exclusivas: al instalarla
se ofrecen casillas para usarla en cada una, y se cambia después en **Ajustes › Sistema › Extensiones**.
Una extensión que falla **3 veces en 10 minutos** se apaga sola; su ranura vuelve al integrado y se avisa
por qué.

---

## 2. El paquete `.claupet`

Es un ZIP con `manifest.json` en la raíz:

```
mi-extension.claupet
├── manifest.json
├── main.py                  (o bin/…, la DLL, las tiras PNG, los .wav…)
└── _claupet/signature.json  (la firma; la agrega --extension-pack)
```

- Las rutas van con `/`, relativas, sin `..`, sin unidades ni enlaces simbólicos. `_claupet/` está reservado.
- Límites: 5000 archivos, 2 GB por archivo y 4 GB en total, descomprimidos. Un archivo que se
  descomprime más de 200 veces su tamaño se rechaza (bombas ZIP).
- Instalar y actualizar es atómico: lo nuevo se extrae aparte y reemplaza a lo anterior de una vez.
- Se instala en `%APPDATA%\Claupet\extensiones\`:
  - `paquetes\<id>\`: lo instalado, tal cual se firmó, de **solo lectura** para la extensión. Antes de cada
    arranque se comprueba que no haya cambiado; si cambió, la extensión se apaga.
  - `datos\<id>\`: lo que la extensión guarda. También es su carpeta de trabajo y donde queda su registro
    (`registro.log`, lo que escribe en stderr, los últimos 512 KB).
  - `claves.json`: las claves (`secret`) de los ajustes, cifradas con DPAPI para el usuario de Windows.
  - `confianza.json`: los autores aceptados, la clave fijada de cada extensión y las revocaciones.

Se instala soltando el `.claupet` sobre la mascota o la isla, con el botón **Instalar desde archivo
.claupet** de Claupet Console (**Ajustes › Extensiones**) o, si es oficial, desde el catálogo de esa misma
página. En todos los casos la Console muestra antes la revisión (qué es, su firma, sus permisos y sus
ranuras) y se instala solo si se acepta allí.

### Publicarla en el catálogo oficial

Las extensiones oficiales viven en [claupet-extensions](https://github.com/darrenarauz21/claupet-extensions):
cada versión es una Release con su `.claupet` firmado con la clave oficial, y `catalog.json` es el catálogo
firmado que lee la app (una vez por día, con ETag). La app solo muestra un catálogo con firma oficial, rechaza
uno con una secuencia más vieja que el último visto y solo instala lo bajado si su tamaño y su SHA-256
coinciden con el catálogo. El formato y los comandos están en
[`docs/catalog.md`](https://github.com/darrenarauz21/claupet-extensions/blob/main/docs/catalog.md) de ese
repositorio (`--extension-catalog`).

---

## 3. `manifest.json`

```json
{
  "schema": 1,
  "id": "autor.nombre",
  "name": { "es": "Notas", "en": "Notes" },
  "description": { "es": "…", "en": "…" },
  "version": "1.0.0",
  "author": "Su nombre",
  "license": "MIT",
  "homepage": "https://…",
  "claupet": ">=2.3.0",
  "api": 1,
  "provides": ["skill"],
  "runtime": { "type": "process", "program": "python", "args": ["-u", "{package}/main.py"] },
  "commands": [ { "name": "nota", "description": { "es": "Guarda una nota", "en": "Saves a note" } } ],
  "events": ["notice"],
  "permissions": ["pet"],
  "requires": ["pet/say"],
  "settings": [ { "key": "maximo", "type": "number", "label": "Notas que se guardan", "default": 50 } ]
}
```

Se valida entero al instalar y al cargar. Lo que no se entiende en una lista cerrada (ranuras, permisos,
formatos, eventos) rechaza el paquete; las claves desconocidas se ignoran, para que un manifiesto con
campos opcionales nuevos siga sirviendo. Se permiten comentarios y comas finales. Si `claupet` pide una versión
más nueva que la instalada, la revisión dice eso en vez de una lista de cosas desconocidas.

| Campo | Obligatorio | Qué es |
|---|---|---|
| `schema` | Sí | `1`, la versión de este formato |
| `id` | Sí | `autor.nombre`: minúsculas, números y guiones (autor hasta 39 caracteres; nombre hasta 63) |
| `name` | Sí | Hasta 60 caracteres. Un texto o uno por idioma: `{"es": "…", "en": "…"}` |
| `description` | No | Hasta 400 caracteres, igual que `name` |
| `version` | Sí | Versión semántica: `1.0.0`, `1.2.0-beta.1` |
| `author`, `license` | No | Hasta 80 caracteres |
| `homepage` | No | Una dirección `https` |
| `claupet` | No | La versión mínima de Claupet: `>=2.3.0` |
| `api` | No | La versión del protocolo (por defecto `1`) |
| `provides` | Sí | Las ranuras de la [sección 1](#1-ranuras) |
| `runtime` | Si trae `skill` o una ranura exclusiva | Cómo corre (sección 4) |
| `commands` | No | Solo con `skill`: hasta 32, `name` como `^[a-z][a-z0-9-]{0,31}$` y `description` de hasta 120 caracteres |
| `events` | No | Solo con `skill`: `notice`, `toolUse`, `session`, `drop` y `chat` (sección 7) |
| `permissions` | No | Sección 5 |
| `requires` | No | Los métodos de la API (sección 8) sin los que no funciona, hasta 64. Cada uno con su permiso en `permissions`. Si esta versión de Claupet no tiene alguno, no se instala y la revisión dice cuál falta ([Compatibilidad](#compatibilidad-capacidades-y-requires)) |
| `settings` | No | Hasta 32 ajustes (abajo) |
| `voices` | Con `voice-style` | Sección 10 |
| `languages` | No | Solo con `text-to-speech` o `speech-to-text`: los idiomas que dice o entiende, por su código ISO 639-1 (`"es"`, `"zh"`; `"pt-BR"` cuenta como `"pt"`), hasta 64. Sin él, todos ([Varios motores de voz](#varios-motores-de-voz)) |
| `pet` | Con `pet` | Sección 10 |
| `sounds` | Con `sounds` | Sección 10 |
| `mcp` | Con `mcp` | Sección 11 |
| `agents` | Con `agent` | Sección 11 |
| `screen` | No | Solo con `skill`: su pantalla dentro de Claupet Console ([Una pantalla](#una-pantalla-screen)) |

Un texto por idioma se muestra en el idioma de la app; si falta ese idioma, en inglés, y si tampoco está,
el primero.

### Ajustes

```json
{ "key": "apiKey", "type": "secret", "label": { "es": "Clave", "en": "Key" } }
```

| `type` | Se edita como | Notas |
|---|---|---|
| `string` (por defecto) | Texto | |
| `number` | Número | Se guarda con punto decimal |
| `bool` | Casilla | `"true"` o `"false"` |
| `choice` | Lista | Necesita `choices: ["a", "b"]` |
| `secret` | Clave oculta | Cifrada con DPAPI; nunca va en `settings.json` ni tiene `default` |

`key` sigue el patrón `^[a-zA-Z][a-zA-Z0-9_]{0,31}$`. La extensión recibe los valores **como texto** (o
`null`), con las claves incluidas, en `initialize` y en `settings/changed`. Si una extensión tiene un ajuste
llamado `model`, ese es el modelo que se usa (en vez de `runtime.model`).

### Una pantalla (`screen`)

Una habilidad puede traer una pantalla propia. Sale en el box **Extensiones** de Claupet Console (el botón de debajo de
Ajustes), se puede fijar en la barra de la izquierda y se abre en el espacio principal.

```json
"screen": {
  "page": "ui/index.html",
  "icon": "M4,6 H20 M4,12 H20 M4,18 H12",
  "color": "#2B3A63",
  "iconColor": "#B9CCFF"
}
```

| Campo | Obligatorio | Qué es |
|---|---|---|
| `page` | Sí | Un `.html` del paquete, de hasta 4 MB, con sus estilos y su código adentro: no puede cargar otros archivos ni salir a internet |
| `icon` | No | Los trazos de un ícono de 24×24 (los datos de un `path` de SVG, hasta 4000 caracteres). Se dibuja sin relleno |
| `color`, `iconColor` | No | El fondo y el ícono de su teja, en `#RRGGBB` |

La cabecera (el nombre, fijar y ajustes) la pone Claupet. La página recibe:

- `claupet.call(método, params, opciones)`: le pide algo a la extensión, que lo atiende en `screen/request`. Devuelve una
  promesa con su respuesta; si la extensión contesta con un error, se rechaza con su mensaje. Con `{ wait: true }` espera
  hasta 10 minutos: para lo que depende de la persona, como `files/pick`.
- `claupet.language` y `claupet.dark`: el idioma de la app y si el tema es oscuro. Al cambiarlos, la página se vuelve a cargar.
- Los colores y la letra del tema, como variables de CSS: `--claupet-window`, `--claupet-surface` (el fondo de la
  pantalla), `--claupet-raised`, `--claupet-pill`, `--claupet-line`, `--claupet-text`, `--claupet-secondary`,
  `--claupet-tertiary`, `--claupet-accent`, `--claupet-on-accent`, `--claupet-ok`, `--claupet-warn`, `--claupet-danger` y
  `--claupet-font`.

```html
<!doctype html>
<html><head><meta charset="utf-8">
<style>body { margin: 0; padding: 20px; font: 14px var(--claupet-font); color: var(--claupet-text); background: var(--claupet-surface) }</style>
</head><body><p id="total"></p>
<script>claupet.call("contar").then((r) => { document.getElementById("total").textContent = r.total; });</script>
</body></html>
```

Si la extensión se cierra o no contesta a tiempo, Claupet lo dice en lugar de la página y ofrece reabrirla. Un Claupet
anterior a la 2.8.5 ignora `screen`: la extensión funciona igual, sin pantalla.

---

## 4. `runtime`

### `process`: un programa

```json
{ "type": "process", "program": "python", "args": ["-u", "{package}/main.py"] }
{ "type": "process", "command": { "win-x64": "bin/notas.exe", "linux-x64": "bin/notas" } }
```

- `program` es un programa del sistema, **solo el nombre** (`python`, `node`, `codex`); se busca en el PATH
  como lo haría la consola. `command` es un archivo del paquete: una ruta, o una por plataforma
  (`win-x64`, `win-x86`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64` o `any`). Lleva uno
  de los dos, no ambos. En Windows, un `.cmd` o `.bat` corre con `cmd.exe`.
- En `args`, `{package}` es la carpeta del paquete y `{data}` la de sus datos.
- Corre en `datos\<id>\`, con estas variables de entorno: `CLAUPET_API` (`1`), `CLAUPET_EXTENSION_ID`,
  `CLAUPET_PACKAGE`, `CLAUPET_DATA`, `CLAUPET_LANGUAGE` y, si la API local está encendida, `CLAUPET_API_URL` y
  `CLAUPET_API_TOKEN`. No hereda `ANTHROPIC_API_KEY` ni las variables de Claude Code. Si Windows tiene un
  proxy, recibe `HTTPS_PROXY`.
- En Windows corre en un *Job* que la cierra si Claupet termina, aunque sea de golpe: un programa de una
  extensión nunca queda corriendo solo.
- stdout es del protocolo. Lo que se escriba en **stderr** queda en `registro.log`, que se lee como UTF-8.
- Arranca la primera vez que hace falta, no al abrir la app, salvo las habilidades que escuchan eventos.

> En Windows, `python` puede ser el alias de Microsoft Store, que no corre nada si Python no se instaló
> desde la tienda. Si su extensión es para Windows, considere `py` (el lanzador de python.org) o traer su
> propio ejecutable en `command`.

#### `protocol: "text"`: un asistente de consola

Para usar como asistente un programa de consola cualquiera (`codex exec`, `ollama run`, `llm`…), sin
escribir código:

```json
{
  "provides": ["assistant"],
  "runtime": { "type": "process", "protocol": "text", "program": "ollama", "args": ["run", "{model}"], "model": "llama3.2" }
}
```

Con `codex exec`, la respuesta puede salir de un archivo: `"args": ["exec", "-o", "{output}", …]`.
Revise las opciones de su versión de Codex para que lea la pregunta por stdin.

Por cada pregunta se corre una vez. Claupet escribe la conversación por stdin: primero las instrucciones,
luego cada turno como `Persona: …` y `Tú: …` y, al final, `Tú:`. En inglés son `Person:` y `You:`. Lee la
respuesta de stdout mientras llega. Si
los argumentos nombran `{output}`, la respuesta es lo que el programa deja en ese archivo. `{model}` es el
modelo elegido. Tiene 5 minutos; un código de salida distinto de 0 es un error, con la última línea de
stderr.

### `native`: una DLL con la ABI de C

```json
{ "type": "native", "library": { "win-x64": "bin/eco.dll", "win-arm64": "bin/eco-arm64.dll" }, "threading": "single" }
```

Claupet **no** carga la biblioteca en su proceso: arranca otra vez su propio ejecutable con
`--extension-host <dll>`, que la carga y la traduce a JSON-RPC. Si la DLL se cuelga o revienta, cae ese
proceso y Claupet sigue. Por eso la DLL debe ser **de la misma arquitectura que Claupet** (x64 o arm64):
una DLL x86 se rechaza con un mensaje que lo dice.

La ABI completa está en [`claupet.h`](claupet.h). En resumen:

```c
int32_t claupet_api_version(void);                 /* devuelve 1 */
int32_t claupet_init(const claupet_host* host);    /* 0: lista */
int32_t claupet_call(int64_t id, const char* method, const char* params_json, char** result_json);
void    claupet_free(char* p);
void    claupet_cancel(int64_t id);                /* opcional */
void    claupet_shutdown(void);
```

Los métodos y sus parámetros son los mismos de JSON-RPC (sección 6). `host->call` le pide algo a Claupet
(la API de la sección 8) y `host->notify` manda notificaciones, como `$/progress`. Con `"threading": "single"`
Claupet no llama a `claupet_call` desde dos hilos a la vez; con `"multi"` (por defecto), sí.

### `http`: un servidor

```json
{
  "provides": ["assistant"],
  "runtime": { "type": "http", "format": "openai-chat", "url": "https://api.deepseek.com/v1",
               "model": "deepseek-chat", "auth": "bearer", "authSetting": "apiKey" },
  "permissions": ["network:api.deepseek.com"],
  "settings": [ { "key": "apiKey", "type": "secret", "label": "Clave de DeepSeek" } ]
}
```

| `format` | Ranura | Lo que se llama |
|---|---|---|
| `openai-chat` | `assistant` | `POST {url}/chat/completions` con `stream: true` (SSE); también acepta la respuesta entera en JSON |
| `openai-transcription` | `speech-to-text` | `POST {url}/audio/transcriptions`, multipart con el WAV (16 kHz, mono) y `response_format: json` |
| `openai-speech` | `text-to-speech` (y `voice-style`) | `POST {url}/audio/speech` con `response_format: wav`; la voz sale del ajuste `voice` |
| `claupet-rpc` | Cualquiera | `POST {url}` con un mensaje JSON-RPC por pedido (sección 6), sin avances: solo cuenta la respuesta final. El servidor no puede llamar a la API de Claupet |

- `url` es `https`; `http` se acepta solo para este equipo (`localhost`, `127.0.0.1`), como Ollama o LM
  Studio. Fuera de este equipo, el host debe estar en `permissions` (`network:api.deepseek.com`,
  `network:*.groq.com` o `network`, que permite cualquier host).
- La dirección puede venir de un ajuste: `"url": "{setting:baseUrl}"` o `"https://{setting:region}.api.com"`.
  Con un valor nuevo se vuelve a comprobar el destino: https y un host declarado.
- `auth`: `none`, `bearer` (`Authorization: Bearer <clave>`) o `header:<Nombre>` (por ejemplo
  `header:x-api-key`). La clave sale del ajuste `secret` que nombra `authSetting`.

Un modelo local con Ollama:

```json
{
  "schema": 1, "id": "ejemplo.ollama", "name": "Ollama", "version": "1.0.0", "provides": ["assistant"],
  "runtime": { "type": "http", "format": "openai-chat", "url": "{setting:baseUrl}" },
  "settings": [
    { "key": "baseUrl", "type": "string", "label": "Dirección", "default": "http://localhost:11434/v1" },
    { "key": "model", "type": "string", "label": "Modelo", "default": "llama3.2" }
  ],
  "permissions": ["network"]
}
```

---

## 5. Permisos

| Permiso | Para qué | Lo hace cumplir Claupet |
|---|---|---|
| `pet` | `pet/animate`, `pet/say` | Sí |
| `notices` | `notice/show` | Sí |
| `island` | `island/card`, `island/choose`, `island/ask` | Sí |
| `voice` | `voice/speak`, `voice/stop`, `voice/voices`, `voice/synthesize`, `audio/play`, `audio/stop` | Sí |
| `microphone` | `voice/listen`, `audio/subscribe` con `source: "microphone"` | Sí |
| `audio:system` | `audio/subscribe` con `source: "system"` (lo que suena en el equipo) | Sí |
| `claude` | `claude/ask` (gasta del uso de la persona) | Sí |
| `assistant` | `assistant/ask` (como diga **Ajustes › Respuestas**; si responde la nube, gasta del uso de la persona) | Sí |
| `sessions` | `sessions/list` y los eventos `session` y `toolUse` | Sí |
| `clipboard` | `clipboard/read`, `clipboard/write` | Sí |
| `network`, `network:<host>` | Conectarse a internet, o a ese host (`*.dominio` vale) | Solo en `http`; en un programa, se declara y se muestra |
| `files:<ruta>` | Usar archivos en esa ruta | Se declara y se muestra |

Un método sin su permiso responde el error `-32001`. Si una actualización pide permisos nuevos, se
muestran al instalarla. `voice/transcribe` y `files/pick` no piden permiso: el primero solo lee archivos que la
extensión ya tiene, y en el segundo elige la persona.

---

## 6. JSON-RPC

Es JSON-RPC 2.0 en UTF-8. Por stdio, cada mensaje lleva el encabezado `Content-Length`, como en LSP:

```
Content-Length: 52\r\n
\r\n
{"jsonrpc":"2.0","id":1,"method":"shutdown","params":{}}
```

Un mensaje puede pesar hasta 64 MB. Los dos lados piden y responden a la vez: mientras atiende un pedido
de Claupet, la extensión puede pedirle algo a Claupet y esperar su respuesta (los ejemplos muestran cómo).

### Lo que Claupet le pide a la extensión

| Método | Cuándo | `params` | Respuesta | Tiempo |
|---|---|---|---|---|
| `initialize` | Al arrancar | `claupetApi`, `claupet` (versión), `language`, `platform`, `extension {id, version, packageFolder, dataFolder}`, `permissions` (los concedidos), `settings`, `capabilities` ([Compatibilidad](#compatibilidad-capacidades-y-requires)) | Un objeto (puede ir vacío) | 20 s |
| `shutdown` | Al detenerla | `{}` | `null` | 3 s |
| `exit` (notificación) | Después de `shutdown` | — | Terminar el proceso. A los 3 s, Claupet lo cierra | — |
| `settings/changed` (notificación) | La persona cambió un ajuste | Los ajustes, como en `initialize` | — | — |
| `skill/command` | La persona escribió `/comando texto` | `command`, `text`, `language` | `{"reply": "…"}` | 5 min |
| `skill/event` (notificación) | Un evento que escucha (sección 7) | `event`, `data` | — | — |
| `screen/request` | Su pantalla pidió algo con `claupet.call` ([Una pantalla](#una-pantalla-screen)) | `method`, `params`, `language` | Lo que quiera devolverle a la página | 30 s, o 10 min con `wait` |
| `speechToText/transcribe` | Pasar la voz a texto | `audio` (PCM de 16 bits, mono, en base64), `sampleRate` (16000), `language` | `{"text": "…"}` | 2 min |
| `textToSpeech/synthesize` | Leer en voz alta | `text`, `voice` (o `null`), `language`, `stream: true` | `{}`, o `{"audio", "sampleRate"}` con lo que no mandó por avances | 5 min |
| `assistant/respond` | Una pregunta a la mascota o la isla | `system`, `messages [{role: "user"/"assistant", text}]` (los últimos 8 turnos; la pregunta va al final), `model`, `language`, `stream: true` | `{"text": "…", "model": "…"}` | 5 min |

**Avances.** Durante un pedido, la extensión manda `$/progress` con `{"id": <id del pedido>, "value": …}`:

- `skill/command` y `assistant/respond`: `{"text": "trozo"}`. Se muestra mientras llega; la respuesta final
  lo reemplaza (en `assistant/respond`, si la respuesta no trae `text`, vale lo que llegó en trozos).
- `textToSpeech/synthesize`: `{"audio": "<PCM de 16 bits, mono, en base64>", "sampleRate": 22050}`. Suena
  en cuanto llega cada trozo (entre 8000 y 192000 Hz).

**Cancelar.** Si la persona cancela o se acaba el tiempo, Claupet manda `$/cancelRequest {"id"}` y deja de
esperar. La extensión puede dejar de trabajar en ese pedido.

**Errores.** Un error de JSON-RPC (`{"code", "message"}`) se le muestra a la persona con su mensaje. Los
códigos: `-32700` JSON inválido, `-32600` pedido inválido, `-32601` método desconocido, `-32602`
parámetros inválidos, `-32603` error interno, `-32800` cancelado, `-32001` sin permiso, `-32002` conexión
cerrada y `-32003` tiempo agotado.

Una habilidad responde a los comandos que declaró en `commands`. Si dos habilidades declaran el mismo
comando, lo atiende la primera y Ajustes avisa del choque.

---

## 7. Eventos

Una habilidad que declara `events` arranca al abrir la app y recibe `skill/event {event, data}`:

| `event` | Permiso | `data` |
|---|---|---|
| `notice` | — | `kind` (`done`, `question`, `permission`, `failed`, `retrying`, `closed`, `usagehigh`, `usagecritical`, `usagereset`, `expired`, `reminder`, `extension`, `alertinfo`, `alertwarning`, `alerturgent`), `title`, `text`, `session` |
| `session` | `sessions` | La sesión que cambió de estado, como en `sessions/list` |
| `toolUse` | `sessions` | `session`, `title`, `action` (lo que está haciendo la sesión) |
| `drop` | — | `file` (la ruta), `where` (`pet` o `island`): un archivo soltado que no es un `.claupet` |
| `chat` | — | `from` (`person` o `claupet`), `text`: cada mensaje del chat de la mascota y la isla |

Sin el permiso `sessions`, los eventos `session` y `toolUse` no se mandan. `drop` y `chat` no piden permiso,
pero se muestran al instalar («Se entera de…»).

---

## 8. La API del anfitrión: lo que la extensión le pide a Claupet

Por el mismo canal (o `host->call` en una DLL, o la API local de la sección 9). La columna «API local» dice si un
programa con un token también puede pedirlo; lo que no, es solo para extensiones (necesita su carpeta, su canal o los
archivos que eligió la persona) y por la API local responde `-32601`.

| Método | Permiso | API local | `params` | Respuesta |
|---|---|---|---|---|
| `host/info` | — | Sí | — | `claupet`, `language`, `platform`, `permissions`, `capabilities` |
| `settings/get` | — | No | — | Sus ajustes |
| `settings/set` | — | No | `key`, `value` (texto, número, booleano o `null`) | `null` |
| `log` (también como notificación) | — | No | `message` (hasta 2000 caracteres) | `null` |
| `pet/animate` | `pet` | Sí | `move`, `ms` (100 a 60000) | `null` |
| `pet/say` | `pet` | Sí | `text` (hasta 300) | `null` |
| `notice/show` | `notices` | Sí | `title` (hasta 80), `text` (hasta 300) | `null` |
| `island/card` | `island` | Sí | `title` (hasta 80), `text` (hasta 4000) | `null` |
| `island/choose` | `island` | Sí | `title` (hasta 80), `text` (hasta 1000), `options` (de 1 a 6: textos o `{id, label}`), `default` | `{"choice"}`: el `id` elegido, o `null` |
| `island/ask` | `island` | Sí | `title` (hasta 80), `text` (hasta 1000), `placeholder` (hasta 80), `value`, `secret`, `accept` y `cancel` (hasta 30) | `{"text"}`: lo escrito, o `null` |
| `voice/speak` | `voice` | Sí | `text` (hasta 4000), `voice`, `language` | `null`, cuando termina de hablar (o lo cortan) |
| `voice/stop` | `voice` | Sí | — | `{"stopped"}` |
| `voice/voices` | `voice` | Sí | — | `{"voices": [{id, name}], "current", "languages", "synthesize", "listen"}` |
| `voice/synthesize` | `voice` | No | `text` (hasta 4000), `voice`, `language`, `name` | `{"path", "seconds", "language"}` |
| `voice/listen` | `microphone` | No | `seconds` (1 a 60, 15 de entrada), `silenceMs` (300 a 5000, 1200 de entrada), `language` | `{"text", "seconds", "language"}` |
| `voice/transcribe` | — | No | `path` (un WAV de hasta 5 minutos), `language` | `{"text", "seconds", "language"}` |
| `audio/play` | `voice` | No | `path` (un WAV de hasta 10 minutos) | `{"seconds", "stopped"}`, cuando termina de sonar (o lo cortan) |
| `audio/stop` | `voice` | No | — | `{"stopped"}` |
| `audio/subscribe` | `microphone` o `audio:system` | No | `source`: `microphone` o `system` | `{"subscription"}` |
| `audio/unsubscribe` | — | No | `subscription` | `null` |
| `files/pick` | — | No | `title` (hasta 80), `filters` (hasta 8: `{name, extensions}`), `multiple` | `{"files": [rutas]}`: vacía si no eligió |
| `claude/ask` | `claude` | Sí | `prompt` (hasta 20000), `model` | `{"text"}` |
| `assistant/ask` | `assistant` | Sí | `prompt` (hasta 20000) | `{"text", "engine", "model", "action"}` |
| `sessions/list` | `sessions` | Sí | — | `[{id, title, state, folder, account, model, action, awaitingAnswer, startedAt}]` |
| `clipboard/read` | `clipboard` | Sí | — | `{"text"}` |
| `clipboard/write` | `clipboard` | Sí | `text` (hasta 100000) | `null` |

- `pet/animate`: `move` es un gesto: `idle`, `dance`, `wave`, `cheer`, `think`, `dizzy`, `sleep`,
  `maracas`, `pout`, `sulk`, `fury`, `calm`, `listen`, `talk`, `read`, `search`, `edit`, `run`, `web`,
  `agent`, `ponder`, `tool` o `built`.
- `notice/show` respeta los ajustes de avisos y sonido de la persona. El aviso dice de qué extensión viene.
- `claude/ask` corre `claude -p` con la cuenta de la persona, sin herramientas, sin servidores MCP
  (`--safe-mode`) y sin guardar la sesión, con un límite de 3 minutos.
- `state` de una sesión: `working`, `waiting`, `failed`, `done` o `idle`.
- **Audio.** Tras `audio/subscribe`, llegan notificaciones `audio/chunk` con `subscription`, `source`,
  `sampleRate` (16000) y `audio`: PCM de 16 bits, mono, en base64, en trozos de 100 ms. Con `system` se
  captura lo que suena en el equipo (WASAPI loopback) y, si no suena nada, llega silencio. Mientras una
  extensión escucha, Claupet lo avisa. La suscripción termina con `audio/unsubscribe` o al detener la
  extensión.

- **Voz e idiomas.** `language` es uno de los 31 idiomas de la voz de Claupet (Supertonic 3), por su código ISO 639-1:
  `en`, `es`, `fr`, `de`, `it`, `pt`, `nl`, `ja`, `ko`, `ar`, `hi`, `ru`, `uk`, `pl`, `cs`, `sk`, `sl`, `hr`, `bg`, `ro`,
  `hu`, `el`, `tr`, `vi`, `id`, `da`, `sv`, `fi`, `et`, `lt` y `lv` (`pt-BR` vale como `pt`). Sin él, el de la app;
  otro responde `-32602`. Whisper entiende los mismos.
- `voice/synthesize` dice el texto con la voz de Claupet (o la de la extensión de texto a voz) sin que suene, y lo
  guarda como WAV de 16 bits en `audio/` de la carpeta de datos de la extensión, con `name` (letras, cifras, `-`,
  `_`; sin él, la fecha y la hora). Necesita la voz de Claupet descargada.
- `voice/listen` escucha el micrófono hasta que la persona se calla (`silenceMs` después de hablar), hasta `seconds`,
  o 8 s sin que empiece a hablar, y lo pasa a texto con Whisper (o con la extensión de voz a texto) en `language`.
  Sin voz, `text` llega vacío. Claupet avisa que está escuchando. Necesita el modelo de Whisper descargado.

- **Detener.** `voice/stop` corta lo que la misma extensión (o el mismo token) está diciendo con `voice/speak`, y
  `audio/stop` lo que hace sonar con `audio/play`; el pedido cortado responde enseguida (`audio/play`, con `"stopped":
  true`). `stopped` dice si había algo que cortar. Lo que piden otros no se corta, pero la voz es una sola: decir algo o
  hacer sonar un audio corta lo que estuviera sonando antes.
- `voice/voices`: `voices` son las de Claupet y las de los paquetes `voice-style` encendidos (su `id` es lo que va en
  `voice`); `current`, la elegida en Ajustes; `synthesize` y `listen` dicen si ahora pueden andar `voice/synthesize` y
  `voice/listen` o `voice/transcribe` (la voz de Claupet y Whisper descargados, o una extensión en esa ranura).
- **Archivos.** `audio/play` y `voice/transcribe` reciben `path`, relativo a su carpeta de datos o completo: un archivo
  de su carpeta de datos, de su paquete o uno que la persona eligió con `files/pick` (vale hasta que la extensión se
  detiene). Otro responde `-32001`; un enlace, también. El WAV puede ser PCM de 8, 16, 24 o 32 bits o flotante de 32, de
  1 a 8 canales y de 8 a 192 kHz. `voice/transcribe` lo pasa a texto como `voice/listen`, sin el micrófono.
- **Preguntas que esperan.** `island/choose` e `island/ask` muestran una tarjeta en la isla, con el nombre de la
  extensión, y responden cuando la persona elige o escribe; `null` si la descarta, si otra pregunta la reemplaza o a los
  10 minutos. Con la isla apagada, preguntan en una ventana. En `options`, un texto vale como `id` y como botón.
  En `island/ask`, `secret: true` oculta lo que se escribe (un PIN, una contraseña), y `accept` y `cancel` cambian lo que
  dicen los botones («Enviar» y «Cancelar» de entrada). Una versión de Claupet que no los conoce los ignora.
- `files/pick` abre el diálogo del sistema para elegir archivos, con el nombre de la extensión en el título. Las
  `extensions` de cada filtro van sin punto (`["txt", "md"]`); con `multiple`, hasta 20 archivos.
- `assistant/ask` responde como la mascota, repartido según **Ajustes › Respuestas** (sin IA, el modelo local o la
  nube), pero sin la conversación, sin el contexto de las sesiones y sin la ubicación del equipo. `engine` es `none`,
  `local` o `cloud`. Si la pregunta es una acción de la app (abrir algo, una nota), Claupet no la hace: `action` dice
  cuál y `text` puede llegar vacío.

### Compatibilidad: capacidades y `requires`

Una extensión no tiene que adivinar qué sabe hacer la app por su número de versión. `initialize` y `host/info` traen
`capabilities`:

```json
"capabilities": {
  "methods": ["host/info", "settings/get", "voice/speak", "voice/listen", "island/choose", "…"],
  "languages": ["en", "ko", "ja", "es", "…"],
  "events": ["notice", "toolUse", "session", "drop", "chat"]
}
```

- `methods`: los métodos de esta sección que puede pedir (por la API local, sin los que son solo para extensiones).
  `languages`: los idiomas de la voz. `events`: los de la sección 7.
- Lo que es opcional se mira ahí: si falta `voice/listen`, la extensión puede ofrecer escribir en vez de hablar.
- Lo imprescindible va en `requires` del manifiesto (sección 3). Si esta versión de Claupet no tiene alguno de esos
  métodos, no se instala y la revisión dice cuáles faltan, aunque el autor no haya subido `claupet`.
- Un método que la app no tiene responde `-32601`. Los métodos nuevos se suman a esta tabla sin cambiar los que ya
  están; por eso `api` sigue en `1`.

---

## 9. La API local

Otros programas del equipo (un script, una macro, Stream Deck…) pueden pedirle cosas a Claupet con los
mismos métodos de la sección 8. Está **apagada por defecto**: se enciende en Claupet Console
(**Ajustes › Extensiones › Ranuras y API local**), donde también se crean los tokens, cada uno con sus permisos.

```
POST http://127.0.0.1:47615/v1/rpc
Authorization: Bearer cpt_…
Content-Type: application/json

{"jsonrpc":"2.0","id":1,"method":"pet/say","params":{"text":"¡Terminó la compilación!"}}
```

```powershell
$token = "cpt_…"
Invoke-RestMethod http://127.0.0.1:47615/v1/rpc -Method Post -ContentType application/json `
  -Headers @{ Authorization = "Bearer $token" } `
  -Body '{"jsonrpc":"2.0","id":1,"method":"pet/say","params":{"text":"Hola"}}'
```

- Solo escucha en `127.0.0.1`. Rechaza los pedidos con `Origin` (los navegadores siempre lo mandan) y
  los de un `Host` que no sea este equipo (contra el DNS rebinding), y exige `Content-Type:
  application/json`. Una página web no puede usarla.
- El token se muestra una sola vez; se guarda su hash. Se revoca en la misma ventana.
- Una extensión que corre recibe su propio token en `CLAUPET_API_TOKEN` (con sus permisos). Cambia en
  cada arranque.
- Respuestas: `401` sin token válido, `403` desde un navegador o con otro `Host`, `404` otra ruta, `413`
  más de 1 MB, `415` otro `Content-Type`, `429` más de 20 pedidos por segundo.

---

## 10. Paquetes de datos: mascotas, voces y sonidos

No llevan `runtime`. Se verifican una vez por sesión antes de usarse; si sus archivos cambiaron, se
apagan.

### Mascota

```json
{
  "provides": ["pet"],
  "pet": {
    "name": { "es": "Gatito", "en": "Kitty" },
    "width": 32, "height": 40,
    "animations": {
      "idle":  { "file": "pet/idle.png",  "ms": 250 },
      "dance": { "file": "pet/dance.png", "ms": 120 },
      "talk":  { "file": "pet/talk.png" }
    }
  }
}
```

- Cada animación es una **tira PNG** horizontal de cuadros de `width` × `height` (de 8 a 128 pixeles): el
  alto de la tira es `height` y el ancho, un múltiplo de `width`. `ms` es lo que dura cada cuadro (de 30 a
  5000; por defecto 200).
- `idle` es obligatoria. Las demás se llaman como los gestos de `pet/animate` y los que hace Claupet sola:
  además de los de la sección 8, `hear`, `catch`, `carry`, `carryLeft`, `carryRight`, `throw`, `walkLeft` y
  `walkRight`. La que falte se reemplaza por `idle`.
- PNG de 8 bits por canal, sin entrelazado (escala de grises, RGB, paleta, con o sin alfa). Un pixel con
  alfa menor a 128 es transparente: la ventana de la mascota no tiene medias transparencias.
- Se muestra al mismo alto en pantalla que el chibi, según el tamaño elegido. Se elige en **Ajustes ›
  Apariencia › Mascota**.

### Voces

```json
{
  "provides": ["voice-style"],
  "voices": [ { "id": "abuela", "name": { "es": "Abuela", "en": "Grandma" }, "file": "voces/abuela.json", "language": "es" } ]
}
```

`file` es un estilo de voz de **Supertonic** (el JSON del mismo formato que sus `voice_styles`). Se elige en
**Ajustes › Asistente › Voz** y habla con el modelo de Claupet (hay que tenerlo descargado). Con un
`text-to-speech` de una extensión ocupando la ranura, la voz la elige esa extensión. Con `openai-speech`,
`voice-style` puede ir junto a `text-to-speech`.

### Varios motores de voz

Una extensión de `text-to-speech` o `speech-to-text` puede decir qué idiomas maneja:

```json
{
  "provides": ["text-to-speech", "speech-to-text"],
  "languages": ["zh"],
  "runtime": { "type": "process", "program": "python", "args": ["{package}/voz.py"] }
}
```

Claupet reparte cada frase por su idioma:

- **Para hablar**: primero la extensión elegida en la ranura, si dice ese idioma. Si no, la voz de Claupet
  (Supertonic) si lo habla. Si tampoco, otra extensión encendida que lo declare en `languages`, en el orden en
  que se instalaron. Al final, la voz del sistema.
- **Para escuchar**: la extensión elegida, si entiende ese idioma. Si no, Whisper, que entiende todos.
- Una extensión **sin** `languages` dice o entiende todos: ocupa la ranura entera, como antes.

Así, una voz para chino puede convivir con la de Claupet: el chino lo dice la extensión y el español sigue con
Supertonic. Los idiomas que declaran las extensiones de texto a voz encendidas se suman a `capabilities.languages`
y a `voice/voices`, y `voice/speak` los acepta. Una versión de Claupet anterior a esto no lee `languages`: usa la
extensión en todos los idiomas.

### Sonidos

```json
{ "provides": ["sounds"], "sounds": { "terminado": "s/fin.wav", "pregunta": "s/pregunta.wav", "fallo": "s/fallo.wav" } }
```

Los nombres son los de los avisos: `terminado`, `pregunta`, `permiso`, `fallo`, `uso` y `aviso`. Archivos
`.wav`; el que falte suena con el estilo clásico. Se elige en **Ajustes › Avisos › Estilo de sonido**. Los sonidos propios de
la persona (la carpeta `propios`) siguen teniendo prioridad.

---

## 11. Herramientas para los agentes (MCP)

La ranura `mcp` trae servidores [MCP](https://modelcontextprotocol.io). Claupet los suma a su propio servidor
(el del canvas) en cada agente que abre la Console: Claude Code (`--mcp-config`), Codex (`-c mcp_servers…`) y
los agentes ACP: Gemini CLI, Copilot CLI y OpenCode (`session/new`). No lleva `runtime`: el agente arranca el
servidor y habla con él, no Claupet. Así, cualquier servidor MCP que ya exista se instala soltando un `.claupet`.

```json
{
  "provides": ["mcp"],
  "permissions": ["network:api.example.com"],
  "settings": [ { "key": "token", "type": "secret", "label": "Token" } ],
  "mcp": {
    "notas":  { "type": "stdio", "program": "node", "args": ["{package}/server.js"] },
    "remoto": { "type": "http", "url": "https://api.example.com/mcp", "headers": { "Authorization": "Bearer {setting:token}" } }
  }
}
```

| Campo | Qué es |
|---|---|
| nombre (la clave) | `^[a-z][a-z0-9_-]{0,31}$`; no puede empezar con `claupet`. Hasta 8 por extensión |
| `type` | `stdio` (un programa) o `http` (Streamable HTTP). Si falta, `http` cuando hay `url` |
| `command` | Solo `stdio`: un archivo del paquete (o uno por plataforma, como en `runtime`) |
| `program` | Solo `stdio`: un programa del sistema por su nombre (`node`, `python`, `uvx`…). Uno de los dos con `command` |
| `args`, `env` | Solo `stdio`. Al proceso se le suman `CLAUPET_EXTENSION_ID`, `CLAUPET_PACKAGE`, `CLAUPET_DATA`, `CLAUPET_LANGUAGE` y, con el permiso `voice`, `CLAUPET_EXE` |
| `url`, `headers` | Solo `http`. https (o http en este equipo), a un host declarado en `permissions` |

En `args`, `env`, `url` y `headers` van `{package}`, `{data}` y `{setting:clave}`. Una clave (un ajuste
`secret`) solo puede ir en `env` o `headers`, nunca en la dirección ni en los argumentos.

- El paquete se verifica la primera vez que se usa en la sesión; si sus archivos cambiaron, se apaga.
- Si dos extensiones traen un servidor con el mismo nombre, queda el de la que se instaló primero.
- Un servidor que no se puede armar (falta su programa, la dirección no es válida) se salta y queda en el
  registro de errores; los demás siguen.
- Los agentes piden permiso antes de usar herramientas de una extensión, como con cualquier MCP.
  Las marcadas `readOnlyHint` pueden ir sin preguntar, según el agente.
- Las claves se escriben en el archivo de configuración que lee Claude Code, en la carpeta de datos de la
  persona (`%APPDATA%\Claupet\Canvas\mcp`).
- A Codex no se le da un servidor con comillas, saltos de línea o `& % ^ | < >` en sus valores, porque cmd.exe
  los rompería; los demás agentes sí lo reciben. A un agente ACP se le dan los servidores `http` solo si dice
  que los acepta (`mcpCapabilities.http`).
- En Windows, `npx` es un `.cmd`: para un paquete de npm, use `"program": "node"` con la ruta al script del
  paquete, o tráigalo dentro del `.claupet`.

### Cómo se ven sus herramientas en la Terminal

Cada paso de una herramienta de la extensión se ve con el nombre de la extensión y el de la herramienta, sus datos
como etiquetas y lo que tardó. La primera vez que aparece un paso de su servidor, Claupet lo abre por su cuenta
(como lo abre el agente: el mismo programa, los mismos argumentos y el mismo entorno, con sus ajustes), le pregunta
sus herramientas (`initialize` y `tools/list`, siguiendo `nextCursor`, sin llamar ninguna) y lo cierra. Lo que
contesta se guarda hasta la próxima versión de la extensión o el próximo cambio de idioma; si no contesta en 20
segundos, no se guarda nada y se vuelve a intentar a los 10 minutos. Por eso el servidor no debe hacer nada al
arrancar más que esperar pedidos. Solo se abre a los servidores `stdio`; los `http` se ven con el nombre de la
herramienta en palabras.

- El nombre sale del `title` de la herramienta (o de `annotations.title`). Si no tiene, del comienzo de su
  `description` hasta el primer punto, coma, paréntesis o dos puntos, si queda corto («Genera la voz (audio/…)» →
  «Genera la voz»). Si no, de su nombre en palabras (`voice_generate` → «Voice generate»).
- Escriba el `title` como una acción corta («Generar la voz»), en el idioma de `CLAUPET_LANGUAGE`.
- Los datos del pedido van primero los que dicen sobre qué trabaja (`title`, `name`, `project`, `scene`, `path`,
  `id`…). No se muestran los que parecen claves: nombres con `token`, `secret`, `password`, `pwd` o `apiKey`, ni
  valores con forma de token; en una dirección o una cadena de conexión, la clave se reemplaza por `•••`.

### Narrar con la voz de Claupet

Un servidor MCP con el permiso `voice` recibe en `CLAUPET_EXE` la ruta de Claupet. Con ella puede narrar textos
largos con la voz de Claupet, sin la bandeja abierta ni la API local:

```
"%CLAUPET_EXE%" --narrate trabajos.json
```

```json
{
  "voice": "F4",
  "language": "es",
  "jobs": [
    { "text": "Primera escena.

Segunda escena.", "out": "C:/proyecto/audio/intro.wav" }
  ]
}
```

| Campo | Qué es |
|---|---|
| `voice` | `F4` (femenina) o `M1` (masculina). Por trabajo o para todos; si falta, `F4` |
| `language` | Uno de los 31 idiomas de la voz de Claupet. Por trabajo o para todos; si falta, el de la app |
| `text` | Lo que se dice. Una línea en blanco separa párrafos: entre ellos queda una pausa de 0,6 s |
| `out` | Ruta completa del WAV (16 bits, un canal, 44,1 kHz) |
| `json` | Opcional: dónde va el JSON de la narración; si falta, junto al WAV con extensión `.json` |

Por cada trabajo escribe un JSON con `texto`, `duracion`, `motor`, `voz`, `idioma`, `alineado` y `words`
(`[{ "text", "start", "end" }]`, en segundos). Las palabras son las del texto, una por una, separadas por
espacios. Si el modelo del micrófono (Whisper) está descargado, el tiempo de cada palabra sale de escuchar el
audio (`alineado: "whisper"`); si no, se estima por su largo (`"estimado"`).

A la salida estándar va una línea JSON por trabajo terminado (`done`, `of`, `out`, `json`, `seconds`) o una con
`error`. Sale con 0 si terminó todo y con 1 si no. Si falta descargar la voz, lo dice en `error`.

Hay un ejemplo completo, sin dependencias, en [`ejemplos/mcp`](ejemplos/mcp).

### Especialistas (`agent`)

> **Experimental.** La vista Especialistas de la Console todavía puede cambiar.

Un especialista es un agente con nombre, rol, instrucciones y herramientas, que se abre como una pestaña de la
Terminal. La ranura `agent` trae especialistas listos; la persona los ve en **Especialistas › De extensiones**, de
solo lectura, y los duplica para cambiarlos. Suelen ir junto con sus servidores (`"provides": ["mcp", "agent"]`).

```json
{
  "provides": ["mcp", "agent"],
  "mcp": { "github": { "url": "https://api.github.com/mcp", "headers": { "Authorization": "Bearer {setting:token}" } } },
  "agents": [
    {
      "id": "revisor",
      "name": { "es": "Revisor de PRs", "en": "PR reviewer" },
      "role": "Revisa los cambios y deja comentarios claros",
      "instructions": "Agrupe los comentarios por archivo, de más grave a menos grave.",
      "agent": "claude", "model": "opus", "effort": "high",
      "color": "#D97757", "icon": "search",
      "tools": ["canvas", "github"]
    }
  ]
}
```

| Campo | Qué es |
|---|---|
| `id` | `^[a-zA-Z][a-zA-Z0-9_]{0,31}$`, único en la extensión. Hasta 16 especialistas |
| `name`, `role` | Hasta 60 y 120 caracteres; un texto o uno por idioma |
| `instructions` | Hasta 8000 caracteres |
| `agent` | `claude` (por defecto), `codex`, `gemini`, `copilot` u `opencode` |
| `model`, `effort` | Solo con `claude`: un modelo de Claude Code y `low`, `medium`, `high`, `xhigh` o `max` |
| `color` | `#D97757`, `#5BA3E0`, `#6DB283`, `#A48BE0`, `#E07CA4` o `#E0A84B` |
| `icon` | `search`, `pen`, `bug`, `chart`, `code`, `book`, `rocket`, `flask`, `shield`, `spark`, `globe` o `heart` |
| `tools` | `canvas` y nombres de servidores de `mcp` de la misma extensión. Piden permiso antes de usarse |

Al abrirlo, Claude Code recibe las instrucciones con `--append-system-prompt-file`; Codex, como
`developerInstructions` del hilo; un agente ACP, con el primer pedido. Cada agente recibe solo las herramientas del
especialista.

---

## 12. Firmar y publicar

Las herramientas vienen en la misma app. Es de ventanas, así que su salida se ve si se redirige:

```powershell
# Una clave de firma (guárdela fuera de cualquier repositorio). La contraseña, en CLAUPET_KEY_PASSWORD.
$env:CLAUPET_KEY_PASSWORD = "…"
Claupet.exe --extension-keygen C:\claves\mi-clave.pem | more

# Empaquetar (sin --key, queda sin firma)
Claupet.exe --extension-pack .\mi-extension .\mi-extension.claupet --key C:\claves\mi-clave.pem --signer "Su nombre" | more

# Qué es, si sirve y quién lo firmó
Claupet.exe --extension-verify .\mi-extension.claupet | more
```

**Qué se firma.** Una lista con una línea por archivo (`sha256 tamaño ruta`), ordenada por ruta, que
empieza con `claupet-package-v1`. Su SHA-256 es el *digest*. La firma es ECDSA P-256 con SHA-256 (ES256)
sobre `claupet-signature-v1\n<digest>\n<firmante>\n<fecha UTC>\n`, y va en `_claupet/signature.json` con
`format`, `algorithm`, `signer`, `signedAt`, `digest`, `publicKey` (SubjectPublicKeyInfo en base64) y
`signature`. Como el manifiesto es un archivo más, también queda firmado.

**Confianza al instalar**, de mejor a peor:

| Nivel | Qué pasa |
|---|---|
| Oficial | Firmada con una clave de Claupet |
| Autor de confianza | Firmada por un autor que la persona ya aceptó |
| Autor nuevo | Se muestra la clave; al instalar, la persona confía en sus próximas versiones |
| Sin firma | Se instala con un aviso: no hay forma de saber quién la hizo ni si alguien la cambió |
| Firma inválida | No se instala |
| Revocada | No se instala |
| Otra clave | No se instala: una actualización debe venir con la misma clave que la instalada (o seguir sin firma si se instaló sin ella). Para cambiar de autor, se desinstala primero |

**Revocaciones.** Una lista firmada con una clave oficial revoca claves de autores y versiones de
extensiones (esa versión y las anteriores dejan de cargarse). Lleva un número de secuencia y no se puede
volver a una lista más vieja. La app la verifica y la aplica; su descarga automática se activará cuando
se publique la dirección de la lista oficial.

```powershell
Claupet.exe --extension-revocations C:\claves\oficial.pem 2 revocaciones.json --revoked-key <keyId> --revoked-version autor.nombre=1.2.0 | more
```

Los nombres de antes de estas opciones (`--clave`, `--firmante`, `--clave-revocada` y `--version-revocada`) siguen
valiendo, para que los scripts que ya los usan no se rompan.

---

## 13. Escribir una extensión paso a paso

1. Copie un ejemplo de [`ejemplos/`](ejemplos) y cambie `id`, `name` y `version`.
2. Atienda `initialize` y `shutdown`, y los métodos de lo que declara en `provides`.
3. Escriba sus mensajes de diagnóstico en stderr: se ven en **Extensiones › Registro**.
4. Empaquétela con `--extension-pack` y revísela con `--extension-verify`.
5. Instálela soltando el `.claupet` sobre la mascota.

Para probar el protocolo sin Claupet, basta con un programa que escriba mensajes con `Content-Length` en el
stdin de su extensión y lea su stdout. Las pruebas de Claupet (`Claupet.Tests`) usan el ejemplo de Node
así, y el de C compilado con Zig.
