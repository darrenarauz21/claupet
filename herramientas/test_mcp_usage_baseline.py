"""Small CLI regression check for empty tool denominators and missing token totals."""
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parent
SCRIPT = ROOT / "mcp-usage-baseline.py"


class BaselineScriptTests(unittest.TestCase):
    def test_empty_tool_rates_and_partial_token_average(self):
        records = [
            {"agent": "no-tools", "version": "1", "model": "m", "settings": None,
             "task_id": "T1", "run_id": "none-1", "tool_calls": [], "tokens": None},
            {"agent": "partial-tokens", "version": "1", "model": "m", "settings": None,
             "task_id": "T3", "run_id": "some-1", "tool_calls": ["canvas_create"], "tokens": 120},
            {"agent": "partial-tokens", "version": "1", "model": "m", "settings": None,
             "task_id": "T1", "run_id": "some-2", "tool_calls": [], "tokens": None},
        ]
        with tempfile.TemporaryDirectory(prefix="claupet-mcp-baseline-test-") as folder:
            events = Path(folder) / "runs.jsonl"
            events.write_text("".join(json.dumps(record) + "\n" for record in records), encoding="utf-8")
            result = subprocess.run([sys.executable, str(SCRIPT), str(events)], capture_output=True, text=True)

        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("no-tools | 1 | 1 | 0 | 0 | n/a | n/a | n/a (0 runs)", result.stdout)
        self.assertIn("partial-tokens | 2 | 2 | 0 | 0 | 1/1 (100.0%) | 0/1 (0.0%) | 120 tokens (1 run)", result.stdout)


if __name__ == "__main__":
    unittest.main()
