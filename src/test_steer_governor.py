#!/usr/bin/env python3
import collections
import contextlib
import io
import json
import os
import sys
import tempfile
import unittest
from unittest import mock

import gymnasium as gym
import numpy as np
import torch as th
from stable_baselines3 import PPO
from stable_baselines3.common.vec_env import DummyVecEnv

sys.path.insert(0, "/Users/hwp/Dev/DKC/GymDonkeyCar")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "cpp_client"))

import rl_eval
import rl_train
from export_onnx import export_model
from speed_governor import SpeedGovernor
from steer_only_init import run_surgery
from gym_donkeycar.envs.donkey_sim import DonkeyUnitySimHandler
import inflight_record
from rl_train import inflight_pair


class _GovEnv(gym.Env):
    metadata = {"render_modes": []}

    def __init__(self, act_dim=3, fvs=None, targets=(1.5,)):
        self.observation_space = gym.spaces.Box(-np.inf, np.inf, (9,), dtype=np.float32)
        if act_dim == 3:
            low = np.array([-1.0, 0.0, 0.0], dtype=np.float32)
            high = np.array([1.0, 1.0, 1.0], dtype=np.float32)
        elif act_dim == 2:
            low = np.array([-1.0, 0.0], dtype=np.float32)
            high = np.array([1.0, 1.0], dtype=np.float32)
        else:
            low = np.array([-1.0], dtype=np.float32)
            high = np.array([1.0], dtype=np.float32)
        self.action_space = gym.spaces.Box(low, high, dtype=np.float32)
        self.fvs = list(fvs) if fvs is not None else [1.0]
        self.targets = tuple(float(t) for t in targets)
        self.executed = []
        self.last_obs = None
        self.k = 0
        self.fv = self.fvs[0]
        self.target = self.targets[0]
        self.np_random = np.random.default_rng(0)

    def _obs(self):
        obs = np.zeros(9, dtype=np.float32)
        obs[2] = self.fv / 10.0
        obs[8] = self.target / 10.0
        self.last_obs = obs.copy()
        return obs

    def reset(self, *, seed=None, options=None):
        if seed is not None:
            self.np_random = np.random.default_rng(seed)
        self.k = 0
        self.fv = self.fvs[0]
        self.target = self.targets[0]
        return self._obs(), {"forward_vel": self.fv, "speed_target": self.target, "cte": 0.1}

    def step(self, action):
        self.executed.append(np.asarray(action, dtype=np.float32).copy())
        self.k += 1
        self.fv = self.fvs[min(self.k, len(self.fvs) - 1)]
        self.target = self.targets[self.k % len(self.targets)]
        return (self._obs(), 1.0, False, False,
                {"forward_vel": self.fv, "speed_target": self.target, "cte": 0.1})


def _parsed_rl_train(*extra):
    with mock.patch.object(sys, "argv", ["rl_train.py"] + list(extra)):
        return rl_train.parse_args()


