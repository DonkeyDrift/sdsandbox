#!/usr/bin/env python3
"""STEERGOV 实跑前主审必修项离线测试(不起 sim、不运行 dkcpp)。"""
import math
import os
import sys
import tempfile
import unittest
from types import SimpleNamespace
from unittest import mock

import gymnasium as gym
import numpy as np
from stable_baselines3 import PPO

sys.path.insert(0, "/Users/hwp/Dev/DKC/GymDonkeyCar")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import rl_train
from speed_governor import SpeedGovernor
from gym_donkeycar.envs.donkey_sim import DonkeyUnitySimHandler

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


class _OneDEnv(gym.Env):
    metadata = {"render_modes": []}
    observation_space = gym.spaces.Box(-np.inf, np.inf, (13,), dtype=np.float32)
    action_space = gym.spaces.Box(np.array([-1.0], np.float32), np.array([1.0], np.float32), dtype=np.float32)

    def reset(self, *, seed=None, options=None):
        super().reset(seed=seed)
        return np.zeros(13, dtype=np.float32), {}

    def step(self, action):
        return np.zeros(13, dtype=np.float32), 0.0, False, False, {}


class _InnerTrackEnv(gym.Env):
    metadata = {"render_modes": []}

    def __init__(self, terminate_at=None, inner_reward=-7.0, term_reward=-11.0):
        self.observation_space = gym.spaces.Box(-np.inf, np.inf, (9,), dtype=np.float32)
        self.action_space = gym.spaces.Box(
            np.array([-1.0, 0.0, 0.0], np.float32), np.array([1.0, 1.0, 1.0], np.float32), dtype=np.float32)
        self.terminate_at = terminate_at
        self.inner_reward = inner_reward
        self.term_reward = term_reward
        self.executed = []
        self.k = 0

    def _obs(self):
        o = np.zeros(9, dtype=np.float32)
        o[2] = np.float32(1.4 / 10.0)
        o[8] = np.float32(0.15)
        return o

    def reset(self, *, seed=None, options=None):
        self.k = 0
        return self._obs(), {"forward_vel": 1.4, "speed_target": 1.5, "cte": 0.0}

    def step(self, action):
        self.executed.append(np.asarray(action, dtype=np.float32).copy())
        self.k += 1
        term = self.terminate_at is not None and self.k >= self.terminate_at
        r = self.term_reward if term else self.inner_reward
        return self._obs(), r, term, False, {"forward_vel": 1.4, "speed_target": 1.5, "cte": 0.0}


def _train_args(*extra):
    with mock.patch.object(sys, "argv", ["rl_train.py"] + list(extra)):
        a = rl_train.parse_args()
    rl_train.validate_speed_args(a)
    return a


