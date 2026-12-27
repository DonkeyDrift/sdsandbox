# 驴车模拟器强化学习与控制器优化报告

> 生成日期：2026-12-28  
> 项目：`sdsandbox / DonkeySim`  
> 范围：状态量 RL、视觉 RL、量化异步部署、启发式控制器、评测与 macOS 后台保帧  
> 证据原则：所有结论必须能回溯到原始日志、模型快照或协议测试；不同评测口径的数字不直接混比。

## 1. 执行摘要

本轮最终交付不是单一的 PPO 模型，而是一套混合驾驶系统：

- **状态量 RL**：champion2 在同步口径下实现多域 2500 步满步。
- **异步高速驾驶**：采用 **RL 转向 + PI 纵向速度控制 + CTE 风险减速守卫（SPEEDGUARD）**。
- **正式 75 局**：74 局成功，成功率 **98.67%**，crash **1.33%**，平均速度 **1.5206 m/s**，完成 **87 圈**。
- **新种子 100 局**：99 局成功，成功率 **99.0%**，crash **1.0%**，平均速度 **1.5232 m/s**，完成 **115 圈**。
- **低速回归**：开/关 CTE 守卫各 75 局，均 **100% 成功、0 crash、61 圈**。
- **部署性能**：C++ 客户端 60 秒性能门 p95 处理环耗时 **0.118 ms**，超界率 **0%**。
- **工程保帧**：通过 `NSProcessInfo` 原生活动令牌阻止 macOS App Nap，后台量化遥测保持约 **50 Hz**，非量化遥测约 **20 Hz**。

最重要的结论是：**RL 并非必须包办所有控制。把纵向速度控制交给可解释的 PI，把高速横向误差交给 RL 与确定性安全守卫，比继续堆 PPO 步数或调整奖励罚项更有效。**

## 2. 最终产物与能力边界

| 产物 | 当前结果 | 主要证据 |
|---|---|---|
| 同步状态量策略 champion2 | 多域 2500 步满步，10 场景零样本泛化通过 | `outputs/rl_halloffame/20261018-0505_champion2-1M-acc10-avg2500-crash0-laps39.zip` |
| 异步高速混合策略 SPEEDGUARD | 正式域 74/75 成功、新种子 99/100 成功，低速回归通过 | `outputs/rl_halloffame/SPEEDGUARD_cte_pi_1.5_candidate.zip` |
| C++ 推理客户端 | 观测逐位一致、亚毫秒处理环、60 秒超界率 0% | `src/cpp_client/`、`outputs/speedguard_eval/gate3_60s.log` |
| 视觉策略 vision3 | 新门口径 681.5 步，其他视觉路线未形成稳定替代 | `outputs/rl_review.md` |
| macOS 保帧构建 | `nativeActivity=True`，后台遥测节拍达标 | `build/donkey_sim_background.app`、`outputs/background_probe/REPORT.md` |

**未采用为交付模型的实验**：STEERGOV 单转向 A/B 模型。A 正式域成功率 0%，B 仅 2.67%，均未过门；200k canary 只是过程存档，不是冠军。

## 3. 最终验收指标

### 3.1 正式域与新种子

| 验收批次 | 局数 | 成功局 | 成功率 | crash 率 | 平均速度 (m/s) | 完圈数 |
|---|---:|---:|---:|---:|---:|---:|
| SPEEDGUARD 标定 8000 | 5 | 5 | 100% | 0% | 1.5290 | 5 |
| SPEEDGUARD 正式 8100 | 50 | 49 | 98.0% | 2.0% | 1.5176 | 59 |
| SPEEDGUARD 正式 8200 | 25 | 25 | 100% | 0% | 1.5266 | 28 |
| **SPEEDGUARD 正式合并** | **75** | **74** | **98.67%** | **1.33%** | **1.5206** | **87** |
| SPEEDGUARD 新种子 8300 | 50 | 49 | 98.0% | 2.0% | 1.5217 | 58 |
| SPEEDGUARD 新种子 8400 | 50 | 50 | 100% | 0% | 1.5247 | 57 |
| **SPEEDGUARD 新种子合并** | **100** | **99** | **99.0%** | **1.0%** | **1.5232** | **115** |

正式域 crash 95% Wilson 区间为 **[0.24%, 7.17%]**。新种子 crash 95% Wilson 区间为 **[0.18%, 5.45%]**。

### 3.2 低速回归（target = 1.0 m/s）

| 组 | 局数 | 成功率 | crash 率 | parked | 平均速度 | 完圈数 |
|---|---:|---:|---:|---:|---:|---:|
| 关闭 CTE 守卫 | 75 | 100% | 0% | 0 | 1.0151 | 61 |
| 开启 CTE 守卫 | 75 | 100% | 0% | 0 | 1.0151 | 61 |

