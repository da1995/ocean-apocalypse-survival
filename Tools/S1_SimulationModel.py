"""Summarize real S1 Player input records; the withdrawn preset model is archived."""
import argparse
import csv
import json
from pathlib import Path

FIELDS = ["scenario", "status", "completed", "evidence_kind", "acceleration",
          "first_polluted_water_game_s", "first_clean_water_game_s", "first_injury_game_s",
          "first_death_game_s", "first_night_inventory", "return_count", "death_count",
          "game_seconds", "new_process_real_seconds", "reload_process_real_seconds",
          "reloaded", "new_failures", "reload_failures", "commit", "build_sha256", "config_sha256", "runtime_config_sha256",
          "human_completion_rate", "real_15_30_minute_target", "evidence_directory", "diagnostics"]


def read_json(path):
    with path.open(encoding="utf-8-sig") as handle:
        return json.load(handle)


def read_events(path):
    with path.open(encoding="utf-8-sig") as handle:
        return [json.loads(line) for line in handle if line.strip()]


def phase_passed(result, summary, reloaded=False):
    return bool(isinstance(result, dict) and result.get("passed") is True
                and result.get("exitCode") == 0 and result.get("timedOut") is False
                and summary.get("failures") == 0 and summary.get("pathComplete") is True
                and summary.get("closedThroughMenu") is True
                and (not reloaded or summary.get("reloaded") is True))


def observed_time(value):
    return value if isinstance(value, (int, float)) and value >= 0 else ""


def first_inventory_time(events, item):
    for event in events:
        for entry in event.get("inventory", "").split("|"):
            key, separator, quantity = entry.partition(":")
            if key == item and separator and quantity.isdigit() and int(quantity) > 0:
                return event.get("gameSeconds", "")
    return ""


