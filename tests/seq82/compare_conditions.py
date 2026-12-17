#!/usr/bin/env python3
"""Compare only locally saved, authorized participant match summaries, never raw opponent artifacts."""

from __future__ import annotations

import argparse
import json
from collections import defaultdict
from pathlib import Path

MAX_BYTES = 256 * 1024


def need(condition, message):
    if not condition:
        raise ValueError(message)


def integer(value):
    return type(value) is int and -2147483648 <= value <= 2147483647


def pair(value):
    need(type(value) is list and len(value) == 2 and all(integer(v) for v in value),
         "expected two authorized half-point values")
    return tuple(value)


def as_game(value, canonical_index):
    need(type(value) is dict and value.get("teamBySide") in ([0, 1], [1, 0])
         and all(type(v) is int for v in value["teamBySide"]), "expected red/blue seat mapping")
    need(type(value.get("forfeit")) is bool, "expected authorized forfeit flag")
    need("result" not in value and "finalSnapshot" not in value, "raw replay or referee results are out of scope")
    order = tuple(canonical_index[i] for i in value["teamBySide"])
    scores = pair(value.get("scoreHalfPoints"))
    return {"redBlueReferenceSeats": order, "redBlueHalfPoints": scores, "forfeit": value["forfeit"]}


def compare(payloads):
    need(len(payloads) >= 2, "choose at least two completed match summaries")
    reference = None
    rows = []
    ids = set()
    groups = defaultdict(list)
    for order, body in enumerate(payloads, start=1):
        need(type(body) is dict and type(body.get("match")) is dict and type(body.get("result")) is dict,
             "expected authorized /api/matches/{id} participant summary")
        m, r = body["match"], body["result"]
        need(m.get("status") == "completed", "only completed matches may be compared")
        mid = m.get("id")
        need(type(mid) is str and 0 < len(mid) <= 160 and mid not in ids, "expected distinct completed matches")
        ids.add(mid)
        versions = (m.get("teamASubmissionId"), m.get("teamBSubmissionId"))
        need(all(type(v) is str and 0 < len(v) <= 160 for v in versions) and versions[0] != versions[1],
             "expected both distinct pinned submission IDs, not display names")
        if reference is None:
            reference = versions
        need(set(versions) == set(reference), "exact submission IDs differ; do not compare version names")
        canonical_index = tuple(reference.index(v) for v in versions)
        score = pair(r.get("totalScoreHalfPoints"))
        normal = tuple(score[versions.index(v)] for v in reference)
        winner = r.get("winnerTeam")
        need(type(winner) is int and winner in (-1, 0, 1), "expected a winner seat or historical no-winner flag")
        need(integer(m.get("seed")), "this record has no verified seed")
        need(type(m.get("kind")) is str and 0 < len(m["kind"]) <= 40 and type(m.get("seriesRulesVersion")) is str
             and 0 < len(m["seriesRulesVersion"]) <= 100, "expected match kind and rules")
        need(type(r.get("decision")) is str and 0 < len(r["decision"]) <= 100,
             "expected a historical result decision")
        games = r.get("games")
        need(type(games) is list and len(games) == 2, "expected the two regular rounds")
        rounds = tuple(as_game(v, canonical_index) for v in games)
        need(rounds[1]["redBlueReferenceSeats"] == rounds[0]["redBlueReferenceSeats"][::-1],
             "expected regular rounds to swap red/blue")
        decisive = None if r.get("decisiveGame") is None else as_game(r["decisiveGame"], canonical_index)
        # The scheduled role is an input. A deciding round actually happening is an outcome.
        attacker = m.get("decisiveAttackerTeam")
        planned = "AB"[canonical_index[attacker]] if type(attacker) is int and attacker in (0,1) and m["seriesRulesVersion"] in (
            "signal-relay-series-2", "signal-relay-series-3"
        ) else None
        conditions = (m["kind"], m["seriesRulesVersion"], m["seed"], tuple(x["redBlueReferenceSeats"] for x in rounds), planned)
        groups[conditions].append(order)
        rows.append({"record": order, "seed": m["seed"], "kind": m["kind"], "rules": m["seriesRulesVersion"],
                     "referenceHalfPoints": normal, "referenceGapHalfPoints": normal[0] - normal[1],
                     "winnerReferenceSeat": None if winner == -1 else "AB"[canonical_index[winner]],
                     "decision": r["decision"], "rounds": rounds, "plannedDecisiveAttackerReferenceSeat": planned, "decisiveRound": decisive})
    differ = []
    for matches in groups.values():
        outcomes = {(rows[i-1]["referenceHalfPoints"], rows[i-1]["winnerReferenceSeat"],
                     rows[i-1]["decision"], tuple((g["redBlueHalfPoints"], g["forfeit"]) for g in rows[i-1]["rounds"]),
                     None if rows[i-1]["decisiveRound"] is None else (
                         rows[i-1]["decisiveRound"]["redBlueReferenceSeats"],
                         rows[i-1]["decisiveRound"]["redBlueHalfPoints"], rows[i-1]["decisiveRound"]["forfeit"]))
                    for i in matches}
        if len(outcomes) > 1:
            differ.append(matches)
    return {"referenceSeats": "A/B of the first provided match; all later scores aligned by exact submission ID",
            "records": rows, "distinctSeeds": len({r["seed"] for r in rows}),
            "sameVisibleConditionsDifferentResults": differ,
            "limits": "Display metadata cannot establish identical binaries, map, precise budgets, or command traces. A difference is a lead, not a bug verdict."}


def read_summary(path):
    need(path.is_file() and not path.is_symlink(), "expected an explicit local regular summary file")
    with path.open("rb") as stream:
        raw = stream.read(MAX_BYTES + 1)
    need(len(raw) <= MAX_BYTES, "unexpected large file; raw artifacts are out of scope")
    return json.loads(raw)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("summaries", nargs="+", type=Path, help="Local participant summaries in desired (usually time) order")
    args = parser.parse_args()
    try:
        result = compare([read_summary(p) for p in args.summaries])
    except (OSError, ValueError, UnicodeError) as e:
        parser.exit(2, "Cannot compare these participant summaries: " + (str(e) if isinstance(e, ValueError) else type(e).__name__) + "\n")
    print(json.dumps(result, indent=2, ensure_ascii=True))


if __name__ == "__main__":
    main()