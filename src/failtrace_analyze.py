#!/usr/bin/env python3
"""FAILTRACE JSONL 机制诊断分析(纯标准库,不依赖第三方库)。

读取 dkcpp gate4 --trace <dir> 生成的逐帧 JSONL(每局一个文件或合并文件均可),
输出:
  - 时间窗口内 cte/steer 符号相关(cte_steer_sign_corr = mean(sign(cte)*sign(steer)),
    仅统计两者均非 0 的帧;+1 同号、-1 异号)与线性相关 cte_steer_pearson;
  - steer 过零次数(忽略 steer==0,比较相邻非零符号);
  - steer 饱和比例(|steer| > --sat-steer,默认 0.8,严格大于);
  - |cte| 峰值、最小 effective_target;
  - 首次风险(|cte| > --risk-cte,默认 1.2,严格大于)的步号/遥测与距窗口末步数;
  - 本局最后 20 帧(last_20,始终取整局末尾 20 帧,不受 --window 截断)摘要。

窗口选择:默认整局;--window N 取末尾 N 步;或 --start-step/--end-step(闭区间)指定步号范围。
SVG:--svg <path> 生成纯 SVG 时序图(多局时自动按 ep/seed 分文件,避免覆盖)。

用法:
  python3 src/failtrace_analyze.py outputs/failtrace_8144 --failed-only --window 200 --svg outputs/failtrace_8144/svg
"""

import argparse
import json
import math
import os
import sys
from xml.sax.saxutils import escape

DEFAULT_RISK_CTE = 1.2
DEFAULT_SAT_STEER = 0.8
LAST_N_DEFAULT = 20


def expand_jsonl_paths(inputs):
    files = []
    for p in inputs:
        if os.path.isdir(p):
            files.extend(
                os.path.join(p, name)
                for name in sorted(os.listdir(p))
                if name.endswith(".jsonl") and not name.startswith(".")
            )
        elif os.path.isfile(p):
            files.append(p)
        else:
            raise FileNotFoundError("trace input not found: " + p)
    return files


def load_jsonl(inputs):
    """读取 jsonl 文件或目录列表,返回 [(source_path, row_dict), ...];坏行抛带行号错误。"""
    records = []
    for path in expand_jsonl_paths(inputs):
        with open(path, "r", encoding="utf-8") as f:
            for lineno, line in enumerate(f, 1):
                line = line.strip()
                if not line:
                    continue
                try:
                    row = json.loads(line)
                except json.JSONDecodeError as exc:
                    raise ValueError("{}:{} invalid JSON: {}".format(path, lineno, exc))
                if not isinstance(row, dict):
                    raise ValueError("{}:{} expected JSON object".format(path, lineno))
                records.append((path, row))
    return records


def group_episodes(records):
    """按 (来源文件, ep, seed) 分组,组内按 steps 稳定排序。返回 episode dict 列表。"""
    groups = {}
    for source, row in records:
        key = (source, row.get("ep", 0), row.get("seed", 0))
        groups.setdefault(key, []).append(row)
    episodes = []
    for (source, ep, seed), rows in sorted(groups.items(), key=lambda kv: kv[0]):
        rows.sort(key=lambda r: r.get("steps", 0))
        episodes.append({"source": source, "ep": ep, "seed": seed, "rows": rows})
    return episodes


def _mean(values):
    vals = list(values)
    return sum(vals) / len(vals) if vals else None


def _sign(x):
    if x > 0:
        return 1
    if x < 0:
        return -1
    return 0


def _pearson(xs, ys):
    n = len(xs)
    if n < 2:
        return None
    mx = sum(xs) / n
    my = sum(ys) / n
    cov = sum((x - mx) * (y - my) for x, y in zip(xs, ys))
    vx = sum((x - mx) ** 2 for x in xs)
    vy = sum((y - my) ** 2 for y in ys)
    if vx <= 0.0 or vy <= 0.0:
        return None
    return cov / math.sqrt(vx * vy)


