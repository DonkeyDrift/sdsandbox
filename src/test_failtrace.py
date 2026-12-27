#!/usr/bin/env python3
"""FAILTRACE 离线单元/合成测试:不启动 sim、不运行 dkcpp 二进制。

覆盖:
- C++ 默认关闭接线(trace 默认 nullptr、所有 trace 调用受 trace != nullptr 保护、gate5 不传 trace);
- C++ JSONL schema 字段完整性、gyro_z/active_node 取值源、reason 与 flush/close 结束落盘代码契约;
- Python 分析器:cte/steer 符号相关、steer 过零、饱和比例、|cte| 峰值、effective_target 最小值、
  首次风险(|cte|>1.2)、最后 20 帧摘要、时间窗口、失败局过滤、JSONL 落盘重读与 SVG 良构性。
"""

import contextlib
import io
import json
import os
import re
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

SRC_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(SRC_DIR)
CPP_DIR = os.path.join(REPO_ROOT, "src", "cpp_client")
sys.path.insert(0, SRC_DIR)

import failtrace_analyze as fa  # noqa: E402

REQUIRED_FIELDS = {
    "frame_id", "steps", "seed", "reason", "cte", "speed", "forward_vel",
    "steer", "throttle", "brake", "speed_target", "effective_target",
    "x", "y", "z", "gyro_z", "active_node", "lap",
}


def make_row(step, cte=0.0, steer=0.0, **kw):
    row = {
        "frame_id": 1000 + step,
        "steps": step,
        "ep": 0,
        "seed": 8144,
        "over": False,
        "reason": "",
        "cte": cte,
        "speed": abs(steer) + 1.2,
        "forward_vel": 1.2,
        "steer": steer,
        "throttle": 0.5,
        "brake": 0.0,
        "speed_target": 1.5,
        "effective_target": 1.5,
        "x": float(step) * 0.1,
        "y": 0.3,
        "z": float(step) * 0.2,
        "gyro_z": -40.0 + 0.5 * step,
        "active_node": 200 + step,
        "lap": 1,
        "speed_governor": True,
        "cte_guard": True,
        "kp": 1.0,
        "ki": 0.5,
        "dt": 0.02,
        "guard_cte_threshold": 1.2,
        "guard_slope": 0.6,
        "guard_min_target": 0.8,
    }
    row.update(kw)
    return row


def make_episode(ep, seed, n, crash=True):
    rows = []
    for s in range(1, n + 1):
        cte = 0.2 if s < n - 30 else (1.0 + (s - (n - 30)) * 0.06)
        if s > n - 20:
            cte = -1.5 if (s % 2 == 0) else 1.5
        steer = 0.2 if s < n - 20 else (0.9 if s % 3 else -0.9)
        over = crash and s == n
        reason = ""
        if s == n:
            reason = (f"terminated(cte={cte:.2f} hit=none flipped=0 missed_ckpt=0 dq=0 "
                      f"stuck=0.00 lap=0 pos=(12.34,0.50,56.78))" if crash else "max_steps")
        rows.append(make_row(
            s, cte=cte, steer=steer, ep=ep, seed=seed, over=over, reason=reason,
            effective_target=max(0.8, 1.5 - 0.6 * max(0.0, abs(cte) - 1.2)),
            throttle=0.3, brake=0.1 if cte > 1.2 else 0.0))
    return rows


class CppTraceSourceContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with open(os.path.join(CPP_DIR, "main.cpp"), encoding="utf-8") as f:
            cls.main_src = f.read()
        with open(os.path.join(CPP_DIR, "fail_trace.hpp"), encoding="utf-8") as f:
            cls.trace_src = f.read()
        with open(os.path.join(CPP_DIR, "obs.hpp"), encoding="utf-8") as f:
            cls.obs_src = f.read()

    def test_schema_contains_all_required_and_governor_fields(self):
        m = re.search(r"nlohmann::json j = \{(.*?)\n\s*\};", self.trace_src, re.S)
        self.assertIsNotNone(m, "FailTraceWriter json object literal not found")
        keys = set(re.findall(r'\{"([a-zA-Z_]+)",', m.group(1)))
        self.assertTrue(REQUIRED_FIELDS.issubset(keys), REQUIRED_FIELDS - keys)
        self.assertTrue({"ep", "speed_governor", "cte_guard", "kp", "ki", "dt",
                         "guard_cte_threshold", "guard_slope", "guard_min_target"}.issubset(keys))

    def test_gyro_and_active_node_mapped_from_obs_state(self):
        self.assertIn('{"gyro_z", st.gyro_z}', self.trace_src)
        self.assertIn('{"active_node", st.active_node}', self.trace_src)
        self.assertIn('{"steer", steer}', self.trace_src)
        self.assertIn('{"throttle", throttle}', self.trace_src)
        self.assertIn('{"brake", brake}', self.trace_src)
        # ObsState 内 gyro_z 来自遥测 gyro_z,active_node 来自遥测 activeNode
        self.assertIn('gyro_z = m["gyro_z"].get<double>()', self.obs_src)
        self.assertIn('active_node = m["activeNode"].get<int>()', self.obs_src)
        # run_episode 写入 steer 用的是原始 act[0]
        self.assertRegex(self.main_src, r"trace->write_step\([^;]*act\[0\]")

    def test_default_off_and_gate4_only(self):
        self.assertIn("dk::FailTraceWriter* trace = nullptr", self.main_src)
        # 所有 trace 使用点都受 trace != nullptr 保护
        body = re.search(r"static EpResult run_episode\(.*?\n\}", self.main_src, re.S).group(0)
        self.assertEqual(body.count("trace->"), 3)
        guarded = re.findall(
            r"if \(trace != nullptr\)\s*(?:trace->\w+\([^;]*\);|\{[^}]*trace->write_step\([^;]*\);?\s*\})",
            body)
        self.assertEqual(len(guarded), 3, guarded)
        # gate5 仍按原参数调用 run_episode(不传 gov/trace),默认关闭零行为变化
        self.assertIn("run_episode(c, policy, st, seed, lats[ep % 64], a.max_steps)", self.main_src)
        self.assertIn('else if (k == "--trace") a.trace = next();', self.main_src)
        self.assertIn('"--trace is only effective for gate4"', self.main_src)
        self.assertIn("if (!a.trace.empty())", self.main_src)

    def test_reason_complete_and_flush_close_per_episode(self):
        self.assertIn('ofs_ << j.dump() << \'\\n\';\n        ofs_.flush();', self.trace_src)
        self.assertIn("void close()", self.trace_src)
        self.assertIn("ofs_.flush();\n            ofs_.close();", self.trace_src)
        self.assertIn('"/ep_" + std::to_string(ep)', self.trace_src)
        self.assertIn("std::ios::out | std::ios::trunc", self.trace_src)
        self.assertIn('{"reason", reason}', self.trace_src)
        self.assertIn('const std::string reason_line = done ? out.reason', self.main_src)
        self.assertIn('std::string("max_steps")', self.main_src)
        self.assertIn("if (trace != nullptr) trace->close();", self.main_src)
        # out.reason 在 done 时由完整 terminated(...) 构造,且 write_step 在 close 之前调用
        run_body = re.search(r"static EpResult run_episode\(.*?\n\}", self.main_src, re.S).group(0)
        self.assertLess(run_body.index("trace->write_step"), run_body.index("trace->close()"))
        self.assertIn("os << \"terminated(cte=\"", run_body)
        self.assertIn("missed_ckpt=", run_body)
        self.assertIn("out.reason = os.str();", run_body)

    def test_guard_constants_shared_with_formula(self):
        self.assertIn("static constexpr double kGuardCteThreshold = 1.2;", self.main_src)
        self.assertIn("static constexpr double kGuardSlope = 0.6;", self.main_src)
        self.assertIn("static constexpr double kGuardMinTarget = 0.8;", self.main_src)
        self.assertIn("std::max(kGuardMinTarget, target - kGuardSlope * "
                      "std::max(0.0, std::fabs(cte) - kGuardCteThreshold))", self.main_src)


