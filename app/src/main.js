const experiments = [
  {
    id: "champion2", name: "champion2 同步状态量", category: "state", categoryName: "状态量",
    success: 100, crash: 0, speed: 2.006, laps: 39, n: 40,
    conclusion: "多域 2500 步满步，10 场景零样本泛化通过。同步状态量主资产，证明 PPO + 状态观测 + 随机出生课程有效。",
    evidence: "../outputs/rl_halloffame/20261018-0505_champion2-1M-acc10-avg2500-crash0-laps39.zip",
    evidenceName: "模型快照"
  },
  {
    id: "delay20j3", name: "delay20j3 双模", category: "state", categoryName: "状态量",
    success: 6.7, crash: 93.3, speed: 1.79, laps: 0, n: 50,
    conclusion: "异步封箱口径 8100×50 avg 1148 / crash 93.3%。后续证明 crash 墙来自 resume 谱系缺陷，而不是 20ms 协议极限。",
    evidence: "../outputs/rl_halloffame/20261019-1220_delay20j3-dualmode-sync2251-crash10-async1044-crash80.zip",
    evidenceName: "双模模型"
  },
  {
    id: "inflight", name: "INFLIGHT 从头重训", category: "state", categoryName: "状态量",
    success: 100, crash: 0, speed: 1.0, laps: 0, n: 75,
    conclusion: "main 与 ctrl 各 75 局 crash 0。从头重训对照推翻“20ms 协议极限”；在飞观测贡献主要是提速，不是 crash 的决定因子。",
    evidence: "../outputs/rl_halloffame/20261031-INFLIGHT_main-1M-8100x50-crash0-reward2197.zip",
    evidenceName: "主臂模型"
  },
  {
    id: "fastsafe", name: "FASTSAFE 速度前沿", category: "state", categoryName: "状态量",
    success: 100, crash: 0, speed: 1.108, laps: 0, n: 75,
    conclusion: "75 局 crash 0，但速度带只有 1.108。速度奖励没有推出高速，速度成为策略内生选择；证明安全可达但没有解决速度目标。",
    evidence: "../outputs/fastsafe_final_8100x50.log",
    evidenceName: "终验日志"
  },
  {
    id: "speedgov", name: "SPEEDGOV · RL + PI", category: "controller", categoryName: "控制器",
    success: 94.67, crash: 5.33, speed: 1.5234, laps: 84, n: 75,
    conclusion: "RL 转向 + PI 纵向控制解决“安全但慢”。正式 71/75 成功、mean_speed 1.5234，剩余失败收敛为横向 CTE 越界。",
    evidence: "../outputs/speedgov_eval/gate4_summary.json",
    evidenceName: "正式汇总"
  },
  {
    id: "speedguard", name: "SPEEDGUARD · CTE 守卫", category: "controller", categoryName: "控制器",
    success: 98.67, crash: 1.33, speed: 1.5206, laps: 87, n: 75,
    conclusion: "正式 74/75 成功、crash 1.33%，速度 1.5206。CTE 超过 1.2m 时连续降低目标速度，几乎不损失平均速度。",
    evidence: "../outputs/speedguard_eval/summary.json",
    evidenceName: "最终验收汇总"
  },
  {
    id: "heldout", name: "SPEEDGUARD 新种子", category: "controller", categoryName: "控制器",
    success: 99, crash: 1, speed: 1.5232, laps: 115, n: 100,
    conclusion: "8300/8400 合并 99/100 成功、crash 1.0%，证明提升不是只对既有种子域有效。",
    evidence: "../outputs/speedguard_eval/heldout_summary.json",
    evidenceName: "新种子汇总"
  },
  {
    id: "lowspeed", name: "低速开/关对照", category: "controller", categoryName: "控制器",
    success: 100, crash: 0, speed: 1.0151, laps: 61, n: 75,
    conclusion: "开/关 CTE 守卫各 75 局均 100% 成功、0 crash、61 圈。低速下守卫基本不介入，没有引入新型失效。",
    evidence: "../outputs/speedguard_eval/lowspeed_summary.json",
    evidenceName: "低速回归"
  },
  {
    id: "steergov-a", name: "STEERGOV A · 续训", category: "state", categoryName: "状态量",
    success: 0, crash: 100, speed: 1.483, laps: 50, n: 75,
    conclusion: "纵向 PI 达标，但横向控制失败。高增益近饱和修正导致振荡，正式域 0% 成功，不晋级。",
    evidence: "../outputs/steergov_eval/summary.json",
    evidenceName: "失败实验档案"
  },
  {
    id: "steergov-b", name: "STEERGOV B · 从头", category: "state", categoryName: "状态量",
    success: 2.67, crash: 97.33, speed: 1.499, laps: 57, n: 75,
    conclusion: "仅 2/75 成功，73/75 crash。失败集中于单一弯角，证明削减动作维度不能自动解决横向稳定性。",
    evidence: "../outputs/steergov_eval/summary.json",
    evidenceName: "失败实验档案"
  },
  {
    id: "vision3", name: "vision3 视觉基线", category: "vision", categoryName: "视觉",
    success: null, crash: null, speed: null, laps: null, n: 10,
    conclusion: "新门口径 681.5 步。899.3 为旧口径水分值，不能作为后续硬门；视觉轨多路证伪后保持封存。",
    evidence: "../outputs/rl_review.md",
    evidenceName: "历史定性档案"
  },
  {
    id: "luckpoint", name: "ctrl_lr1e4 评点", category: "vision", categoryName: "视觉",
    success: null, crash: null, speed: null, laps: null, n: 10,
    conclusion: "773.6/875.0 曾是候选最佳，但阶梯、复跑和新种子证明是单点评点运气，已降级为 LUCKPOINT_，不再作为冠军。",
    evidence: "../outputs/rl_review.md",
    evidenceName: "翻案记录"
  },
  {
    id: "cpp", name: "C++ 推理与 gate3", category: "engineering", categoryName: "工程",
    success: 100, crash: 0, speed: null, laps: null, n: 3001,
    conclusion: "60 秒 3001 帧，处理环 p95 0.118ms、超界率 0%。Python/C++ 观测差 0，动作误差低于 1e-4。",
    evidence: "../outputs/speedguard_eval/gate3_60s.log",
    evidenceName: "性能门日志"
  },
  {
    id: "macbg", name: "macOS 后台保帧", category: "engineering", categoryName: "工程",
    success: 100, crash: 0, speed: null, laps: null, n: 24,
    conclusion: "NSProcessInfo 活动令牌真实生效。后台量化遥测 50.02Hz、非量化约 19.78Hz；旧 app 未持续掉帧，不能宣称治愈已复现问题。",
    evidence: "../outputs/background_probe/REPORT.md",
    evidenceName: "保帧验证报告"
  }
];

