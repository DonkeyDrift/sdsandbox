#!/usr/bin/env python3
import os
import sys
import unittest
from unittest import mock

import gymnasium as gym
import numpy as np

sys.path.insert(0, "/Users/hwp/Dev/DKC/GymDonkeyCar")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import rl_train
from rl_train import ActionDelayWrapper, SpeedTrackRewardWrapper, inflight_pair, validate_speed_args
from gym_donkeycar.envs.donkey_env import DonkeyEnv
from gym_donkeycar.envs.donkey_sim import DonkeyUnitySimHandler, validate_speed_conf


def handler_conf(**kw):
    conf = {
        "log_level": 50, "level": "mountain_track", "max_cte": 2.5,
        "cam_resolution": (120, 160, 3), "state_obs": True,
        "host": "127.0.0.1", "port": 9730, "spawn_cfg": None,
    }
    conf.update(kw)
    return conf


class ForkBrakeAndTargetTests(unittest.TestCase):
    def test_action_space_and_brake_wire_default_and_3d(self):
        h0 = DonkeyUnitySimHandler(handler_conf())
        sent = []
        h0.loaded = True
        h0.queue_message = lambda msg: sent.append(msg)
        h0.take_action(np.array([0.2, 0.6]))
        self.assertEqual(h0.get_obs_size(), (8,))
        self.assertEqual(sent[-1], {"msg_type": "control", "steering": "0.2",
                                    "throttle": "0.6", "brake": "0.0"})

        h1 = DonkeyUnitySimHandler(handler_conf(enable_brake=True, obs_inflight=True))
        sent1 = []
        h1.loaded = True
        h1.queue_message = lambda msg: sent1.append(msg)
        h1.take_action(np.array([0.2, 0.6, 0.75], dtype=np.float32))
        self.assertAlmostEqual(float(sent1[-1]["brake"]), 0.75, places=6)
        self.assertAlmostEqual(float(h1._inflight[1][0]), 0.2, places=6)
        self.assertEqual(len(h1._inflight[1]), 2)

        fake_viewer = mock.MagicMock()
        fake_viewer.get_obs_size.return_value = (8,)
        fake_viewer.get_sensor_size.return_value = (120, 160, 3)
        fake_viewer.handler = DonkeyUnitySimHandler(handler_conf())
        with mock.patch("gym_donkeycar.envs.donkey_env.DonkeyUnityProcess") as proc_cls, \
                mock.patch("gym_donkeycar.envs.donkey_env.DonkeyUnitySimContoller",
                           return_value=fake_viewer), \
                mock.patch("time.sleep"):
            env_default = DonkeyEnv("mountain_track", conf={"exe_path": "remote", "state_obs": True})
            self.assertEqual(env_default.action_space.shape, (2,))
            env_default.close()
            env_brake = DonkeyEnv("mountain_track",
                                  conf={"exe_path": "remote", "state_obs": True, "enable_brake": True})
            self.assertEqual(env_brake.action_space.shape, (3,))
            np.testing.assert_allclose(env_brake.action_space.low, [-1.0, 0.0, 0.0])
            np.testing.assert_allclose(env_brake.action_space.high, [1.0, 1.0, 1.0])
            env_brake.close()
        self.assertIsNotNone(proc_cls)

    def test_target_mutual_exclusion_and_validation(self):
        with self.assertRaises(ValueError):
            validate_speed_conf({"speed_target": 1.5, "speed_targets": [1.0, 1.5]})
        for bad in ([], [1.0, 0.0], [-1.0]):
            with self.assertRaises(ValueError):
                validate_speed_conf({"speed_targets": bad})
        with self.assertRaises(ValueError):
            validate_speed_conf({"speed_target": 0.0})

    def test_target_rng_sequence_once_per_reset_and_obs_order(self):
        candidates = [1.0, 1.5, 1.8]
        h = DonkeyUnitySimHandler(handler_conf(speed_targets=candidates, enable_brake=True))
        h.loaded = True
        h.send_reset_car = mock.MagicMock()
        targets = []
        with mock.patch("time.sleep"):
            h.reset(seed=123)
            t0 = h.speed_target
            targets.append(t0)
            _, _, _, info0 = h.observe()
            self.assertEqual(info0["speed_target"], t0)
            h.reset(seed=None)
            targets.append(h.speed_target)
            h.reset(seed=None)
            targets.append(h.speed_target)
            h.reset(seed=123)
            self.assertEqual(h.speed_target, targets[0])

        rng = np.random.default_rng(123)
        expected = [float(rng.choice(candidates)) for _ in range(3)]
        self.assertEqual(targets[:3], expected)
        self.assertEqual(h.send_reset_car.call_count, 4)

        # seed=None 连续推进独立 RNG,且目标在 observe 首帧前已生效
        seq = []
        with mock.patch("time.sleep"):
            for _ in range(20):
                h.reset(seed=None)
                self.assertEqual(h.get_obs_size(), (9,))
                self.assertAlmostEqual(h.observe()[3]["speed_target"] * 10, h.speed_target * 10)
                seq.append(h.speed_target)
        self.assertEqual(set(seq), set(candidates))

        # handler 直接开 inflight 时也满足 [base8, target/10, inflight4]
        h.obs_inflight = True
        self.assertEqual(h.get_obs_size(), (13,))
        h.take_action(np.array([0.3, 0.7, 0.9]))
        obs, _, _, info = h.observe()
        self.assertEqual(obs.shape, (13,))
        self.assertAlmostEqual(float(obs[8]), h.speed_target / 10.0, places=7)
        np.testing.assert_allclose(obs[9:], [0.3, 0.7, 0.0, 0.0], atol=1e-7)
        self.assertEqual(info["speed_target"], h.speed_target)

    def test_global_numpy_rng_not_consumed(self):
        np.random.seed(999)
        before = np.random.get_state()[1].copy()
        h = DonkeyUnitySimHandler(handler_conf(speed_targets=[1.0, 1.5, 1.8]))
        h.send_reset_car = mock.MagicMock()
        with mock.patch("time.sleep"):
            for s in (1, None, None, 5, None):
                h.reset(seed=s)
        after = np.random.get_state()[1].copy()
        np.testing.assert_array_equal(before, after)


