"""Replay Studio's 2.5 examples with the independently built 2.5-A CLI."""

import argparse
import hashlib
import json
from pathlib import Path
import subprocess


def read(path):
    return json.loads(path.read_bytes())


def run(args):
    cli, catalog, evidence = args.cli.resolve(), args.catalog.resolve(), args.evidence.resolve()
    studio = read(evidence / "core-checks.json")
    explorer = read(catalog / "manifest.json")
    assert studio["hashes"] == explorer["files"]
    assert studio["catalogRef"] == explorer["catalogRef"]
    assert hashlib.sha256((catalog / "graph.json").read_bytes()).hexdigest() == explorer["graphSha256"]
    assert hashlib.sha256((catalog / "scene25.json").read_bytes()).hexdigest() == studio["hashes"]["scene25.json"]

    def call(command, scene, request=None):
        argv = [str(cli), str(catalog), command, str(evidence / (scene + ".json"))]
        if request:
            path = args.output / "request.json"
            path.write_text(json.dumps(request), encoding="utf-8")
            argv.append(str(path.resolve()))
        result = subprocess.run(argv, check=True, capture_output=True)
        return json.loads(result.stdout)

    args.output.mkdir(parents=True, exist_ok=True)
    cases = {}
    for name in ("zero", "one", "two", "three", "conflict", "legacy-migrated", "locked-covered"):
        result = call("evaluate", name)
        expected = read(evidence / f"{name}-effective.json")
        effective = result["effectiveScene"]
        characters, relations = effective["characters"], effective["interactions"]
        assert effective["activeCharacterIds"] == expected["active"], name
        assert result["counts"]["storedCharacters"] == expected["stored"], name
        assert {key: v["action"]["actionId"] for key, v in characters.items() if "action" in v} == expected["actions"], name
        assert {key: v["typeId"] for key, v in relations.items()} == expected["interactions"], name
        assert {key: v["response"]["typeId"] for key, v in relations.items() if "response" in v} == expected["responses"], name
        cases[name] = result["counts"]
        (args.output / (name + ".json")).write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")

    two = read(args.output / "two.json")
    a, b = two["effectiveScene"]["activeCharacterIds"]
    hair = [item for item in two["fields"] if item["field"] == "attributes.hairColor"]
    assert len(hair) == 2 and {row["owner"] for row in hair} == {a, b}
    assert len({row["canonicalAxis"] for row in hair}) == 1
    assert hair[0]["canonicalValues"] != hair[1]["canonicalValues"]
    query = {"mode": "count", "scopes": [{"field": "attributes.idlePose", "values": ["front", "behind"]}]}
    count_a = call("query", "two", {**query, "owner": a})
    count_b = call("query", "two", {**query, "owner": b})
    assert count_a["countExact"] and count_a["effectiveCount"] == "1"
    assert count_b["countExact"] and count_b["effectiveCount"] == "2"
    cancelled = call("query", "two", {**query, "owner": a, "cancel": True})
    assert cancelled["status"] == "UNKNOWN"
    covered = "outfit.slots.legs.pieceId"
    locked = read(args.output / "locked-covered.json")
    field = next(row for row in locked["fields"] if row["owner"] == a and row["field"] == covered)
    assert field["locked"] and field["selected"] == "thighhigh" and field["effective"] is None
    query = {"owner": a, "scopes": [{"field": covered}], "contains": {covered: "thighhigh"}}
    containment = call("query", "locked-covered", query)
    assert containment["status"] == "UNSAT"
    report = {"status": "passed", "catalogRef": studio["catalogRef"], "hashes": studio["hashes"], "cases": cases,
              "instanceCounts": {"first": count_a["effectiveCount"], "second": count_b["effectiveCount"]},
              "cancellation": cancelled["status"], "coveredRawLock": field, "effectiveContainment": containment["status"]}
    (args.output / "parity.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for option in ("cli", "catalog", "evidence", "output"):
        parser.add_argument("--" + option, type=Path, required=True)
    run(parser.parse_args())
