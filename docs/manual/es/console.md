# 🪟 Claupet Console

**Español** · [English](../en/console.md)

La ventana grande de Claupet: el chat, la Terminal, el editor, Canvas, Proyectos y todos los ajustes, en un solo lugar.

**En esta página:** [Cómo abrirla](#cómo-abrirla) · [El riel](#el-riel) · [Chat](#chat) ·
[Editor](#editor) · [Navegador](#navegador) · [Canvas](#canvas) · [Proyectos](#proyectos) · [Ajustes](#ajustes) · [Accesos directos](#accesos-directos)

## Cómo abrirla

Cualquiera de estas formas abre la Console (o la trae al frente, si ya está abierta):

- **Claupet Console** en el menú del ícono.
- **Todos los ajustes › Abrir**, al pie de los ajustes rápidos.
- Su acceso directo del menú Inicio o del escritorio (Windows).
- Abrir Claupet otra vez mientras ya está abierta.

Hay una sola Console a la vez. Usa el modo claro u oscuro y el color o tema que elija en **Ajustes › Apariencia**.

> [!NOTE]
> El chat y los ajustes los atiende Claupet, la del ícono. Si no está abierta, la Console lo dice y ofrece
> **Abrir Claupet**. La Terminal y el editor funcionan igual sin ella.

## El riel

A la izquierda, un riel con siete botones:

| Botón | Para qué |
|---|---|
| 💬 **Chat** | Conversar con Claupet y guardar las conversaciones. |
| ⌨️ **Terminal** | Sesiones de agentes y shells en bloques. Tiene su propia página: [Claupet Terminal](terminal.md). |
| 📝 **Editor** | Abrir y escribir documentos y código. |
| 🎨 **Canvas** | Documentos vivos que usted y cualquier IA editan a la vez. |
| 📊 **Proyectos** | Los planes de sus proyectos: tablero, cronograma, diagrama y métricas. |
| 🧑‍🔬 **Especialistas** | Agentes con su rol, sus instrucciones y sus herramientas (experimental). |
| ⚙️ **Ajustes** | Todas las opciones de Claupet, por secciones. |

### Buscar en toda la Console

**Ctrl+Mayús+K**, desde cualquier sección, busca en toda la Console: las secciones, las opciones de Ajustes, las
pestañas de la Terminal, los archivos del editor (abiertos y recientes), los canvas, los planes y los chats. Se
escribe sin preocuparse por tildes ni mayúsculas; las flechas eligen, **Intro** lleva a lo elegido y **Esc** cierra.

Dentro de una sección, **Ctrl+K** busca solo en ella: en Ajustes, en Canvas y en Proyectos.

## Chat

A la izquierda, la lista de conversaciones; a la derecha, la abierta.

- **Conversación rápida:** es la misma de la isla y de la nubecita de la mascota.
- **Las guardadas:** cada una con su título, agrupadas en Hoy, Ayer, Esta semana y Antes. Se guardan en este
  equipo.

### Cómo conversar

1. Pulse **Chat nuevo** (o elija una conversación de la lista).
2. Escriba en «Escríbale a Claupet», o toque uno de los pedidos para empezar que trae una conversación vacía.
   **Intro** envía y **Mayús+Intro** hace otra línea.
3. **Adjuntar archivos** suma archivos de una misma carpeta: se ven sobre el cuadro, con una **×** para quitarlos,
   y el asistente los lee al enviar, con texto o sin él.
4. **Hablar** escucha con el micrófono de Claupet (encendido en **Ajustes › Asistente**). Lo que entiende queda en
   el cuadro, para enviarlo con **Intro**; toque el micrófono otra vez para terminar antes.
5. Mientras responde, **Detener** la corta.

Junto al cuadro puede **Cambiar de modelo** (**Automático**, que elige el modelo y el esfuerzo según la
pregunta; «El de sus sesiones»; Haiku, Sonnet, Opus o Fable) y encender **Leer en voz alta las respuestas**. Los bloques de
código traen **Copiar**, y debajo de cada respuesta se ve quién respondió.

> [!TIP]
> Responde el mismo asistente de la mascota y la isla, con respuestas más completas. Lo explica
> [Asistente y voz](asistente-y-voz.md).

Para borrar una conversación guardada, use **Borrar la conversación…** (pide confirmarlo). La rápida se
vacía con **Vaciar la conversación**.

## Editor

Un editor sencillo para documentos y código.

| Qué | Cómo |
|---|---|
| **Texto** | El Markdown se ve sin sus marcas (títulos, negritas, enlaces, viñetas), salvo en la línea del cursor. |
| **Código** | Números de línea y colores para C#, JavaScript, Python, PowerShell, SQL, HTML, CSS, JSON, XML y otros. |
| **Archivos del proyecto** | El panel de la izquierda (**Ctrl+B**) muestra la carpeta del proyecto como árbol, con el estado de git de cada archivo; lo ignorado por .gitignore se ve con el ojo. Crea archivos y carpetas, **F2** cambia el nombre, **Supr** manda a la Papelera (con **Deshacer**) y arrastrar mueve. Arriba se cambia de proyecto. |
| **Abrir rápido** | **Ctrl+P** busca por nombre con letras salteadas («edp» encuentra EditorPane); «archivo:40» abre en la línea 40. |
| **Buscar en los archivos** | **Ctrl+Mayús+F**, con mayúsculas, palabra completa, expresión regular y «Solo en» («Console/*.cs»). Un clic abre en esa línea. |
| **Cambios de afuera** | Si un agente u otro programa cambia un archivo abierto, se recarga solo (Ctrl+Z lo devuelve). Si usted tiene cambios sin guardar, pregunta qué conservar; guardar tampoco pisa nada sin preguntar. |

| Tecla | Qué hace |
|---|---|
| Ctrl+N | Nuevo |
| Ctrl+O | Abrir… |
| Ctrl+S | Guardar |
| Ctrl+Mayús+S | Guardar como… |
| Ctrl+W | Cerrar |
| Ctrl+P | Abrir rápido |
| Ctrl+Mayús+F | Buscar en los archivos |
| Ctrl+B | Mostrar u ocultar los archivos del proyecto |

Guarda en UTF-8 y, si cierra un archivo con cambios, pregunta antes. Las pestañas llevan un punto si hay cambios sin guardar.

## Navegador

Para ver la página que está desarrollando sin salir de Claupet. Usa el motor web del sistema: WebView2 en Windows,
WebKit en macOS y WPE WebKit o WebKitGTK 4.1 en Linux.

- **Cómo se abre.** Es un panel de cualquier sección, oculto hasta que lo abre: con el globo de la barra de arriba o con
  **Ctrl+Mayús+B** (las mismas lo cierran, en cualquiera de sus posiciones). Al tocar en la Terminal una dirección local
  (localhost, 127.0.0.1, [::1] o 0.0.0.0, también escrita sin http:// como «localhost:5173»), se abre en una pestaña del
  panel; las demás direcciones siguen abriéndose en su navegador.
- **Dónde va.** Los tres íconos junto a las pestañas eligen su posición, y se recuerda la última:
  - **Al lado** (la de siempre): pegado a la sección. En la Terminal va entre la sesión y su panel de la derecha (Ramas,
    Cambios, Procesos, Historial), que queda después del Navegador. Su borde izquierdo se arrastra para cambiar el ancho.
  - **Abajo**: debajo de la sección, a todo su ancho. Su borde de arriba se arrastra para cambiar el alto.
  - **En una ventana aparte**: el Navegador pasa a su propia ventana, con sus pestañas, que puede mover y agrandar libre
    (por ejemplo, a otro monitor). **Volver al panel** lo regresa a la última posición en la Console. Cerrar esa ventana
    oculta el Navegador, como cerrar el panel: las pestañas siguen. Se cierra con la Console y la próxima vez abre donde
    quedó (si ese monitor ya no está, en uno que se vea).

  Al cambiar de posición, las páginas siguen como estaban. El ancho, el alto y el lugar de la ventana se recuerdan.
- **Pestañas.** **+** o **Ctrl+T** abre otra, **Ctrl+W** o el botón del medio del mouse la cierra y **Ctrl+Tab** pasa
  a la siguiente. Un enlace va a la pestaña que ya muestra ese servidor; si no, a la de ahora si está vacía, o a una
  nueva. Los enlaces de una página que abren una ventana nueva también van a otra pestaña.
- **La barra.** Atrás, adelante, recargar (detener mientras carga) y la dirección con el título de la página. Lo que
  escriba sin http:// va con http:// si es local y con https:// si es un dominio; lo que no parece una dirección no se
  busca en ningún buscador: se avisa. A la derecha: el tamaño de pantalla, los errores de la consola (si hay alguno),
  herramientas de desarrollo (en Windows; en macOS y Linux, clic derecho › Inspeccionar elemento) y abrir en el navegador
  del sistema. Junto a las pestañas, después de dónde va: verlo en grande (y volver) y la **×**, que cierra el panel.
- **Tamaño de pantalla.** El botón del teléfono, en la barra de cada pestaña, elige cómo se ve la página: **Ajustar al
  panel** (de entrada), **Móvil** (390 × 844), **Tableta** (820 × 1180), **Escritorio** (1440 × 900) u **Otro…** (el
  ancho y el alto escritos, como «1280 × 800»). Con uno elegido, la página ve ese ancho, centrada sobre un fondo neutro;
  la barra lo muestra («390 × 844») con un botón para girarla. Solo cambia el ancho que ve la página: no se hace pasar por
  un teléfono (el agente de usuario es el mismo). Cada pestaña tiene el suyo, y se acomoda al lado, abajo y en la ventana
  aparte, también al cambiar de lugar o de tamaño.
  - Si no cabe en el panel, se achica y la barra dice a qué porcentaje; la página sigue viendo el mismo ancho.
  - En Windows se achica hasta el 25 %. Más chica no cabe: el área se desplaza con sus barras.
  - En macOS y Linux se achica lo que haga falta. Si el motor no deja achicarla, se ve a tamaño real recortada a lo que
    cabe, y la barra avisa qué ancho ve la página de verdad.
- **Errores de la consola de la página.** Cada pestaña lee los `console.error` y `console.warn` de su página, las
  excepciones sin atrapar, las promesas rechazadas sin manejar y las peticiones que fallan (4xx, 5xx o de red). Si hay
  alguno, la barra muestra cuántos errores (en rojo) y advertencias (más discretas). Al tocarlo se abre un cajón abajo con
  la lista: tipo, mensaje, archivo y línea, y hora. Arriba, los filtros **Errores**, **Advertencias** y **Todo**, y sus
  botones: conservar al recargar (el alfiler), copiar todo como texto, limpiar, **Pasar a la sesión** y cerrar.
  - **Pasar a la sesión** deja un resumen en la caja de la sesión elegida de la Terminal, sin enviarlo, para que lo
    revise: los primeros 20 de lo que se ve, cada uno recortado, con las direcciones sin lo que va después de «?».
  - Se limpian al ir a otra página. Al recargar la misma también, salvo que estén conservados.
  - Guarda los últimos 200 por pestaña, cada uno recortado a 2000 caracteres, y frena a una página que manda demasiados
    juntos (dice cuántos descartó). Lo que dice la página solo se muestra como texto.
  - En Windows se lee por las herramientas de desarrollo de WebView2, desde el comienzo de la página. En macOS y Linux,
    con un script que se pone en la página al empezar a cargarla; si el motor no lo permite (WPE), recién al terminar de
    cargar, y el cajón lo avisa: lo que la página dijo antes no se ve.
- **Las páginas ocultas siguen corriendo.** Al cerrar el panel o pasar a otra pestaña, la página no se cierra: su
  audio, sus videos y sus temporizadores siguen hasta que cierre su pestaña o Claupet Console.
- **Cada proyecto recuerda su última página** (solo las de este equipo, sin lo que va después de «?» o «#»): sin
  página abierta, el Navegador la ofrece.
- **Si no carga**, dice por qué (por ejemplo, que nada responde en ese puerto) y ofrece **Reintentar**. El aviso nombra
  solo el servidor («127.0.0.1:5173»), sin la ruta ni lo que va después de «?», donde puede haber un token; la barra sí
  muestra la dirección entera.
- **Su perfil es propio**, en la carpeta de datos de Claupet (`Navegador`), aparte del de Canvas. Una página web no abre archivos del equipo: un archivo se abre si usted lo escribe en
  la barra. Los enlaces a otras apps (mailto:, protocolos de programas) no se abren.
- **Permisos y descargas.** En Windows niega los permisos (cámara, micrófono, ubicación, notificaciones) y no descarga
  archivos: avisa y, si es una dirección web, ofrece bajarlo con su navegador. En macOS y Linux, los permisos y las
  descargas siguen lo que haga el motor del sistema.

## Canvas

Documentos vivos que usted y cualquier IA editan a la vez, al estilo de un canvas. Un canvas es una lista de secciones,
cada una con su tipo:

| Tipo | Qué es |
|---|---|
| **Texto** | Markdown: títulos, listas, tablas, enlaces. |
| **Código** | En cualquier lenguaje. |
| **HTML** | Una página o una app entera (con su CSS y JavaScript). En Windows se ve y se usa dentro del canvas, aislada; en macOS y Linux, con el botón que la abre en el navegador. |
| **Diagrama** | Mermaid. Los de flujo se dibujan en la app; los demás (secuencias, Gantt, clases, estados…), en Windows, con Mermaid, que viene dentro de la app y no necesita internet. En Linux y macOS se ven como código. En el navegador y el PDF se ven todos dibujados. |
| **SVG**, **Datos** (JSON o CSV, que se ve como tabla o gráfico) e **Imagen** | Gráficos, tablas y resultados, imágenes. |
| **Plan** | Etapas y tareas con resumen, tablero y cronograma. |

**Pizarra y mesa de trabajo.** Usan el motor web del sistema: WebView2 en Windows, el de Safari en macOS y WebKitGTK
(o WPE WebKit) en Linux; si en Linux no está, instale `libwebkit2gtk-4.1` y toque **Reintentar**. Lo mismo vale para
las secciones HTML, SVG y Mermaid vivas. Se pueden apagar en **Ajustes › Canvas**.

**Mermaid en la pizarra.** Mientras dibuja, el botón **Diagrama Mermaid** del riel (o **Insertar diagrama Mermaid** en
el menú **…**) abre un cuadro: pegue o escriba el diagrama, mire la vista previa y toque **Insertar**. Queda como
elementos que se pueden editar. Pegar un diagrama en la pizarra abre el mismo cuadro, que también deja pegarlo como texto,
y si el diagrama tiene un error, el cuadro lo dice. Los de flujo, secuencias y clases entran como elementos; los demás
(Gantt, torta…), como imagen. Los agentes también pueden dibujar un diagrama Mermaid en la pizarra; si usted no la tiene
abierta, se dibuja cuando la abre.

**Con los agentes.** Pídale a un agente de la [Terminal](terminal.md) «hazlo en un canvas»: Claude Code, Codex, Gemini
CLI y Copilot reciben Claupet Canvas al abrirse (es un servidor MCP), con el modelo que usen. El canvas aparece en la
lista de Canvas y se actualiza mientras el agente lo edita; lo que acaba de cambiar se marca un momento. La Console no
cambia de vista sola: cuando la sesión termina su turno, un aviso abajo a la derecha dice qué sesión terminó qué canvas,
con **Ver canvas** y **Cerrar**. El agente no reescribe
todo: cambia el pedazo que hace falta, así que puede seguir escribiendo usted en otra sección. Lo que usted le pide desde
el canvas (Ctrl+J o el chat de la mesa de diseño) va a una sesión del proyecto del canvas, nunca a la de otro; si no hay
ninguna, se abre una en su carpeta.

**La lista.** Los canvas se agrupan por el proyecto (la carpeta) en que se hicieron, como las sesiones de la Terminal:
primero el que tiene el canvas más reciente y, al final, los que no son de ningún proyecto. El título de cada proyecto se
pliega al tocarlo. Cada canvas muestra un punto de color por cada agente que trabajó en él y los modelos con que lo hizo,
juntos (por ejemplo, «Opus 5.5, Fable 5.2»; los cambios hechos antes de la 2.7.1 no guardaban el modelo y muestran el
agente), usted al final, y hace cuánto cambió, que se actualiza solo. Al pasar el mouse se ve cada agente con sus modelos;
las versiones y las secciones también dicen con qué modelo se hicieron. **Buscar** encuentra por título, por proyecto, por
agente o por modelo.

**Borrar.** Un canvas borrado va a la papelera: **Deshacer**, en el aviso, lo devuelve con todo su historial. Pasados 30
días se borra del todo.

**Comentarios.** El botón de comentario de cada sección deja una nota (para la IA o para usted). Los agentes los leen,
los responden y los marcan como resueltos.

**Versiones.** Cada cambio, suyo o de un agente, es una versión nueva. **Versiones** muestra quién cambió qué y permite
volver a una anterior (la de ahora queda guardada).

**Editar.** El lápiz de cada sección la abre para escribir. Ctrl+Intro o un clic afuera la guarda, y también cambiar de
canvas o cerrar la ventana; **Esc descarta lo escrito**. Ctrl+K busca e inserta, Ctrl+N crea un canvas y Ctrl+J le pide un
cambio a la IA.

**Ligar a un plan.** El botón de enlace de la barra liga el canvas a un plan. Se ve su avance en la barra y, al tocarlo,
sus detalles en [Proyectos](#proyectos). Un canvas se liga a un solo plan; un plan puede tener varios canvas. Un agente
también puede ligarlos.

**Exportar.** PDF, Word, Markdown, una página HTML que se abre sola en cualquier navegador, o JSON. También **Ver en el
navegador**. El PDF necesita Microsoft Edge, Google Chrome o Chromium; cada sección HTML o SVG va en sus propias hojas,
entera y con sus colores. La página HTML dibuja sus diagramas sin internet; con ellos pesa unos 6 MB más. En Word,
los diagramas y el HTML van como texto.

**Desde otras apps.** **⋯ › Usar desde otras apps** copia la configuración MCP para pegarla en Claude Desktop, Cursor,
VS Code o cualquier app con MCP: sus modelos verán y editarán los mismos canvas. A mano, el comando es
`Claupet --canvas-mcp`.

Se guardan en la carpeta de datos de Claupet, en `Canvas` (en Windows, `%APPDATA%\Claupet\Canvas`).

## Proyectos

Los planes (`*.plan.json`) de las carpetas vinculadas en la Terminal, cada uno con su avance y sus atrasos. Los escriben las
IAs (con las herramientas `plan_*`) o usted: el archivo sigue en la carpeta del proyecto, y lo que cambia ahí se ve solo. El
**+** crea un plan o abre uno de otra carpeta.

| Vista | Qué muestra |
|---|---|
| **Resumen** | El avance, lo atrasado y bloqueado, lo que se puede hacer ahora y cada etapa. |
| **Tablero** | Las tareas por estado. Arrastre una tarjeta a otra columna para cambiar su estado. |
| **Cronograma** | Las barras por día, las dependencias, los hitos y la línea de hoy. |
| **Diagrama** | Qué depende de qué. Al pasar el mouse se resalta la cadena de una tarea; Ctrl+rueda acerca o aleja. |
| **Métricas** | El avance real contra el ideal y las horas reales contra las estimadas. |
| **Actividad** | Quién hizo qué y cuándo, desde que Claupet ve el plan. |

**Buscar.** Arriba de la lista se busca por proyecto o por tarea; la lupa de la barra atenúa lo que no coincide dentro del
plan, y **Ctrl+K** busca en todos. El embudo filtra por atrasadas, bloqueadas, listas o en curso. Las teclas 1 a 6 cambian de vista.

**Una tarea.** Al tocarla se abre su detalle: su estado (se guarda en el archivo), sus horas, lo que necesita y lo que la
espera. **Trabajar en esto** pone la tarea en curso y abre una sesión de Claude Code en la carpeta del proyecto que empieza a
trabajar de una vez: con el plan, la etapa, las notas y lo que ya está hecho, y la indicación de marcar la tarea al terminar. La
barra de abajo le pide un cambio a una sesión de esa misma carpeta (si no hay, abre una que empieza con su pedido).

**Canvas del plan.** El botón de canvas de la barra abre los que están ligados a este plan o crea uno nuevo, ya ligado.

**Exportar a PDF.** El botón de la barra guarda la vista que se ve o todo el plan como un informe: hojas carta en blanco,
con el mismo contenido en tablas y gráficos pensados para leer o imprimir, sea cual sea el tema. Lo que no cabe sigue en
la hoja siguiente.

## Especialistas

> [!NOTE]
> **Experimental.** Esta vista todavía no está terminada: puede cambiar o fallar.

Un especialista es un agente con nombre, rol, instrucciones y herramientas. Por ejemplo, un «Revisor de PRs» con
Claude Code, sus reglas para revisar y el servidor de GitHub. Se usa dentro de cualquier pestaña de la Terminal
(eligiéndolo en la caja o con `@`, ver [Terminal](terminal.md#especialistas-y-otras-sesiones)) o se abre aparte, en
una pestaña propia.

- Con **+** se crea uno. El nombre y el rol se escriben en el mismo lugar; tocando el ícono grande se cambian el
  color y el ícono. Todo se guarda solo.
- **Agente**: Claude Code, Codex, Gemini, Copilot u OpenCode. Con Claude Code también se eligen el modelo y el esfuerzo.
- **Carpeta**: dónde abre; si no se elige, en la del proyecto que se está usando.
- **Herramientas**: el canvas de Claupet y los servidores MCP de sus extensiones. El escudo dice si el agente
  pide permiso antes de usar cada una o la usa sin preguntar. El **+** lleva a las extensiones para sumar más.
- **Buscar**, arriba de la lista, filtra por nombre o rol.
- **▶ Abrir** lo abre como una pestaña de la Terminal (en la lista, ▶ aparece al pasar el mouse). También aparece en el menú **+** de la Terminal.
- Los que traen las extensiones están en **De extensiones**, de solo lectura: **Duplicar** hace una copia suya.
- En **⋯** está **Exportar como .json**, para compartirlo.

## Ajustes

Todas las opciones de Claupet, en secciones: **General**, **Avisos**, **Apariencia**, **Mascota**,
**Asistente**, **Extensiones**, **Isla**, **Cuentas**, **Skills**, **Consumo** y **Terminal**. Los
ajustes rápidos del ícono traen solo lo de todos los días; aquí está todo.

Las listas para elegir se manejan también con el teclado: flechas, **Intro** para elegir y **Esc** para
cerrar.

Arriba de la lista de secciones está el campo **Buscar en Ajustes**: haga clic en él o pulse **Ctrl+K** dentro de Ajustes. La búsqueda se abre sobre el campo, con los resultados debajo; al elegir uno, lleva a esa opción y la marca un momento.

Cada opción está explicada en [Ajustes](ajustes.md).

## Accesos directos

*Solo en Windows.* En **Ajustes › General › Accesos directos**:

- **En el menú Inicio** (encendido de entrada).
- **En el escritorio**.

Los dos abren Claupet Console con el ícono de Claupet. Si Claupet no estaba abierta, la abren también.

---

[← Uso, actividad e historial](uso.md) · [Índice](../README.md) · [Claupet Terminal →](terminal.md)
