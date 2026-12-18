"""Summarize the local Numa reader journal. Requires only Python's standard library."""

import argparse
from collections import Counter, defaultdict
from datetime import datetime
from decimal import Decimal
import json
from math import ceil
import os
from pathlib import Path


def load(directory):
    seen = set()
    skipped = 0
    rows = []
    for name in ("reader.previous.jsonl", "reader.jsonl"):
        path = directory / name
        if not path.exists():
            continue
        with path.open(encoding="utf-8") as journal:
            for line in journal:
                try:
                    row = json.loads(line, parse_float=Decimal)
                except json.JSONDecodeError:
                    skipped += 1
                    continue
                if row.get("schema") != 1:
                    continue
                if row["kind"] == "browser":
                    browser = row["data"]
                    key = browser["visit"], browser["document"], browser["seq"]
                    if key in seen:
                        continue
                    seen.add(key)
                rows.append(row)
    if skipped:
        print(f"Skipped {skipped} incomplete or unreadable records.")
    return rows


def summarize_provider(rows):
    groups = defaultdict(list)
    dispatched = Counter()
    for row in rows:
        data = row["data"]
        if row["kind"] == "provider" and data["tags"].get("attempts", 0):
            tags = data["tags"]
            groups[(tags["task"], tags["provider"], tags["model"])].append(tags)
        if row["kind"] == "metric" and data["name"] == "numa.provider.requests":
            dispatched[data["tags"]["task"]] += int(data["value"])

    print("\nAI usage")
    accounted = Counter()
    total = Decimal(0)
    reported_count = 0
    missing_count = 0
    for (task, provider, model), calls in sorted(groups.items()):
        requests = sum(call["attempts"] for call in calls)
        accounted[task] += requests
        reported = sum(call.get("usd", Decimal(0)) for call in calls)
        unknown_cost = sum("usd" not in call for call in calls)
        total += reported
        reported_count += len(calls) - unknown_cost
        missing_count += unknown_cost
        unknown_tokens = sum(not {"inputTokens", "outputTokens"} <= call.keys() for call in calls)
        inputs = sum(call.get("inputTokens", 0) for call in calls)
        outputs = sum(call.get("outputTokens", 0) for call in calls)
        charged = sum(call.get("chargedCents", 0) for call in calls)
        cost = f"USD {reported:f} reported" if unknown_cost < len(calls) else "cost unknown"
        print(f"  {task} / {provider} / {model} | {requests} requests, {len(calls)} model runs"
              f" | {inputs:,} reported input and {outputs:,} reported output tokens | {cost}"
              f" | {unknown_cost} runs missing cost, {unknown_tokens} missing token data"
              f" | {charged} reader credit cents settled")
    for task, count in sorted((dispatched - accounted).items()):
        print(f"  {task} | {count} dispatched requests without a completed model record in this range")
    if reported_count:
        print(f"  Total reported spend USD {total:f} across {reported_count} runs | {missing_count} more with unknown cost")
    if not groups and not dispatched:
        print("  No AI dispatches recorded.")


def summarize_performance(rows, browser):
    timings = defaultdict(list)
    incidents = Counter()
    active_hosts = set()
    for row in rows:
        kind, data = row["kind"], row["data"]
        tags = data.get("tags", {})
        if kind == "http" and (tags.get("route") == "/_blazor" or tags.get("outcome") == "disconnected"):
            continue
        label = tags.get("route") or tags.get("task") or tags.get("kind")
        if kind in {"turn", "reading-load", "reading-start", "reader-image", "provider", "http"}:
            timings[f"{kind} / {label}" if label else kind].append(data["ms"])
        if "queueMs" in tags and tags["queueMs"] > 0:
            timings[f"queue / {label or kind}"].append(tags["queueMs"])
        if kind == "metric" and data["name"] == "numa.turn.stage.duration":
            timings[f"turn stage / {tags['kind']} / {tags['stage']}"].append(data["value"])
        if kind == "metric" and data["name"] == "numa.provider.attempt.duration":
            timings[f"provider attempt / {tags['task']}"].append(data["value"])
            if tags.get("error") or tags.get("httpStatus", 0) >= 400:
                incidents[f"provider attempt / {tags.get('error') or tags['httpStatus']}"] += 1
        if kind == "server-log":
            detail = (data.get("error") or {}).get("type") or data.get("eventName") or data["eventId"]
            incidents[f"{data['level']} / {data['category']} / {detail}"] += 1
        if tags.get("error") or tags.get("status", 0) >= 500 or tags.get("httpStatus", 0) >= 400:
            incidents[f"{kind} / {tags.get('error') or tags.get('status') or tags.get('httpStatus')}"] += 1
        if kind == "host-start":
            if active_hosts:
                incidents["Earlier reader host ended without a shutdown record"] += len(active_hosts)
            active_hosts = {row["pid"]}
        if kind in {"host-error", "host-stop", "host-launcher-stop"}:
            active_hosts.discard(row["pid"])
            if kind == "host-error":
                incidents[f"Host error / {data.get('type', 'unknown')}"] += 1
    for event in browser:
        if "ms" in event:
            timings[f"browser / {event['target']}"].append(event["ms"])
        if event["kind"] == "fault":
            incidents[f"browser / {event['target']}"] += 1

    print("\nLatency in ms")
    for label, values in sorted(timings.items()):
        ordered = sorted(values)
        p95 = ordered[ceil(len(ordered) * 0.95) - 1]
        print(f"  {label} | n={len(ordered)}, p95 {p95:.1f}, max {ordered[-1]:.1f}")
    runtime = [r["data"] for r in rows if r["kind"] == "runtime"]
    if runtime:
        print(f"  Peak resident memory {max(r['workingBytes'] for r in runtime) / 2**20:.1f} MiB"
              f" | peak queued work {max(r['queuedWork'] for r in runtime)}")
    print("\nFailures and warnings")
    for label, count in incidents.most_common(20):
        print(f"  {count:>4}  {label}")
    if not incidents:
        print("  None recorded in this selection.")