class ResumeSeedAndTimeLimitTests(unittest.TestCase):
    def test_resume_load_passes_args_seed_not_checkpoint_seed0(self):
        # 真 SB3 load(seed=1):存档内 seed=0,加载后 model.seed 与随机种子必须为 1
        ppo0 = PPO("MlpPolicy", _OneDEnv(), n_steps=64, batch_size=32, seed=0, device="cpu", verbose=0)
        self.assertEqual(ppo0.seed, 0)
        with tempfile.TemporaryDirectory() as td:
            path = os.path.join(td, "seed0.zip")
            ppo0.save(path)
            args = SimpleNamespace(tb=None, seed=1)
            loaded = rl_train.load_resume_model(PPO, path, _OneDEnv(), args)
            self.assertEqual(loaded.seed, 1)
            self.assertNotEqual(loaded.seed, 0)

        # 显式检查 rl_train helper 给 ctor.load 传了 seed=args.seed
        ctor = mock.MagicMock()
        sentinel = object()
        ctor.load.return_value = sentinel
        args = SimpleNamespace(tb="tb_dir", seed=1)
        self.assertIs(rl_train.load_resume_model(ctor, "m.zip", "env", args), sentinel)
        ctor.load.assert_called_once_with("m.zip", env="env", tensorboard_log="tb_dir", verbose=1, seed=1)

    def test_timelimit_inside_wrappers_preserves_truncation_and_delay(self):
        inner = _InnerTrackEnv(terminate_at=None, inner_reward=-7.0)
        args = _train_args("--enable-brake", "--speed-target", "1.5", "--speed-track-reward",
                           "--action-delay", "1", "--obs-inflight", "--action-jitter", "0")
        with mock.patch.object(rl_train.gym, "make", return_value=inner):
            env = rl_train.make_env(0, args, None, True, "none", time_limit=2)()
        self.assertIsInstance(env, rl_train.SpeedTrackRewardWrapper)
        self.assertIsInstance(env.env, rl_train.ActionDelayWrapper)
        self.assertIsInstance(env.env.env, gym.wrappers.TimeLimit)
        self.assertEqual(env.env.env._max_episode_steps, 2)

        obs, _ = env.reset(seed=3)
        self.assertEqual(obs.shape, (13,))
        a1 = np.array([0.4, 0.8, 0.1], dtype=np.float32)
        a2 = np.array([0.2, 0.6, 0.0], dtype=np.float32)
        _, r1, term1, trunc1, _ = env.step(a1)
        expected_track = 1.0 * max(0.0, 1.0 - abs(1.4 - 1.5) / 1.5)
        self.assertAlmostEqual(r1, expected_track, places=6)  # 非截断步仍是 track 公式奖励
        self.assertFalse(term1)
        self.assertFalse(trunc1)

        obs2, r2, term2, trunc2, info2 = env.step(a2)
        self.assertTrue(trunc2, "TimeLimit 截断必须发生在奖励 wrapper 内侧才可见")
        self.assertFalse(term2)
        self.assertEqual(r2, -7.0, "截断步必须保留内层原始奖励,不能被 track 公式覆盖")
        self.assertEqual(obs2.shape, (13,), "ActionDelay 观测增广仍在外侧正常执行")
        np.testing.assert_array_equal(inner.executed[0], np.zeros(3, dtype=np.float32))
        np.testing.assert_array_equal(inner.executed[1], a1)  # 完整 3D 延迟 1 步语义保持

        # 外层 VecEnv(SubprocVecEnv/DummyVecEnv)根据 truncated=True 写 TimeLimit.truncated 给回调/GAE
        from stable_baselines3.common.vec_env import DummyVecEnv, VecMonitor
        inner_v = _InnerTrackEnv(terminate_at=None, inner_reward=-7.0)
        with mock.patch.object(rl_train.gym, "make", return_value=inner_v):
            raw_v = rl_train.make_env(0, args, None, True, "none", time_limit=2)()
        vec = VecMonitor(DummyVecEnv([lambda: raw_v]))
        vec.reset()
        vec.step(np.array([a1]))
        _, rw_v, dones_v, infos_v = vec.step(np.array([a2]))
        self.assertTrue(dones_v[0])
        self.assertAlmostEqual(float(rw_v[0]), -7.0, places=6)
        self.assertTrue(infos_v[0]["TimeLimit.truncated"])
        self.assertIn("episode", infos_v[0])
        vec.close()

        # 真终止:terminated=True,truncated=False,奖励同样保留内层
        inner_t = _InnerTrackEnv(terminate_at=1, inner_reward=-7.0, term_reward=-11.0)
        with mock.patch.object(rl_train.gym, "make", return_value=inner_t):
            env_t = rl_train.make_env(0, args, None, True, "none", time_limit=2)()
        env_t.reset(seed=4)
        _, rt, tt, trt, it = env_t.step(a1)
        self.assertTrue(tt)
        self.assertFalse(trt)
        self.assertEqual(rt, -11.0)
        env_t.close()
        env.close()


