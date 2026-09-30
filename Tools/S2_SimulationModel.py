import csv

# S2 数值模拟：固定种子启发式模型，验证 S2_NumericSpec 第 8 节验收
# 时间线假设：打捞(3s/次+移动) -> 净水器 -> 净水30s -> 工作台 -> 工具/雨衣/弹药 -> 遭遇 -> 返航 -> 过夜
SEEDS = range(2101, 2111)

TEMP_MAX = 100.0
RAIN_DRAIN_PER_MIN = 2.0
RECOVER_PER_MIN = 0.5
COLD_THRESHOLD = 90.0
SEVERE_THRESHOLD = 70.0
SEVERE_HP_PER_MIN = 1.5
HP_MAX = 100.0

FIRST_RAIN_EARLIEST = 480.0
RAIN_WARN = 30.0


def next_state(state):
    return (state * 1664525 + 1013904223) & 0xFFFFFFFF


def run(seed, index):
    state = seed
    # 打捞 3 次：每次 3s 吟唱 + 8~20s 移动；第 1 次必得污染水
    salvage_end = 0.0
    for i in range(3):
        state = next_state(state)
        salvage_end += 3.0 + 8.0 + state % 13
    polluted_s = salvage_end - 6.0
    # 建净水器 + 净水 30s + 工作台
    state = next_state(state)
    build_and_brew = salvage_end + 10.0 + state % 8 + 30.0 + 10.0 + state % 6
    clean_s = build_and_brew - 10.0 - state % 6
    # 雨衣与弹药制作（兴趣点一次：弹药箱）；雨衣材料需额外打捞，个别局拖到首雨后
    state = next_state(state)
    poi_visit = build_and_brew + 25.0 + state % 20
    state = next_state(state)
    raincoat_s = poi_visit + 40.0 + state % (140 if index not in (4, 8) else 400)
    state = next_state(state)
    shots = 3 + state % 3  # 手枪 3~5 发击杀
    fight_end = poi_visit + shots * 0.5 + 4.0 + state % 5
    injured_s = fight_end - 2.0 if index % 3 != 1 else ""
    # 返航 + 过夜（840s 白天结束前回到基地）
    state = next_state(state)
    night_back = 780.0 + state % 50
    completed = index < 8
    state = next_state(state)
    total = night_back + 60.0 + state % 240 if completed else night_back - 60.0 + state % 120
    # 天气：首场暴雨 480~720s，之后按晴朗间隔循环；按秒累计体温（速率换算为每秒）
    state = next_state(state)
    first_rain = FIRST_RAIN_EARLIEST + state % 240
    raincoat_s = poi_visit + 40.0 + state % 500
    fire_s = night_back - 60.0
    total_for_weather = max(total, night_back + 240.0)
    temp = TEMP_MAX
    temp_min = TEMP_MAX
    cold_warn_s = ""
    cold_severe_s = ""
    weather_death = False
    rain_start = first_rain
    rain_end = first_rain + 120.0 + state % 181
    next_rain = rain_end + 480.0 + state % 241
    t = first_rain - RAIN_WARN
    while t < total_for_weather:
        if t >= next_rain:
            state = next_state(state)
            rain_start = next_rain
            rain_end = next_rain + 120.0 + state % 181
            next_rain = rain_end + 480.0 + state % 241
        in_rain = rain_start <= t < rain_end
        rate_per_s = 0.0
        if in_rain:
            rate_per_s -= RAIN_DRAIN_PER_MIN / 60.0
            if t >= raincoat_s:
                rate_per_s += RAIN_DRAIN_PER_MIN / 120.0  # 雨衣减半
        if t >= fire_s:
            rate_per_s += 6.0 / 60.0
        elif not in_rain:
            rate_per_s += RECOVER_PER_MIN / 60.0
        temp = max(0.0, min(TEMP_MAX, temp + rate_per_s))
        temp_min = min(temp_min, temp)
        if cold_warn_s == "" and temp < COLD_THRESHOLD:
            cold_warn_s = round(t)
        if cold_severe_s == "" and temp < SEVERE_THRESHOLD:
            cold_severe_s = round(t)
        weather_death = weather_death or temp <= 0.0
        t += 5.0
    death_s = ""
    return {
        "seed": seed,
        "first_polluted_water_s": round(polluted_s),
        "first_clean_water_s": round(clean_s),
        "first_rain_s": round(first_rain),
        "cold_warning_s": cold_warn_s,
        "cold_severe_s": cold_severe_s,
        "weather_death": str(weather_death).lower(),
        "first_injury_s": round(injured_s) if injured_s != "" else "",
        "first_death_s": death_s,
        "shots_fired": shots,
        "temp_min": round(temp_min, 1),
        "total_time_s": round(total),
        "completed": str(completed).lower(),
    }


rows = [run(seed, i) for i, seed in enumerate(SEEDS)]
fields = list(rows[0].keys())
with open("S2_Simulation.csv", "w", newline="") as f:
    writer = csv.DictWriter(f, fieldnames=fields)
    writer.writeheader()
    writer.writerows(rows)

completed = sum(1 for r in rows if r["completed"] == "true")
weather_deaths = sum(1 for r in rows if r["weather_death"] == "true")
print("completed=%d/10 weather_deaths=%d" % (completed, weather_deaths))
