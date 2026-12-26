#!/usr/bin/env python3
import contextlib
import hashlib
import io
import json
import os
import sys
import tempfile
import unittest
from unittest import mock

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rl_eval


def make_args(**overrides):
    argv = ["rl_eval.py", "--model", "fake_model.zip", "--episodes", "2",
            "--max-steps", "10", "--seed-base", "8700", "--json"]
    with mock.patch.object(sys, "argv", argv):
        args = rl_eval.parse_args()
    for k, v in overrides.items():
        setattr(args, k, v)
    return args


class DistanceTests(unittest.TestCase):
    def test_euclidean_accumulation_from_first_frame(self):
        prev, dist = rl_eval._update_distance(None, [0.0, 0.0, 0.0], 0.0)
        self.assertEqual(dist, 0.0)
        prev, dist = rl_eval._update_distance(prev, [3.0, 0.0, 0.0], dist)
        prev, dist = rl_eval._update_distance(prev, [3.0, 4.0, 0.0], dist)
        self.assertAlmostEqual(dist, 7.0)

    def test_missing_or_invalid_pos_degrades_to_none(self):
        prev, dist = rl_eval._update_distance(None, [0, 0, 0], 0.0)
        prev, dist = rl_eval._update_distance(prev, None, dist)
        self.assertIsNone(dist)
        prev, dist = rl_eval._update_distance(None, [1, 2], 0.0)
        prev, dist = rl_eval._update_distance(prev, "bad", dist)
        self.assertIsNone(dist)
        self.assertIsNone(rl_eval._update_distance(None, [np.nan, 0, 0], 0.0)[1])


class SuccessAndSummaryTests(unittest.TestCase):
    def test_success_definition(self):
        self.assertTrue(rl_eval._is_success(100, "max_steps", False, 100))
        self.assertTrue(rl_eval._is_success(100, "truncated", False, 100))
        self.assertFalse(rl_eval._is_success(98, "truncated", False, 100))
        self.assertFalse(rl_eval._is_success(99, "max_steps", False, 100))
        self.assertFalse(rl_eval._is_success(100, "terminated(cte=3.0)", False, 100))
        self.assertFalse(rl_eval._is_success(100, "max_steps", True, 100))
        self.assertFalse(rl_eval._is_success(50, "max_steps", False, 100))

    def test_summary_preserves_valid_only_legacy_fields(self):
        results = [
            {"reward": 20.0, "steps": 100, "reason": "max_steps", "lap": 2,
             "mean_speed": 5.0, "parked": False, "distance_m": 50.0, "success": True},
            {"reward": -10.0, "steps": 40, "reason": "terminated(cte=2.51 hit=None "
             "flipped=False stuck=0.0 lap=0)", "lap": 0, "mean_speed": 3.0,
             "parked": False, "distance_m": 30.0, "success": False},
            {"reward": 50.0, "steps": 100, "reason": "max_steps", "lap": 1,
             "mean_speed": 0.5, "parked": True, "distance_m": 100.0, "success": False},
            {"reward": 0.0, "steps": 10, "reason": "terminated(cte=9.99)", "lap": 0,
             "mean_speed": 0.1, "parked": True, "distance_m": None, "success": False},
        ]
        args = make_args(progress_gate=1.0, park_epsilon=2.0)
        s = rl_eval._build_eval_summary(results, args, "abc123")

        self.assertEqual(s["episodes"], 4)
        self.assertEqual(s["valid_episodes"], 2)
        self.assertEqual(s["parked_episodes"], 2)
        self.assertEqual(s["avg_reward"], 5.0)
        self.assertEqual(s["avg_steps"], 70.0)
        self.assertEqual(s["mean_speed"], 4.0)
        self.assertEqual(s["crash_episodes"], 1)
        self.assertEqual(s["crash_rate"], 0.5)
        self.assertEqual(s["laps"], 2)
        self.assertEqual(s["per_episode"][1]["reason"], results[1]["reason"])
        self.assertGreater(len(s["per_episode"][1]["reason"]), 40)
        self.assertEqual([e["seed"] for e in s["per_episode"]], [8700, 8701, 8702, 8703])
        self.assertEqual(s["seeds"], [8700, 8701, 8702, 8703])
        self.assertEqual(s["per_episode"][0]["distance_m"], 50.0)
        self.assertIsNone(s["per_episode"][3]["distance_m"])

        self.assertEqual(s["success_rate"], 0.25)
        self.assertEqual(s["crash_rate_all"], 0.5)
        self.assertEqual(s["parked_rate"], 0.5)
        self.assertEqual(s["avg_steps_all"], 62.5)
        self.assertEqual(s["avg_reward_all"], 15.0)
        self.assertAlmostEqual(s["mean_speed_all"], 2.15, places=3)
        self.assertAlmostEqual(s["avg_distance_all"], 60.0)
        self.assertEqual(s["avg_distance_valid"], 40.0)

        cfg = s["config"]
        self.assertEqual(cfg["model"], "fake_model.zip")
        self.assertEqual(cfg["model_sha256"], "abc123")
        self.assertEqual(cfg["cam_res"], [120, 160])
        self.assertEqual(cfg["seed_base"], 8700)
        self.assertEqual(cfg["seed"], 7)
        for key in ("level", "sync_mode", "time_step", "ctl_step", "state_obs",
                    "frame_stack", "max_steps", "progress_gate", "park_epsilon",
                    "action_repeat", "seed"):
            self.assertIn(key, cfg)

    def test_summary_seed_base_none_uses_seed_plus_ep(self):
        results = [
            {"reward": 0.0, "steps": 10, "reason": "max_steps", "lap": 0,
             "mean_speed": 1.5, "parked": False, "distance_m": 15.0,
             "success": True, "seed": s}
            for s in (321, 322, 323)
        ]
        args = make_args(episodes=3, seed=321, seed_base=None)
        s = rl_eval._build_eval_summary(results, args, None)
        self.assertEqual(s["seeds"], [321, 322, 323])
        self.assertEqual([e["seed"] for e in s["per_episode"]], [321, 322, 323])
        self.assertEqual(s["config"]["seed"], 321)
        self.assertIsNone(s["config"]["seed_base"])

    def test_summary_all_distance_none_degrades(self):
        results = [{"reward": 0.0, "steps": 5, "reason": "max_steps", "lap": 0,
                    "mean_speed": 2.0, "parked": False, "distance_m": None,
                    "success": False}]
        s = rl_eval._build_eval_summary(results, make_args(episodes=1), None)
        self.assertIsNone(s["avg_distance_all"])
        self.assertIsNone(s["avg_distance_valid"])