class _DelayMockEnv(gym.Env):
    metadata = {"render_modes": []}

    def __init__(self, obs_dim=9, act_dim=3, target=1.5):
        self.observation_space = gym.spaces.Box(-np.inf, np.inf, (obs_dim,), dtype=np.float32)
        self.action_space = gym.spaces.Box(-1.0, 1.0, (act_dim,), dtype=np.float32)
        self.np_random = np.random.default_rng(77)
        self.target = target
        self.executed = []
        self.k = 0

    def reset(self, *, seed=None, options=None):
        if seed is not None:
            self.np_random = np.random.default_rng(seed)
        self.k = 0
        obs = np.zeros(self.observation_space.shape, dtype=np.float32)
        if obs_dim_is_target(self):
            obs[8] = self.target / 10.0
        return obs, {"speed_target": self.target}

    def step(self, action):
        self.executed.append(np.asarray(action, dtype=np.float32).copy())
        self.k += 1
        obs = np.full(self.observation_space.shape, self.k, dtype=np.float32)
        if obs_dim_is_target(self):
            obs[8] = self.target / 10.0
        return obs, 0.0, False, False, {"speed_target": self.target}


def obs_dim_is_target(env):
    return env.observation_space.shape[0] in (9, 13)


class ExportSpecTests(unittest.TestCase):
    def test_export_all_obs_action_shapes_and_16_cases(self):
        import json
        import tempfile
        from export_onnx import export_model
        from stable_baselines3 import PPO

        class _E(gym.Env):
            metadata = {"render_modes": []}

            def __init__(self, obs_dim, act_dim):
                self.observation_space = gym.spaces.Box(-1, 1, (obs_dim,), dtype=np.float32)
                self.action_space = gym.spaces.Box(-1, 1, (act_dim,), dtype=np.float32)

            def reset(self, *, seed=None, options=None):
                return np.zeros(self.observation_space.shape, dtype=np.float32), {}

            def step(self, a):
                return np.zeros(self.observation_space.shape, dtype=np.float32), 0.0, False, False, {}

        with tempfile.TemporaryDirectory() as td:
            for obs_dim, act_dim in [(8, 2), (9, 2), (12, 2), (13, 3), (13, 1)]:
                ppo = PPO("MlpPolicy", _E(obs_dim, act_dim), n_steps=8, batch_size=8, verbose=0)
                mp = os.path.join(td, "m_%d_%d.zip" % (obs_dim, act_dim))
                op = os.path.join(td, "m_%d_%d.onnx" % (obs_dim, act_dim))
                ppo.save(mp)
                spec = export_model(mp, op)
                self.assertEqual(len(spec["obs_vector"]), obs_dim)
                self.assertEqual(spec["num_check_cases"], 16)
                self.assertEqual(spec["action_dim"], act_dim)
                self.assertEqual(len(spec["action"]), act_dim)
                if obs_dim in (9, 13):
                    self.assertEqual(spec["obs_vector"][8][0], "speed_target/10.0")
                if obs_dim in (12, 13):
                    self.assertEqual(spec["obs_vector"][-1][0], "a_{k-2}.throttle")
                self.assertTrue(os.path.exists(op + ".spec.json") or
                                os.path.exists(os.path.splitext(op)[0] + ".spec.json"))
                with open(os.path.splitext(op)[0] + ".spec.json") as f:
                    self.assertEqual(json.load(f)["obs_dim"], obs_dim)


