# Componentes de terceros

Claupet se distribuye bajo la licencia MIT (ver [LICENSE](LICENSE)). Los paquetes de un solo archivo
incluyen las bibliotecas de esta lista, cada una con su propia licencia.

## Bibliotecas incluidas

| Componente | Versión | Licencia | Fuente |
|---|---|---|---|
| Whisper.net | 1.9.1 | MIT, © 2024 sandrohanea | https://github.com/sandrohanea/whisper.net |
| Whisper.net.Runtime (whisper.cpp) | 1.9.1 | MIT | https://github.com/ggml-org/whisper.cpp |
| Microsoft.ML.OnnxRuntime | 1.20.1 | MIT, © Microsoft Corporation | https://github.com/microsoft/onnxruntime |
| System.Speech | 10.0.14 | MIT, © .NET Foundation | https://github.com/dotnet/runtime |
| Avalonia (Claupet Console; la app de Linux y macOS) | 12.2.1 | MIT | https://github.com/AvaloniaUI/Avalonia |
| AvaloniaEdit (el motor del editor de Claupet Console) | 12.0.0 | MIT | https://github.com/AvaloniaUI/AvaloniaEdit |
| XTerm.NET (la pantalla completa de los shells de Claupet Terminal) | 3.0.0 | MIT | https://github.com/tomlm/XTerm.NET |
| Porta.Pty (los shells de Claupet Terminal en Linux y macOS, con su ayudante nativo) | 2.2.3 | MIT | https://github.com/tomlm/Porta.Pty |
| Markdig (los .md de la vista de archivos de Claupet Terminal) | 1.4.1 | BSD-2-Clause, © Alexandre Mutel | https://github.com/xoofx/markdig |
| QRCoder (el código para vincular un teléfono) | 1.10.0 | MIT, © 2013-2025 Raffael Herrmann, © 2024-2025 Shane Krueger | https://github.com/Shane32/QRCoder |
| Microsoft.Web.WebView2 (las secciones HTML y SVG vivas de Claupet Canvas y los permisos, las descargas y las herramientas de desarrollo del Navegador, en Windows; solo su núcleo) | 1.0.4314.35 | BSD-3-Clause, © Microsoft Corporation | https://aka.ms/webview |
| Avalonia.Controls.WebView (el Navegador de Claupet Console y, en macOS y Linux, las páginas vivas de Claupet Canvas, con el motor web de cada sistema) | 12.1.2 | MIT, © AvaloniaUI OÜ | https://github.com/AvaloniaUI/Avalonia.Controls.WebView |
| Mermaid (los diagramas de Claupet Canvas que no son de flujo; su licencia va en `Console/Mermaid/LICENSE`) | 12.4.0 | MIT, © Knut Sveidqvist | https://github.com/mermaid-js/mermaid |
| Excalidraw (la pizarra de Claupet Canvas, armada en `Console/Pizarra/pagina`; los avisos de sus partes van en `LICENCIAS.txt`) | 0.18.1 | MIT, © Excalidraw | https://github.com/excalidraw/excalidraw |
| Fuentes de la pizarra: Excalifont, Virgil, Nunito, Lilita One, Cascadia Code y Assistant (vienen con Excalidraw; el aviso de cada una y el texto completo de la licencia van en `Console/Pizarra/LICENCIAS-FUENTES.txt`, que la app deja al lado de `LICENCIAS.txt`) | las de Excalidraw 0.18.1 | SIL Open Font License 1.1 (Cascadia Code: © 2019 Microsoft Corporation, con el nombre reservado «Cascadia Code», según su repositorio); el © de cada autor va en ese archivo | https://openfontlicense.org |
| Comic Shanns Mono (fuente de la pizarra; aviso y licencia en `Console/Pizarra/LICENCIAS-FUENTES.txt`) | 1.3.0 | MIT, © 2018 Shannon Miwa y otros | https://github.com/jesusmgg/comic-shanns-mono |
| Liberation Sans (fuente de la pizarra; su aviso, el acuerdo de licencia de Liberation 1.x con sus excepciones y el texto completo de la GPL v2 van en `Console/Pizarra/LICENCIAS-FUENTES.txt`) | 1.05 | GNU GPL v2 con las excepciones de Red Hat para Liberation 1.x (la de fuentes incrustadas en documentos); © 2007 Ascender Corporation, © 2007-2011 Red Hat, Inc. | https://github.com/liberationfonts/liberation-fonts |
| mermaid-to-excalidraw (de Mermaid a elementos de la pizarra) | 3.6.0 | MIT, © Excalidraw | https://github.com/excalidraw/mermaid-to-excalidraw |
| pele (lee Mermaid para el conversor) | 1.13.0 | MIT, © kepano | https://github.com/obsidianmd/pele |
| React y React DOM (dentro de la pizarra) | 19.3.1 | MIT, © Meta Platforms, Inc. and affiliates | https://github.com/facebook/react |
| SkiaSharp (con Skia) | 3.119.4 | MIT, © Microsoft Corporation (Skia: BSD-3-Clause) | https://github.com/mono/SkiaSharp |
| HarfBuzzSharp (con HarfBuzz) | 8.3.1.3 | MIT, © Microsoft Corporation (HarfBuzz: Old MIT) | https://github.com/mono/SkiaSharp |
| ANGLE (Avalonia.Angle.Windows.Natives) | 2.1.27548.20260419 | BSD-3-Clause, © The ANGLE Project Authors | https://chromium.googlesource.com/angle/angle |
| Microsoft.ICU.ICU4C.Runtime (Linux) | 72.1.0.3 | Unicode License | https://www.unicode.org/copyright.html |