class MainMockTests(unittest.TestCase):
    def _run_main(self, script, model_path):
        env = mock.MagicMock()
        env.reset.return_value = (np.zeros(4, dtype=np.float32), {})
        steps = iter(script)
        env.step.side_effect = lambda a: next(steps)
        model = mock.MagicMock()
        model.predict.return_value = (np.array([0.0, 0.0]), None)
        buf = io.StringIO()
        args = make_args(episodes=2, max_steps=3, model=model_path)
        with mock.patch.object(rl_eval, "parse_args", return_value=args), \
                mock.patch.object(rl_eval.gym, "make", return_value=env), \
                mock.patch("stable_baselines3.PPO.load", return_value=model), \
                contextlib.redirect_stdout(buf):
            rl_eval.main()
        out = buf.getvalue()
        json_lines = [ln for ln in out.splitlines() if ln.startswith("RL_EVAL_JSON ")]
        self.assertEqual(len(json_lines), 1)
        self.assertIn("distance=", out)
        return json.loads(json_lines[0][len("RL_EVAL_JSON "):])

    def test_main_end_to_end_mock_distance_and_config(self):
        with tempfile.NamedTemporaryFile(suffix=".zip", delete=False) as f:
            f.write(b"dummy-model-bytes")
            model_path = f.name
        self.addCleanup(os.unlink, model_path)
        expected_sha = hashlib.sha256(b"dummy-model-bytes").hexdigest()

        # ep0: 三步位移 3+4=7, 非 parked -> success; ep1: 第2步 terminated, 第1步缺 pos -> distance None
        script = [
            (None, 1.0, False, False, {"speed": 4.0, "pos": [0, 0, 0], "lap": 0}),
            (None, 1.0, False, False, {"speed": 4.0, "pos": [3, 0, 0], "lap": 0}),
            (None, 1.0, False, False, {"speed": 4.0, "pos": [3, 4, 0], "lap": 1}),
            (None, -1.0, False, False, {"speed": 3.0}),
            (None, -1.0, True, False, {"speed": 3.0, "pos": [1, 1, 1], "lap": 0}),
        ]
        s = self._run_main(script, model_path)
        self.assertEqual(s["per_episode"][0]["distance_m"], 7.0)
        self.assertIsNone(s["per_episode"][1]["distance_m"])
        self.assertAlmostEqual(s["avg_distance_all"], 7.0)
        self.assertAlmostEqual(s["avg_distance_valid"], 7.0)
        self.assertEqual(s["success_rate"], 0.5)
        self.assertEqual(s["crash_rate_all"], 0.5)
        self.assertEqual(s["config"]["model_sha256"], expected_sha)
        self.assertEqual(s["config"]["model"], model_path)
        self.assertEqual(s["seeds"], [8700, 8701])
        self.assertEqual([e["seed"] for e in s["per_episode"]], [8700, 8701])
        self.assertIn("pos=[1, 1, 1]", s["per_episode"][1]["reason"])

    def test_model_sha256_missing_file_is_none(self):
        self.assertIsNone(rl_eval._model_sha256("nonexistent/path/model.zip"))
        self.assertIsNone(rl_eval._model_sha256(None))


if __name__ == "__main__":
    unittest.main()