def count_steer_zero_crossings(steers):
    crossings = 0
    prev = 0
    for v in steers:
        s = _sign(v)
        if s == 0:
            continue
        if prev != 0 and s != prev:
            crossings += 1
        prev = s
    return crossings


def _basic_window_stats(rows, risk_cte, sat_steer):
    n = len(rows)
    if n == 0:
        return {
            "n": 0,
            "cte_steer_sign_corr": None,
            "cte_steer_pearson": None,
            "sign_agree_frac": None,
            "steer_zero_crossings": 0,
            "steer_sat_frac": None,
            "steer_abs_max": None,
            "abs_cte_max": None,
            "effective_target_min": None,
            "speed_mean": None,
            "first_risk": None,
        }
    ctes = [float(r["cte"]) for r in rows]
    steers = [float(r["steer"]) for r in rows]
    pairs = [(_sign(c), _sign(s)) for c, s in zip(ctes, steers) if _sign(c) != 0 and _sign(s) != 0]
    sign_corr = _mean(a * b for a, b in pairs)
    agree = _mean(1.0 if a == b else 0.0 for a, b in pairs)
    eff_targets = [
        float(r["effective_target"]) for r in rows if r.get("effective_target") is not None
    ]
    first_risk = None
    for r, c, s in zip(rows, ctes, steers):
        if abs(c) > risk_cte:
            first_risk = {
                "steps": r["steps"],
                "frame_id": r.get("frame_id"),
                "cte": c,
                "steer": s,
                "speed": r.get("speed"),
                "forward_vel": r.get("forward_vel"),
                "effective_target": r.get("effective_target"),
                "steps_before_window_end": rows[-1]["steps"] - r["steps"],
            }
            break
    return {
        "n": n,
        "cte_steer_sign_corr": sign_corr,
        "cte_steer_pearson": _pearson(ctes, steers),
        "sign_agree_frac": agree,
        "steer_zero_crossings": count_steer_zero_crossings(steers),
        "steer_sat_frac": sum(1 for s in steers if abs(s) > sat_steer) / n,
        "steer_abs_max": max(abs(s) for s in steers),
        "abs_cte_max": max(abs(c) for c in ctes),
        "effective_target_min": min(eff_targets) if eff_targets else None,
        "speed_mean": _mean(float(r.get("speed", 0.0)) for r in rows),
        "first_risk": first_risk,
    }


def summarize_episode(ep, window=None, start_step=None, end_step=None,
                      risk_cte=DEFAULT_RISK_CTE, sat_steer=DEFAULT_SAT_STEER,
                      last_n=LAST_N_DEFAULT):
    """对单局 rows 计算窗口指标与整局最后 last_n 帧摘要。"""
    rows = ep["rows"]
    if not rows:
        raise ValueError("episode has no rows")
    if window is not None:
        if window <= 0:
            raise ValueError("--window must be > 0")
        win_rows = rows[-window:]
    else:
        lo = start_step if start_step is not None else -math.inf
        hi = end_step if end_step is not None else math.inf
        win_rows = [r for r in rows if lo <= r["steps"] <= hi]

    stats = _basic_window_stats(win_rows, risk_cte, sat_steer)
    ep_first_risk = next((r["steps"] for r in rows if abs(float(r["cte"])) > risk_cte), None)
    tail = rows[-last_n:]
    tail_stats = _basic_window_stats(tail, risk_cte, sat_steer)
    last_reason = rows[-1].get("reason", "")
    is_over = bool(rows[-1].get("over")) or str(last_reason).startswith("terminated")
    gov_row = next((r for r in rows if "speed_governor" in r), {})

    return {
        "ep": ep["ep"],
        "seed": ep["seed"],
        "source": ep["source"],
        "speed_governor": gov_row.get("speed_governor"),
        "cte_guard": gov_row.get("cte_guard"),
        "speed_target_cfg": gov_row.get("speed_target"),
        "n_total": len(rows),
        "failed": is_over,
        "last_reason": last_reason,
        "window_steps": [win_rows[0]["steps"], win_rows[-1]["steps"]] if win_rows else None,
        "window": stats,
        "episode_first_risk_step": ep_first_risk,
        "last_20": {
            "n": len(tail),
            "steps_range": [tail[0]["steps"], tail[-1]["steps"]],
            "mean_cte": _mean(float(r["cte"]) for r in tail),
            "mean_abs_cte": _mean(abs(float(r["cte"])) for r in tail),
            "abs_cte_max": tail_stats["abs_cte_max"],
            "mean_steer": _mean(float(r["steer"]) for r in tail),
            "steer_zero_crossings": tail_stats["steer_zero_crossings"],
            "steer_sat_frac": tail_stats["steer_sat_frac"],
            "mean_speed": tail_stats["speed_mean"],
            "min_effective_target": tail_stats["effective_target_min"],
            "mean_throttle": _mean(float(r.get("throttle", 0.0)) for r in tail),
            "mean_brake": _mean(float(r.get("brake", 0.0)) for r in tail),
        },
    }