const timeline = [
  { date: "10-17", title: "RL 协议与同步步进落地", type: "基建", description: "同步步进、随机出生、time_scale、无图像模式上线，形成可复现训练底座。" },
  { date: "10-18", title: "champion2 加冕", type: "状态量", description: "多域 2500 步、10 场景泛化、39 圈。同步状态量主资产确定。" },
  { date: "10-19", title: "量化异步相位协议", type: "部署", description: "ctl_step_ms 对齐控制与遥测相位；C++ 客户端后续将处理环降至亚毫秒。" },
  { date: "10-20", title: "视觉与 BC 多路证伪", type: "视觉", description: "停车伪存活、MSE 多峰平均、分类头先验坍缩相继暴露，视觉轨保持 vision3 的诚实边界。" },
  { date: "10-31", title: "从头重训推翻 crash 墙", type: "归因", description: "INFLIGHT 双 arm crash 0，证明 delay20j3 的 resume 谱系缺陷不是协议极限。" },
  { date: "11-01", title: "FASTSAFE 与 DURAB 收束", type: "方法", description: "速度带内生选择得到确认；ctrl_lr1e4 单点评点被翻案，vision3 回退为视觉最佳。" },
  { date: "12-27 上旬", title: "速度条件与刹车双臂", type: "训练", description: "完成 enable_brake、speed_target、13 维观测和 1M 训练，为混合控制做准备。" },
  { date: "12-27 中段", title: "SPEEDGOV：PI 解决速度", type: "控制器", description: "RL 转向 + PI 纵向控制，正式成功率 94.67%，平均速度 1.5234，但仍有少数横向越界。" },
  { date: "12-27 后段", title: "SPEEDGUARD：风险减速", type: "控制器", description: "正式 74/75、新种子 99/100，低速开/关各 75 局均 crash 0，达到最终目标。" },
  { date: "12-27 工程", title: "macOS App Nap 保帧", type: "工程", description: "原生 NSProcessInfo 活动令牌阻止后台节流；量化遥测约 50Hz、非量化约 20Hz。" }
];