def _raw_handler(speed_target=1.5):
    conf = {
        "log_level": 50, "level": "mountain_track", "max_cte": 2.5,
        "cam_resolution": (120, 160, 3), "state_obs": True,
        "host": "127.0.0.1", "port": 9798, "spawn_cfg": None,
        "sync_mode": False, "enable_brake": True, "speed_target": speed_target,
    }
    h = DonkeyUnitySimHandler(conf)
    h.send_reset_car = mock.MagicMock()
    h.send_control = mock.MagicMock()
    return h


def _base_msg():
    return {
        "frame_id": 1, "cte": 0.0, "speed": 1.0, "vel_x": 0.0, "vel_y": 0.0, "vel_z": 1.0,
        "gyro_x": 0.0, "gyro_y": 0.0, "gyro_z": 0.0, "yaw": 0.0, "roll": 0.0, "pitch": 0.0,
        "activeNode": 1, "totalNodes": 240, "collision_impulse": 0.0, "flipped": False,
        "stuck_time": 0.0, "lap": 0, "hit": "none",
    }


def _cpp_staged_forward_vel(prev, m):
    """逐行镜像修改后 C++ obs.hpp 的 staged 局部量 + quaternion 计算(用于离线数值对照)。"""
    sp = float(m["pitch"]) if "pitch" in m else prev["pitch"]
    sy = float(m["yaw"]) if "yaw" in m else prev["yaw"]
    sr = float(m["roll"]) if "roll" in m else prev["roll"]
    svx = float(m["vel_x"]) if "vel_x" in m else prev["vel_x"]
    svy = float(m["vel_y"]) if "vel_y" in m else prev["vel_y"]
    svz = float(m["vel_z"]) if "vel_z" in m else prev["vel_z"]
    e0, e1, e2 = sp * math.pi / 180.0, sy * math.pi / 180.0, sr * math.pi / 180.0
    cx, sx = math.cos(e0 * 0.5), math.sin(e0 * 0.5)
    cy, syy = math.cos(e1 * 0.5), math.sin(e1 * 0.5)
    cz, sz = math.cos(e2 * 0.5), math.sin(e2 * 0.5)
    qx = sz * cx * cy - cz * sx * syy
    qy = cz * sx * cy + sz * cx * syy
    qz = cz * cx * syy - sz * sx * cy
    qw = cz * cx * cy + sz * sx * syy

    def cross(ax, ay, az, bx, by, bz):
        return (ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx)

    u = cross(qx, qy, qz, 0.0, 0.0, 1.0)
    uu = cross(qx, qy, qz, u[0], u[1], u[2])
    s = 2.0 * qw
    f = (u[0] * s + uu[0] * 2.0, u[1] * s + uu[1] * 2.0, 1.0 + u[2] * s + uu[2] * 2.0)
    fv = f[0] * svx + f[1] * svy + f[2] * svz
    new_prev = {"pitch": sp, "yaw": sy, "roll": sr, "vel_x": svx, "vel_y": svy, "vel_z": svz}
    return fv, new_prev


