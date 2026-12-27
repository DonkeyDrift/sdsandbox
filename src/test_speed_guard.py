#!/usr/bin/env python3
import contextlib
import io
import os
import sys
import unittest
from unittest import mock

import gymnasium as gym
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import rl_eval
from speed_governor import SpeedGovernor


class SpeedGuardFormulaTests(unittest.TestCase):
    def eff(self, base_target, cte, forward_vel=1.0):
        g = SpeedGovernor(base_target, cte_guard=True)
        g.update(forward_vel, 0.0, cte=cte)
        return g.effective_target

    def test_cte_1p2_no_slowdown(self):
        self.assertAlmostEqual(self.eff(1.5, 1.2), 1.5, places=12)
        self.assertAlmostEqual(self.eff(1.5, -1.2), 1.5, places=12)
        self.assertAlmostEqual(self.eff(1.5, 0.0), 1.5, places=12)
        on = SpeedGovernor(1.5, cte_guard=True)
        off = SpeedGovernor(1.5, cte_guard=False)
        np.testing.assert_array_equal(on.update(1.3, -0.2, cte=1.2),
                                      off.update(1.3, -0.2, cte=1.2))

    def test_cte_1p5_reduces_0p18(self):
        self.assertAlmostEqual(self.eff(1.5, 1.5), 1.5 - 0.18, places=12)
        g = SpeedGovernor(1.5, cte_guard=True)
        a = g.update(1.0, 0.25, cte=1.5)
        # err=0.32, integral=0.0064, u=0.32+0.5*0.0064=0.3232
        np.testing.assert_allclose(a, [0.25, 0.3232, 0.0], atol=1e-7)

    def test_cte_2p0_reduces_0p48(self):
        self.assertAlmostEqual(self.eff(1.5, 2.0), 1.5 - 0.48, places=12)

    def test_cte_2p5_clamps_to_0p8(self):
        self.assertAlmostEqual(self.eff(1.5, 2.5), 0.8, places=12)
        self.assertAlmostEqual(self.eff(1.5, 10.0), 0.8, places=12)
        self.assertAlmostEqual(self.eff(1.0, 2.5), 0.8, places=12)

    def test_negative_cte_symmetric(self):
        for cte in (1.21, 1.5, 1.9, 2.2, 2.5, 4.0):
            self.assertEqual(self.eff(1.5, cte), self.eff(1.5, -cte))
            gp = SpeedGovernor(1.5, cte_guard=True)
            gn = SpeedGovernor(1.5, cte_guard=True)
            np.testing.assert_array_equal(gp.update(1.1, 0.3, cte=cte),
                                          gn.update(1.1, 0.3, cte=-cte))

    def test_base_target_1p0_never_increases(self):
        for cte in (None, 0.0, 0.5, -1.2, 1.2, 1.5, 2.0, 2.5, -2.5):
            g = SpeedGovernor(1.0, cte_guard=True)
            g.update(1.0, 0.0, cte=cte)
            expected = min(1.0, max(0.8, 1.0 - 0.6 * max(0.0, abs(cte or 0.0) - 1.2)))
            self.assertLessEqual(g.effective_target, 1.0)
            self.assertAlmostEqual(g.effective_target, expected, places=12)
        g = SpeedGovernor(1.5, cte_guard=True)
        g.update(1.0, 0.0, cte=2.5, target=1.0)
        self.assertEqual(g.target, 1.0)
        self.assertAlmostEqual(g.effective_target, 0.8, places=12)

    def test_disabled_bit_identical(self):
        for g in (SpeedGovernor(1.5), SpeedGovernor(1.5, cte_guard=False)):
            self.assertFalse(g.cte_guard)
        off = SpeedGovernor(1.5, cte_guard=False)
        legacy = SpeedGovernor(1.5, cte_guard=False)
        rng = np.random.default_rng(42)
        for k in range(200):
            fv = float(rng.uniform(0.0, 2.5))
            steer = float(rng.uniform(-1.0, 1.0))
            tgt = None if k % 17 else float(rng.uniform(1.0, 1.8))
            a1 = off.update(fv, steer, target=tgt, cte=float(rng.uniform(-5.0, 5.0)))
            a2 = legacy.update(fv, steer, target=tgt)
            np.testing.assert_array_equal(a1, a2)
            self.assertEqual(off.integral, legacy.integral)
            self.assertEqual(off.effective_target, off.target)

    def test_cte_none_with_guard_enabled_keeps_base_target(self):
        g = SpeedGovernor(1.5, cte_guard=True)
        g.update(1.2, 0.0, cte=None)
        self.assertEqual(g.effective_target, 1.5)

    def test_reset_only_clears_integral_not_config(self):
        g = SpeedGovernor(1.5, kp=1.0, ki=0.5, dt=0.02, cte_guard=True)
        for _ in range(10):
            g.update(0.5, 0.1, cte=2.5)
        self.assertNotEqual(g.integral, 0.0)
        g.reset()
        self.assertEqual(g.integral, 0.0)
        self.assertTrue(g.cte_guard)
        self.assertEqual(g.target, 1.5)
        self.assertEqual((g.kp, g.ki, g.dt), (1.0, 0.5, 0.02))
        g.update(1.0, 0.0, cte=1.5)
        self.assertAlmostEqual(g.effective_target, 1.32, places=12)