def aggregate_summaries(summaries):
    def avg(key):
        return _mean(s["window"][key] for s in summaries if s["window"][key] is not None)

    n = len(summaries)
    failed = sum(1 for s in summaries if s["failed"])
    return {
        "episodes": n,
        "failed": failed,
        "risk_episodes": sum(1 for s in summaries if s["window"]["first_risk"] is not None),
        "mean_cte_steer_sign_corr": avg("cte_steer_sign_corr"),
        "mean_steer_zero_crossings": avg("steer_zero_crossings"),
        "mean_steer_sat_frac": avg("steer_sat_frac"),
        "mean_abs_cte_max": avg("abs_cte_max"),
        "overall_abs_cte_max": max(
            (s["window"]["abs_cte_max"] for s in summaries if s["window"]["abs_cte_max"] is not None),
            default=None,
        ),
        "mean_effective_target_min": avg("effective_target_min"),
    }


def _fmt(v, digits=4):
    if v is None:
        return "n/a"
    if isinstance(v, int):
        return str(v)
    return ("{:." + str(digits) + "g}").format(v)


def format_text(summaries, agg, window_desc):
    lines = ["FAILTRACE summary (window={}):".format(window_desc)]
    for s in summaries:
        w = s["window"]
        t = s["last_20"]
        risk = w["first_risk"]
        risk_txt = "none" if risk is None else (
            "step={steps} cte={cte} steer={steer} eff_tgt={eff} steps_before_end={rem}".format(
                steps=risk["steps"], cte=_fmt(risk["cte"]), steer=_fmt(risk["steer"]),
                eff=_fmt(risk["effective_target"]), rem=risk["steps_before_window_end"])
        )
        lines.append(
            "ep{ep} seed={seed} n={n}/{ntotal} steps={wr} failed={fail} gov={gov} guard={guard}\n"
            "  sign_corr={sc} pearson={pc} zero_x={zx} sat={sat} |cte|max={cm} eff_min={em} speed_mean={sm}\n"
            "  first_risk(|cte|>thr): {risk} (ep_first_risk_step={egr})\n"
            "  last20: cte_mean={lmc} |cte|max={lcm} steer_mean={lms} zx={lzx} sat={lsat} "
            "speed_mean={lspd} eff_min={lem} thr/brk={lth}/{lbr}\n"
            "  last_reason: {reason}".format(
                ep=s["ep"], seed=s["seed"], n=w["n"], ntotal=s["n_total"], wr=s["window_steps"],
                fail=s["failed"], gov=s["speed_governor"], guard=s["cte_guard"],
                sc=_fmt(w["cte_steer_sign_corr"]), pc=_fmt(w["cte_steer_pearson"]),
                zx=w["steer_zero_crossings"], sat=_fmt(w["steer_sat_frac"]),
                cm=_fmt(w["abs_cte_max"]), em=_fmt(w["effective_target_min"]),
                sm=_fmt(w["speed_mean"]), risk=risk_txt, egr=s["episode_first_risk_step"],
                lmc=_fmt(t["mean_cte"]), lcm=_fmt(t["abs_cte_max"]), lms=_fmt(t["mean_steer"]),
                lzx=t["steer_zero_crossings"], lsat=_fmt(t["steer_sat_frac"]),
                lspd=_fmt(t["mean_speed"]), lem=_fmt(t["min_effective_target"]),
                lth=_fmt(t["mean_throttle"]), lbr=_fmt(t["mean_brake"]), reason=s["last_reason"]
            )
        )
    lines.append(
        "AGGREGATE n={episodes} failed={failed} risk_eps={risk_episodes} "
        "mean_sign_corr={sc} mean_zx={zx} mean_sat={sat} mean_|cte|max={cm} overall_|cte|max={ocm} "
        "mean_eff_min={em}".format(
            episodes=agg["episodes"], failed=agg["failed"], risk_episodes=agg["risk_episodes"],
            sc=_fmt(agg["mean_cte_steer_sign_corr"]), zx=_fmt(agg["mean_steer_zero_crossings"]),
            sat=_fmt(agg["mean_steer_sat_frac"]), cm=_fmt(agg["mean_abs_cte_max"]),
            ocm=_fmt(agg["overall_abs_cte_max"]), em=_fmt(agg["mean_effective_target_min"]))
    )
    return "\n".join(lines)