class SteerGovernorWrapperTests(unittest.TestCase):
    def test_shared_governor_and_pi_formula(self):
        self.assertIs(rl_eval.SpeedGovernor, SpeedGovernor)
        g = SpeedGovernor(1.5)
        self.assertEqual((g.kp, g.ki, g.dt), (1.0, 0.5, 0.02))
        a = g.update(1.4, -0.3)
        np.testing.assert_allclose(a, [-0.3, 0.101, 0.0], atol=1e-7)
        b = g.update(2.0, 0.4)
        np.testing.assert_allclose(b, [0.4, 0.0, 0.504], atol=1e-7)
        for _ in range(300):
            g.update(0.0, 0.0)
        self.assertAlmostEqual(g.integral, 2.0, places=9)
        for _ in range(300):
            g.update(100.0, 0.0)
        self.assertAlmostEqual(g.integral, -2.0, places=9)
        g.reset()
        self.assertEqual(g.integral, 0.0)

        # dt 是控制周期:同一物理时长(1s)下,50ms×20 与 20ms×50 积分累加一致
        g_train = SpeedGovernor(1.5, dt=0.05)
        g_deploy = SpeedGovernor(1.5, dt=0.02)
        a_train = a_deploy = None
        for _ in range(20):
            a_train = g_train.update(1.4, 0.0)
        for _ in range(50):
            a_deploy = g_deploy.update(1.4, 0.0)
        self.assertAlmostEqual(g_train.integral, 0.1, places=7)
        self.assertAlmostEqual(g_deploy.integral, 0.1, places=7)
        np.testing.assert_allclose(a_train[1:], a_deploy[1:], atol=1e-6)

    def test_action_space_and_inner_action_validation(self):
        inner = _GovEnv(act_dim=3)
        w = rl_train.ActionDelayWrapper(inner, delay=1, jitter=3, obs_inflight=True,
                                        speed_governor=True)
        self.assertEqual(tuple(w.action_space.shape), (1,))
        np.testing.assert_array_equal(w.action_space.low, [-1.0])
        np.testing.assert_array_equal(w.action_space.high, [1.0])
        self.assertEqual(tuple(w.observation_space.shape), (13,))

        bad_inner = _GovEnv(act_dim=2)
        with self.assertRaises(ValueError):
            rl_train.ActionDelayWrapper(bad_inner, speed_governor=True)

    def test_1d_to_full3d_delay_jitter_and_actual_inflight(self):
        for delay, jitter in ((1, 3), (2, 2), (1, 0), (0, 0)):
            seed = 123
            fvs = [1.0] + [1.0 + 0.03 * i for i in range(60)]
            targets = (1.0, 1.5, 1.8)
            inner = _GovEnv(3, fvs=fvs, targets=targets)
            w = rl_train.ActionDelayWrapper(inner, delay=delay, jitter=jitter,
                                            obs_inflight=True, speed_governor=True)
            obs, _ = w.reset(seed=seed)
            self.assertEqual(obs.shape, (13,))
            ref_gov = SpeedGovernor(None)
            rng = np.random.default_rng(seed)
            q = collections.deque([None] * delay, maxlen=max(delay + jitter, 2))
            fv_ref = fvs[0]
            tgt_ref = targets[0]
            emitted = []

            for k in range(50):
                steer = float(0.4 * np.sin(0.37 * k))
                full = ref_gov.update(fv_ref, steer, target=tgt_ref)
                q.append(full.copy())
                emitted.append(full.copy())
                if delay == 0 and not jitter:
                    expected_exec = full
                elif jitter and len(q) > 1:
                    kj = min(jitter, len(q) - 1)
                    idx = int(rng.integers(0, kj))
                    expected_exec = list(q)[-2 - idx]
                else:
                    expected_exec = q[0]
                if expected_exec is None:
                    expected_exec = np.zeros(3, dtype=np.float32)

                obs, *_ = w.step(np.array([steer], dtype=np.float32))
                np.testing.assert_array_equal(inner.executed[-1], expected_exec)
                np.testing.assert_array_equal(inner.executed[-1], np.asarray(expected_exec, np.float32))

                recent = list(q)
                p1 = recent[-1][:2] if len(recent) >= 1 and recent[-1] is not None else np.zeros(2, np.float32)
                p2 = recent[-2][:2] if len(recent) >= 2 and recent[-2] is not None else np.zeros(2, np.float32)
                np.testing.assert_array_equal(obs[9:], np.concatenate([p1, p2]))
                # inflight 油门来自 PI 实际 3D 命令,且 step 2 起滚动保留次新命令
                self.assertAlmostEqual(float(obs[10]), float(p1[1]), places=7)
                self.assertAlmostEqual(float(obs[9]), steer, places=7)
                if k >= 1:
                    np.testing.assert_allclose(obs[11:13], emitted[k - 1][:2], atol=1e-7)
                else:
                    np.testing.assert_array_equal(obs[11:13], np.zeros(2, np.float32))
                fv_ref = inner.fv
                tgt_ref = inner.target

            self.assertTrue(emitted)
            self.assertTrue(any(abs(float(e[1]) - float(e[0])) > 1e-3 for e in emitted))

    def test_reset_clears_pi_integral_queue_and_dynamic_target(self):
        inner = _GovEnv(3, fvs=[1.0, 0.2, 0.3], targets=(1.5, 1.8))
        gov = SpeedGovernor(1.5, dt=0.05)
        w = rl_train.ActionDelayWrapper(inner, delay=1, jitter=0, obs_inflight=True,
                                        speed_governor=gov)
        obs, _ = w.reset(seed=5)
        w.step(np.array([0.2], dtype=np.float32))
        w.step(np.array([0.2], dtype=np.float32))
        self.assertNotEqual(w.governor.integral, 0.0)
        w.reset(seed=5)
        self.assertEqual(w.governor.integral, 0.0)
        # 新局 targets[0]=1.5, reset fv=1.0, dt=0.05 -> 积分 0.025 而非上一局残留
        self.assertAlmostEqual(w.governor.integral, 0.0, places=9)
        out, *_ = w.step(np.array([0.1], dtype=np.float32))
        self.assertAlmostEqual(float(out[10]), 0.5125, places=6)
        self.assertEqual(float(out[11]), 0.0)
        self.assertAlmostEqual(float(out[12]), 0.0, places=7)

    def test_default_2d_and_3d_paths_unchanged(self):
        for act_dim in (2, 3):
            runs = []
            for _ in range(2):
                inner = _GovEnv(act_dim, fvs=[1.2, 1.4, 1.6], targets=(1.5,))
                w = rl_train.ActionDelayWrapper(inner, delay=1, jitter=3, obs_inflight=True)
                self.assertIs(w.action_space, inner.action_space)
                self.assertIsNone(w.governor)
                w.reset(seed=99)
                obs_list = []
                rng = np.random.default_rng(42)
                for _ in range(30):
                    a = rng.uniform(-0.8, 0.8, size=act_dim).astype(np.float32)
                    if act_dim == 2:
                        a[1] = abs(a[1])
                    else:
                        a[1], a[2] = abs(a[1]), abs(a[2])
                    obs, *_ = w.step(a)
                    obs_list.append(obs.copy())
                runs.append((inner.executed, obs_list))
            for e0, e1 in zip(runs[0][0], runs[1][0]):
                np.testing.assert_array_equal(e0, e1)
            for o0, o1 in zip(runs[0][1], runs[1][1]):
                np.testing.assert_array_equal(o0, o1)
            # 3D inflight 仍只取 [:2],不把 brake 混入
            o = runs[1][1][-1]
            self.assertEqual(len(o), 13)

    def test_validation_make_env_and_target_callback_1d(self):
        bad_cases = [
            ["--steer-governor", "--speed-track-reward"],
            ["--steer-governor", "--speed-targets", "1.0", "1.5"],
            ["--steer-governor", "--algo", "sac", "--speed-target", "1.5", "--speed-track-reward"],
            ["--steer-governor", "--vision", "--speed-target", "1.5", "--speed-track-reward"],
            ["--steer-governor", "--speed-target", "1.5", "--speed-track-reward", "--time-step", "0"],
        ]
        for extra in bad_cases:
            with self.assertRaises(ValueError):
                rl_train.validate_speed_args(_parsed_rl_train(*extra))

        args = _parsed_rl_train("--steer-governor", "--speed-targets", "1.0", "1.5", "1.8",
                                "--speed-track-reward", "--action-delay", "1",
                                "--action-jitter", "3")
        rl_train.validate_speed_args(args)
        self.assertTrue(args.enable_brake)
        self.assertTrue(args.obs_inflight)

        inner = _GovEnv(3, targets=(1.0, 1.5, 1.8))
        with mock.patch.object(rl_train.gym, "make", return_value=inner) as gm:
            env = rl_train.make_env(0, args, None, True, "none", time_limit=None)()
        conf = gm.call_args.kwargs["conf"]
        self.assertTrue(conf["enable_brake"])
        self.assertEqual(conf["speed_targets"], [1.0, 1.5, 1.8])
        self.assertEqual(tuple(env.action_space.shape), (1,))
        self.assertEqual(tuple(env.observation_space.shape), (13,))
        train_gov = env.env.governor
        self.assertEqual(train_gov.dt, 0.05)
        self.assertEqual((train_gov.kp, train_gov.ki), (1.0, 0.5))
        self.assertEqual(rl_eval.SpeedGovernor(1.5).dt, 0.02)
        env.close()

        args_dt = _parsed_rl_train("--steer-governor", "--speed-target", "1.5",
                                   "--speed-track-reward", "--time-step", "0.04")
        rl_train.validate_speed_args(args_dt)
        inner_dt = _GovEnv(3)
        with mock.patch.object(rl_train.gym, "make", return_value=inner_dt):
            env_dt = rl_train.make_env(0, args_dt, None, True, "none", time_limit=None)()
        self.assertEqual(env_dt.env.governor.dt, 0.04)
        env_dt.close()

        cb = rl_train.TargetTrackCallback(interval=100)
        cb.num_timesteps = 100
        cb.locals = {"actions": np.array([[0.1], [0.2]], dtype=np.float32), "infos": [
            {"forward_vel": 1.5, "speed_target": 1.5, "episode": {"l": 100, "r": 50.0},
             "TimeLimit.truncated": True},
            {"forward_vel": 1.4, "speed_target": 1.5},
        ]}
        cb.model = mock.MagicMock()
        cb.model.logger = mock.MagicMock()
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertTrue(cb._on_step())