class FailTraceAnalyzerTests(unittest.TestCase):
    def summarize_rows(self, rows, **kw):
        return fa.summarize_episode({"ep": 0, "seed": 8144, "source": "syn", "rows": rows}, **kw)

    def test_sign_corr_and_zero_crossings(self):
        # 同号为主,中间夹 0 不计入符号相关
        rows = [make_row(1, cte=0.5, steer=0.4), make_row(2, cte=0.8, steer=0.0),
                make_row(3, cte=0.6, steer=0.2), make_row(4, cte=-0.1, steer=0.0)]
        s = self.summarize_rows(rows)["window"]
        self.assertAlmostEqual(s["cte_steer_sign_corr"], 1.0)
        self.assertAlmostEqual(s["sign_agree_frac"], 1.0)
        self.assertEqual(s["steer_zero_crossings"], 0)

        # 反号 steer 与过零(steer=0 不重置符号记忆)
        rows = [make_row(1, cte=0.5, steer=0.1), make_row(2, cte=0.6, steer=-0.2),
                make_row(3, cte=0.4, steer=0.0), make_row(4, cte=0.3, steer=-0.3),
                make_row(5, cte=0.2, steer=0.4), make_row(6, cte=-0.2, steer=0.1)]
        s = self.summarize_rows(rows)["window"]
        # 非零符号对: (+,+), (+,-), (+,-), (+,+), (-,+) => 符号积和 = -1, n = 5 => -0.2
        self.assertAlmostEqual(s["cte_steer_sign_corr"], -0.2)
        self.assertEqual(s["steer_zero_crossings"], 2)  # 0.1->-0.2、-0.3->0.4(0 不重置符号)

    def test_steer_saturation_strict_threshold(self):
        steers = [0.8, -0.8, 0.8001, -0.9, 0.79]
        rows = [make_row(i + 1, steer=v) for i, v in enumerate(steers)]
        s = self.summarize_rows(rows)["window"]
        self.assertAlmostEqual(s["steer_sat_frac"], 2.0 / 5.0)

    def test_peaks_eff_min_and_first_risk_strict(self):
        rows = [make_row(1, cte=1.2), make_row(2, cte=-1.2), make_row(3, cte=1.21, effective_target=0.99),
                make_row(4, cte=-2.5, effective_target=0.8), make_row(5, cte=0.3)]
        s = self.summarize_rows(rows)["window"]
        self.assertAlmostEqual(s["abs_cte_max"], 2.5)
        self.assertAlmostEqual(s["effective_target_min"], 0.8)
        self.assertIsNotNone(s["first_risk"])
        self.assertEqual(s["first_risk"]["steps"], 3)
        self.assertAlmostEqual(s["first_risk"]["cte"], 1.21)
        self.assertEqual(s["first_risk"]["steps_before_window_end"], 2)

        no_risk = self.summarize_rows([make_row(1, cte=1.2), make_row(2, cte=-1.2)])["window"]
        self.assertIsNone(no_risk["first_risk"])
        neg_risk = self.summarize_rows([make_row(1, cte=0.1), make_row(2, cte=-1.2001)])["window"]
        self.assertEqual(neg_risk["first_risk"]["steps"], 2)

    def test_last_20_and_windows(self):
        rows = make_episode(0, 8144, 100, crash=True)
        s = self.summarize_rows(rows, window=30)
        self.assertEqual(s["window"]["n"], 30)
        self.assertEqual(s["window_steps"], [71, 100])
        # last_20 始终取整局最后 20 帧
        self.assertEqual(s["last_20"]["n"], 20)
        self.assertEqual(s["last_20"]["steps_range"], [81, 100])
        expected_mean_cte = sum(r["cte"] for r in rows[-20:]) / 20.0
        self.assertAlmostEqual(s["last_20"]["mean_cte"], expected_mean_cte)
        self.assertTrue(s["failed"])
        self.assertTrue(s["last_reason"].startswith("terminated("))

        s2 = self.summarize_rows(rows, start_step=10, end_step=20)
        self.assertEqual(s2["window_steps"], [10, 20])
        self.assertEqual(s2["window"]["n"], 11)


