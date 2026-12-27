#!/usr/bin/env python3
"""把 3D 动作 PPO 的转向头手术成 1D steer 模型(STEERGOV 热启动,纯离线不连 sim)。

只复制 action_net 第 0 行权重/偏置、log_std[0] 及其余形状一致的网络权重(特征、
mlp policy/value 隐层、value_net),action_net 其余行不进入新模型;PPO 重新构造,
optimizer 为全新空状态 Adam,num_timesteps=0。保存前/后固定观测逐点校验转向 mean。
"""

import argparse
import copy
import hashlib
import json
import os

import gymnasium as gym
import numpy as np
import torch as th
from stable_baselines3 import PPO

TOL = 1e-6


class _OfflineEnv(gym.Env):
    metadata = {"render_modes": []}

    def __init__(self, obs_dim):
        self.observation_space = gym.spaces.Box(-np.inf, np.inf, (obs_dim,), dtype=np.float32)
        self.action_space = gym.spaces.Box(
            np.array([-1.0], dtype=np.float32), np.array([1.0], dtype=np.float32), dtype=np.float32)

    def reset(self, *, seed=None, options=None):
        return np.zeros(self.observation_space.shape, dtype=np.float32), {}

    def step(self, action):
        return np.zeros(self.observation_space.shape, dtype=np.float32), 0.0, False, False, {}


def _sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def _steer_means_and_values(model, obs):
    vals = []
    with th.no_grad():
        for row in obs:
            t = th.as_tensor(row[None, :], dtype=th.float32, device=model.policy.device)
            feats = model.policy.extract_features(t)
            latent_pi, latent_vf = model.policy.mlp_extractor(feats)
            dist = model.policy._get_action_dist_from_latent(latent_pi)
            vals.append((float(dist.mode()[0, 0].item()),
                         float(model.policy.value_net(latent_vf).item())))
    return np.asarray(vals, dtype=np.float64)


def _fixed_obs(n, obs_dim, seed):
    rng = np.random.default_rng(seed)
    obs = rng.normal(0.0, 0.6, size=(n, obs_dim)).astype(np.float32)
    obs[:, 6] = 0.0
    obs[:, 7] = 0.0
    if obs_dim in (9, 13):
        targets = np.array([1.0, 1.5, 1.8], dtype=np.float32)
        obs[:, 8] = targets[np.arange(n) % 3] / 10.0
    if obs_dim in (12, 13):
        off = 9 if obs_dim == 13 else 8
        obs[:, off] = rng.uniform(-1.0, 1.0, size=(n, 2)).astype(np.float32)[:, 0]
        obs[:, off + 1] = rng.uniform(0.0, 1.0, size=n).astype(np.float32)
        obs[:, off + 2] = rng.uniform(-1.0, 1.0, size=n).astype(np.float32)
        obs[:, off + 3] = rng.uniform(0.0, 1.0, size=n).astype(np.float32)
    obs[:4] = 0.0
    return obs