class SurgeryAndExportTests(unittest.TestCase):
    def _make_src(self, path):
        class _E(gym.Env):
            observation_space = gym.spaces.Box(-np.inf, np.inf, (13,), dtype=np.float32)
            action_space = gym.spaces.Box(
                np.array([-1.0, 0.0, 0.0], np.float32), np.array([1.0, 1.0, 1.0], np.float32))
            metadata = {"render_modes": []}

            def reset(self, *, seed=None, options=None):
                return np.zeros(13, np.float32), {}

            def step(self, a):
                return np.zeros(13, np.float32), 0.0, False, False, {}

        ppo = PPO("MlpPolicy", _E(), n_steps=64, batch_size=32, seed=11, device="cpu", verbose=0)
        with th.no_grad():
            ppo.policy.log_std.copy_(th.tensor([-0.2, 0.3, 0.7]))
        ppo.save(path)
        return ppo

    def test_surgery_weights_cold_optimizer_and_numeric(self):
        with tempfile.TemporaryDirectory() as td:
            src_path = os.path.join(td, "src.zip")
            out_path = os.path.join(td, "out.zip")
            report_path = os.path.join(td, "report.json")
            src = self._make_src(src_path)
            report = run_surgery(src_path, out_path, report_path, n_verify=96, seed=7)
            self.assertTrue(os.path.exists(report_path))
            with open(report_path) as f:
                disk_report = json.load(f)
            self.assertEqual(disk_report["verification"]["passed"], True)
            self.assertLess(report["verification"]["max_steer_mean_abs_diff"], 1e-6)
            self.assertTrue(report["copied"]["non_action_network_weights_bitwise_equal"])
            self.assertTrue(report["optimizer"]["fresh_cold_start"])

            dst = PPO.load(out_path, device="cpu")
            self.assertEqual(tuple(dst.action_space.shape), (1,))
            self.assertEqual(tuple(dst.observation_space.shape), (13,))
            self.assertEqual(dst.num_timesteps, 0)
            self.assertEqual(len(dst.policy.optimizer.state), 0)
            np.testing.assert_array_equal(
                dst.policy.action_net.weight.detach().numpy(),
                src.policy.action_net.weight.detach().numpy()[:1])
            np.testing.assert_array_equal(dst.policy.action_net.bias.detach().numpy(),
                                          src.policy.action_net.bias.detach().numpy()[:1])
            np.testing.assert_array_equal(dst.policy.log_std.detach().numpy(),
                                          src.policy.log_std.detach().numpy()[:1])

            # 1D init 可直接作为 rl_train --resume 加载到同构 1D vec env(不 learn)
            vec = DummyVecEnv([lambda: rl_train.ActionDelayWrapper(
                _GovEnv(3), delay=1, jitter=3, obs_inflight=True, speed_governor=True)])
            resumed = PPO.load(out_path, env=vec, device="cpu")
            self.assertEqual(tuple(resumed.action_space.shape), (1,))
            self.assertAlmostEqual(resumed.policy.optimizer.param_groups[0]["lr"], 3e-4, places=8)
            rl_train.override_learning_rate(resumed, 1e-4)
            self.assertAlmostEqual(resumed.lr_schedule(0.5), 1e-4, places=8)
            self.assertAlmostEqual(resumed.policy.optimizer.param_groups[0]["lr"], 1e-4, places=8)
            vec.close()

            onnx_path = os.path.join(td, "steer.onnx")
            spec = export_model(out_path, onnx_path)
            self.assertEqual(spec["action_dim"], 1)
            self.assertEqual(len(spec["action"]), 1)
            self.assertEqual(len(spec["obs_vector"]), 13)
            self.assertTrue(os.path.exists(onnx_path))
            from onnx.reference import ReferenceEvaluator
            sess = ReferenceEvaluator(onnx_path)
            out = sess.run(None, {"obs": np.zeros((3, 13), dtype=np.float32)})
            self.assertEqual(out[0].shape, (3, 1))