class EndToEndSyntheticFilesTests(unittest.TestCase):
    def test_jsonl_files_and_svg_and_cli(self):
        with tempfile.TemporaryDirectory(prefix="failtrace_test_") as tmp:
            trace_dir = os.path.join(tmp, "trace")
            os.makedirs(trace_dir)
            # 两局:ep0 seed 8144 撞车,ep1 seed 8145 跑满 max_steps
            for ep, seed, crash in ((0, 8144, True), (1, 8145, False)):
                path = os.path.join(trace_dir, f"ep_{ep}_seed_{seed}.jsonl")
                with open(path, "w", encoding="utf-8") as f:
                    for row in make_episode(ep, seed, 120, crash=crash):
                        f.write(json.dumps(row) + "\n")
                        f.flush()
                # 模拟 writer close() 后文件完整可读,最后一行 reason 完整
                with open(path, encoding="utf-8") as f:
                    loaded = [json.loads(line) for line in f if line.strip()]
                self.assertEqual(len(loaded), 120)
                self.assertTrue(all(r["reason"] == "" for r in loaded[:-1]))
                if crash:
                    self.assertTrue(loaded[-1]["over"])
                    self.assertIn("missed_ckpt=", loaded[-1]["reason"])
                    self.assertIn("pos=(12.34,0.50,56.78)", loaded[-1]["reason"])
                else:
                    self.assertFalse(loaded[-1]["over"])
                    self.assertEqual(loaded[-1]["reason"], "max_steps")
                # gyro/active_node 独特值落盘重读无串列
                self.assertAlmostEqual(loaded[7]["gyro_z"], make_row(8)["gyro_z"])
                self.assertEqual(loaded[7]["active_node"], 208)

            records = fa.load_jsonl([trace_dir])
            eps = fa.group_episodes(records)
            self.assertEqual(len(eps), 2)
            summaries = [fa.summarize_episode(e) for e in eps]
            self.assertTrue(summaries[0]["failed"])
            self.assertFalse(summaries[1]["failed"])

            # CLI: --failed-only --window 60 --json --svg 目录
            svg_dir = os.path.join(tmp, "svg_out")
            buf = io.StringIO()
            with contextlib.redirect_stdout(buf):
                rc = fa.main([trace_dir, "--failed-only", "--window", "60", "--json",
                              "--svg", svg_dir])
            self.assertEqual(rc, 0)
            payload = json.loads(buf.getvalue())
            self.assertEqual(payload["aggregate"]["episodes"], 1)
            self.assertEqual(payload["episodes"][0]["seed"], 8144)
            self.assertEqual(len(payload["svg_files"]), 1)
            self.assertTrue(os.path.isfile(payload["svg_files"][0]))
            with open(payload["svg_files"][0], encoding="utf-8") as f:
                svg_text = f.read()
            root = ET.fromstring(svg_text)
            self.assertTrue(root.tag.endswith("svg"))
            self.assertGreaterEqual(len(root.findall("{http://www.w3.org/2000/svg}polyline")), 6)

            # 多局 SVG 输出到 .svg 前缀时自动按 ep/seed 分文件且互不覆盖
            buf2 = io.StringIO()
            svg_prefix = os.path.join(tmp, "multi.svg")
            with contextlib.redirect_stdout(buf2):
                fa.main([trace_dir, "--svg", svg_prefix])
            multi_files = sorted(os.listdir(tmp))
            self.assertIn("multi_ep0_seed8144.svg", multi_files)
            self.assertIn("multi_ep1_seed8145.svg", multi_files)

            # 文本输出格式包含所有核心指标标签
            buf3 = io.StringIO()
            with contextlib.redirect_stdout(buf3):
                fa.main([os.path.join(trace_dir, "ep_0_seed_8144.jsonl")])
            text = buf3.getvalue()
            for token in ("sign_corr=", "zero_x=", "sat=", "|cte|max=", "eff_min=",
                          "first_risk", "last20:", "last_reason:"):
                self.assertIn(token, text)


if __name__ == "__main__":
    unittest.main()