const evidenceItems = [
  { type: "FINAL", title: "SPEEDGUARD 正式汇总", description: "正式域、标定、快照、性能与睡眠事故重跑的机器可读总证据。", path: "../outputs/speedguard_eval/summary.json" },
  { type: "HELD-OUT", title: "新种子与复跑审计", description: "8300/8400 新种子、8100/8200 复跑方差及失败空间聚类。", path: "../outputs/robust_eval/summary.json" },
  { type: "REGRESSION", title: "低速对照回归", description: "开/关 CTE 守卫各 75 局的逐局指标、Wilson 区间与失效分类。", path: "../outputs/speedguard_eval/lowspeed_summary.json" },
  { type: "DEPLOYMENT", title: "C++ 部署与性能", description: "gate3 60 秒：3001 帧，处理环 p95 0.118ms，超界率 0%。", path: "../outputs/speedguard_eval/gate3_60s.log" },
  { type: "VISUAL", title: "伴随录帧与蒙太奇", description: "8100/8200 各两局连续真实驾驶，排除停车伪存活。", path: "../outputs/speedguard_eval/rec_python_8100/" },
  { type: "BACKGROUND", title: "macOS 保帧验证", description: "原生断言、前后台遥测间隔、24 项 smoke 与适用边界。", path: "../outputs/background_probe/REPORT.md" },
  { type: "ARCHIVE", title: "实验操作日志", description: "全部训练、探针、失败、重试和验收的操作级证据链。", path: "../outputs/rl_journal.md" },
  { type: "ARCHIVE", title: "历史定性档案", description: "各战线经核验的结论、证伪史、口径修正与方法论 14 条。", path: "../outputs/rl_review.md" },
  { type: "REPORT", title: "Markdown 优化报告", description: "本次归纳的完整文字版，可下载、归档或继续编辑。", path: "../outputs/rl_optimization_report.md", download: true }
];

const commits = [
  { sha: "e87f102", title: "速度目标观测与可选刹车动作", validation: "fork 双仓推送" },
  { sha: "1f2598e", title: "速度条件与刹车双臂训练链路", validation: "18 单测 · 24 smoke · 双臂 1M" },
  { sha: "f3b567e", title: "RL 转向与 PI 纵向速度控制", validation: "正式 75 局 · gate2/gate3" },
  { sha: "37cf35d", title: "SPEEDGOV 低速安全回归", validation: "低速开/关各 75 局" },
  { sha: "c0e28e5", title: "PI 闭环单转向训练链路", validation: "1D+PI 回放 · 40 单测" },
  { sha: "fd696ad", title: "CTE 风险减速守卫", validation: "正式 74/75 · 新种子 99/100" },
  { sha: "2b78515", title: "SPEEDGUARD 低速对照回归", validation: "两组 crash 0 · 61 圈" },
  { sha: "093c5f9", title: "macOS 后台保帧与 App Nap 防护", validation: "原生断言 · 后台节拍 · 24 smoke" }
];