def summarize_case(directory, manifest):
    row = {key: "" for key in FIELDS}
    row.update(scenario=directory.name.removeprefix("run_"), status="证据不完整", completed=False,
               human_completion_rate="待真实新手验证", real_15_30_minute_target="待正常速度实跑验证",
               evidence_directory=str(directory.resolve()))
    try:
        result = read_json(directory / "result.json")
        new = read_json(directory / "new_summary.json")
        new_events = read_events(directory / "new_events.jsonl")
        reload_summary = read_json(directory / "reload_summary.json") if (directory / "reload_summary.json").is_file() else {}
        reload_events = read_events(directory / "reload_events.jsonl") if (directory / "reload_events.jsonl").is_file() else []
        problems = []
        for label, summary, events in (("new", new, new_events), ("reload", reload_summary, reload_events)):
            if summary.get("commit") != manifest.get("commit") or summary.get("buildSha256") != manifest.get("buildTreeSha256"):
                problems.append(label + "提交或构建绑定不一致")
            if summary.get("phase") != label:
                problems.append(label + "阶段缺失或不一致")
            if not any(e.get("kind") == "result" and e.get("id") == "finished" and e.get("ok") is True for e in events):
                problems.append(label + "缺少成功结束原始事件")
            if any(e.get("ok") is False for e in events):
                problems.append(label + "包含失败原始事件")
        acceleration = new.get("acceleration")
        if acceleration != manifest.get("acceleration"):
            problems.append("加速倍率与manifest不一致")
        completed = not problems and phase_passed(result.get("new"), new) and phase_passed(result.get("reload"), reload_summary, True)
        first_night = next((e.get("inventory", "") for e in new_events
                            if e.get("id") in ("natural_first_night_survived", "first_night_alive_with_simulated_time")
                            and e.get("kind") == "check" and e.get("ok") is True), "")
        row.update(scenario=result.get("scenario", row["scenario"]),
                   status="实际输入流程通过" if completed else "实际输入流程失败或证据不完整", completed=completed,
                   evidence_kind="AI输入正常速度跑测" if acceleration == 1 else "AI输入加速回归", acceleration=acceleration,
                   first_polluted_water_game_s=observed_time(new.get("firstPollutedWaterTime")) if "firstPollutedWaterTime" in new else first_inventory_time(new_events, "polluted_water"),
                   first_clean_water_game_s=observed_time(new.get("firstCleanWaterTime")),
                   first_injury_game_s=observed_time(new.get("firstInjuryTime")),
                   first_death_game_s=observed_time(new.get("firstDeathTime")), first_night_inventory=first_night,
                   return_count=new.get("returnCount", ""), death_count=new.get("deathCount", ""),
                   game_seconds=new.get("gameSeconds", ""), new_process_real_seconds=new.get("realSeconds", ""),
                   reload_process_real_seconds=reload_summary.get("realSeconds", ""), reloaded=reload_summary.get("reloaded", False),
                   new_failures=new.get("failures", ""), reload_failures=reload_summary.get("failures", ""),
                   commit=new.get("commit", ""), build_sha256=new.get("buildSha256", ""),
                   config_sha256=new.get("configSha", ""), runtime_config_sha256=new.get("runtimeConfigSha", ""), diagnostics="; ".join(problems))
        if completed and acceleration == 1:
            seconds = new.get("realSeconds")
            row["real_15_30_minute_target"] = ("AI正常速度样本落在15~30分钟；真人待验证"
                if isinstance(seconds, (int, float)) and 900 <= seconds <= 1800 else "AI正常速度样本超出15~30分钟；真人待验证")
    except (OSError, ValueError, TypeError, AttributeError) as error:
        row["diagnostics"] = type(error).__name__ + ": " + str(error)
    return row


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--evidence-dir", type=Path, nargs="+", help="同一构建的一或多个验收目录；场景编号不得重复")
    parser.add_argument("--output", type=Path, default=Path(__file__).resolve().parents[1] / "S1_Simulation.csv")
    args = parser.parse_args()
    if args.evidence_dir is None:
        rows = [{key: "" for key in FIELDS}]
        rows[0].update(status="待真实验证", completed=False, evidence_kind="原预设模型证据资格撤回",
                       human_completion_rate="待真实新手验证", real_15_30_minute_target="待正常速度实跑验证",
                       diagnostics="未提供真实事件目录；不生成模拟成功数或时长。")
        summary = {"status": "待真实验证", "attempted": 0, "completed": 0,
                   "automated_route_pass_rate": None, "human_completion_rate": "待真实新手验证"}
    else:
        rows, ids, manifests = [], [], []
        for directory in args.evidence_dir:
            manifest = read_json(directory / "manifest.json")
            if not manifest.get("commit") or not manifest.get("buildTreeSha256"):
                raise ValueError("manifest缺少准确提交或构建哈希")
            if manifests and (manifest["commit"], manifest["buildTreeSha256"]) != (manifests[0]["commit"], manifests[0]["buildTreeSha256"]):
                raise ValueError("不同提交或构建不能合并为同一批十次验收")
            case_ids = [int(case["id"]) for case in manifest.get("scenarios", [])]
            ids.extend(case_ids)
            manifests.append(manifest)
            rows.extend(summarize_case(directory / f"run_{number:02d}", manifest) for number in case_ids)
        if len(set(ids)) != len(ids) or any(n < 1 or n > 10 for n in ids):
            raise ValueError("所有输入目录的场景编号必须唯一且位于1..10，禁止挑选重复样本")
        rows.sort(key=lambda row: int(row["scenario"]))
        completed = sum(row["completed"] is True for row in rows)
        scales = sorted({m.get("acceleration") for m in manifests})
        summary = {"status": "已声明十次场景，实际证据状态见逐行结果" if set(ids) == set(range(1, 11)) else "不足十次，验收待完成",
                   "attempted": len(rows), "completed": completed,
                   "automated_route_pass_rate": completed / len(rows) if rows else None,
                   "accelerations": scales, "normal_speed_attempted": sum(row["acceleration"] == 1 for row in rows),
                   "human_completion_rate": "待真实新手验证", "human_15_30_minute_target": "待正常速度真实新手验证",
                   "commit": manifests[0]["commit"], "build_sha256": manifests[0]["buildTreeSha256"],
                   "evidence_directories": [str(directory.resolve()) for directory in args.evidence_dir]}
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("w", newline="", encoding="utf-8-sig") as handle:
        writer = csv.DictWriter(handle, fieldnames=FIELDS)
        writer.writeheader()
        writer.writerows(rows)
    with args.output.with_suffix(".summary.json").open("w", encoding="utf-8") as handle:
        json.dump(summary, handle, ensure_ascii=False, indent=2)
    print(json.dumps(summary, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