def _xml(s):
    return escape(str(s), {'"': "&quot;"})


def render_svg(rows, summary, risk_cte=DEFAULT_RISK_CTE, sat_steer=DEFAULT_SAT_STEER,
               last_n=LAST_N_DEFAULT):
    """生成多面板共享 steps 横轴的 SVG 字符串(纯标准库)。"""
    if not rows:
        raise ValueError("cannot render empty rows")
    width = 1140
    panel_h = 130
    gap = 34
    top0 = 68
    x0, x1 = 78, width - 28
    panels = [
        ("cte (risk ±%.2f)" % risk_cte, [("cte", "#1f77b4")], [-risk_cte, risk_cte]),
        ("steer (sat ±%.2f)" % sat_steer, [("steer", "#2ca02c")], [0.0, -sat_steer, sat_steer]),
        ("speed / targets", [
            ("speed", "#1f77b4"), ("forward_vel", "#888888"),
            ("effective_target", "#ff7f0e"), ("speed_target", "#9467bd"),
        ], []),
        ("throttle / brake", [("throttle", "#2ca02c"), ("brake", "#d62728")], [0.0]),
        ("gyro_z", [("gyro_z", "#17becf")], [0.0]),
    ]
    height = top0 + len(panels) * (panel_h + gap) + 26
    s_min = rows[0]["steps"]
    s_max = rows[-1]["steps"]
    s_span = max(s_max - s_min, 1)

    def xmap(step):
        return x0 + (step - s_min) / s_span * (x1 - x0)

    out = [
        '<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" '
        'viewBox="0 0 {w} {h}" font-family="Menlo,monospace" font-size="12">'.format(w=width, h=height),
        '<rect width="100%" height="100%" fill="#ffffff"/>',
    ]
    title = "FAILTRACE ep={ep} seed={seed} steps={s0}..{s1} failed={failed}".format(
        ep=summary["ep"], seed=summary["seed"], s0=s_min, s1=s_max, failed=summary["failed"])
    out.append('<text x="{x}" y="22" font-size="14" font-weight="bold">{t}</text>'.format(
        x=x0, t=_xml(title)))
    out.append('<text x="{x}" y="40" fill="#444">{t}</text>'.format(
        x=x0, t=_xml("reason: " + str(summary.get("last_reason", ""))[:140])))

    # 最后 last_n 帧背景淡色高亮 + 首次风险竖线
    tail_steps = summary["last_20"]["steps_range"]
    for pi in range(len(panels)):
        py0 = top0 + pi * (panel_h + gap)
        if tail_steps[1] >= s_min and tail_steps[0] <= s_max:
            tx_a = xmap(max(tail_steps[0], s_min))
            tx_b = xmap(min(tail_steps[1], s_max))
            out.append('<rect x="{a:.1f}" y="{y}" width="{w:.1f}" height="{h}" '
                       'fill="#ffd6d6" opacity="0.45"/>'.format(a=tx_a, y=py0, w=max(tx_b - tx_a, 1), h=panel_h))

    for pi, (label, series, refs) in enumerate(panels):
        py0 = top0 + pi * (panel_h + gap)
        py1 = py0 + panel_h
        vals = []
        for _, key in [(k, k) for k, _ in series]:
            for r in rows:
                if r.get(key) is not None:
                    vals.append(float(r[key]))
        vals.extend(refs)
        if not vals:
            vals = [0.0, 1.0]
        vmin, vmax = min(vals), max(vals)
        if abs(vmax - vmin) < 1e-9:
            vmax = vmin + 1.0
        pad = 0.08 * (vmax - vmin)
        vmin -= pad
        vmax += pad

        def ymap(v):
            return py1 - (v - vmin) / (vmax - vmin) * panel_h

        out.append('<rect x="{x0}" y="{y0}" width="{w}" height="{h}" fill="#fafafa" '
                   'stroke="#cccccc"/>'.format(x0=x0, y0=py0, w=x1 - x0, h=panel_h))
        out.append('<text x="6" y="{y}" font-weight="bold">{t}</text>'.format(
            y=py0 - 6, t=_xml(label)))
        for tv in (vmin + pad, (vmin + vmax) / 2.0, vmax - pad):
            out.append('<text x="6" y="{y:.1f}" fill="#666" font-size="10">{v}</text>'.format(
                y=ymap(tv) + 3, v=_xml(_fmt(tv, 3))))
        for rv in refs:
            out.append('<line x1="{x0}" x2="{x1}" y1="{y:.1f}" y2="{y:.1f}" stroke="#d62728" '
                       'stroke-dasharray="5,4" stroke-width="0.8" opacity="0.7"/>'.format(
                           x0=x0, x1=x1, y=ymap(rv)))
        lx = x0 + 200
        for key, color in series:
            pts = ["{:.1f},{:.1f}".format(xmap(r["steps"]), ymap(float(r[key])))
                   for r in rows if r.get(key) is not None]
            if pts:
                out.append('<polyline fill="none" stroke="{c}" stroke-width="1.2" '
                           'points="{p}"/>'.format(c=color, p=" ".join(pts)))
            out.append('<text x="{x}" y="{y}" fill="{c}" font-size="11">{k}</text>'.format(
                x=lx, y=py0 - 6, c=color, k=_xml(key)))
            lx += 8 * len(key) + 26

    # 风险竖线与 x 轴刻度画在最上层
    risk = summary["window"]["first_risk"]
    for pi in range(len(panels)):
        py0 = top0 + pi * (panel_h + gap)
        if risk is not None and s_min <= risk["steps"] <= s_max:
            rx = xmap(risk["steps"])
            out.append('<line x1="{x:.1f}" x2="{x:.1f}" y1="{y0}" y2="{y1}" stroke="#d62728" '
                       'stroke-width="1.4" stroke-dasharray="3,3"/>'.format(x=rx, y0=py0, y1=py0 + panel_h))

    axis_y = top0 + len(panels) * (panel_h + gap) - gap + 16
    for i in range(6):
        step_val = s_min + (s_max - s_min) * i / 5.0
        tx = xmap(step_val)
        out.append('<line x1="{x:.1f}" x2="{x:.1f}" y1="{y}" y2="{y2}" stroke="#888"/>'.format(
            x=tx, y=axis_y - 6, y2=axis_y))
        out.append('<text x="{x:.1f}" y="{y}" text-anchor="middle" font-size="11">{v}</text>'.format(
            x=tx, y=axis_y + 16, v=_xml(int(round(step_val)))))
    out.append('<text x="{x}" y="{y}" font-size="11" fill="#444">steps (red shaded = last {n} frames; '
               'red dashed vertical = first risk in window)</text>'.format(
                   x=x0, y=height - 6, n=summary["last_20"]["n"]))
    out.append('</svg>')
    return "\n".join(out) + "\n"


