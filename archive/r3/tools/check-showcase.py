"""Check that real AI replays demonstrate the full match, including both teams."""
import argparse
from collections import Counter
import json
from pathlib import Path


def check(directory):
    series = json.loads((directory / "series.result.json").read_text(encoding="utf-8-sig"))
    assert series["status"] == "completed"
    assert [game["teamBySide"] for game in series["games"]] == [[0, 1], [1, 0]], "Expected two games with swapped sides"
    reports = []
    required = {"plain-delivery", "urgent-delivery", "secret-delivery", "broadcast-delivery",
                "assault-delivery", "bridge-construction", "relay-construction",
                "hub-personnel", "hub-network", "hub-materials"}
    for number, game in enumerate(series["games"], 1):
        replay = json.loads((directory / f"game-{number}/relay.replay.json").read_text(encoding="utf-8-sig"))
        state = game["result"]["finalSnapshot"]
        assert not game["forfeit"] and not replay["forfeit"] and state["tick"] == len(replay["frames"]) == 9000
        actors, actions = set(), Counter()
        for frame in replay["frames"]:
            for batch in frame["batches"]:
                for action in batch["actions"]:
                    actors.add(action["unitId"])
                    actions[action["action"]] += 1
        assert len(state["units"]) == 14 and actors == {unit["id"] for unit in state["units"]}, "Every unit must have a real assignment"
        assert actions["suppress"] > 0
        for side in (0, 1):
            reasons = {entry["reason"] for entry in state["ledger"] if entry["side"] == side}
            assert required <= reasons, (side, required - reasons)
            assert sum(entry["awardedHalfPoints"] for entry in state["ledger"] if entry["side"] == side) == state["scoreHalfPoints"][side]
        reports.append({"game": number, "ticks": 9000, "activeUnits": len(actors),
                        "score": [value / 2 for value in state["scoreHalfPoints"]],
                        "ledgerEntries": len(state["ledger"]), "suppressionCommands": actions["suppress"],
                        "demonstratedScoringCategoriesPerTeam": sorted(required)})
    (directory / "SHOWCASE_CHECKS.json").write_text(json.dumps({"status": "passed", "games": reports}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("SHOWCASE_CHECKS_PASSED games=2 ticks=9000 allUnits=14 scoringCategories=10")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--series", type=Path, required=True)
    check(parser.parse_args().series)
