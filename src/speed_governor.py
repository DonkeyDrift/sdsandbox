"""PI 纵向速度控制器,供 Python 训练/评测与 C++ gate4 公式对齐。"""

import numpy as np

SPEED_GOV_KP = 1.0
SPEED_GOV_KI = 0.5
SPEED_GOV_DT = 0.02


class SpeedGovernor:
    """steer 取模型输出,throttle/brake 由 PI 产生;integral clamp[-2,2] 并在 reset 清零。
    cte_guard=True 时按 effective_target=min(base, max(0.8, base-0.6*max(0,|cte|-1.2))) 减速。"""

    def __init__(self, target=None, kp=SPEED_GOV_KP, ki=SPEED_GOV_KI, dt=SPEED_GOV_DT,
                 cte_guard=False):
        self.target = None if target is None else float(target)
        self.kp = float(kp)
        self.ki = float(ki)
        self.dt = float(dt)
        self.cte_guard = bool(cte_guard)
        self.effective_target = self.target
        self.integral = 0.0

    def reset(self):
        self.integral = 0.0

    def update(self, forward_vel, steer, target=None, cte=None):
        if target is not None:
            self.target = float(target)
        if self.target is None:
            raise ValueError("SpeedGovernor target is not set")
        base_target = self.target
        if self.cte_guard:
            cte_abs = abs(float(cte)) if cte is not None else 0.0
            self.effective_target = min(
                base_target, max(0.8, base_target - 0.6 * max(0.0, cte_abs - 1.2)))
        else:
            self.effective_target = base_target
        err = self.effective_target - float(forward_vel)
        self.integral = min(2.0, max(-2.0, self.integral + err * self.dt))
        u = self.kp * err + self.ki * self.integral
        if u >= 0.0:
            throttle, brake = min(1.0, u), 0.0
        else:
            throttle, brake = 0.0, min(1.0, -u)
        return np.array([float(steer), throttle, brake], dtype=np.float32)