class StagedForwardVelTests(unittest.TestCase):
    def test_partial_telemetry_updates_forward_vel_immediately_and_pi(self):
        h = _raw_handler(1.5)
        prev = {"pitch": 0.0, "yaw": 0.0, "roll": 0.0, "vel_x": 0.0, "vel_y": 0.0, "vel_z": 0.0}
        gov_cur = SpeedGovernor(1.5, dt=0.02)
        gov_lag = SpeedGovernor(1.5, dt=0.02)
        fvs = []
        pi_cur, pi_lag = [], []
        partials = [
            {},  # 全量帧 yaw=0, vel_z=1
            {"vel_z": 3.0, "speed": 3.0},  # 只给新 vel,姿态回退
            {"yaw": 90.0},  # 只给新 yaw,vel 回退
            {"vel_y": 2.0, "yaw": 35.0},  # 单字段 vel_y + yaw
        ]
        with mock.patch("time.sleep"):
            h.reset(seed=5)
            for i, extra in enumerate(partials):
                msg = _base_msg()
                msg["frame_id"] = i + 1
                msg.update(extra)
                h.fns["telemetry"](msg)
                obs, _, _, info = h.observe()
                exp_fv, prev = _cpp_staged_forward_vel(prev, msg)
                self.assertAlmostEqual(info["forward_vel"], exp_fv, places=9)
                self.assertAlmostEqual(float(obs[2]), exp_fv / 10.0, places=6)
                self.assertAlmostEqual(float(h.vel_x), prev["vel_x"], places=9)
                fvs.append(float(info["forward_vel"]))
                pi_cur.append(float(gov_cur.update(info["forward_vel"], 0.0)[1]))
                # 模拟旧「滞后一帧 fv」的 PI 输入做对照
                lagged_fv = fvs[i - 1] if i > 0 else 0.0
                pi_lag.append(float(gov_lag.update(lagged_fv, 0.0)[1]))

        self.assertAlmostEqual(fvs[0], 1.0, places=7)
        self.assertAlmostEqual(fvs[1], 3.0, places=7)  # 当前帧新 vel_z=3 立即生效,不是旧 1.0
        self.assertGreater(abs(fvs[2] - 3.0), 1.0)    # 新 yaw=90 立即作用于速度方向
        self.assertNotEqual(pi_cur[1], pi_lag[1])     # PI 反馈无滞后
        self.assertNotEqual(pi_cur[2], pi_lag[2])

        with open(os.path.join(ROOT, "src", "cpp_client", "obs.hpp")) as f:
            src = f.read()
        self.assertIn("const double st_vz = m.contains(\"vel_z\")", src)
        self.assertIn("forward_vel = fx * st_vx + fy * st_vy + fz * st_vz;", src)
        self.assertNotIn("forward_vel = fx * vel_x + fy * vel_y + fz * vel_z;", src)
        self.assertNotIn("【上一帧】", src)


class _CppTermStateMirror:
    """离线模拟 C++ ObsState 的 non-telemetry/telemetry/determine 顺序,验证成功判定逻辑。"""

    def __init__(self):
        self.missed_checkpoint = False
        self.dq = False
        self.aborted = False
        self.over = False
        self.hit = "none"
        self.cte = 0.0
        self.steps = 0

    def on_non_telemetry(self, ev):
        mt = ev.get("msg_type", "")
        if mt == "missed_checkpoint":
            self.missed_checkpoint = True
        elif mt == "DQ":
            self.dq = True
        elif mt == "aborted":
            self.aborted = True
            self.over = True

    def on_telemetry(self, m):
        self.steps += 1
        self.cte = m.get("cte", self.cte)
        if m.get("hit", "none") != "none" and not self.over:
            self.hit = m["hit"]
        cte_abs = abs(self.cte)
        grace = self.steps < 5 and cte_abs <= 2.0 * 2.5
        if cte_abs > 2.5 and not grace:
            self.over = True
        elif self.hit != "none":
            self.over = True
        elif self.missed_checkpoint:
            self.over = True
        elif self.dq:
            self.over = True
        if self.aborted:
            self.over = True