def _select_window_rows(rows, window, start_step, end_step):
    if window is not None:
        return rows[-window:]
    lo = start_step if start_step is not None else -math.inf
    hi = end_step if end_step is not None else math.inf
    return [r for r in rows if lo <= r["steps"] <= hi]


def write_svgs(episodes, summaries, svg_path, window, start_step, end_step, risk_cte, sat_steer):
    paths = []
    multi = len(summaries) > 1
    for ep, s in zip(episodes, summaries):
        rows = _select_window_rows(ep["rows"], window, start_step, end_step)
        if not rows:
            continue
        if multi:
            if svg_path.endswith(".svg"):
                base = svg_path[:-4]
                out_path = "{}_ep{}_seed{}.svg".format(base, s["ep"], s["seed"])
            else:
                os.makedirs(svg_path, exist_ok=True)
                out_path = os.path.join(svg_path, "ep_{}_seed_{}.svg".format(s["ep"], s["seed"]))
        else:
            out_path = svg_path
            parent = os.path.dirname(os.path.abspath(out_path))
            os.makedirs(parent, exist_ok=True)
        with open(out_path, "w", encoding="utf-8") as f:
            f.write(render_svg(rows, s, risk_cte=risk_cte, sat_steer=sat_steer))
        paths.append(out_path)
    return paths


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("inputs", nargs="+", help="trace .jsonl 文件或目录(可多个)")
    ap.add_argument("--window", type=int, default=None, help="仅统计每局末尾 N 步(默认整局)")
    ap.add_argument("--start-step", type=int, default=None, help="窗口起始 steps(闭区间)")
    ap.add_argument("--end-step", type=int, default=None, help="窗口结束 steps(闭区间)")
    ap.add_argument("--failed-only", action="store_true", help="只分析 st.over / terminated 结束的局")
    ap.add_argument("--risk-cte", type=float, default=DEFAULT_RISK_CTE, help="风险 |cte| 阈值(严格大于,默认 1.2)")
    ap.add_argument("--sat-steer", type=float, default=DEFAULT_SAT_STEER, help="饱和 |steer| 阈值(严格大于,默认 0.8)")
    ap.add_argument("--json", action="store_true", help="输出 JSON 汇总")
    ap.add_argument("--svg", default=None, help="输出 SVG 路径(多局自动加 _ep_seed 后缀或当目录用)")
    args = ap.parse_args(argv)

    if args.window is not None and args.window <= 0:
        ap.error("--window must be > 0")
    if args.window is not None and (args.start_step is not None or args.end_step is not None):
        ap.error("--window cannot be combined with --start-step/--end-step")

    episodes = group_episodes(load_jsonl(args.inputs))
    summaries = []
    kept_eps = []
    for ep in episodes:
        s = summarize_episode(ep, window=args.window, start_step=args.start_step,
                              end_step=args.end_step, risk_cte=args.risk_cte, sat_steer=args.sat_steer)
        if args.failed_only and not s["failed"]:
            continue
        summaries.append(s)
        kept_eps.append(ep)

    agg = aggregate_summaries(summaries)
    svg_paths = []
    if args.svg:
        svg_paths = write_svgs(kept_eps, summaries, args.svg, args.window,
                               args.start_step, args.end_step, args.risk_cte, args.sat_steer)

    if args.json:
        print(json.dumps({"episodes": summaries, "aggregate": agg, "svg_files": svg_paths}, indent=2))
    else:
        if args.window is not None:
            wdesc = "last {} steps".format(args.window)
        elif args.start_step is not None or args.end_step is not None:
            wdesc = "[{}, {}]".format(args.start_step, args.end_step)
        else:
            wdesc = "full episode"
        print(format_text(summaries, agg, wdesc))
        for p in svg_paths:
            print("SVG written: " + p)
    return 0


if __name__ == "__main__":
    sys.exit(main())
