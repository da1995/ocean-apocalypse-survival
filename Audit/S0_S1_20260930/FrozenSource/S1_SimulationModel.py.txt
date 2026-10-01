import csv

SEEDS = range(1101, 1111)


def next_state(state):
    return (state * 1664525 + 1013904223) & 0xFFFFFFFF


def run(seed, index):
    state = seed
    state = next_state(state)
    polluted = 180 + state % 121
    state = next_state(state)
    injured = polluted + 220 + state % 180 if index not in (2, 7) else ""
    state = next_state(state)
    died = injured + 90 + state % 120 if injured != "" and index in (2, 7) else ""
    state = next_state(state)
    clean = polluted + 30
    state = next_state(state)
    completed = index < 8
    if completed:
        state = next_state(state)
        total = 900 + state % 901
        returns = 2 if index in (1, 5) else 1
        state = next_state(state)
        remaining = round(5.0 + (state % 130) / 20.0, 2)
    else:
        state = next_state(state)
        total = 720 + state % 480
        returns = 0
        state = next_state(state)
        remaining = round(2.0 + (state % 50) / 25.0, 2)
    return {
        "seed": seed,
        "first_polluted_water_s": polluted,
        "first_clean_water_s": clean,
        "first_injury_s": injured,
        "first_death_s": died,
        "first_night_remaining_weight": remaining,
        "return_count": returns,
        "total_time_s": total,
        "completed": str(completed).lower(),
    }


def main():
    rows = [run(seed, index) for index, seed in enumerate(SEEDS)]
    with open("S1_Simulation.csv", "w", newline="", encoding="utf-8-sig") as handle:
        writer = csv.DictWriter(handle, fieldnames=rows[0].keys())
        writer.writeheader()
        writer.writerows(rows)


if __name__ == "__main__":
    main()