def summarize_paths(browser):
    by_visit = defaultdict(list)
    actions = Counter()
    for event in browser:
        by_visit[event["visit"]].append(event)
        if event["kind"] in {"click", "change"}:
            actions[event.get("surface") or event["route"], event["target"]] += 1
    print("\nMost used controls")
    for (area, control), count in actions.most_common(15):
        print(f"  {count:>4}  {area} / {control}")
    paths = Counter()
    triples = Counter()
    repeats = Counter()
    for events in by_visit.values():
        trail = []
        prior = None
        for event in sorted(events, key=lambda e: (e["at"], e["seq"])):
            kind, target, at = event["kind"], event["target"], event["at"]
            if prior and (at - prior["at"] > 25_000 or
                          prior.get("reading") == event.get("reading") and prior.get("revision") is not None
                          and event.get("revision") is not None and prior["revision"] != event["revision"]):
                trail.clear()
            if kind in {"click", "change"}:
                area = event.get("surface") or event["route"]
                label = f"{area}/{target}"
                if prior and kind == prior["kind"] and target == prior["target"] and at - prior["at"] <= 5000:
                    repeats[label] += 1
                # Page turns and story decisions remain in counts and the raw trail.
                if target not in {"next-page", "previous-page", "reread", "story-request", "submit", "viewpoint-choice"} \
                        and not target.startswith("choice-"):
                    trail.append(label)
                    if len(trail) >= 3:
                        triples[tuple(trail[-3:])] += 1
            elif kind in {"open", "view", "route"} and len(trail) >= 4:
                paths[(len(trail), tuple(trail[-10:]), target)] += 1
            if kind in {"click", "change", "open", "view", "route"}:
                prior = event
    print("\nRapid repeats and recurring sequences")
    for label, count in repeats.most_common(10):
        print(f"  {count:>4}  {label} repeated within five seconds")
    for steps, count in triples.most_common(10):
        if count > 1:
            print(f"  {count:>4}  {' > '.join(steps)}")
    print("\nLongest observed routes to a screen or tool")
    for (length, steps, target), count in sorted(paths.items(), key=lambda item: (-item[0][0], -item[1]))[:12]:
        print(f"  {length} actions, observed {count} time(s) | {'… > ' if length > len(steps) else ''}"
              f"{' > '.join(steps)} => {target}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    root = Path(__file__).resolve().parents[1]
    data = root / (os.environ.get("Numa__Data__Path") or root.with_name("NumaData"))
    parser.add_argument("--directory", type=Path, default=data / "local" / "reading-diagnostics")
    parser.add_argument("--since", type=datetime.fromisoformat, help="ISO date or timestamp. Times without offsets use local time.")
    parser.add_argument("--reading", help="Limit to a reading ID from the address bar.")
    parser.add_argument("--visits", action="store_true", help="List browser visit IDs, routes and reading IDs.")
    parser.add_argument("--visit", help="Limit to one browser visit from --visits and server rows for its readings.")
    args = parser.parse_args()
    rows = load(args.directory)
    if args.since:
        rows = [r for r in rows if datetime.fromisoformat(r["utc"]).timestamp() >= args.since.timestamp()]
    browser = [r["data"] for r in rows if r["kind"] == "browser"]
    if args.reading:
        browser = [e for e in browser if e.get("reading") == args.reading]
    if args.visit:
        browser = [e for e in browser if e["visit"] == args.visit]
    if args.reading or args.visit:
        readings = {args.reading} if args.reading else {e["reading"] for e in browser if e.get("reading")}
        rows = [r for r in rows if r.get("context", {}).get("reading") in readings]
    if args.visits:
        counts = defaultdict(Counter)
        for event in browser:
            counts[event["visit"]][event.get("reading") or event["route"]] += 1
        for visit, details in counts.items():
            print(f"{visit}  " + ", ".join(f"{key} ({count})" for key, count in details.items()))
        return
    print(f"{len(browser)} browser observations and {sum(r['kind'] != 'browser' for r in rows)} server records")
    summarize_provider(rows)
    summarize_performance(rows, browser)
    summarize_paths(browser)


if __name__ == "__main__":
    main()