守卫在低速下基本不介入，未引入新的 hit、flipped、stuck、CTE 或 DQ 失效。target=1.0 附近的 parked 只作参考，不作为硬判。

### 3.3 部署与工程验证

| 验证项 | 结果 |
|---|---|
| Python/C++ 回放一致性 | 多组观测差 `0`，动作差低于 `1e-4` |
| ONNX 数值一致性 | 每个导出模型均通过 16 组随机观测校验 |
| 协议 smoke | **24/24 PASS** |
| C++ gate3（60 秒） | 3001 帧，处理环 p95 **0.118 ms**，超界率 **0%** |
| 真实物理刹车 | 全刹前向速度衰减为滑行的 **3.522 倍** |
| 蒙太奇 | 连续真实驾驶，无停车伪存活 |
| 端口与进程 | 所有实验端口清理完成，9091 未触碰 |

## 4. 迭代路线与关键数字

### 4.1 状态量 RL：从同步冠军到异步部署

| 阶段 | 代表结果 | 结论 |
|---|---|---|
| champion2 同步状态量 | 多域 2500 步满步、10 场景泛化 | 主资产，证明 PPO + 状态观测 + 随机出生有效 |
| delay20j3 双模 | 同步 2251.7；异步 8100 域 avg 1148、crash 93.3% | resume 谱系存在缺陷，不能误判为协议极限 |
| INFLIGHT 从头重训 | main/ctrl 各 75 局 crash 0 | 从头重训对照是归因必需件；在飞观测主要带来提速，不是 crash 的决定因素 |
| FASTSAFE | 75 局 crash 0，mean_speed 1.108 | 安全可达，但速度是策略内生选择，速度奖励无法保证高速 |
| SPEEDGOV（PI 纵向） | 正式 71/75 成功、crash 5.33%、mean_speed 1.5234 | PI 解决“安全但慢”，剩余问题转为横向越界 |
| SPEEDGUARD（加入 CTE 守卫） | 正式 74/75、新种子 99/100 | 在几乎不损失速度的情况下显著降低越界 |

### 4.2 视觉 RL：保留诚实边界

- 当前档案最佳为 **vision3 单帧 120×160，新门口径 681.5 步**。
- 899.3 是旧口径数值，含停车水分，不作为后续硬门。
- `ctrl_lr1e4-200k` 曾取得 773.6/875.0，但阶梯复跑、同日方差和新种子对测证明它是单点评点运气，已降级为 `LUCKPOINT_`。
- 高分辨率、叠帧、MSE-BC、分类头、人驾 BC、pilot 教师和 PPOBC 先验均未形成稳定替代。
- 视觉路线继续保持封存，不把单次高点误写成持续能力。

### 4.3 失败实验：STEERGOV 单转向训练

| 臂 | 成功率 | crash 率 | 平均速度 | 判定 |
|---|---:|---:|---:|---|
| A（安全模型低学习率续训） | 0% | 100% | 1.4830 | 失败，不晋级 |
| B（同配方从头训练） | 2.67% | 97.33% | 1.4990 | 失败，不晋级 |

两臂纵向速度都达标，但横向控制失效：A 出现高增益、近饱和转向修正，B 的失败高度集中于单一弯角。结论：**不能通过简单削减动作维度来解决高速横向振荡；纵向 PI 有效并不代表训练出的横向策略自然稳定。**

## 5. 最终控制架构

```text
RL 策略（speedcmd_brake）
  └─ 输出转向 steer
       │
       ├─ PI 纵向控制器：kp=1.0、ki=0.5
       │    训练同步步长 dt=0.05；C++ 20ms 部署 dt=0.02
       │
       └─ CTE 风险减速守卫
            effective_target = min(
              base_target,
              max(0.8, base_target - 0.6 * max(0, |cte| - 1.2))
            )
```

设计要点：

- RL 负责连续转向，PI 负责油门和刹车，避免策略通过恒刹把速度压低。
- CTE 超过 1.2m 时连续降低目标速度，最低 0.8m/s；不改变基础模型权重。
- 默认关闭时保持历史行为，所有新增能力都有独立开关与回归测试。
- 大模型负责控制器与实验代码生成，**不进入 20ms 在线推理环路**。

## 6. 工程与实验方法论

1. **先探针，后长训**：单测、物理探针、协议 smoke、ONNX 校验、Python/C++ 回放全部通过后，才进入长训和长测。
2. **同预算对照臂**：负贡献必须由同预算对照证明，不能只看单臂曲线。
3. **从头重训对照**：resume 谱系可能遗传表型，不能把续训失败误判为任务极限。
4. **验收门与训练奖励分离**：训练端避免罚函数塑造停车/快死/蠕行，验收端用进展、帧差和蒙太奇兜住诚实性。
5. **全 episode 指标与 valid-only 指标并列**：防止 parked 被剔除后形成选择偏差。
6. **单点不是能力**：固定种子复跑、阶梯检查点、新种子和 Wilson 区间共同判断。
7. **负面结果入档**：失败分支、证伪和工程边界都是交付物，不能静默删除。
8. **长测环境也属于实验条件**：系统睡眠、焦点切换、CPU 并发和 C++ 二进制版本必须写入证据清单。