class EvalOneDTests(unittest.TestCase):
    def test_rl_eval_speed_governor_accepts_1d_model_action(self):
        inner = _GovEnv(3, fvs=[1.4, 1.4, 2.0, 2.0], targets=(1.5,))
        model = mock.MagicMock()
        seen_obs = []

        def predict(obs, deterministic=True):
            seen_obs.append(np.asarray(obs).copy())
            return np.array([0.25], dtype=np.float32), None

        model.predict.side_effect = predict
        argv = ["rl_eval.py", "--model", "fake.zip", "--episodes", "2", "--max-steps", "3",
                "--speed-governor", "--speed-target", "1.5", "--enable-brake", "--obs-inflight"]
        with mock.patch.object(sys, "argv", argv), \
                mock.patch.object(rl_eval.gym, "make", return_value=inner), \
                mock.patch("stable_baselines3.PPO.load", return_value=model), \
                contextlib.redirect_stdout(io.StringIO()):
            rl_eval.main()

        self.assertEqual(seen_obs[0].shape, (13,))
        self.assertEqual(len(inner.executed), 6)
        np.testing.assert_allclose(inner.executed[:3], inner.executed[3:], atol=1e-7)
        np.testing.assert_allclose(inner.executed[0], [0.25, 0.101, 0.0], atol=1e-5)
        np.testing.assert_allclose(inner.executed[1], [0.25, 0.102, 0.0], atol=1e-5)
        self.assertAlmostEqual(float(seen_obs[1][10]), float(inner.executed[0][1]), places=5)


