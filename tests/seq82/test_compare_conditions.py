import unittest
from compare_conditions import compare


def metadata(index, *, seed=5, switched=False, a=520, b=360):
    return {
        "match": {"id": f"fixture-{index}", "kind": "practice", "status": "completed",
                  "seed": seed, "seriesRulesVersion": "signal-relay-series-3", "decisiveAttackerTeam": 1 if switched else 0,
                  "teamASubmissionId": "second" if switched else "first",
                  "teamBSubmissionId": "first" if switched else "second"},
        "result": {"decision": "total-score", "winnerTeam": 0 if a > b else 1,
                   "totalScoreHalfPoints": [a,b], "games": [
                       {"teamBySide": [0,1], "scoreHalfPoints": [a//2,b//2], "forfeit": False},
                       {"teamBySide": [1,0], "scoreHalfPoints": [b-b//2,a-a//2], "forfeit": False},
                   ], "decisiveGame": None},
    }


class VerifyMatchComparisons(unittest.TestCase):
    def test_normalize_versions_and_colors(self):
        result = compare([metadata(1), metadata(2, switched=True, a=360, b=520, seed=3)])
        got = result["records"]
        self.assertEqual([r["referenceHalfPoints"] for r in got], [(520,360), (520,360)])
        self.assertEqual([r["winnerReferenceSeat"] for r in got], ["A", "A"])
        self.assertEqual(result["distinctSeeds"], 2)
        self.assertEqual(result["sameVisibleConditionsDifferentResults"], [])

    def test_different_seed_can_flip_without_strict_repro_claim(self):
        result = compare([metadata(1), metadata(2, seed=13, a=280, b=380)])
        self.assertEqual([r["referenceGapHalfPoints"] for r in result["records"]], [160, -100])
        self.assertEqual(result["sameVisibleConditionsDifferentResults"], [])

    def test_identical_visible_inputs_divergence_is_flagged(self):
        result = compare([metadata(1), metadata(2, a=280, b=380)])
        self.assertEqual(result["sameVisibleConditionsDifferentResults"], [[1,2]])

    def test_played_decider_is_outcome_not_comparison_input(self):
        tied = metadata(2, a=500, b=500)
        tied["result"]["decision"] = "decisive-defense"
        tied["result"]["decisiveGame"] = {"teamBySide": [0,1], "scoreHalfPoints": [0,0], "forfeit": False}
        result = compare([metadata(1), tied])
        self.assertEqual(result["sameVisibleConditionsDifferentResults"], [[1,2]])
        self.assertEqual(result["records"][1]["plannedDecisiveAttackerReferenceSeat"], "A")

    def test_excludes_raw_or_unrelated_summaries(self):
        different = metadata(2)
        different["match"]["teamASubmissionId"] = "another-version"
        with self.assertRaisesRegex(ValueError, "exact submission IDs differ"):
            compare([metadata(1), different])
        raw = metadata(3)
        raw["result"]["games"][0]["result"] = {"finalSnapshot": {"diagnostic": "unused synthetic value"}}
        with self.assertRaisesRegex(ValueError, "raw replay"):
            compare([metadata(1), raw])

    def test_skips_noncompleted_unknown_seed_and_fake_cli_replays(self):
        pending = metadata(2)
        pending["match"]["status"] = "queued"
        with self.assertRaisesRegex(ValueError, "only completed"):
            compare([metadata(1), pending])
        unknown_seed = metadata(3, seed=None)
        with self.assertRaisesRegex(ValueError, "no verified seed"):
            compare([metadata(1), unknown_seed])


if __name__ == "__main__":
    unittest.main()