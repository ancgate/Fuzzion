"""Compare two BenchmarkDotNet JSON reports and fail on slowdowns.

Usage:
    python tools/benchmarks/compare.py BASE_DIR HEAD_DIR [--threshold 0.20]

Each directory is a BenchmarkDotNet artifacts folder (or any folder) containing
*-report*.json files, produced with `--exporters json`. Benchmarks are matched by
their full name including parameters.

Exits with 1 when any benchmark's mean time grew by more than the threshold (20% by
default), and also when the results cannot be trusted: a side has no results at all (for
example, its build failed), or a report lists a benchmark without a measurement (it
failed to run). A benchmark that exists on only one side, such as a class added by the
head, is listed as "new" or "removed" and does not fail the comparison.
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path


def load(folder: Path) -> tuple[dict[str, float], list[str]]:
    """Mean time of each measured benchmark, and the names of benchmarks without a measurement."""
    means: dict[str, float] = {}
    failed: list[str] = []
    for report in folder.rglob("*-report*.json"):
        data = json.loads(report.read_text(encoding="utf-8"))
        for benchmark in data.get("Benchmarks", []):
            # DisplayInfo names the class, method and job; Parameters holds e.g. "Length=64".
            key = f'{benchmark.get("DisplayInfo", "")} {benchmark.get("Parameters", "")}'.strip()
            stats = benchmark.get("Statistics") or {}
            if stats.get("Mean") is None:
                failed.append(key)
            else:
                means[key] = float(stats["Mean"])
    return means, failed


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("base", type=Path)
    parser.add_argument("head", type=Path)
    parser.add_argument("--threshold", type=float, default=0.20, help="allowed slowdown, as a fraction (default 0.20)")
    args = parser.parse_args()

    (base, base_failed), (head, head_failed) = load(args.base), load(args.head)

    problems = []
    for side, folder, means, failed in (("base", args.base, base, base_failed), ("head", args.head, head, head_failed)):
        if not means:
            problems.append(f"No benchmark results found for the {side} in {folder}: did its build or run fail?")
        problems.extend(f"No measurement for {name} on the {side}: it failed to run." for name in failed)
    if problems:
        for problem in problems:
            print(problem, file=sys.stderr)
        print("Not comparing: the results are incomplete.", file=sys.stderr)
        return 1

    failures = 0
    print(f"{'benchmark':<90} {'base (ns)':>14} {'head (ns)':>14} {'change':>8}")
    for name in sorted(head):
        if name not in base:
            print(f"{name:<90} {'-':>14} {head[name]:>14.1f} {'new':>8}")
            continue
        change = head[name] / base[name] - 1
        flag = ""
        if change > args.threshold:
            flag = "  SLOWER"
            failures += 1
        print(f"{name:<90} {base[name]:>14.1f} {head[name]:>14.1f} {change:>+7.1%}{flag}")
    for name in sorted(set(base) - set(head)):
        print(f"{name:<90} {base[name]:>14.1f} {'-':>14} {'removed':>8}")

    if failures:
        print(f"\n{failures} benchmark(s) more than {args.threshold:.0%} slower than the base.", file=sys.stderr)
        return 1
    print(f"\nNo benchmark is more than {args.threshold:.0%} slower than the base.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