## 7. macOS 后台保帧

原生保活使用：

```text
NSProcessInfo beginActivityWithOptions:
  NSActivityUserInitiated | NSActivityLatencyCritical
```

验证结果：

- 启动日志 `nativeActivity=True`，`pmset` 可直接读取保活断言。
- Finder 后台 60 秒：量化遥测有效帧率 **50.02Hz**，非量化遥测约 **19.78Hz**。
- 24/24 协议 smoke 通过，`frame_id` 连续、`tx_drop=0`。
- 旧 app 在本机没有持续掉帧，因此只能证明保帧机制和后台节拍达标，**不能宣称已经复现并治愈旧包持续掉帧**。
- 合盖睡眠属于电源策略，不在 App Nap 修复范围；窗口隐藏瞬间和其他程序抢焦点仍可能出现短暂停顿。

相关文件：`sdsim/Assets/Scripts/MacBackgroundKeeper.cs`、`tools/mac_background_keeper/MacBackgroundKeeper.mm`、`tools/build_macos_background.sh`。

## 8. 证据索引

### 8.1 最终验收

- 正式 SPEEDGUARD 汇总：`outputs/speedguard_eval/summary.json`
- 新种子与复跑审计：`outputs/robust_eval/summary.json`
- 低速回归：`outputs/speedguard_eval/lowspeed_summary.json`
- C++ 性能：`outputs/speedguard_eval/gate3_60s.log`
- 伴随录帧：`outputs/speedguard_eval/rec_python_8100/`、`outputs/speedguard_eval/rec_python_8200/`
- 后台保帧：`outputs/background_probe/REPORT.md`
- 完整实验日志：`outputs/rl_journal.md`
- 历史定性档案：`outputs/rl_review.md`

### 8.2 模型与部署

- SPEEDGUARD 快照：`outputs/rl_halloffame/SPEEDGUARD_cte_pi_1.5_candidate.zip`
- SPEEDGOV 快照：`outputs/rl_halloffame/SPEEDGOV_rlsteer_pi1M_1.5_candidate.zip`
- ONNX：`outputs/rl_export/speedcmd_brake.onnx` 与同名 `.spec.json`
- C++ 使用说明：`src/cpp_client/README.md`
- 保帧构建：`build/donkey_sim_background.app`

### 8.3 近期提交

| 提交 | 内容 |
|---|---|
| `e87f102` | GymDonkeyCar 速度目标观测与可选刹车动作 |
| `1f2598e` | 速度条件与刹车双臂训练链路 |
| `f3b567e` | RL 转向 + PI 纵向速度控制 |
| `37cf35d` | SPEEDGOV 低速安全回归 |
| `c0e28e5` | PI 闭环单转向训练链路 |
| `fd696ad` | CTE 风险减速守卫 |
| `2b78515` | SPEEDGUARD 低速对照回归 |
| `093c5f9` | macOS 后台保帧与 App Nap 防护 |

双仓均已在验证后提交并推送；用户原有 `sdsim/Assets/Scripts/tcp/TcpCarHandler.cs` 未提交改动保持独立，未混入这些提交。

## 9. 后续建议

1. **优先提升高速转向稳定性**：分析 SPEEDGUARD 仅剩的 seed 8144、8322 越界，记录逐帧 steer、CTE、gyro 和节点，而不是继续增加 PPO 步数。
2. **保持单因子实验纪律**：任何曲率前馈、转向平滑或横向恢复修改都必须与当前 SPEEDGUARD 同场对照，并守住正式域和新种子域。
3. **评估 1.8 m/s 拉伸门**：在当前安全基线稳定后，再测量真实速度—安全前沿，不用正式种子调参。
4. **扩大部署验证**：增加断连、丢包、窗口遮挡和长时浸泡测试；后台保帧需要以真实墙钟帧间隔判断，不能只看仿真步数。
5. **视觉轨保持封存**：除非出现新的观测/训练机制，不重开已经多路证伪的纯视觉 BC、奖励加罚或同配方续训。

## 10. 总结

本项目的核心成果不只是训练出了一个更快的模型，而是形成了一套可复现、可部署、可审计的驾驶优化方法：

> **用 RL 学习连续控制，用确定性代码处理明确的速度与安全约束，用严格验收约束每一次代码和模型变更。**

最终 SPEEDGUARD 在正式域、未见种子域和低速回归中均达到目标，C++ 与 macOS 后台链路也具备实际部署所需的性能与稳定性。剩余工作应聚焦少数高速横向越界和更长时域的鲁棒性，而不是重复已经完成的训练路线。