class SpeedGuardEvalTests(unittest.TestCase):
    def _args(self, *extra):
        argv = ["rl_eval.py", "--model", "fake.zip", *extra]
        with mock.patch.object(sys, "argv", argv):
            return rl_eval.parse_args()

    def test_cli_flag_and_validation(self):
        self.assertFalse(self._args().cte_guard)
        self.assertTrue(self._args("--cte-guard").cte_guard)
        with self.assertRaises(SystemExit):
            rl_eval.validate_speed_governor_args(self._args("--cte-guard"))
        bad = self._args("--cte-guard", "--speed-governor", "--speed-target", "1.5")
        with self.assertRaises(SystemExit):
            rl_eval.validate_speed_governor_args(bad)
        ok = self._args("--cte-guard", "--speed-governor", "--speed-target", "1.5",
                        "--enable-brake")
        rl_eval.validate_speed_governor_args(ok)

    def test_summary_config_records_cte_guard(self):
        args = self._args("--cte-guard", "--speed-governor", "--speed-target", "1.5",
                          "--enable-brake")
        summary = rl_eval._build_eval_summary([], args, None)
        self.assertTrue(summary["config"]["cte_guard"])
        summary_off = rl_eval._build_eval_summary([], self._args(), None)
        self.assertFalse(summary_off["config"]["cte_guard"])

    def test_main_passes_info_cte_to_governor(self):
        class _Env(gym.Env):
            def __init__(self):
                self.observation_space = gym.spaces.Box(-np.inf, np.inf, (9,), dtype=np.float32)
                self.action_space = gym.spaces.Box(-1, 1, (3,), dtype=np.float32)
                self.executed = []

            def reset(self, *, seed=None, options=None):
                return np.zeros(9, dtype=np.float32), {"forward_vel": 1.5, "cte": 2.5}

            def step(self, action):
                self.executed.append(np.asarray(action, dtype=np.float32).copy())
                return (np.zeros(9, dtype=np.float32), 0.0, False, False,
                        {"speed": 1.5, "forward_vel": 1.5, "cte": 2.5})

        inner = _Env()
        model = mock.MagicMock()
        model.predict.return_value = (np.array([0.2, 0.9, 0.0], dtype=np.float32), None)
        args = self._args("--episodes", "1", "--max-steps", "2", "--cte-guard",
                          "--speed-governor", "--speed-target", "1.5", "--enable-brake")
        with mock.patch.object(rl_eval, "parse_args", return_value=args), \
                mock.patch.object(rl_eval.gym, "make", return_value=inner), \
                mock.patch("stable_baselines3.PPO.load", return_value=model), \
                contextlib.redirect_stdout(io.StringIO()):
            rl_eval.main()
        # cte=2.5 -> eff_target=0.8, fv=1.5 -> err=-0.7 -> brake,而无 guard 时 err=0 会发 0/0
        self.assertGreater(inner.executed[0][2], 0.0)
        self.assertAlmostEqual(float(inner.executed[0][1]), 0.0, places=6)


if __name__ == "__main__":
    unittest.main()