class NonTelemetryTerminationTests(unittest.TestCase):
    def test_fork_handlers_set_dq_and_missed_even_in_spawn_grace_and_reset_clears(self):
        for msg_type, attr in (("missed_checkpoint", "missed_checkpoint"), ("DQ", "dq")):
            h = _raw_handler(1.5)
            ev = {"msg_type": msg_type}
            h.fns[msg_type](ev)  # 使用 fork 真实 fns 分发表与键名
            self.assertTrue(getattr(h, attr))
            self.assertFalse(h.over)  # fork 在下一帧 on_telemetry 判终止
            m = _base_msg()
            m["cte"] = 2.6  # 位于出生宽限(<=5.0)内,仍不得吞掉 DQ/漏检查点
            with mock.patch("time.sleep"):
                h.fns["telemetry"](m)
                obs, r, done, info = h.observe()
            self.assertTrue(done)
            self.assertTrue(h.over)
            self.assertEqual(r, -1.0)
            h._clear_episode_state()
            self.assertFalse(h.missed_checkpoint)
            self.assertFalse(h.dq)
            self.assertFalse(h.over)

    def test_non_telemetry_not_dropped_and_prevents_false_success(self):
        # 事件在 telemetry1 与 telemetry2 之间到达:next_telemetry 先攒入队列,
        # next_telemetry_synced 在 on_telemetry(telemetry2) 前先 drain 事件。
        for mt in ("missed_checkpoint", "DQ", "aborted"):
            st = _CppTermStateMirror()
            pending_events = []

            def next_telemetry_mock(stream):
                for item in stream:
                    if item["msg_type"] == "telemetry":
                        for ev in pending_events:
                            st.on_non_telemetry(ev)
                        pending_events.clear()
                        st.on_telemetry(item)
                        return True
                    pending_events.append(item)
                return False

            # 第 1 帧存活
            self.assertTrue(next_telemetry_mock([{"msg_type": "telemetry", "cte": 0.1}]))
            # 第 2 帧之前插入非遥测终止消息
            self.assertTrue(next_telemetry_mock([
                {"msg_type": mt}, {"msg_type": "ping"}, {"msg_type": "telemetry", "cte": 0.1}]))
            done = st.over
            reason = ("terminated(dq)" if done else "max_steps")
            crash = reason.startswith("terminated")
            success = (not done and reason == "max_steps")
            self.assertTrue(done and crash and not success, "%s 必须终止且不算成功" % mt)
            self.assertTrue(pending_events == [])

        # 对照:无终止事件时同状态本可活到 max_steps 判 success
        st_ok = _CppTermStateMirror()
        st_ok.on_telemetry({"msg_type": "telemetry", "cte": 0.1})
        self.assertFalse(st_ok.over)

    def test_cpp_headers_and_main_event_wiring_guards(self):
        with open(os.path.join(ROOT, "src", "cpp_client", "obs.hpp")) as f:
            oh = f.read()
        self.assertIn("bool missed_checkpoint = false;", oh)
        self.assertIn("bool dq = false;", oh)
        self.assertIn('if (mt == "missed_checkpoint") missed_checkpoint = true;', oh)
        self.assertIn('else if (mt == "DQ") dq = true;', oh)
        self.assertIn("else if (missed_checkpoint) over = true;", oh)
        self.assertIn("else if (dq) over = true;", oh)
        self.assertIn("missed_checkpoint = false;\n        dq = false;", oh)

        with open(os.path.join(ROOT, "src", "cpp_client", "sim_client.hpp")) as f:
            sh = f.read()
        self.assertIn("non_telemetry_.push_back(std::move(j));", sh)
        self.assertIn("std::vector<nlohmann::json> take_non_telemetry()", sh)
        nt_body = sh.split("nlohmann::json next_telemetry() {")[1].split("std::vector<nlohmann::json> take_non_telemetry()")[0]
        self.assertNotIn("continue;", nt_body.split("push_back")[1])

        with open(os.path.join(ROOT, "src", "cpp_client", "main.cpp")) as f:
            mc = f.read()
        # 所有 live telemetry 消费统一走 next_telemetry_synced(除 helper 自身一次底层调用)
        self.assertEqual(mc.count("c.next_telemetry("), 1)
        helper = mc.split("static nlohmann::json next_telemetry_synced")[1].split("// ---------------- gate1")[0]
        self.assertLess(helper.index("st.on_non_telemetry(ev)"), helper.index("st.on_telemetry(t);"))
        self.assertIn("done = st.over;", mc)
        self.assertIn('"missed_checkpoint", r.missed_checkpoint', mc)
        self.assertIn('"dq", r.dq', mc)


if __name__ == "__main__":
    unittest.main()
