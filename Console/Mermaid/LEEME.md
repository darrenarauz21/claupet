# Mermaid

`mermaid.min.js` es Mermaid **12.4.0** tal cual viene en su paquete de npm (`package/dist/mermaid.min.js`), con su
licencia MIT en `LICENSE`. Va dentro de Claupet (recurso `canvas/mermaid.min.js`) para que Claupet Canvas dibuje los
diagramas que su dibujo propio no hace (secuencias, Gantt, clases, estados…) sin pedir nada a internet.
También dibuja los del HTML y el PDF exportados: la página lo lleva adentro, con su licencia (recurso
`canvas/mermaid-LICENSE`), solo si tiene alguno.

- Paquete: `npm pack mermaid@12.4.0`, integridad `sha512-j2gvsGUFeS/53WdYLl9H5G2YtMZX9G/PlCvV3E5Pf4j5XSnK19DwazU6wki7OTcKeYKed7+qujRDLhy8NV2zBg==` (la del registro).
- `mermaid.min.js`: SHA-256 `c0891e4c0413d0710ad193b431d8cbbe9d031636e51c467d11daa4721ba22094`.

Para cambiar de versión: bajar el paquete con `npm pack mermaid@<versión>`, comprobar su integridad contra la de
`npm view mermaid@<versión> dist.integrity`, copiar `package/dist/mermaid.min.js` y `package/LICENSE`, y actualizar
esta nota y `THIRD_PARTY_NOTICES.md`. No se edita a mano.