def run_surgery(src_path, out_path, report_path=None, n_verify=512, seed=0):
    src = PPO.load(src_path, device="cpu")
    obs_shape = tuple(src.observation_space.shape)
    if len(obs_shape) != 1 or tuple(src.action_space.shape) != (3,):
        raise ValueError("源模型必须是状态量 1D 观测 + 3D 动作 PPO,得到 obs=%s act=%s"
                         % (obs_shape, src.action_space.shape))
    obs_dim = obs_shape[0]

    th.manual_seed(seed)
    dummy = _OfflineEnv(obs_dim)
    model = PPO(
        "MlpPolicy", dummy,
        policy_kwargs=copy.deepcopy(src.policy_kwargs or {}),
        n_steps=src.n_steps, batch_size=src.batch_size, gamma=src.gamma,
        gae_lambda=src.gae_lambda, n_epochs=src.n_epochs,
        ent_coef=src.ent_coef, vf_coef=src.vf_coef, max_grad_norm=src.max_grad_norm,
        target_kl=src.target_kl, learning_rate=src.learning_rate,
        seed=seed, device="cpu", verbose=0,
    )

    src_sd = src.policy.state_dict()
    dst_sd = model.policy.state_dict()
    merged = {}
    copied_keys, kept_random_keys = [], []
    for k, dst_v in dst_sd.items():
        src_v = src_sd.get(k)
        if src_v is not None and src_v.shape == dst_v.shape:
            merged[k] = src_v.clone()
            copied_keys.append(k)
        else:
            merged[k] = dst_v.clone()
            kept_random_keys.append(k)
    merged["action_net.weight"] = src_sd["action_net.weight"][:1].clone()
    merged["action_net.bias"] = src_sd["action_net.bias"][:1].clone()
    merged["log_std"] = src_sd["log_std"][:1].clone()
    model.policy.load_state_dict(merged, strict=True)
    model.num_timesteps = 0

    opt = model.policy.optimizer
    fresh_optimizer = len(opt.state) == 0
    if not fresh_optimizer:
        raise RuntimeError("新 PPO optimizer 非冷启动: state entries=%d" % len(opt.state))

    obs = _fixed_obs(n_verify, obs_dim, seed)
    src_mean_val = _steer_means_and_values(src, obs)
    dst_mean_val = _steer_means_and_values(model, obs)
    max_mean_diff = float(np.max(np.abs(src_mean_val[:, 0] - dst_mean_val[:, 0])))
    max_val_diff = float(np.max(np.abs(src_mean_val[:, 1] - dst_mean_val[:, 1])))
    src_det, _ = src.predict(obs, deterministic=True)
    dst_det, _ = model.predict(obs, deterministic=True)
    max_det_diff = float(np.max(np.abs(src_det[:, 0] - dst_det[:, 0])))
    if max(max_mean_diff, max_det_diff) >= TOL:
        raise AssertionError("转向 mean 逐点校验失败: mean=%.3e det=%.3e" % (max_mean_diff, max_det_diff))
    if tuple(dst_det.shape) != (n_verify, 1):
        raise AssertionError("1D 模型 predict shape 异常: %s" % (dst_det.shape,))

    out_dir = os.path.dirname(os.path.abspath(out_path))
    os.makedirs(out_dir, exist_ok=True)
    model.save(out_path)
    out_sha = _sha256(out_path)

    reloaded = PPO.load(out_path, device="cpu")
    reload_mean_val = _steer_means_and_values(reloaded, obs)
    reload_mean_diff = float(np.max(np.abs(src_mean_val[:, 0] - reload_mean_val[:, 0])))
    reload_opt_state = len(reloaded.policy.optimizer.state)
    if reload_mean_diff >= TOL or reload_opt_state != 0:
        raise AssertionError("保存重载后校验失败: mean_diff=%.3e opt_state=%d"
                             % (reload_mean_diff, reload_opt_state))
    dummy.close()

    final_sd = model.policy.state_dict()
    non_action_bitwise = all(
        bool(th.equal(final_sd[k], src_sd[k])) for k in copied_keys
        if k not in ("action_net.weight", "action_net.bias", "log_std")
    )
    if not non_action_bitwise:
        raise AssertionError("非动作头共享权重未逐位保持")
    src_log_std = [float(x) for x in src_sd["log_std"].tolist()]
    dst_log_std = [float(x) for x in final_sd["log_std"].tolist()]
    report = {
        "task": "STEERGOV steer-only surgery (offline, no training)",
        "source_model": os.path.abspath(src_path),
        "source_sha256": _sha256(src_path),
        "source_obs_shape": list(obs_shape),
        "source_action_shape": [3],
        "source_num_timesteps": int(src.num_timesteps),
        "output_model": os.path.abspath(out_path),
        "output_sha256": out_sha,
        "output_obs_shape": list(reloaded.observation_space.shape),
        "output_action_shape": list(reloaded.action_space.shape),
        "output_action_low": reloaded.action_space.low.tolist(),
        "output_action_high": reloaded.action_space.high.tolist(),
        "output_num_timesteps": int(model.num_timesteps),
        "copied": {
            "action_net_weight": "src[0:1, :] -> dst[0:1, :]",
            "action_net_bias": "src[0:1] -> dst[0:1]",
            "log_std": "src[0:1] -> dst[0:1]",
            "same_shape_weight_keys_count": len(copied_keys),
            "non_action_network_weights_bitwise_equal": non_action_bitwise,
            "value_head_and_trunk_preserved": max_val_diff < TOL,
        },
        "action_net_rows_not_carried_over": {"throttle_row_index": 1, "brake_row_index": 2},
        "src_log_std": src_log_std,
        "dst_log_std": dst_log_std,
        "optimizer": {
            "type": type(opt).__name__,
            "fresh_cold_start": fresh_optimizer and reload_opt_state == 0,
            "state_entries_after_init": len(opt.state),
            "state_entries_after_reload": reload_opt_state,
            "lr": float(opt.param_groups[0]["lr"]),
        },
        "verification": {
            "n_fixed_obs": int(n_verify),
            "obs_seed": int(seed),
            "pointwise_method": "single-obs forward through extract_features -> mlp_extractor -> action_dist.mode()",
            "max_steer_mean_abs_diff": max_mean_diff,
            "max_reload_steer_mean_abs_diff": reload_mean_diff,
            "max_deterministic_steer_abs_diff": max_det_diff,
            "max_value_abs_diff": max_val_diff,
            "tolerance": TOL,
            "passed": True,
        },
    }
    if report_path:
        os.makedirs(os.path.dirname(os.path.abspath(report_path)), exist_ok=True)
        with open(report_path, "w", encoding="utf-8") as f:
            json.dump(report, f, ensure_ascii=False, indent=2)
    print(json.dumps({k: report[k] for k in (
        "output_model", "output_sha256", "output_obs_shape", "output_action_shape",
        "dst_log_std", "verification")}, ensure_ascii=False, indent=2))
    return report


def parse_args():
    ap = argparse.ArgumentParser(description="3D PPO -> 1D steer-only PPO 离线手术")
    ap.add_argument("--src", default="outputs/rl_speedcmd_brake.zip")
    ap.add_argument("--out", default="outputs/rl_steergov_init.zip")
    ap.add_argument("--report", default="outputs/rl_export/rl_steergov_init.report.json")
    ap.add_argument("--verify-obs", type=int, default=512)
    ap.add_argument("--seed", type=int, default=0)
    return ap.parse_args()


def main():
    args = parse_args()
    run_surgery(args.src, args.out, args.report, n_verify=args.verify_obs, seed=args.seed)


if __name__ == "__main__":
    main()
