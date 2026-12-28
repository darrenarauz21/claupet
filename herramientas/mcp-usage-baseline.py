#!/usr/bin/env python3
"""Score one sanitized JSONL record per completed session. Keep raw logs local."""
import argparse
import collections
import json
from pathlib import Path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("events", type=Path, help="Sanitized JSONL; one run record per line")
    parser.add_argument("--tasks", type=Path, default=Path(__file__).with_name("mcp-usage-baseline-tasks.json"))
    args = parser.parse_args()
    spec = json.loads(args.tasks.read_text(encoding="utf-8"))
    tasks = {task["id"]: task for task in spec["tasks"]}
    names = {name: family for family, tools in spec["families"].items() for name in tools}
    runs = {}
    for line in args.events.read_text(encoding="utf-8").splitlines():
        if not line.strip():
            continue
        event = json.loads(line)
        required = ("agent", "version", "model", "settings", "task_id", "run_id", "tool_calls")
        absent = [field for field in required if field not in event]
        if absent:
            raise ValueError(f"Missing required run metadata {absent} on line {len(runs) + 1}")
        key = (event["agent"], event["run_id"])
        if key in runs:
            raise ValueError(f"Duplicate run record: {key}")
        runs[key] = {"meta": event, "tools": event.get("tool_calls", []), "tokens": event.get("tokens")}

    totals = collections.defaultdict(lambda: collections.Counter())
    for (agent, run_id), run in runs.items():
        meta = run["meta"]
        task = tasks[meta["task_id"]]
        called = run["tools"]
        families = {names.get(tool, "") for tool in called}
        expected = set(task["expected"])
        missing = expected - families
        wrong = [tool for tool in called if tool not in task.get("allowed_tools", [])]
        required_missing = [tool for tool in task.get("required_tools", []) if tool not in called]
        progress_states = meta.get("progress_states", [])
        states_missing = any(
            not ("done" in progress_states or "failed" in progress_states) if state == "done_or_failed"
            else state not in progress_states
            for state in task.get("progress_states", [])
        )
        miss = bool(missing or required_missing or states_missing)
        passed = not miss and not wrong
        row = totals[agent]
        row.update(runs=1, passes=int(passed), misses=int(miss), wrong_calls=len(wrong),
                   expected_families=len(expected), hit_families=len(expected & families),
                   expected_tools=len(task.get("required_tools", [])),
                   hit_tools=len(task.get("required_tools", [])) - len(required_missing))
        if isinstance(run["tokens"], (int, float)) and not isinstance(run["tokens"], bool):
            row["token_sum"] += run["tokens"]
            row["token_runs"] += 1
        token_text = str(run["tokens"]) if run["tokens"] is not None else "n/a"
        print(f"{agent} {run_id} {meta['task_id']}: {'PASS' if passed else 'MISS'}; "
              f"wrong={len(wrong)}; version={meta.get('version','?')}; model={meta.get('model','?')}; "
              f"settings={json.dumps(meta.get('settings', {}), ensure_ascii=False)}; tokens={token_text}")

    print("\nAgent | runs | pass | miss | wrong calls | expected-tool rate | wrong-tool rate | tokens/session")
    for agent, row in sorted(totals.items()):
        expected = row["expected_tools"] or row["expected_families"]
        hits = row["hit_tools"] if row["expected_tools"] else row["hit_families"]
        tool_calls = sum(1 for (a, _), run in runs.items() if a == agent for _ in run["tools"])
        expected_rate = f"{hits}/{expected} ({hits / expected:.1%})" if expected else "n/a"
        wrong_rate = f"{row['wrong_calls']}/{tool_calls} ({row['wrong_calls'] / tool_calls:.1%})" if tool_calls else "n/a"
        token_runs = row["token_runs"]
        run_label = "run" if token_runs == 1 else "runs"
        token_average = f"{row['token_sum'] / token_runs:.0f} tokens ({token_runs} {run_label})" if token_runs else "n/a (0 runs)"
        print(f"{agent} | {row['runs']} | {row['passes']} | {row['misses']} | {row['wrong_calls']} | "
              f"{expected_rate} | {wrong_rate} | {token_average}")


if __name__ == "__main__":
    main()
