---
id: calidad.codigo
tipo: calidad
titulo: Código
resumen: Sin código muerto ni duplicado, con componentes y buenas prácticas
aplica: ["**/*"]
etiquetas: [codigo, componentes, duplicado, codigo-muerto, buenas-practicas, calidad]
prioridad: obligatoria
formato: 1
actualizado: 2026-12-07
---

## Reglas

- [sin-codigo-muerto] El cambio no deja código muerto: lo que reemplaza se borra (funciones, clases, variables, parámetros, ramas, imports, estilos y archivos que quedan sin uso). Nada comentado «por si acaso» ni renombrado a `old` o `unused`: para volver atrás está git.
- [muerto-de-antes] El código muerto que ya estaba y el cambio no toca se avisa; no se borra sin pedirlo.
- [buscar-antes] Antes de escribir algo nuevo se busca si el proyecto ya lo tiene: un componente, una función, un estilo o una constante.
- [componentes] La interfaz se arma con los componentes del proyecto. Lo que se repite (un botón, una fila, una tarjeta, un menú) se vuelve un componente con parámetros, no se copia y se ajusta.
- [sin-duplicar] Sin código duplicado: la lógica que aparece dos veces se extrae a una función o un componente compartido. Los colores, textos, límites y rutas tienen un solo lugar donde se definen.
- [responsabilidad] Cada función, clase o componente hace una cosa y su nombre dice cuál. Si para explicarlo hace falta un «y», se separa.
- [sin-magia] Sin valores mágicos sueltos: un número o un texto con significado va en una constante o un ajuste con nombre.
- [errores] Los errores se manejan donde se pueden resolver o explicar; no se tragan en silencio.
- [estilo-del-proyecto] Se sigue la forma que ya usa el proyecto (nombres, estructura, patrones) aunque haya otra posible.