class TargetCallbackTests(unittest.TestCase):
    def test_callback_50k_format_and_window_metrics(self):
        import contextlib
        import io
        cb = rl_train.TargetTrackCallback(interval=50000)
        cb.num_timesteps = 50000
        cb.locals = {"infos": [
            {"forward_vel": 1.5, "speed_target": 1.5},
            {"forward_vel": 0.0, "speed_target": 1.5, "episode": {"l": 100, "r": -3.0},
             "TimeLimit.truncated": False},
            {"forward_vel": 1.5, "speed_target": 1.5, "episode": {"l": 200, "r": 50.0},
             "TimeLimit.truncated": True},
        ]}
        cb.model = mock.MagicMock()
        cb.model.logger = mock.MagicMock()
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            self.assertTrue(cb._on_step())
        line = buf.getvalue().strip()
        self.assertIn("[SPEEDCMD] step=50000", line)
        for field in ("mean_speed=1.0000", "target=1.5000", "MAE=0.5000",
                      "lowspeed_frac=0.3333", "eps=2",
                      "crash_rate=", "ep_len=150.0", "ep_rew=23.5"):
            self.assertIn(field, line)
        # 窗口重置后下一步不重复打印旧窗口
        cb.num_timesteps = 50001
        buf2 = io.StringIO()
        cb.locals = {"infos": []}
        with contextlib.redirect_stdout(buf2):
            cb._on_step()
        self.assertEqual(buf2.getvalue(), "")