const state = {
  route: "overview",
  category: "all",
  metric: "success",
  selectedId: "speedguard",
  search: "",
  openTimeline: new Set()
};

const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
const esc = (value) => String(value ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
const fmt = (value, digits = 2) => value === null || value === undefined ? "—" : Number(value).toFixed(digits);
const pct = (value) => value === null || value === undefined ? "—" : `${fmt(value)}%`;

function navigate(route) {
  state.route = route;
  $$(".route").forEach((el) => { el.hidden = el.id !== route; });
  $$(".navbtn").forEach((el) => el.classList.toggle("is-active", el.dataset.route === route));
  if (location.hash !== `#${route}`) history.replaceState(null, "", `#${route}`);
  window.scrollTo({ top: 0, behavior: "smooth" });
}

function filteredExperiments() {
  const query = state.search.trim().toLowerCase();
  return experiments.filter((item) => {
    const inCategory = state.category === "all" || item.category === state.category;
    const inSearch = !query || `${item.name} ${item.conclusion}`.toLowerCase().includes(query);
    return inCategory && inSearch;
  });
}

function metricValue(item, metric) {
  return item[metric] === null || item[metric] === undefined ? null : Number(item[metric]);
}

function metricText(item, metric) {
  const value = metricValue(item, metric);
  if (value === null) return "—";
  if (metric === "success" || metric === "crash") return pct(value);
  if (metric === "speed") return `${fmt(value, 4)} m/s`;
  if (metric === "laps") return String(value);
  return String(value);
}

function renderChart() {
  const items = filteredExperiments();
  const values = items.map((item) => metricValue(item, state.metric));
  const max = Math.max(state.metric === "speed" ? 1.8 : 100, ...values.filter((v) => v !== null));
  $("#experiment-chart").innerHTML = items.map((item) => {
    const value = metricValue(item, state.metric);
    const height = value === null ? 4 : Math.max(4, Math.round((value / max) * 210));
    return `<button type="button" class="chart__item ${item.id === state.selectedId ? "is-selected" : ""}" data-id="${item.id}" title="${esc(item.name)}">
      <span class="chart__value">${metricText(item, state.metric)}</span>
      <span class="chart__bar" style="height:${height}px" aria-hidden="true"></span>
      <span class="chart__label">${esc(item.name)}</span>
    </button>`;
  }).join("");
  $$(".chart__item").forEach((el) => el.addEventListener("click", () => selectExperiment(el.dataset.id)));
}

function renderRows() {
  const items = filteredExperiments();
  $("#result-count").textContent = `${items.length} / ${experiments.length} 项实验`;
  $("#experiment-rows").innerHTML = items.map((item) => `<tr data-id="${item.id}" tabindex="0" class="${item.id === state.selectedId ? "is-selected" : ""}">
    <td>${esc(item.name)}</td><td><span class="tag">${esc(item.categoryName)}</span></td>
    <td>${pct(item.success)}</td><td>${pct(item.crash)}</td><td>${item.speed === null ? "—" : fmt(item.speed, 4)}</td><td>${item.laps === null ? "—" : item.laps}</td>
  </tr>`).join("");
  $$("#experiment-rows tr").forEach((row) => {
    row.addEventListener("click", () => selectExperiment(row.dataset.id));
    row.addEventListener("keydown", (event) => {
      if (event.key === "Enter" || event.key === " ") { event.preventDefault(); selectExperiment(row.dataset.id); }
    });
  });
}

function selectExperiment(id) {
  const item = experiments.find((entry) => entry.id === id);
  if (!item) return;
  state.selectedId = id;
  $("#experiment-detail").innerHTML = `<span class="tag detail-panel__tag">${esc(item.categoryName)}</span>
    <h2>${esc(item.name)}</h2>
    <div class="detail-panel__numbers">
      <div><span>成功率</span><strong>${pct(item.success)}</strong></div>
      <div><span>crash</span><strong>${pct(item.crash)}</strong></div>
      <div><span>速度</span><strong>${item.speed === null ? "—" : fmt(item.speed, 4)}</strong></div>
    </div>
    <p class="detail-panel__conclusion">${esc(item.conclusion)}</p>
    <p>样本：${item.n} 局/帧（按各实验定义）</p>
    <a href="${item.evidence}" ${item.evidence.endsWith(".md") ? "download" : ""}>${esc(item.evidenceName)} →</a>`;
  renderChart();
  renderRows();
}

function renderExperiments() {
  renderChart();
  renderRows();
  selectExperiment(state.selectedId);
}

function renderTimeline() {
  $("#timeline-list").innerHTML = timeline.map((item, index) => {
    const open = state.openTimeline.has(index);
    return `<article class="timeline__item">
      <time class="timeline__date">${esc(item.date)}</time>
      <span class="timeline__dot" aria-hidden="true"></span>
      <div class="timeline__body">
        <button type="button" class="timeline__toggle" data-index="${index}" aria-expanded="${open}" aria-controls="timeline-detail-${index}">
          <div class="timeline__title"><span>${esc(item.title)}</span><span class="timeline__type">${esc(item.type)}</span></div>
          <div class="timeline__description">${esc(item.description)}</div>
        </button>
        <div class="timeline__details" id="timeline-detail-${index}" ${open ? "" : "hidden"}>
          <p>${esc(item.description)}</p>
          <p>结论已纳入本轮证据链；可通过实验对比和证据索引继续追溯。</p>
          <a href="#experiments" data-route="experiments">查看相关实验 →</a>
        </div>
      </div>
    </article>`;
  }).join("");
  $$(".timeline__toggle").forEach((button) => button.addEventListener("click", () => {
    const index = Number(button.dataset.index);
    if (state.openTimeline.has(index)) state.openTimeline.delete(index); else state.openTimeline.add(index);
    renderTimeline();
  }));
}

function renderEvidence() {
  $("#evidence-grid").innerHTML = evidenceItems.map((item) => `<article class="evidence-card">
    <span class="evidence-card__type">${esc(item.type)}</span>
    <h3>${esc(item.title)}</h3><p>${esc(item.description)}</p>
    <a href="${item.path}" ${item.download ? "download" : ""}>打开证据 →</a>
  </article>`).join("");
  $("#commit-rows").innerHTML = commits.map((item) => `<tr><td><code>${esc(item.sha)}</code></td><td>${esc(item.title)}</td><td>${esc(item.validation)}</td></tr>`).join("");
}

function toggleTheme() {
  const current = document.documentElement.dataset.theme === "dark" ? "light" : "dark";
  document.documentElement.dataset.theme = current;
  try { localStorage.setItem("rl-report-theme", current); } catch (_) { /* optional preference */ }
  $("#theme-toggle").setAttribute("aria-label", current === "dark" ? "切换浅色主题" : "切换深色主题");
}

function bindControls() {
  $$('[data-route]').forEach((el) => el.addEventListener("click", (event) => {
    event.preventDefault();
    navigate(el.dataset.route);
  }));
  $$(".segmented button").forEach((button) => button.addEventListener("click", () => {
    state.category = button.dataset.category;
    $$(".segmented button").forEach((el) => el.classList.toggle("is-active", el === button));
    renderExperiments();
  }));
  $("#metric-select").addEventListener("change", (event) => { state.metric = event.target.value; renderChart(); });
  $("#experiment-search").addEventListener("input", (event) => { state.search = event.target.value; renderExperiments(); });
  $("#theme-toggle").addEventListener("click", toggleTheme);
  $("#print-report").addEventListener("click", () => window.print());
}

function init() {
  try { document.documentElement.dataset.theme = localStorage.getItem("rl-report-theme") || "light"; } catch (_) { document.documentElement.dataset.theme = "light"; }
  bindControls();
  renderExperiments();
  renderTimeline();
  renderEvidence();
  const route = location.hash.replace("#", "");
  navigate(["overview", "experiments", "timeline", "evidence"].includes(route) ? route : "overview");
}

init();