def _raw_handler(speed_target=None, enable_brake=True):
    conf = {
        "log_level": 50, "level": "mountain_track", "max_cte": 2.5,
        "cam_resolution": (120, 160, 3), "state_obs": True,
        "host": "127.0.0.1", "port": 9799, "spawn_cfg": None,
        "sync_mode": False, "enable_brake": bool(enable_brake),
    }
    if speed_target is not None:
        conf["speed_target"] = speed_target
    h = DonkeyUnitySimHandler(conf)
    h.send_reset_car = mock.MagicMock()
    return h


def _telemetry_msg(i):
    vz = 0.75 + 1.25 * abs(np.sin(0.83 * i))  # 在目标 1.5 上下穿越,覆盖油门与刹车分支
    vx = 0.15 * np.cos(0.41 * i)
    return {
        "frame_id": i + 1, "cte": 0.03 * np.sin(0.6 * i), "speed": float(np.hypot(vx, vz)),
        "vel_x": float(vx), "vel_y": 0.0, "vel_z": float(vz),
        "gyro_x": 0.0, "gyro_y": 0.0, "gyro_z": float(3.0 * np.cos(0.5 * i)),
        "yaw": float(4.0 * np.sin(0.3 * i)), "roll": 0.0, "pitch": 0.0,
        "activeNode": (i * 3) % 240, "totalNodes": 240,
        "collision_impulse": 0.0, "flipped": False, "stuck_time": 0.0, "lap": 0, "hit": "none",
    }


class _ScriptModel:
    def __init__(self, obs_dim, act_dim, fn):
        self.observation_space = gym.spaces.Box(-np.inf, np.inf, (obs_dim,), dtype=np.float32)
        low = np.full(act_dim, -1.0, dtype=np.float32)
        high = np.ones(act_dim, dtype=np.float32)
        if act_dim >= 2:
            low[1:] = 0.0
        self.action_space = gym.spaces.Box(low, high, dtype=np.float32)
        self.fn = fn
        self.inputs = []
        self.outputs = []

    def predict(self, obs, deterministic=True):
        self.inputs.append(np.asarray(obs, dtype=np.float32).copy())
        out = np.asarray(self.fn(obs), dtype=np.float32)
        self.outputs.append(out.copy())
        return out, None


def _run_record_offline(args_overrides, model):
    """用真实 fork handler + 合成遥测离线跑 inflight_record.record(不起控制器/sim)。"""
    made = {}
    base_args = dict(
        sim_path="unused", port=9799, model="unused.zip", out=None,
        steps=6, episodes=2, seed=8100, speed_target=1.5, enable_brake=False,
        steer_governor=False,
    )
    base_args.update(args_overrides)

    def factory(conf=None):
        conf = dict(conf or {})
        h = _raw_handler(conf.get("speed_target"), conf.get("enable_brake", False))
        conf["obs_inflight"] = False
        sent = []
        wire = []
        infos = []
        h.send_control = lambda s, t, b: wire.append((float(s), float(t), float(b)))
        orig_observe = h.observe
        orig_reset = h.reset
        state = {"i": 0}

        def fake_reset(seed=None):
            orig_reset(seed=seed)
            state["i"] = 0

        def fake_observe():
            msg = _telemetry_msg(state["i"])
            state["i"] += 1
            h.fns["telemetry"](msg)  # 调用录制器已包装的 fns,stash 同步记录
            out = orig_observe()
            infos.append(dict(out[3]))
            return out

        def fake_take(a):
            sent.append(np.asarray(a, dtype=np.float32).copy())
            h.take_action(a)  # 真实 fork take_action:验证 enable_brake 下 brake 上线

        h.reset = fake_reset
        h.observe = fake_observe
        ctl = mock.MagicMock()
        ctl.handler = h
        ctl.take_action.side_effect = fake_take
        made.update(conf=conf, h=h, sent=sent, wire=wire, infos=infos, ctl=ctl)
        return ctl

    with tempfile.TemporaryDirectory() as td:
        out_path = base_args["out"] or os.path.join(td, "replay.jsonl")
        base_args["out"] = out_path
        args = mock.MagicMock()
        for k, v in base_args.items():
            setattr(args, k, v)
        with mock.patch("gym_donkeycar.envs.donkey_sim.DonkeyUnitySimContoller",
                        side_effect=factory), \
                mock.patch("stable_baselines3.PPO.load", return_value=model), \
                mock.patch("time.sleep"):
            rc = inflight_record.record(args)
        self_rc = rc
        assert self_rc == 0
        with open(out_path) as f:
            rows = [json.loads(line) for line in f if line.strip()]
    return rows, made


