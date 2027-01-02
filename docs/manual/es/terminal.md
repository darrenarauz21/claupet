# ⌨️ Claupet Terminal

**Español** · [English](../en/terminal.md)

*Nuevo en la 2.5.0.* Trabaje con sus agentes en bloques, no en la pantalla de una terminal: el pedido, lo
que piensa, cada paso con su cambio, los permisos y el cierre del turno, todo a la vista.

**En esta página:** [Qué es](#qué-es) · [Abrir una sesión](#cómo-abrir-una-sesión) ·
[Los bloques](#los-bloques) · [Permisos y preguntas](#permisos-y-preguntas) ·
[Cambiar modelo, esfuerzo y permisos](#cómo-cambiar-el-modelo-el-esfuerzo-o-los-permisos-a-mitad-de-sesión) ·
[Otros agentes](#codex-gemini-cli-copilot-cli-y-opencode) · [Shells](#shells-en-bloques) ·
[Proyectos](#proyectos) · [Ramas, Cambios y Procesos](#el-panel-ramas-cambios-y-procesos) ·
[Ajustes › Terminal](#ajustes--terminal) · [Límites](#límites)

## Qué es

Claupet Terminal es una vista de [Claupet Console](console.md) (el botón **Terminal** del riel). Abre
agentes de código y shells en pestañas y muestra cada cosa en su bloque:

- **Claude Code**, **Codex**, **Gemini CLI**, **Copilot CLI** y **OpenCode**: los que estén instalados en su equipo.
- **Shells**: PowerShell, Git Bash y bash de WSL en Windows; bash, zsh y PowerShell 7 (si está) en Linux y
  macOS. Cada comando con su salida, y los programas de pantalla completa (vim, less, claude) en la sesión entera.
- **Varias sesiones a la vez**, agrupadas por proyecto, cada una con su cuenta, su modelo, su esfuerzo y
  sus permisos.

<p align="center">
  <img src="../../capturas/manual/terminal-sesion.png" alt="Una sesión de Claude Code en bloques en Claupet Terminal" width="720">
</p>

## Cómo abrir una pestaña

1. En Claupet Console, pulse **Terminal** en el riel.
2. Pulse **+** (**Nueva pestaña**), arriba de la lista, o **Ctrl+T**. Se abre un menú chico:

   | Parte | Qué elige |
   |---|---|
   | **Proyecto** | Arriba: dónde se abre. Toque **Cambiar** para elegir otro: los proyectos vinculados, los recientes, **Buscar una carpeta…** o **Buscar un archivo del proyecto…** (se abre la raíz de su repositorio de git o, sin repositorio, su carpeta). |
   | **Abrir con** | Claude Code, otro agente instalado (Codex, Gemini CLI, Copilot CLI, OpenCode) o una de las terminales de su equipo. |
   | **Worktree propio** | *(Con un agente o un especialista, en un repositorio de git)* La sesión empieza en su propia carpeta y su propia rama, sin tocar la del proyecto. **Desde** dice de qué rama sale: la última elegida en ese proyecto o, la primera vez, la principal; toque **Cambiar** para elegir otra (las locales y las de `origin`). Ver [Worktrees de sesión](#worktrees-de-sesión). |
   | **Con la cuenta** | *(Claude Code)* La cuenta de esta pestaña; el punto verde dice que tiene la sesión iniciada. |
   | **Modelo y esfuerzo** | *(Claude Code)* `haiku`, `sonnet`, `opus`, `fable` o «por defecto», con la versión a la que va cada uno, y el esfuerzo: bajo, medio, alto, muy alto o máximo. Si sale un modelo más nuevo que su alias (por ejemplo, Fable 5.2 mientras `fable` siga en la 5.1), aparece también. La lista la da Claude Code: Claupet la toma de cada sesión, así que un modelo nuevo aparece solo. Los modelos anteriores y `opusplan` se eligen dentro de la sesión. |

3. Pulse **Abrir** (o **Intro**). Tocar de nuevo lo que ya está elegido también lo abre.

Claupet recuerda lo último que abrió, con su cuenta, su modelo y su esfuerzo. Los permisos empiezan en **el de
la sesión**, lo que tenga configurado en Claude Code, y se cambian en la sesión.

Los modos de **Permisos** de Claude Code:

| Modo | Qué hace |
|---|---|
| **el de la sesión** | Usa lo que tenga configurado en Claude Code (por defecto). |
| **pregunta antes** | Pide permiso para lo que lo necesita. |
| **acepta ediciones** | Edita archivos sin preguntar; lo demás, pregunta. |
| **solo planifica** | Piensa y propone un plan, sin cambiar nada. |
| **automático** | Decide solo cuándo preguntar. |

> [!TIP]
> Puede tener varias sesiones abiertas a la vez, cada una con otra cuenta: por ejemplo, una con su cuenta
> personal y otra con la del trabajo, en el mismo proyecto.

### Cómo escribirle

Escriba en la caja de abajo («Escriba a Claude Code…»). **Intro** envía y **Mayús+Intro** hace otra línea.
Mientras trabaja, **Interrumpir** (las dos barras de arriba, o **Esc**) corta el turno.

Lo que escriba mientras trabaja queda **En espera** y lo lee cuando puede. Para que lo lea ya, envíelo con **Ctrl+Intro**;
con la caja vacía, **Ctrl+Intro** envía lo que ya esperaba. Al pasar el mouse por ese mensaje también están **Enviar
ahora** y **Quitar el mensaje**. Claude Code, Codex y OpenCode siguen con lo que hacían. Gemini CLI y Copilot CLI tienen que
cortarlo, igual que Claude Code si espera un permiso o una herramienta MCP: Claupet pregunta antes.

### Cómo cambiar el nombre de una sesión

Pulse **F2**, o haga clic derecho en la sesión › **Cambiar el nombre**. **Intro** guarda y **Esc** lo deja como estaba.
Si lo deja vacío, vuelve el automático: el principio de su primer pedido. El nombre se conserva al reabrir Claupet y en
el historial, y Claude Code y Codex también lo guardan.

### La barra de la sesión

Arriba de la sesión se ven la carpeta, su rama y lo que falta subir, y cuánto del contexto lleva (una barra
con su porcentaje; al pasar el mouse, también el uso de la sesión de 5 horas de la cuenta).

### Cómo copiar

- **Lo pedido o una respuesta entera:** pase el mouse por el bloque y toque el ícono de **Copiar**, a la derecha.
- **Una parte:** selecciónela con el mouse y pulse **Ctrl+C**, o haga clic derecho › **Copiar**
  (**Seleccionar todo** elige el bloque entero).

### Especialistas y otras sesiones

> [!NOTE]
> **Experimental.** Funciona igual con Claude Code, Codex, Gemini CLI, Copilot CLI y OpenCode.

- **El especialista de la pestaña.** En la caja, junto al modelo, **especialista** elige con cuál trabaja esta misma
  sesión, sin abrir otra: desde el próximo pedido sigue sus instrucciones, con toda la conversación y las herramientas
  de la pestaña. Con Claude Code, si el especialista tiene modelo o esfuerzo, la sesión pasa a ellos y vuelve a los de
  antes al elegir **Sin especialista**. La elección se conserva al reabrir Claupet.
- **Un equipo de especialistas.** En esa misma lista se pueden marcar varios: son el equipo de la pestaña. Desde el
  próximo pedido, cada pedido va a todos a la vez, cada uno en su carril, y la sesión junta lo que digan. Si el pedido
  menciona a alguno con `@`, va solo a ese. Quitar hasta dejar uno vuelve a trabajar como él.
- **`@` llama a un especialista.** Al escribir `@` aparece la lista de sus especialistas; se elige con las flechas
  e **Intro** o **Tab** (**Esc** la cierra). `@revisor-de-prs revisa el PR 12` le pasa esa tarea, con lo que hace falta
  de la conversación, y el agente le cuenta el resultado. Con varios (`@revisor-de-prs @tester`), los lanza a la vez y
  junta sus resultados. En Claude Code, los especialistas de Claude Code son
  subagentes de la sesión: el trabajo queda dentro de ella, sin otra pestaña. En los demás agentes, o con un
  especialista creado después de abrir la pestaña, se delega aparte. **Abrir aparte**, en la lista, lo abre en una
  pestaña propia. El agente también puede llamarlos por su cuenta cuando una tarea encaja con el «cuándo usarlo» de un
  especialista.
- **Los carriles.** Lo que hace un subagente se ve debajo del paso **Delegó** que lo lanzó: cuántos pasos lleva, si está
  pensando o escribiendo y sus últimos pasos (**Ver los N pasos** los muestra todos). No se mezcla con la respuesta de la
  sesión; varios a la vez tienen cada uno el suyo. Lo que lanzó en segundo plano (un subagente o un comando) sigue
  girando en su paso mientras trabaja, con cuántas herramientas usó y la última; al terminar dice su resumen y, si no está
  mirando esa pestaña, Claupet avisa qué terminó.
- **Lo que hacen los especialistas aparte** se ve arriba de la caja: cómo va, sus últimos pasos y cuánto lleva; al
  terminar, su respuesta. **Ver su sesión** abre su conversación en una pestaña; **Detener** lo para. Sus permisos se
  responden en la isla.
- **Lo que corre, junto.** Arriba de la sesión, **N en curso** abre la lista de lo que trabaja en cualquier pestaña: las
  sesiones con su paso actual, sus subagentes, las tareas en segundo plano, los comandos de las terminales y los
  especialistas aparte. Un clic lleva a su pestaña. Sin nada corriendo no se ve.
- **`#` trae el contexto de otra sesión.** Al escribir `#` aparecen las otras pestañas; `¿qué decidiste sobre el
  token? #arreglo-del-login` agrega al pedido de qué trata esa sesión, sus últimas respuestas y lo que editó.
- **Enviar a…**: pase el mouse por una respuesta y toque la flecha para mandarla a otra pestaña. Queda arriba de su
  caja («Va con su próximo pedido») y viaja con lo próximo que usted le escriba; la **×** la quita.
- **Entre agentes.** Una sesión puede leer de qué trata otra y dejarle un mensaje. Si la otra está quieta, el mensaje
  le llega como un pedido («Mensaje de la sesión…»); si trabaja, al terminar. Después de tres mensajes seguidos sin
  que usted escriba, los siguientes ya no entran solos: esperan arriba de la caja a su próximo pedido.
- **La pizarra del proyecto** es un canvas («Pizarra · nombre del proyecto») que todas las sesiones del proyecto leen
  y donde anotan decisiones y acuerdos, cada nota con quién la dejó y cuándo. Se abre en **Canvas**.

## Los bloques

| Bloque | Qué muestra |
|---|---|
| **El pedido** | Lo que usted escribió, con **›** adelante y en negrita. |
| **Pensando** | Tres puntos que se mueven mientras piensa; al terminar, «Pensó · 1.234 tokens». |
| **La respuesta** | El texto, con los bloques de código aparte. |
| **Un paso** | Qué hizo («Leyó», «Editó», «Creó», «Ejecutó», «Buscó», «Delegó»…) y sobre qué, con las líneas sumadas y quitadas (`+12 −3`). Un clic abre su diff o lo que devolvió. Un comando en segundo plano que imprime su avance muestra debajo el porcentaje, lo que falta y una barra que se mueve sola. |
| **Un paso de una herramienta MCP** | El servidor con su ícono (Canvas, Planes, Especialistas, Avance, Contratos o el nombre de la extensión), lo que hace («Editando el canvas» mientras trabaja, «Editó el canvas» al terminar), sus datos como etiquetas y lo que tardó. Un clic muestra todos sus datos y lo que devolvió; si falló, el motivo se ve sin abrirlo. Los pasos seguidos del mismo servidor van juntos y, al terminar, se resumen en una línea que se abre con un clic. |
| **La lista de tareas** | En una línea, la que hace y cuántas van («2 de 5»). Un clic la abre: ☑ hecha, ◐ en curso, ☐ pendiente. |
| **Un permiso o una pregunta** | Con **?** en ámbar y «pide permiso» hasta que responda. |
| **El cierre del turno** | ✓ y cuánto tardó, los turnos y el costo si el agente lo informa; o ✕ con el error. |

## Permisos y preguntas

<p align="center">
  <img src="../../capturas/manual/terminal-permiso.png" alt="Un permiso de Claude Code en su bloque" width="720">
</p>

Cuando el agente necesita permiso, su bloque dice qué quiere hacer («Quiere ejecutar», «Quiere editar»…),
sobre qué, y el comienzo del comando o del texto. Elija:

- **Permitir**: solo esta vez.
- **Siempre aquí**: lo permite siempre en este proyecto (aparece cuando el agente lo ofrece).
- **Rechazar**.

<p align="center">
  <img src="../../capturas/manual/terminal-pregunta.png" alt="Una pregunta de Claude Code con sus opciones" width="720">
</p>

Cuando le hace una pregunta, el bloque muestra cada pregunta («Pregunta 1 de 2») con sus opciones y su
explicación. Elija una (o varias, si dice «puede elegir varias»), o escriba la suya en **Otra
respuesta…**, y pulse **Responder**. Con una sola pregunta de una opción, el clic ya responde. **No
responder** la rechaza.

> [!TIP]
> **También en la isla.** Si la [isla](isla.md) está encendida, el permiso o la pregunta aparecen también
> allí, para responder sin volver a la Console. Vale la primera respuesta: el bloque dice después
> «Permitido en la isla» o «Respondido en la isla».

En la lista de la izquierda, una pestaña que espera permiso lleva el punto en ámbar.

## Cómo cambiar el modelo, el esfuerzo o los permisos a mitad de sesión

En la caja de abajo, a la derecha (o debajo, si la ventana es angosta), están la cuenta, el modelo con el
esfuerzo («opus · alto») y los permisos.

1. Toque el que quiere cambiar.
2. Elija otro valor.
3. Vale desde el turno siguiente.

La cuenta no se cambia en una sesión abierta: si elige otra, se abre una pestaña nueva con esa cuenta, en la
misma carpeta y con el mismo modelo.

## Codex, Gemini CLI, Copilot CLI y OpenCode

Si están instalados (y en el `PATH`), aparecen en el menú de la pestaña nueva. Se ven en bloques igual que
Claude Code, con sus permisos aquí y en la isla.

- El modelo, el esfuerzo y los permisos se eligen **dentro de la sesión**, en la caja de abajo, entre lo que
  el agente dice tener al abrirse.
- La marca de la pestaña dice qué es: **✻** Claude Code, **cx** Codex, **✦** Gemini CLI, **gh** Copilot CLI, **oc**
  OpenCode y **>_** una terminal.

### Cómo iniciar sesión en los otros agentes

Cada agente tiene que tener su sesión iniciada. Si no la tiene, su sesión lo avisa con el comando que hace
falta. Hágalo una vez en una terminal cualquiera y vuelva a escribir en la sesión:

| Agente | Qué ejecutar |
|---|---|
| **Gemini CLI** | `gemini` (y siga los pasos para iniciar sesión) |
| **Copilot CLI** | `copilot login` |
| **OpenCode** | `opencode auth login` |
| **Codex** | `codex login`, o inicie sesión en la extensión de Codex de su editor (VS Code, Cursor o Windsurf): si `codex` no está en el PATH, Claupet usa el que trae esa extensión |

> [!NOTE]
> Si un agente no aparece o dice «No encontré … ¿Está instalado y en el PATH?», instálelo y compruebe que
> se abre escribiendo su nombre en una terminal.

## Shells en bloques

En el menú de la pestaña nueva, elija una terminal: Claupet ofrece las que encuentra en su equipo.

| Sistema | Terminales |
|---|---|
| **Windows 10 (1809) o más nuevo** | PowerShell (la 7 si está; si no, Windows PowerShell), Git Bash y bash de WSL |
| **Linux y macOS** | zsh, bash y PowerShell 7 (si está instalado); primero, la de su usuario |

En zsh y bash se cargan sus archivos de siempre (`.zshrc`, `.zprofile`, `.bashrc` o `.bash_profile`); Claupet
solo agrega las marcas de los bloques.

<p align="center">
  <img src="../../capturas/manual/terminal-shell.png" alt="PowerShell en bloques, cada comando con su salida" width="720">
</p>

Cada comando queda en su bloque, con su salida, cómo terminó («Terminó bien (código 0)» o «Terminó con el
código 1») y cuánto tardó.

| Tecla | Qué hace |
|---|---|
| **Intro** | Ejecuta el comando. |
| **↑** / **↓** | Recorren los comandos anteriores. |
| **Ctrl+C** | Interrumpe el que corre (sin nada corriendo, borra lo escrito). |

- Mientras un comando corre, lo que escriba le llega a él (por ejemplo, para responder «¿Continuar? [S/N]»).
  Con el cuadro vacío, las flechas, **Tab**, **Intro** y **Esc** le llegan directo: así se elige una opción
  de una pregunta, como la de confianza de `claude`.
- Al pasar el cursor sobre un bloque aparecen los íconos de **Copiar** y **Repetir**.

### Programas de pantalla completa

Los programas que usan toda la pantalla (`vim`, `nano`, `less`, el paginador de `git log`, `claude`, `htop`)
se ven en la sesión entera, con sus colores y del tamaño del panel, como en cualquier terminal. Las teclas, el
texto, la rueda del mouse y **Ctrl+V** (pegar) les llegan directo. Al salir del programa vuelven los bloques.
- Un bloque muestra las primeras 30 líneas; **Ver más líneas** abre el resto. Se guardan las últimas 400.

## Proyectos

La lista de la izquierda agrupa las pestañas por proyecto (la carpeta). Un proyecto se vincula solo al abrir
una sesión en su carpeta.

- **Desplegado:** su rama y cómo está el repositorio (por ejemplo, «↑2 · 3 sin commit»), con sus
  pestañas debajo.
- **Plegado:** cuántas pestañas tiene y un punto por cada una.
- **Plegar todos los proyectos** / **Desplegar todos los proyectos**: el botón de arriba de la lista.
- **El menú «⋯»** de cada proyecto: **Nueva terminal aquí** (la terminal por defecto), **Abrir un agente u
  otra pestaña aquí…** (el menú de la pestaña nueva, en esa carpeta), **Abrir la carpeta**, **Preparación de
  worktrees…** y **Limpiar worktrees…** (en un repositorio de git; ver [Worktrees de sesión](#worktrees-de-sesión)) y
  **Desvincular**.

> [!NOTE]
> Desvincular solo quita el proyecto de la lista: no borra la carpeta. Si tenía sesiones abiertas, las
> cierra.

### Worktrees de sesión

Con **Worktree propio**, cada sesión trabaja en una carpeta hermana del proyecto («proyecto-sesion-fecha») con
su rama («sesion/fecha»), que sale de la rama elegida en **Desde**, al día con `origin`. Así varias sesiones
trabajan a la vez sin pisarse.

- **Archivos locales.** git no trae lo que no está en el repositorio. Al crear el worktree, Claupet copia desde
  la carpeta del proyecto, sin pisar nada ni seguir enlaces (symlinks o junctions):
  - Lo que diga el archivo `.worktreeinclude` de la raíz: una ruta por línea (archivo o carpeta), relativa a la
    raíz; las líneas con `#` son comentarios. Solo se copia lo que git ignora. No acepta comodines (`*`, `?`),
    `!`, rutas absolutas ni `..`. Tope: 2 GB y 50 000 archivos por worktree; lo que no entra se avisa en la sesión.
  - `.claude/settings.local.json`, si existe y git lo ignora.
  - Los archivos marcados con `git update-index --skip-worktree` (valores locales sobre un archivo del
    repositorio): se copia la versión local y quedan marcados igual en el worktree, así nunca salen como cambios
    ni se suben en un commit.
- **Preparación.** En **⋯ › Preparación de worktrees…** se escribe lo que corre en cada worktree nuevo antes de
  abrir el agente (por ejemplo, instalar dependencias). Corre con la terminal por defecto y cada línea es un paso:
  - En PowerShell (también Windows PowerShell 5.1) se corta en la primera línea que dé un error o cuyo programa
    termine con un código distinto de 0. Cada paso va en una sola línea: un bloque de varias líneas (un `if` con
    la llave en otra línea) no se admite.
  - En bash y zsh corre con `set -e`: se corta en el primer comando que falle, salvo dentro de una tubería, donde
    solo cuenta el último.

  La pestaña se abre enseguida y el agente arranca al terminar; si falla, se ve la salida y se elige **Abrir el
  agente igual** o **Cerrar la pestaña**. Lo que la preparación deje corriendo en segundo plano se detiene al
  terminar, y todo se detiene si se cierra la pestaña o la Console. Se guarda en este equipo, no en el
  repositorio, y tiene un tope de 10 minutos.
- **Al cerrar la sesión,** si no dejó nada (sin cambios ni commits propios), se borran su carpeta y su rama.
- **Limpiar worktrees.** **⋯ › Limpiar worktrees…** muestra primero qué se borra y qué se deja, con el porqué.
  Solo se ofrecen los worktrees que creó Claupet, nunca el del proyecto, uno en la rama principal ni uno cuya rama
  sea la base de otra. Se borran los que no tienen cambios ni archivos sin seguimiento, cuya rama ya está entera
  en su rama de origen, sin una sesión trabajando ahí y sin archivos locales que se perderían: un archivo
  ignorado por git que también está en la carpeta del proyecto o que pide `.worktreeinclude`, o uno con
  skip-worktree, cuyo contenido cambió (las copias iguales no cuentan; las carpetas enteras ignoradas, como `bin`,
  `obj` o `node_modules`, se pueden regenerar y tampoco). Justo antes de borrar cada uno se vuelve a revisar.
  Nada se fuerza: si git no quiere borrar una carpeta o una rama, queda y se dice por qué.

El borde de la lista se arrastra para ensancharla, y el botón de arriba la cambia a **Solo íconos**. Ahí:

- Cada proyecto empieza con una ficha de sus iniciales en un color propio (siempre el mismo para esa carpeta); un clic
  lo pliega o lo despliega. Plegado, la ficha lleva un punto si adentro hay una sesión que le necesita o que terminó.
- Cada pestaña muestra las dos primeras letras de su pedido, con el sello chico de su agente. Una recién abierta muestra
  la marca del agente; una terminal, `>_`; un especialista, su ícono y su color.
- **Ámbar con «!»**: espera su respuesta (un permiso o una pregunta). **Un anillo que gira**: está trabajando. **Un
  punto**: terminó y no la ha visto (se apaga al abrirla), o rojo si el último turno falló. **Atenuada**: está cerrada.
- La abierta se marca con un fondo suave. Al pasar el cursor se ve su pedido, el proyecto y la rama, cómo
  corre y su estado.

## El panel Ramas, Cambios y Procesos

El botón **Ramas, cambios y procesos**, arriba de la sesión, abre un panel a la derecha con estas pestañas:

| Pestaña | Qué muestra |
|---|---|
| **Ramas** | Las ramas del repositorio, qué agente trabaja en cada una, si tiene worktree, lo que falta por commit y si su remota ya no está. Toque la rama actual o una con worktree para abrir ahí una sesión. |
| **Cambios** | Los archivos sin commit con sus líneas sumadas y quitadas. Toque uno para ver su diff. |
| **Procesos** | Lo que abrió cada sesión, con su memoria. **Detener** corta el proceso y lo que abrió. Se actualiza cada 3 segundos. |
| **Avance** | Cómo va lo que tiene porcentaje, sin preguntarle al agente: las descargas de Claupet (modelo local, voces, extensiones, actualización), los comandos en segundo plano que imprimen su avance (barras de descarga, `45 %`, `12/25`), lo que el agente informa con `progress_update` (con sus etapas) y lo que un script informa con `cpt progress`. Toque lo de otra sesión para ir a su pestaña. Se actualiza cada 2 segundos. |

> [!TIP]
> Un script puede informar su avance con `cpt progress "<título>" <40 | 3/25 | done | failed> [detalle]`. Si lo corre un
> agente de la Terminal, sale en la sesión de ese agente.

### Alertas de los agentes

Pídale a un agente que vigile algo y le avise, por ejemplo: «revise la red cada 10 minutos y mándeme una alerta urgente
si aparece un equipo nuevo». El agente usa `alert_send` y Claupet muestra un aviso con el nombre de la sesión y del
agente. Hay tres niveles: **info** se cierra sola, **warning** y **urgent** se quedan hasta que las cierre. Toque el
aviso para ir a esa sesión. Una alerta solo muestra texto: no aprueba permisos ni ejecuta nada.

Cada sesión puede avisar hasta 5 veces en 10 minutos, y otras 5 con las urgentes. Las repetidas se juntan en una.

Un script avisa igual, sin modelo:

```sh
cpt alert "Disco casi lleno" "Quedan 2 GB" --level warning --key disco
cpt alert --key disco --resolved "Se liberaron 40 GB"
```

<p align="center">
  <img src="../../capturas/manual/terminal-panel-ramas.png" alt="La pestaña Ramas del panel" width="48%">
  <img src="../../capturas/manual/terminal-panel-cambios.png" alt="La pestaña Cambios del panel, con un diff" width="48%">
</p>

> [!NOTE]
> Ramas y Cambios necesitan que la carpeta sea un repositorio de git y que git esté instalado.

## Ajustes › Terminal

Cómo se ven las sesiones y qué hacen cuando quedan quietas. Se abre desde **Ajustes › Terminal** en la Console. Se guarda en este equipo y vale para todas las pestañas.

<p align="center">
  <img src="../../capturas/manual/terminal-ajustes.png" alt="Los ajustes de la Terminal con su vista previa" width="720">
</p>

En cuatro grupos:

**Pestañas**

| Opción | Valores |
|---|---|
| **Lista de pestañas** | Con descripción o Solo íconos (también con el botón de arriba de la lista). |
| **Terminal por defecto** | La que abre **Nueva terminal aquí**, en el menú de cada proyecto. |

**Sesiones**

| Opción | Valores |
|---|---|
| **Pausar las sesiones quietas** | Encendida de entrada. Cierra el agente de una pestaña que no se usa, para liberar memoria; al volver a ella se retoma solo, con su conversación y lo escrito en la caja. |
| **Pausar después de** | De 1 minuto a 24 horas (de entrada, 30 minutos) sin trabajar, sin verse y sin que nadie le escriba. |
| **Seguir al reiniciarse el límite** | Encendida de entrada. Si un turno se cortó por el límite de uso de la cuenta, a la hora del reinicio le pide al agente que siga. |

**Apariencia** (arriba, una vista previa que cambia al elegir)

| Opción | Valores |
|---|---|
| **Fuente** | «La de siempre» o una de ancho fijo instalada (Cascadia Mono, Consolas, JetBrains Mono, Fira Code…). |
| **Tamaño** | De 11,5 a 18 pt, con **−** y **+**. |
| **Interlineado** | Junto, Normal o Amplio. |
| **Color del texto** | El del tema, Ámbar, Verde o Hielo. |
| **Paleta de la terminal** | Claupet, Suave o Viva: los 16 colores que usan los programas de pantalla completa. |
| **Cursor** | Bloque, Barra o Subrayado (el de los programas de pantalla completa). |
| **Fondo** | Del tema, Más oscuro o Negro. |
| **Animaciones** | Completas o Ninguna («Pensando», cargando, enviando y al aparecer). Sin ellas, gasta menos. |
| **Ligaduras** | Apagadas, `->` y `!=` se ven como se escribieron; encendidas, en un solo signo (si la letra los tiene). |

**Proyectos vinculados**, cada uno con su carpeta, cuántas pestañas tiene y **Desvincular**. **Lo de siempre**,
arriba, vuelve a los valores de entrada.

## Límites

- **Cerrar Claupet Console cierra todas las sesiones** de la Terminal: ningún agente queda corriendo. Si alguna pestaña sigue trabajando (también con tareas en segundo plano), primero pregunta; lo mismo al cerrar esa pestaña o desvincular su proyecto.
- **Al volver a abrir Claupet Console**, las pestañas quedan en pausa. Al retomar una sigue la misma conversación, con su modelo, su esfuerzo y sus permisos, también con Codex, Gemini CLI, Copilot CLI y OpenCode: la conversación de estos la guarda cada agente y se ve al retomarla. Si el agente no puede retomarla, la pestaña dice por qué y deja intentarlo otra vez o abrir una nueva, con lo escrito en la caja.
- **Si una sesión termina**, una franja sobre la caja lo dice y ofrece retomarla (o abrirla de nuevo). Lo que haya escrito se conserva y no se envía solo.
- **Una sesión quieta se pausa sola** (si está encendido en Ajustes › Terminal): las de Claude Code, Codex, Gemini CLI y OpenCode, cuando terminaron su turno, no se ven (otra pestaña, otra sección de la Console o la ventana minimizada) y no dejaron nada corriendo: un permiso o una pregunta sin responder, tareas en segundo plano (también los subagentes lanzados en segundo plano, hasta que llega su aviso de fin), especialistas, mensajes de otras sesiones por entregar, tareas programadas (CronCreate, también las de `/loop`), un `ScheduleWakeup` en su último turno o un `Monitor` sin detener. Lo programado se reconoce por los pasos de la conversación: lo que se programó fuera de ella no se ve. Si el aviso de fin de una tarea no llega, deja de retenerla tras 6 horas sin noticias suyas. De Codex, Gemini CLI y OpenCode se miran los subagentes y comandos que avisan que siguen corriendo y los procesos que abrieron desde su primer comando: mientras quede uno, no se pausan. Copilot CLI no se pausa nunca: puede dejar subagentes trabajando y no está comprobado que lo avise. Tampoco se pausa la sesión que sirve una página abierta en el Navegador: si su agente, o un proceso que abrió (un servidor de desarrollo), escucha en el puerto de una pestaña local (`localhost`, `127.0.0.1`…), aunque el panel esté cerrado. En macOS, si no se puede leer quién escucha, mientras haya una página local abierta no se pausa ninguna sesión que haya abierto otros procesos. En la lista se ve como quieta, no como cerrada. Se retoma al volver a verla, o sola si le llega un mensaje de otra sesión o un pedido de Proyectos.
- **Si un turno se corta por el límite de uso**, una franja sobre la caja dice a qué hora se reinicia: a esa hora se le pide que siga («Continue where you left off.»). No pasa si le escribe antes, si toca **Cancelar** o si faltan 24 horas o más. Si a esa hora hay algo escrito sin enviar en su caja, no se le pide y la franja lo dice. Funciona con Claude Code y Codex, mientras la Console esté abierta.
- Los otros agentes tienen que estar instalados y con la sesión iniciada.

---

[← Claupet Console](console.md) · [Índice](../README.md) · [Las mascotas →](mascotas.md)
