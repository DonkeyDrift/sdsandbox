#!/usr/bin/env python3
"""冠军策略导出:PPO MlpPolicy -> ONNX(+ 真车推理侧的输入归一化说明)。

观测向量(gym_donkeycar state_obs 模式,8 维 float32,组装见
GymDonkeyCar/gym_donkeycar/envs/donkey_sim.py 的 observe()):
  [0] cte / 2.0          横向偏差(米),赛道中心线坐标系,左正右负
  [1] speed / 10.0       车速(米/秒,标量速度)
  [2] forward_vel / 10.0 前向速度(米/秒)
  [3] yaw / 180.0        偏航角(度)
  [4] gyro_z / 90.0      偏航角速度(度/秒)
  [5] active_node / total_nodes  赛道进度 [0,1](当前节点/总节点数)
  [6] 0.0(保留)
  [7] 0.0(保留)
真车侧必须按同样公式归一化后再喂 ONNX。

输出 1、2 或 3 维:1D 为 [steering](配外部 PI 接管纵向),2/3D 为 [steering, throttle(, brake)]
——steering ∈ [-1,1](左正),throttle ∈ [0,1],brake ∈ [0,1]。ONNX 内部已含 SB3 的
clip(GaussianPolicy 确定性动作 = 网络 mean 后 clip 到 action_space),直接输出物理量,无需再线性变换。

用法:python3 src/export_onnx.py --model <冠军.zip> --out outputs/rl_export/champion.onnx
"""

import argparse
import json
import os

import numpy as np
import torch
from stable_baselines3 import PPO

OBS_SPEC = [
    ("cte/2.0", "横向偏差(米),赛道中心线坐标系,左正右负"),
    ("speed/10.0", "车速(米/秒,标量)"),
    ("forward_vel/10.0", "前向速度(米/秒)"),
    ("yaw/180.0", "偏航角(度)"),
    ("gyro_z/90.0", "偏航角速度(度/秒)"),
    ("active_node/max(total_nodes,1)", "赛道进度 [0,1]"),
    ("0.0", "保留"),
    ("0.0", "保留"),
]


class ExportPolicy(torch.nn.Module):
    """包装 SB3 策略:obs -> (action 反缩放到物理量, value)。"""

    def __init__(self, policy):
        super().__init__()
        self.policy = policy

    def forward(self, obs):
        feats = self.policy.extract_features(obs)
        latent_pi, latent_vf = self.policy.mlp_extractor(feats)
        mean = self.policy.action_net(latent_pi)
        value = self.policy.value_net(latent_vf)
        # GaussianPolicy(squash_output=False)的确定性动作 = 网络 mean 后直接
        # clip 到 action_space(SB3 BasePolicy.predict 的 unsquashed 分支),
        # 不是仿射反缩放——反缩放只用于 squash_output 的 tanh 策略。
        low = torch.as_tensor(self.policy.action_space.low, dtype=torch.float32)
        high = torch.as_tensor(self.policy.action_space.high, dtype=torch.float32)
        action = torch.clamp(mean, low, high)
        return action, value


def export_model(model_path, out_path):
    model = PPO.load(model_path, device="cpu")
    obs_shape = model.observation_space.shape
    assert isinstance(obs_shape, tuple) and obs_shape in ((8,), (9,), (12,), (13,)), \
        "导出只支持状态量 8/9/12/13 维观测模型(MlpPolicy),vision CNN 请走 torch.jit"
    obs_dim = obs_shape[0]
    act_shape = model.action_space.shape
    assert isinstance(act_shape, tuple) and act_shape in ((1,), (2,), (3,)), \
        "导出只支持 1/2/3 维连续动作"
    act_dim = act_shape[0]

    wrapped = ExportPolicy(model.policy).eval()
    obs = torch.zeros(1, obs_dim)
    out_dir = os.path.dirname(out_path)
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)
    torch.onnx.export(
        wrapped, obs, out_path,
        input_names=["obs"], output_names=["action", "value"],
        dynamic_axes={"obs": {0: "batch"}},
        opset_version=17,
    )

    # 数值一致性:onnx.reference 参考实现 vs SB3 确定性 predict
    from onnx.reference import ReferenceEvaluator
    rng = np.random.default_rng(0)
    cases = rng.normal(0, 0.5, (16, obs_dim)).astype(np.float32)
    sess = ReferenceEvaluator(out_path)
    ok = True
    for c in cases:
        onnx_out = sess.run(None, {"obs": c[None, :]})[0][0]
        sb3_out, _ = model.predict(c, deterministic=True)
        if not np.allclose(onnx_out, sb3_out, atol=1e-5):
            ok = False
            print("[export] MISMATCH onnx=%s sb3=%s" % (onnx_out, sb3_out))
    assert ok, "ONNX 输出与 SB3 predict 不一致"

    obs_vector = list(OBS_SPEC)
    if obs_dim in (9, 13):
        obs_vector.append(("speed_target/10.0", "目标速度(米/秒)除以 10"))
    if obs_dim in (12, 13):
        obs_vector += [
            ("a_{k-1}.steer", "最近一步策略输出转向"),
            ("a_{k-1}.throttle", "最近一步策略输出油门"),
            ("a_{k-2}.steer", "次近一步策略输出转向"),
            ("a_{k-2}.throttle", "次近一步策略输出油门"),
        ]
    action_spec = ["steering [-1,1] 左正"]
    if act_dim >= 2:
        action_spec.append("throttle [0,1]")
    if act_dim == 3:
        action_spec.append("brake [0,1]")
    spec = {
        "source_model": os.path.abspath(model_path),
        "obs_dim": obs_dim,
        "action_dim": act_dim,
        "obs_vector": obs_vector,
        "action": action_spec,
        "num_check_cases": len(cases), "max_abs_diff_check": "1e-5",
    }
    spec_path = os.path.splitext(out_path)[0] + ".spec.json"
    with open(spec_path, "w") as f:
        json.dump(spec, f, ensure_ascii=False, indent=2)
    print("[export] done: %s (+ %s),obs=%d action=%d,16 组随机观测与 SB3 确定性输出一致"
          % (out_path, spec_path, obs_dim, act_dim))
    return spec


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--model", required=True)
    ap.add_argument("--out", required=True)
    args = ap.parse_args()
    export_model(args.model, args.out)


if __name__ == "__main__":
    main()
