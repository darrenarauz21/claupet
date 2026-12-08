# Claupet IDE: cómo seguir

El plan está en `claupet-ide.plan.json` (esta carpeta): Claupet lo muestra en Proyectos y las herramientas `plan_*` lo editan. Al empezar una tarea, ponerla `en-curso`; al terminarla, `revision` o `hecho`.

## Dónde quedó

- Rama `feature/ide-explorador` (sale de `development`, sin PR todavía). Trabajar en un worktree propio.
- Hecho (etapa 1, núcleo): árbol del proyecto con marcas de git; crear, F2, Supr a la Papelera y arrastrar, con Deshacer; Ctrl+P; buscar en los archivos (Ctrl+Mayús+F); «Abiertos» con los grupos de pestañas; íconos por tipo (`Console/FileKinds.cs`); imágenes en el editor.
- Prototipo aprobado: Canvas «IDE: explorador y Ctrl+P» (id 20261203-62ba31). Su sección «Terminal ↔ IDE, desmenuzado» describe las piezas i1 a i5.
- Falta: que la persona lo pruebe en la app y el PR a `development` (solo cuando lo pida).

## Siguiente

1. i0: decidir si la Terminal de abajo del IDE es la misma sesión que su pestaña.
2. Piezas 1 y 4 (contexto IDE → sesión; cambios por sesión con Aceptar / Deshacer), luego 2 y 5, y los comandos al final.
3. i6 (vista previa de Markdown y HTML) e i7 (posiciones de los paneles).

## Para probar

- Compilar: `dotnet build Claupet.Avalonia/Claupet.Avalonia.csproj` (SDK de .NET 10).
- Abrir junto al Claupet instalado: `Claupet.exe --console --prueba [archivo]`. Usa una carpeta temporal (`%TEMP%\claupet-prueba`) con copia de los ajustes y proyectos, y su propio mutex y pipe.
- Pruebas del editor: `dotnet test Claupet.Tests --filter "FullyQualifiedName~EditorExplorador"`.

## Acordado con la persona

- Prototipo HTML en Claupet Canvas antes de cada pantalla grande; acciones con ícono, no con texto.
- Nada de franjas o bordes de color de acento para marcar lo activo: fondo suave.
- Commits sin coautoría ni informe de pruebas; push y PR solo a pedido; nunca `git add .`.
