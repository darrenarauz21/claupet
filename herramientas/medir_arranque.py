"""Mide el arranque de Claupet en Windows: el hook, la bandeja y Claupet Console.

Publica el .exe igual que la Release (empaquetar.publish) en paquetes/_medir/<etiqueta>/ y lo abre varias veces
con --trial, así los datos van a %TEMP%\\claupet-prueba y nunca se toca la carpeta de datos real. La bandeja y la
Console se abren además con --preview, para que convivan con la instalada sin tocar sus hooks ni el inicio.

    python herramientas/medir_arranque.py --label base
    python herramientas/medir_arranque.py --label base --exe <ruta/Claupet.exe>   mide un .exe ya hecho

Qué mide:
  hook      tiempo completo de «Claupet.exe --hook» con un evento de ejemplo (lo que paga Claude Code en cada evento)
            y la marca main (cuánto tarda .NET en llegar a Main)
  bandeja   marcas de StartupTrace: main, avalonia, framework, tray, mascot e idle (el hilo de la interfaz quedó libre), y la
            memoria a los segundos indicados
  console   marcas main, framework, console e idle, y la memoria

La primera vuelta de cada caso va aparte («fría»): incluye extraer las bibliotecas nativas del .exe a %TEMP%\\.net.
El resto se resume en mediana y máximo. El resultado queda en paquetes/_medir/<etiqueta>.json y en una tabla.

Al terminar cada vuelta se cierra el proceso a la fuerza: el ícono de la bandeja de prueba puede quedar un momento
en el área de notificación hasta pasar el ratón por encima.

Solo usa la biblioteca estándar.
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import json
import os
import statistics
import subprocess
import sys
import tempfile
import time

import empaquetar

ROOT = empaquetar.ROOT
OUT = os.path.join(ROOT, "paquetes", "_medir")
TRACE_VARIABLE = "CLAUPET_STARTUP_TRACE"
HOOK_EVENT = json.dumps({"hook_event_name": "Stop", "session_id": "medicion", "cwd": "C:\\medicion"}).encode()


def child_env(trace):
    """El entorno de la copia, sin las variables de la sesión de Claude ni de Claupet que la rodean."""
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith(("CLAUDE", "CLAUPET_"))}
    if trace:
        env[TRACE_VARIABLE] = trace
    return env


class Counters(ctypes.Structure):
    _fields_ = [("cb", wt.DWORD), ("PageFaultCount", wt.DWORD), ("PeakWorkingSetSize", ctypes.c_size_t),
                ("WorkingSetSize", ctypes.c_size_t), ("QuotaPeakPagedPoolUsage", ctypes.c_size_t),
                ("QuotaPagedPoolUsage", ctypes.c_size_t), ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t),
                ("QuotaNonPagedPoolUsage", ctypes.c_size_t), ("PagefileUsage", ctypes.c_size_t),
                ("PeakPagefileUsage", ctypes.c_size_t), ("PrivateUsage", ctypes.c_size_t)]


def memory_mb(pid):
    """Memoria del proceso en MB: (working set, privada)."""
    kernel32, psapi = ctypes.WinDLL("kernel32"), ctypes.WinDLL("psapi")
    handle = kernel32.OpenProcess(0x1000 | 0x0010, False, pid)  # QUERY_LIMITED_INFORMATION | VM_READ
    if not handle:
        return None, None
    try:
        counters = Counters()
        counters.cb = ctypes.sizeof(Counters)
        if not psapi.GetProcessMemoryInfo(handle, ctypes.byref(counters), counters.cb):
            return None, None
        return round(counters.WorkingSetSize / 2**20), round(counters.PrivateUsage / 2**20)
    finally:
        kernel32.CloseHandle(handle)


def read_marks(path):
    marks = {}
    try:
        with open(path, encoding="utf-8") as h:
            for line in h:
                name, _, ms = line.strip().partition("\t")
                if name and ms and name not in marks:  # la primera de cada una (la mascota se puede volver a abrir)
                    marks[name] = int(ms)
    except FileNotFoundError:
        pass
    return marks


def kill(process):
    subprocess.run(["taskkill", "/T", "/F", "/PID", str(process.pid)], capture_output=True)
    try:
        process.wait(timeout=10)
    except subprocess.TimeoutExpired:
        pass


def run_hook(exe):
    trace = os.path.join(tempfile.gettempdir(), f"claupet-medir-{os.getpid()}-{time.time_ns()}.txt")
    start = time.perf_counter()
    subprocess.run([exe, "--trial", "--hook"], input=HOOK_EVENT, env=child_env(trace), capture_output=True, timeout=60)
    result = read_marks(trace)
    result["total"] = round((time.perf_counter() - start) * 1000)
    try:
        os.remove(trace)
    except OSError:
        pass
    return result


def run_window(exe, args, until, settle, timeout=60):
    """Abre la copia, espera la marca «until» y, «settle» segundos después, mide la memoria y la cierra."""
    trace = os.path.join(tempfile.gettempdir(), f"claupet-medir-{os.getpid()}-{time.time_ns()}.txt")
    process = subprocess.Popen([exe, "--trial", "--preview", *args], env=child_env(trace),
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        deadline = time.monotonic() + timeout
        while until not in read_marks(trace):
            if process.poll() is not None or time.monotonic() > deadline:
                break
            time.sleep(0.05)
        time.sleep(settle)
        working, private = memory_mb(process.pid)
        result = read_marks(trace)
        result["ram_ws_mb"], result["ram_private_mb"] = working, private
        if until not in result:
            result["error"] = f"no llegó a «{until}» (salió con {process.poll()})"
        return result
    finally:
        kill(process)
        try:
            os.remove(trace)
        except OSError:
            pass
        time.sleep(1.5)  # que suelte el mutex y las tuberías antes de la siguiente


def summarize(runs):
    keys = sorted({k for r in runs for k, v in r.items() if isinstance(v, int)})
    summary = {}
    for key in keys:
        values = [r[key] for r in runs if isinstance(r.get(key), int)]
        if values:
            summary[key] = {"mediana": round(statistics.median(values)), "max": max(values), "n": len(values)}
    return summary


def measure(name, runs, fn):
    print(f"  {name}: {runs} vueltas…", flush=True)
    cold = fn()
    warm = [fn() for _ in range(runs - 1)]
    return {"fria": cold, "calientes": summarize(warm), "vueltas": warm}


def table(label, exe_mb, results):
    order = ["total", "main", "avalonia", "framework", *sorted(k for d in results.values() for k in d["calientes"] if k[:2] in ("t-", "p-")), "tray", "mascot", "console", "idle", "ram_ws_mb", "ram_private_mb"]
    lines = [f"Medición «{label}» · .exe de {exe_mb} MB", "",
             "| Caso | Marca | Fría | Mediana | Máx |", "|---|---|---|---|---|"]
    for case, data in results.items():
        for key in order:
            if key in data["calientes"]:
                s = data["calientes"][key]
                lines.append(f"| {case} | {key} | {data['fria'].get(key, '')} | {s['mediana']} | {s['max']} |")
        errors = {r.get("error") for r in [data["fria"], *data["vueltas"]] if r.get("error")}
        for error in errors:
            lines.append(f"| {case} | error | {error} | | |")
    lines.append("")
    lines.append("Tiempos en ms desde que empieza el proceso (hook: tiempo total visto desde fuera); memoria en MB.")
    return "\n".join(lines)


def main():
    if os.name != "nt":
        sys.exit("Por ahora solo mide en Windows.")
    parser = argparse.ArgumentParser(description="Mide el arranque de Claupet.")
    parser.add_argument("--label", required=True, help="nombre de esta medición (base, sin-compresion…)")
    parser.add_argument("--exe", help="un Claupet.exe ya publicado; si no, se publica como la Release")
    parser.add_argument("--hooks", type=int, default=15, help="vueltas del hook (15)")
    parser.add_argument("--runs", type=int, default=5, help="vueltas de la bandeja y de la Console (5)")
    parser.add_argument("--settle", type=float, default=8, help="segundos tras quedar libre antes de medir memoria (8)")
    parser.add_argument("--only", choices=["hook", "bandeja", "console"], action="append", help="solo esos casos")
    options = parser.parse_args()

    exe = options.exe
    if not exe:
        output = os.path.join(OUT, options.label)
        empaquetar.publish(empaquetar.AVALONIA, "win-x64", output, single_file=True)
        exe = os.path.join(output, "Claupet.exe")
    exe = os.path.abspath(exe)
    exe_mb = round(os.path.getsize(exe) / 2**20)

    cases = options.only or ["hook", "bandeja", "console"]
    results = {}
    if "hook" in cases:
        results["hook"] = measure("hook", options.hooks, lambda: run_hook(exe))
    if "bandeja" in cases:
        results["bandeja"] = measure("bandeja", options.runs, lambda: run_window(exe, [], "idle", options.settle))
    if "console" in cases:
        results["console"] = measure("console", options.runs, lambda: run_window(exe, ["--console"], "idle", options.settle))

    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, options.label + ".json"), "w", encoding="utf-8") as h:
        json.dump({"label": options.label, "exe": exe, "exe_mb": exe_mb, "results": results}, h, ensure_ascii=False, indent=2)
    print()
    print(table(options.label, exe_mb, results))


if __name__ == "__main__":
    main()