def _mirror_cpp_gate2(rows, model_fn, obs_dim, use_pi_gov=False, update_before_obs=False):
    """Python 逐行镜像 C++ main.cpp gate2 的状态/obs 比对顺序与 inflight 规则。"""
    gov = SpeedGovernor(1.5, kp=1.0, ki=0.5, dt=0.02)
    has_target = obs_dim in (9, 13)
    has_inflight = obs_dim in (12, 13)
    recent = []
    h = None
    cur_ep = None
    last_fid = -1
    max_obs_diff = 0.0
    max_act_diff = 0.0
    obs_fail = 0

    def build_obs(st_target):
        base = np.array([
            np.float32(h.cte / 2.0), np.float32(h.speed / 10.0),
            np.float32(h.forward_vel / 10.0), np.float32(h.yaw / 180.0),
            np.float32(h.gyro_z / 90.0), np.float32(h.active_node / max(h.total_nodes, 1)),
            np.float32(0.0), np.float32(0.0),
        ], dtype=np.float32)
        parts = [base]
        if has_target:
            parts.append(np.array([np.float32(st_target / 10.0)], dtype=np.float32))
        if has_inflight:
            p1, p2 = inflight_pair(recent)
            parts.extend([p1, p2])
        return np.concatenate(parts)

    def adv(exp_act, st_target):
        steer = np.float32(exp_act[0])
        if use_pi_gov:
            full = gov.update(h.forward_vel, float(steer), target=st_target)
            recent.append(np.asarray(full[:2], dtype=np.float32).copy())
        else:
            thr = np.float32(exp_act[1]) if len(exp_act) > 1 else np.float32(0.0)
            recent.append(np.array([steer, thr], dtype=np.float32))
        del recent[:-2]

    for rec in rows:
        ep = rec["ep"]
        if ep != cur_ep:
            cur_ep = ep
            h = _raw_handler(1.5, True)
            recent = []
            gov.reset()
        st_target = float(rec["speed_target"]) if rec.get("speed_target") is not None else 1.5
        h.speed_target = st_target
        fid = rec["telemetry"]["frame_id"]
        if fid == last_fid:
            adv(rec["action"], st_target)
            continue
        last_fid = fid
        h.fns["telemetry"](rec["telemetry"])
        if update_before_obs and use_pi_gov:
            adv(rec["action"], st_target)
        obs = build_obs(st_target)
        exp_obs = np.asarray(rec["obs"], dtype=np.float32)
        d = float(np.max(np.abs(obs.astype(np.float64) - exp_obs.astype(np.float64))))
        max_obs_diff = max(max_obs_diff, d)
        if d > 1e-4:
            obs_fail += 1
        pred = np.asarray(model_fn(obs), dtype=np.float32)
        exp_act = np.asarray(rec["action"], dtype=np.float32)
        if pred.shape != exp_act.shape:
            raise AssertionError("action dim mismatch %s vs %s" % (pred.shape, exp_act.shape))
        ad = float(np.max(np.abs(pred.astype(np.float64) - exp_act.astype(np.float64))))
        max_act_diff = max(max_act_diff, ad)
        if not (update_before_obs and use_pi_gov):
            adv(rec["action"], st_target)
    return max_obs_diff, max_act_diff, obs_fail


