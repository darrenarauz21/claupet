"""Mide Claupet Terminal: abrir un agente y un shell, la primera salida, los cuadros con mucha salida y la memoria.

Compila las pruebas en Release y corre los casos de Claupet.Tests/MedirTerminal.cs, cada uno en su propio proceso y de a
uno (a la vez se estorbarían). Los datos los genera el código: son iguales en cualquier equipo. No abre la app, no usa
ninguna cuenta ni internet, y no toca la carpeta de datos.

    python herramientas/medir_terminal.py --label base
    python herramientas/medir_terminal.py --label cambio --against base     compara con una medición anterior
    python herramientas/medir_terminal.py --label base --only cuadros-shell --runs 5

Qué mide:
  agente         un agente de mentira (Node) que habla ACP y responde al instante: abrir la sesión, la primera salida y leer
                 una respuesta de 4000 partes. «solo_node» es lo que tarda Node por su cuenta, para restarlo
  shell          el primer shell del equipo: abrirlo, la primera salida de un comando y leer un archivo de 20 000 líneas
  cuadros        abrir una conversación de 250 turnos y dibujar cada cuadro mientras llega una respuesta
  cuadros-shell  dibujar cada cuadro mientras un comando escribe 200 líneas por cuadro; «leer» es la parte sin dibujo
  memoria        lo que ocupa dentro de Claupet cada conversación de 250 turnos, y además la que se ve. El proceso del
                 agente va aparte

Los cuadros van a 60 por segundo, uno cada 16,7 ms: «media» es lo que se trabaja en cada uno y «mas_de_16ms», el
porcentaje que no llega. Se dibuja con Skia en memoria, sin tarjeta gráfica ni ventana: sirve para comparar un antes y
un después en el mismo equipo, no como lo que se ve en pantalla.
Cuenta la segunda vez, con el código ya compilado; «en_frio» es la primera en un proceso nuevo.
Las animaciones van apagadas: sin pantalla, el círculo que gira obliga a dibujar muchas veces por cuadro y tapa lo demás.
El arranque de la app lo mide medir_arranque.py.

El resumen (mediana y máximo de las vueltas) queda en paquetes/_medir/terminal-<etiqueta>.json. Hace falta Node.
Solo usa la biblioteca estándar.
"""
import argparse
import json
import os
import platform
import statistics
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "paquetes", "_medir")
TESTS = os.path.join(ROOT, "Claupet.Tests", "Claupet.Tests.csproj")
CASES = {"agente": "Agente", "shell": "Shell", "cuadros": "Cuadros", "cuadros-shell": "CuadrosDelShell", "memoria": "Memoria"}


def run(case):
    """Una vuelta de un caso, en un proceso nuevo."""
    handle, path = tempfile.mkstemp(prefix="claupet-medir-", suffix=".jsonl")
    os.close(handle)
    try:
        result = subprocess.run(
            ["dotnet", "test", TESTS, "-c", "Release", "--no-build", "--filter", f"FullyQualifiedName=Claupet.Tests.MedirTerminal.{CASES[case]}"],
            env={**os.environ, "CLAUPET_MEDIR": path}, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=300)
        with open(path, encoding="utf-8") as h:
            lines = h.read().splitlines()
        if result.returncode != 0 or not lines:
            sys.exit(f"No se pudo medir «{case}»:\n{result.stdout[-2000:]}{result.stderr[-500:]}")
        return json.loads(lines[-1])["medidas"]
    finally:
        os.remove(path)


def summarize(runs):
    return {key: {"mediana": round(statistics.median(r[key] for r in runs), 1), "max": round(max(r[key] for r in runs), 1)} for key in runs[0]}


def table(results, before):
    lines = ["| Caso | Medida | Mediana | Máx |" + (" Antes | Cambio |" if before else ""), "|---|---|---|---|" + ("---|---|" if before else "")]
    for case, values in results.items():
        for key, v in values.items():
            line = f"| {case} | {key} | {v['mediana']} | {v['max']} |"
            if before:
                old = before.get(case, {}).get(key, {}).get("mediana")
                line += f" {'' if old is None else old} | {f'{(v['mediana'] - old) * 100 / old:+.0f} %' if old else ''} |"
            lines.append(line)
    return "\n".join(lines)


def main():
    parser = argparse.ArgumentParser(description="Mide Claupet Terminal.")
    parser.add_argument("--label", required=True, help="nombre de esta medición (base, sin-recolocar…)")
    parser.add_argument("--against", help="etiqueta de otra medición con la que se compara")
    parser.add_argument("--runs", type=int, default=3, help="vueltas de cada caso (3)")
    parser.add_argument("--only", choices=list(CASES), action="append", help="solo esos casos")
    options = parser.parse_args()

    before = None
    if options.against:
        with open(os.path.join(OUT, f"terminal-{options.against}.json"), encoding="utf-8") as h:
            before = json.load(h)["resultados"]
    if subprocess.run(["dotnet", "build", TESTS, "-c", "Release", "-v", "q", "--nologo"]).returncode != 0:
        sys.exit("No compiló.")
    results = {}
    for case in options.only or CASES:
        print(f"  {case}: {options.runs} vueltas…", flush=True)
        results[case] = summarize([run(case) for _ in range(options.runs)])

    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, f"terminal-{options.label}.json"), "w", encoding="utf-8") as h:
        json.dump({"sistema": platform.platform(), "nucleos": os.cpu_count(), "vueltas": options.runs, "resultados": results}, h, ensure_ascii=False, indent=2)
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    print(f"\n{platform.platform()} · {os.cpu_count()} núcleos · {options.runs} vueltas\n\n{table(results, before)}")


if __name__ == "__main__":
    main()