El texto completo de cada licencia viene en su paquete NuGet.

Las copias que atienden teléfonos llevan además `claupet-link`, un programa en Rust. Sus componentes y el texto de cada
licencia (MIT, Apache 2.0, BSD y otras permisivas) quedan en `telefonos/programa/LICENCIAS.txt`, en la carpeta de datos.

## Modelos que se descargan al usarlos

La app no incluye estos modelos ni programas: los baja (de Hugging Face y de GitHub) la primera vez que
se activa la función.

| Modelo | Uso | Licencia | Fuente |
|---|---|---|---|
| Whisper `ggml-small.bin` | Micrófono (voz a texto) | MIT | https://huggingface.co/ggerganov/whisper.cpp |
| Supertonic 3 | Voz de Claupet (texto a voz) | BigScience Open RAIL-M | https://huggingface.co/supertone-oss-archive/supertonic-3 |
| Qwen3.5 0.8B, 2B o 4B (GGUF Q4_K_M de Unsloth) | Modelo local de la mascota y la isla | Apache 2.0 | https://huggingface.co/Qwen |
| llama.cpp `llama-server` b11913 (CPU x64) | Corre el modelo local | MIT; incluye LLVM OpenMP (Apache 2.0 con excepción LLVM) | https://github.com/ggml-org/llama.cpp |

Open RAIL-M prohíbe ciertos usos del modelo (los de su Anexo A); quien use la voz de Claupet acepta
esas condiciones.

## Servicios en línea

Sin IA, la app solo usa internet para el clima de Ajustes › Respuestas:

| Servicio | Para qué | Condiciones |
|---|---|---|
| [Open-Meteo](https://open-meteo.com) | Pronóstico y búsqueda de ciudades | Uso no comercial sin clave; datos bajo CC BY 4.0 |
| [ipwho.is](https://ipwho.is) | La ciudad por la IP, si «Mi ciudad» es automática | Uso no comercial sin clave |

## Marcas

Claupet es un proyecto personal y no oficial, sin relación con Anthropic. «Claude» y «Claude Code»
son marcas de Anthropic, PBC.