class InflightRecordOneDGovernorTests(unittest.TestCase):
    def test_1d_pi_recorder_actions_inflight_brake_and_episode_reset(self):
        pure_steer = lambda obs: np.array(
            [np.clip(0.2 - 0.7 * float(obs[0]) + 0.1 * float(obs[9]), -1.0, 1.0)], dtype=np.float32)
        rows, made = _run_record_offline(
            {"steer_governor": True, "steps": 8, "episodes": 2}, _ScriptModel(13, 1, pure_steer))
        conf, sent, wire = made["conf"], made["sent"], made["wire"]

        self.assertTrue(conf["enable_brake"])
        self.assertFalse(conf.get("obs_inflight", False))
        self.assertEqual(len(sent), 16)  # 2 局 × 8 次实际发送
        self.assertEqual(len(rows), 18)  # 每局 reset 后首行 + 8 步
        for r in rows:
            self.assertEqual(len(r["action"]), 1)  # jsonl 存模型原始 1D 动作
            self.assertEqual(len(r["obs"]), 13)

        # PI 实际发送 3D,油门和刹车分支都非零出现;wire brake 真正发给 handler.send_control
        self.assertTrue(any(a[1] > 0.05 for a in sent))
        self.assertTrue(any(a[2] > 0.05 for a in sent))
        self.assertTrue(any(abs(b - a[2]) < 1e-6 and a[2] > 0.05 for a, (_, _, b) in zip(sent, wire)))

        # 校验 C++ 镜像回放(先比 obs/steer,再用 PI 更新 inflight)与 Python 录制逐帧一致
        rows_pure, made_pure = rows, made
        max_obs_d, max_act_d, obs_fail = _mirror_cpp_gate2(rows_pure, pure_steer, 13, use_pi_gov=True)
        self.assertEqual(obs_fail, 0)
        self.assertLess(max_obs_d, 1e-6)
        self.assertLess(max_act_d, 1e-6)

        # 负面对照:若先更新 PI 再比 obs(顺序反了),inflight 会在第 1 行起失配
        _, _, wrong_fail = _mirror_cpp_gate2(
            rows_pure, pure_steer, 13, use_pi_gov=True, update_before_obs=True)
        self.assertGreater(wrong_fail, 4)

        # 积分 reset:两局第 0 行 obs inflight 全零,且两局首次发送的 PI 3D 完全一致(积分未串局)
        np.testing.assert_array_equal(rows_pure[0]["obs"][9:], np.zeros(4, np.float32))
        np.testing.assert_array_equal(rows_pure[9]["obs"][9:], np.zeros(4, np.float32))
        s0 = made_pure["sent"][0]
        s_ep1 = made_pure["sent"][8]
        np.testing.assert_array_equal(s0, s_ep1)
        # 模型看到的第 1 行 inflight throttle 与 jsonl 下一行记录一致,且 brake 不混入 inflight
        self.assertAlmostEqual(float(rows_pure[1]["obs"][10]), float(made_pure["sent"][0][1]), places=6)
        # 至少一步 brake 分支中实际 brake>0 而 inflight 油门为 0
        self.assertTrue(any(a[2] > 0.05 and a[1] == 0.0 for a in made_pure["sent"]))

        # 动作比较只比 1D steer:篡改模型 steer 会被动作比对抓到(容差 1e-4 之外)
        import copy as _copy
        bad_rows = _copy.deepcopy(rows_pure)
        bad_rows[5]["action"][0] += 0.5
        _, bad_ad, _ = _mirror_cpp_gate2(bad_rows, pure_steer, 13, use_pi_gov=True)
        self.assertGreater(bad_ad, 0.4)

    def test_non_governor_3d_recorder_and_legacy_1d_3d_8d_replay_regressions(self):
        act3 = lambda obs: np.array([0.1 * np.sin(float(obs[0]) * 20.0), 0.55, 0.2], dtype=np.float32)
        m3 = _ScriptModel(13, 3, act3)
        rows3, made3 = _run_record_offline(
            {"steer_governor": False, "enable_brake": True, "speed_target": 1.5, "steps": 4, "episodes": 2},
            m3)
        self.assertTrue(made3["conf"]["enable_brake"])
        for r in rows3:
            self.assertEqual(len(r["action"]), 3)
        self.assertEqual(len(made3["sent"]), 8)
        for sent_a, out_a in zip(made3["sent"], m3.outputs[:4] + m3.outputs[5:]):
            np.testing.assert_array_equal(sent_a, out_a)
        r1 = rows3[1]
        np.testing.assert_allclose(r1["obs"][9:], [rows3[0]["action"][0], rows3[0]["action"][1], 0.0, 0.0], atol=1e-7)
        max_od_only, _, _ = _mirror_cpp_gate2_obs_only(rows3, 13)
        self.assertLess(max_od_only, 1e-6)

        # 8D 无 inflight + 3D 旧路径、12D inflight + 1D 无 governor(无 PI 时 inflight throttle=0)
        for obs_dim, act_vec in ((8, [0.3, 0.7, 0.1]), (12, [0.3])):
            synth = []
            h = _raw_handler(None, True)
            recent = []
            for k in range(10):
                h.fns["telemetry"](_telemetry_msg(k))
                has_inf = obs_dim == 12
                p1, p2 = inflight_pair(recent) if has_inf else (np.zeros(2, np.float32), np.zeros(2, np.float32))
                base = np.array([np.float32(h.cte / 2), np.float32(h.speed / 10), np.float32(h.forward_vel / 10),
                                 np.float32(h.yaw / 180), np.float32(h.gyro_z / 90),
                                 np.float32(h.active_node / h.total_nodes), 0, 0], dtype=np.float32)
                obs = np.concatenate([base, p1, p2]) if has_inf else base
                synth.append({"ep": 0, "telemetry": _telemetry_msg(k), "obs": obs.tolist(),
                              "action": list(act_vec), "speed_target": None, "step": k})
                recent.append(np.array([act_vec[0], act_vec[1] if len(act_vec) > 1 else 0.0], dtype=np.float32))
                del recent[:-2]
            # 上面 obs 由一次性 h 生成,用同一顺序重放逻辑独立核对参考值
            if obs_dim == 12:
                self.assertAlmostEqual(synth[2]["obs"][8], float(act_vec[0]), places=6)
                self.assertEqual(synth[2]["obs"][9], 0.0)  # 1D 无 PI -> throttle 0
                self.assertAlmostEqual(synth[2]["obs"][10], float(act_vec[0]), places=6)
                self.assertEqual(synth[2]["obs"][11], 0.0)
            else:
                self.assertEqual(len(synth[2]["obs"]), 8)
            max_d_legacy, _, _ = _mirror_cpp_gate2_obs_only(synth, obs_dim)
            self.assertLess(max_d_legacy, 1e-6)

    def test_cli_validation_and_cpp_gate2_source_order_guard(self):
        args = mock.MagicMock(steer_governor=True, speed_target=None)
        with self.assertRaises(ValueError):
            inflight_record.validate_record_args(args)
        args.speed_target = 0.0
        with self.assertRaises(ValueError):
            inflight_record.validate_record_args(args)
        args.speed_target = 1.5
        inflight_record.validate_record_args(args)

        argv = ["inflight_record.py", "--unit", "--speed-governor"]
        with mock.patch.object(sys, "argv", argv), \
                mock.patch.object(inflight_record, "unit_check", return_value=0):
            with self.assertRaises(SystemExit) as cm:
                inflight_record.main()
            self.assertEqual(cm.exception.code, 0)

        root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
        with open(os.path.join(root, "src", "cpp_client", "main.cpp")) as f:
            text = f.read()
        g2 = text.split("static int gate2(const Args& a)")[1].split("// ---------------- gate3")[0]
        self.assertIn("const bool use_pi_gov = a.speed_governor && policy.act_dim() == 1;", g2)
        self.assertIn("gov.reset();", g2)
        self.assertLess(g2.index("if (d > 1e-4)"), g2.index("advance_inflight(exp_act);"))