class InflightAndWrapperTests(unittest.TestCase):
    def test_3d_inflight_shape_and_whole_vector_delay(self):
        inner = _DelayMockEnv(9, 3, target=1.5)
        w = ActionDelayWrapper(inner, delay=1, jitter=3, obs_inflight=True)
        w.np_random = np.random.default_rng(77)
        obs, _ = w.reset(seed=77)
        self.assertEqual(obs.shape, (13,))
        self.assertAlmostEqual(float(obs[8]), 0.15, places=7)
        np.testing.assert_allclose(obs[9:], np.zeros(4))

        actions = []
        for k in range(40):
            a = np.array([0.01 * (k + 1), -0.02 * (k + 1), 0.03 * (k + 1)], dtype=np.float32)
            actions.append(a)
            obs, *_ = w.step(a)
            self.assertEqual(obs.shape, (13,))
            self.assertAlmostEqual(float(obs[8]), 0.15, places=7)
            recent = actions  # inflight_pair 取最近 2 个策略输出
            p1, p2 = inflight_pair(recent)
            np.testing.assert_array_equal(obs[9:], np.concatenate([p1, p2]))
            # 刹车从不出现在 inflight 段(若混入第 3 维,上式或 shape 已失败)
            self.assertEqual(w.observation_space.shape, (13,))

        # 每个实际执行动作都是某个完整历史 3D 向量(或初始零向量),不是跨步拼凑
        for executed in inner.executed:
            self.assertTrue(any(np.array_equal(executed, a) for a in actions)
                            or np.array_equal(executed, np.zeros(3, dtype=np.float32)),
                            msg="executed action is not a whole historical vector: %s" % executed)
        # 延迟语义:非零执行动作不能是本步刚输入的最新动作(除 jitter 允许的旧步)
        self.assertTrue(any(not np.array_equal(executed, actions[i])
                            for i, executed in enumerate(inner.executed)))

    def test_delay0_obs_inflight_only_does_not_delay_action(self):
        inner = _DelayMockEnv(9, 3, target=1.5)
        w = ActionDelayWrapper(inner, delay=0, jitter=0, obs_inflight=True)
        w.reset(seed=1)
        actions = [np.array([0.1, 0.2, 0.3], dtype=np.float32),
                   np.array([0.4, 0.5, 0.6], dtype=np.float32)]
        for a in actions:
            obs, *_ = w.step(a)
        np.testing.assert_array_equal(inner.executed, actions)
        np.testing.assert_allclose(obs[9:], [0.4, 0.5, 0.1, 0.2], atol=1e-7)

    def test_speed_track_reward_boundaries_and_terminal_passthrough(self):
        class _InfoEnv(gym.Env):
            observation_space = gym.spaces.Box(-np.inf, np.inf, (9,), dtype=np.float32)
            action_space = gym.spaces.Box(-1, 1, (3,), dtype=np.float32)

            def __init__(self):
                self.next = None

            def step(self, a):
                info, r, term, trunc = self.next
                return np.zeros(9, dtype=np.float32), r, term, trunc, info

        inner = _InfoEnv()
        w = SpeedTrackRewardWrapper(inner, weight=2.0, max_cte=2.5)
        cases = [
            (0.0, 1.5, 2.0, False, False),       # cte=0,target 命中: center1*track1*w2
            (1.25, 1.5, 2.0 * 0.5 * 1.0, False, False),
            (0.0, 0.0, 0.0, False, False),        # 停车 track=0
            (0.0, 3.0, 0.0, False, False),        # 超速 2x track=0
            (5.0, 1.5, 0.0, False, False),        # 大 cte center 截断到 0
            (-1.0, -1.0, -1.0, True, False),      # 终止步保留原 reward(-1)
            (-2.0, 1.5, -2.0, True, False),       # 终止步保留原 reward(-2)
            (123.0, 1.5, 123.0, False, True),     # truncated 也原样保留
        ]
        for cte, fv, expected, term, trunc in cases:
            orig_r = expected if (term or trunc) else -1.0
            inner.next = ({"cte": cte, "forward_vel": fv, "speed_target": 1.5}, orig_r, term, trunc)
            _, r, _, _, _ = w.step(np.zeros(3))
            self.assertAlmostEqual(r, expected, places=7)

    def test_validation_and_default_no_wrapping(self):
        def parsed(*extra):
            argv = ["rl_train.py"] + list(extra)
            with mock.patch.object(sys, "argv", argv):
                return rl_train.parse_args()

        default_args = parsed()
        self.assertFalse(default_args.enable_brake)
        self.assertFalse(default_args.speed_track_reward)
        self.assertIsNone(default_args.speed_target)
        self.assertIsNone(default_args.speed_targets)
        validate_speed_args(default_args)

        raw = gym.Env()
        raw.observation_space = gym.spaces.Box(-1, 1, (8,), dtype=np.float32)
        raw.action_space = gym.spaces.Box(-1, 1, (2,), dtype=np.float32)
        with mock.patch.object(rl_train.gym, "make", return_value=raw) as gm:
            out = rl_train.make_env(0, default_args, None, True, "none", time_limit=None)()
            self.assertIs(out, raw, "默认参数不得包装环境")
            conf = gm.call_args.kwargs["conf"]
            self.assertNotIn("enable_brake", conf)
            self.assertNotIn("speed_target", conf)
            self.assertNotIn("speed_targets", conf)

        with self.assertRaises(ValueError):
            validate_speed_args(parsed("--speed-track-reward"))
        with self.assertRaises(ValueError):
            validate_speed_args(parsed("--speed-track-reward", "--speed-target", "1.5",
                                      "--speed-bonus", "0.5"))
        with self.assertRaises(ValueError):
            validate_speed_args(parsed("--speed-track-reward", "--speed-target", "1.5",
                                      "--no-progress-timeout", "10"))
        with self.assertRaises(SystemExit):
            parsed("--speed-target", "1.5", "--speed-targets", "1.0", "1.5", "1.8")


if __name__ == "__main__":
    unittest.main()