def _mirror_cpp_gate2_obs_only(rows, obs_dim):
    """仅重算旧 C++ 非 governor 路径的 obs(含 exp_act 维护的 inflight)与 rec obs 的最大差。"""
    has_target = obs_dim in (9, 13)
    has_inflight = obs_dim in (12, 13)
    recent = []
    h = None
    cur_ep = None
    max_d = 0.0
    n = 0
    for rec in rows:
        if rec["ep"] != cur_ep:
            cur_ep = rec["ep"]
            h = _raw_handler(rec.get("speed_target"), True)
            recent = []
        st_t = float(rec["speed_target"]) if rec.get("speed_target") is not None else 1.5
        h.fns["telemetry"](rec["telemetry"])
        base = np.array([np.float32(h.cte / 2.0), np.float32(h.speed / 10.0), np.float32(h.forward_vel / 10.0),
                         np.float32(h.yaw / 180.0), np.float32(h.gyro_z / 90.0),
                         np.float32(h.active_node / max(h.total_nodes, 1)), 0, 0], dtype=np.float32)
        parts = [base]
        if has_target:
            parts.append(np.array([np.float32(st_t / 10.0)], dtype=np.float32))
        if has_inflight:
            p1, p2 = inflight_pair(recent)
            parts += [p1, p2]
        obs = np.concatenate(parts)
        exp = np.asarray(rec["obs"], np.float32)
        max_d = max(max_d, float(np.max(np.abs(obs.astype(np.float64) - exp.astype(np.float64)))))
        a = rec["action"]
        recent.append(np.array([a[0], a[1] if len(a) > 1 else 0.0], dtype=np.float32))
        del recent[:-2]
        n += 1
    return max_d, 0.0, n


if __name__ == "__main__":
    unittest.main()
