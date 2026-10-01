"""Honest, deterministic S2 parameter experiments; not player completion rates.

Reads real S1/S2 JSON. Thermal runs model weather, temperature and severe-cold HP
only, excluding hunger/thirst/combat. Combat runs model ideal stationary targets,
explicit misses, magazines/reloads, melee, recipes and limited inventory/drops;
incoming damage, movement and player skill are not modelled. Items/facilities in
each scenario are declared fixtures, not inferred player earnings.

Runtime weather contract: firstRainEarliest is initial Clear duration, then
warnSeconds. Thus first warning=480s, first rain=510s with the checked-in JSON.
Python seeded RNG is deterministic but does not reproduce UnityEngine.Random.
Rates multiply dt; steps split at weather/temperature boundaries. Cold is <= the
approved 96 threshold: 120s reaches it, 300s reaches 90. Severe remains <70.
Cold onset is an instant; exposure seconds measure positive-duration cold time.

Run from any directory: python -B Tools/S2_SimulationModel.py
Regression checks without writing: python -B Tools/S2_SimulationModel.py --self-test
"""
import argparse
import copy
import csv
import hashlib
import json
import math
from pathlib import Path
import random
import unittest

ROOT = Path(__file__).resolve().parents[1]
EPS = 1e-9


def read_config(path):
    def unique(pairs):
        result = {}
        for key, value in pairs:
            if key in result:
                raise ValueError("duplicate JSON field: " + key)
            result[key] = value
        return result

    def invalid(value):
        raise ValueError("non-finite JSON number: " + value)

    return json.loads(Path(path).read_text(encoding="utf-8-sig"),
                      object_pairs_hook=unique, parse_constant=invalid)


def load_configs(s2_path, s1_path):
    s2, s1 = read_config(s2_path), read_config(s1_path)

    def finite(value):
        if isinstance(value, (int, float)) and not math.isfinite(value):
            raise ValueError("non-finite configuration")
        if isinstance(value, dict):
            for child in value.values():
                finite(child)
        if isinstance(value, list):
            for child in value:
                finite(child)
    finite(s2)
    finite(s1)
    # No fallback constants for required model parameters.
    for section, keys in (
        (s2["cold"], "tempMax rainDrainPerMin recoverPerMin fireRecoverPerMin severeHpPerMin"),
        (s2["weapons"], "pistolDamage fireInterval meleeInterval reloadSeconds magSize"),
        (s2["dodge"], "staminaCost staminaRegenPerSec"),
        (s2["ambusher"], "hp"),
        (s1, "hpMax enemyHealth weaponDamage inventoryCapacity gameDaySeconds"),
    ):
        for key in keys.split():
            if section[key] <= 0:
                raise ValueError("nonpositive config: " + key)
    w, c = s2["weather"], s2["cold"]
    if not (120 <= w["rainDurationMin"] <= w["rainDurationMax"] <= 300
            and 480 <= w["clearDurationMin"] <= w["clearDurationMax"] <= 900
            and w["firstRainEarliest"] >= 480 and 30 <= w["warnSeconds"] <= w["clearDurationMin"]):
        raise ValueError("invalid weather intervals")
    if not (0 < c["severeThreshold"] < c["coldThreshold"] < c["tempMax"]
            and 0 <= c["coatDrainPerMin"] < c["rainDrainPerMin"]):
        raise ValueError("invalid thermal thresholds/rates")
    for section, keys in ((s2["weapons"], ("magSize", "startingAmmo")),
                          (s2["ambusher"], ("dropAmmo", "dropScrap"))):
        if any(type(section[k]) is not int or section[k] < 0 for k in keys):
            raise ValueError("invalid integer quantity")
    ids = set()
    items = {i["id"]: i for i in s1["items"]}
    facilities = {f["id"] for f in s1["facilities"]}
    for recipe in s2["recipes"]:
        if not recipe["id"] or recipe["id"] in ids or recipe["productionSeconds"] < 0:
            raise ValueError("invalid recipe identity/time")
        ids.add(recipe["id"])
        if recipe["requiredFacility"] not in facilities:
            raise ValueError("unknown recipe facility")
        for side in ("inputs", "outputs"):
            seen = set()
            if not recipe[side]:
                raise ValueError("empty recipe " + side)
            for amount in recipe[side]:
                key, qty = amount["itemId"], amount["quantity"]
                if key not in items or key in seen or type(qty) is not int or not 0 < qty <= items[key]["maxStack"]:
                    raise ValueError("invalid recipe amount")
                seen.add(key)
    if not {"ammo_pack", "raincoat"} <= ids:
        raise ValueError("missing S2 recipes")
    return s2, s1


def weather_schedule(s2, seed, duration, extreme=False):
    """Contiguous half-open intervals; warning is not rain."""
    w, rng = s2["weather"], random.Random(seed)
    t, phase, length = 0.0, "clear", w["firstRainEarliest"]
    while t < duration - EPS:
        end = min(duration, t + length)
        yield t, end, phase
        t = end
        if phase == "clear":
            phase, length = "warning", w["warnSeconds"]
        elif phase == "warning":
            phase = "rain"
            length = w["rainDurationMax"] if extreme else rng.uniform(w["rainDurationMin"], w["rainDurationMax"])
        else:
            phase = "clear"
            length = w["clearDurationMin"] if extreme else rng.uniform(w["clearDurationMin"], w["clearDurationMax"])


def thermal(s2, s1, schedule, dt=5, coat=False, fire=False, initial_temp=None, initial_hp=None):
    if not math.isfinite(dt) or dt <= 0:
        raise ValueError("dt must be finite and positive")
    c, dodge = s2["cold"], s2["dodge"]
    temp = c["tempMax"] if initial_temp is None else initial_temp
    hp = s1["hpMax"] if initial_hp is None else initial_hp
    if not (0 <= temp <= c["tempMax"] and 0 < hp <= s1["hpMax"]):
        raise ValueError("invalid thermal fixture")
    result = dict(duration_s=0.0, first_warning_s=None, first_rain_s=None, rain_seconds=0.0,
                  cold_onset_s=0.0 if temp <= c["coldThreshold"] else None, severe_onset_s=None,
                  cold_seconds=0.0, severe_seconds=0.0, death_s=None, weather_death=False,
                  temp_initial=temp, hp_initial=hp, temp_min=temp, has_coat=coat, near_fire=fire,
                  potential_stamina_regen=0.0)
    for start, end, phase in schedule:
        if phase == "rain" and result["first_rain_s"] is None:
            result["first_rain_s"] = start
        if phase == "warning" and result["first_warning_s"] is None:
            result["first_warning_s"] = start
        rate = (-(c["coatDrainPerMin"] if coat else c["rainDrainPerMin"])
                if phase == "rain" else c["recoverPerMin"]) / 60.0
        if fire:
            rate += c["fireRecoverPerMin"] / 60.0
        t = start
        while t < end - EPS:
            for boundary in (0.0, c["severeThreshold"], c["coldThreshold"], c["tempMax"]):
                if abs(temp - boundary) < EPS:
                    temp = boundary
            step = min(dt, end - t)
            actual_rate = 0 if (temp <= 0 and rate < 0) or (temp >= c["tempMax"] and rate > 0) else rate
            if actual_rate:
                for boundary in (0.0, c["severeThreshold"], c["coldThreshold"], c["tempMax"]):
                    crossing = (boundary - temp) / actual_rate
                    if crossing > EPS:
                        step = min(step, crossing)
            middle = temp + actual_rate * step / 2
            cold, severe = middle <= c["coldThreshold"], middle < c["severeThreshold"]
            hp_rate = c["severeHpPerMin"] / 60.0 if severe else 0
            if hp_rate:
                step = min(step, hp / hp_rate)
            if cold:
                result["cold_seconds"] += step
                if result["cold_onset_s"] is None:
                    result["cold_onset_s"] = t
            if severe:
                result["severe_seconds"] += step
                if result["severe_onset_s"] is None:
                    result["severe_onset_s"] = t  # immediately after strict severe equality
            result["potential_stamina_regen"] += dodge["staminaRegenPerSec"] * (0.5 if cold else 1) * step
            result["rain_seconds"] += step if phase == "rain" else 0
            hp = max(0, hp - hp_rate * step)
            temp = min(c["tempMax"], max(0, temp + actual_rate * step))
            if abs(temp - c["coldThreshold"]) < EPS:
                temp = c["coldThreshold"]
            t += step
            if temp <= c["coldThreshold"] and result["cold_onset_s"] is None:
                result["cold_onset_s"] = t
            result["temp_min"] = min(result["temp_min"], temp)
            result["duration_s"] = t
            if hp <= EPS:
                hp = 0
                result.update(death_s=t, weather_death=True)
                break
        if hp <= 0:
            break
    result.update(temp_final=temp, hp_final=hp, weather_damage=result["hp_initial"] - hp,
                  dodge_recovery_warm_s=dodge["staminaCost"] / dodge["staminaRegenPerSec"],
                  dodge_recovery_cold_s=2 * dodge["staminaCost"] / dodge["staminaRegenPerSec"])
    return result


def fits(inventory, s1):
    items = {i["id"]: i for i in s1["items"]}
    return (all(k in items and 0 <= q <= items[k]["maxStack"] for k, q in inventory.items())
            and sum(items[k]["weight"] * q for k, q in inventory.items()) <= s1["inventoryCapacity"] + EPS)


def craft(s2, s1, inventory, recipe_id, workbench):
    recipe = next(r for r in s2["recipes"] if r["id"] == recipe_id)
    if recipe["requiredFacility"] not in ({"workbench_basic"} if workbench else set()):
        return "missing_facility"
    candidate = inventory.copy()
    for amount in recipe["inputs"]:
        key, qty = amount["itemId"], amount["quantity"]
        if candidate.get(key, 0) < qty:
            return "insufficient_materials"
        candidate[key] -= qty
    for amount in recipe["outputs"]:
        key = amount["itemId"]
        candidate[key] = candidate.get(key, 0) + amount["quantity"]
    if not fits(candidate, s1):
        return "inventory_full"
    inventory.clear()
    inventory.update(candidate)
    return "crafted"


def combat(s2, s1, enemies, ammo=None, materials=None, tool=False, recipes=(), workbench=False, misses=()):
    """No incoming damage/approach time; cooldown and reload advance concurrently."""
    w, amb = s2["weapons"], s2["ambusher"]
    inventory = dict(materials or {})
    inventory["ammo"] = w["startingAmmo"] if ammo is None else ammo
    if tool:
        inventory["basic_tool"] = 1
    if not fits(inventory, s1):
        raise ValueError("combat fixture exceeds real inventory limits")
    initial_ammo, initial_items = inventory["ammo"], json.dumps(inventory, sort_keys=True)
    elapsed, crafted, craft_results = 0.0, 0, []
    for recipe_id in recipes:
        before = inventory["ammo"]
        status = craft(s2, s1, inventory, recipe_id, workbench)
        craft_results.append(recipe_id + ":" + status)
        if status == "crafted":
            elapsed += next(r["productionSeconds"] for r in s2["recipes"] if r["id"] == recipe_id)
            crafted += inventory["ammo"] - before
    magazine = min(w["magSize"], inventory["ammo"])
    inventory["ammo"] -= magazine
    shots = hits = swings = reloads = defeated = collected = lost = scrap = dropped = 0
    next_pistol = next_melee = elapsed
    first_attack, kills, enemy_remaining = None, [], 0.0
    for target in enemies:
        if target not in ("shark", "ambusher"):
            raise ValueError("unknown target")
        hp = s1["enemyHealth"] if target == "shark" else amb["hp"]
        while hp > EPS:
            if magazine == 0 and inventory["ammo"] > 0:
                reloads += 1
                elapsed = max(elapsed + w["reloadSeconds"], next_pistol)
                magazine = min(w["magSize"], inventory["ammo"])
                inventory["ammo"] -= magazine
            if magazine > 0:
                elapsed = max(elapsed, next_pistol)
                next_pistol = elapsed + w["fireInterval"]
                magazine -= 1
                shots += 1
                if shots not in misses:
                    hp -= w["pistolDamage"]
                    hits += 1
            elif tool:
                elapsed = max(elapsed, next_melee)
                next_melee = elapsed + w["meleeInterval"]
                hp -= s1["weaponDamage"]
                swings += 1
            else:
                enemy_remaining = hp
                break
            if first_attack is None:
                first_attack = elapsed
        if hp > EPS:
            break
        defeated += 1
        kills.append(elapsed)
        # S1 shark rewards are not in JSON; do not invent those rewards.
        if target == "ambusher":
            dropped += amb["dropAmmo"]
            for key, qty in (("ammo", amb["dropAmmo"]), ("enemy_scrap", amb["dropScrap"])):
                candidate = inventory.copy()
                candidate[key] = candidate.get(key, 0) + qty
                if fits(candidate, s1):
                    inventory = candidate
                    if key == "ammo":
                        collected += qty
                    else:
                        scrap += qty
                elif key == "ammo":
                    lost += qty
    final_ammo = magazine + inventory["ammo"]
    if final_ammo != initial_ammo + crafted + collected - shots:
        raise AssertionError("ammo conservation failed")
    return dict(duration_s=elapsed, first_attack_s=first_attack, target_kill_times_s=";".join(map(str, kills)),
                outcome="targets_defeated" if defeated == len(enemies) else "resource_exhausted",
                targets=len(enemies), targets_defeated=defeated, target_hp_remaining=enemy_remaining,
                shots_fired=shots, shots_hit=hits, melee_hits=swings, reloads=reloads,
                ammo_initial=initial_ammo, ammo_crafted=crafted, ammo_dropped=dropped,
                ammo_collected=collected, ammo_lost=lost, ammo_final=final_ammo,
                magazine_final=magazine, reserve_final=inventory["ammo"], scrap_collected=scrap,
                craft_results=";".join(craft_results), fixture_items=initial_items,
                fixture_workbench=workbench, fixture_tool=tool, fixture_missed_shots=";".join(map(str, misses)),
                inventory_final=json.dumps(inventory, sort_keys=True))


def experiments(s2, s1, dt):
    rows = []
    thermal_scope = "thermal_only;no_hunger_thirst_combat;coat_fire_are_fixtures;cold_le_threshold"
    combat_scope = "stationary_targets;no_incoming_damage_or_approach;explicit_misses;shark_drops_not_modelled"
    for seed in range(2101, 2111):
        schedule = list(weather_schedule(s2, seed, s1["gameDaySeconds"]))
        for name, coat, fire in (("exposed", False, False), ("coat", True, False), ("fire", False, True)):
            rows.append(dict(kind="weather", scenario="seeded_" + name, seed=seed, assumptions=thermal_scope,
                             **thermal(s2, s1, schedule, dt, coat, fire)))
    w, c = s2["weather"], s2["cold"]
    for name, duration, options in (
        ("rain_min_exposed", w["rainDurationMin"], {}),
        ("rain_max_exposed", w["rainDurationMax"], {}),
        ("rain_max_coat", w["rainDurationMax"], {"coat": True}),
        ("rain_max_fire", w["rainDurationMax"], {"fire": True}),
        ("severe_crossing", w["rainDurationMax"], {"initial_temp": c["severeThreshold"] + 1}),
        ("severe_low_hp", w["rainDurationMax"], {"initial_temp": c["severeThreshold"] - 1, "initial_hp": 1}),
        ("zero_temp_is_not_death", w["rainDurationMin"], {"initial_temp": 0}),
    ):
        rows.append(dict(kind="weather_boundary", scenario=name, assumptions=thermal_scope + ";forced_rain_at_t0",
                         **thermal(s2, s1, [(0, duration, "rain")], dt, **options)))
    horizon = w["firstRainEarliest"] + 10 * (w["rainDurationMax"] + w["clearDurationMin"] + w["warnSeconds"])
    rows.append(dict(kind="weather_boundary", scenario="ten_max_rains_no_protection", assumptions=thermal_scope,
                     **thermal(s2, s1, weather_schedule(s2, 0, horizon, True), dt)))
    recipe = next(r for r in s2["recipes"] if r["id"] == "ammo_pack")
    materials = {a["itemId"]: a["quantity"] for a in recipe["inputs"]}
    for name, targets, options in (
        ("shark_pistol", ["shark"], {}),
        ("ambusher_pistol", ["ambusher"], {}),
        ("shark_melee", ["shark"], {"ammo": 0, "tool": True}),
        ("dry_no_tool", ["shark"], {"ammo": 0}),
        ("one_round_then_melee", ["shark"], {"ammo": 1, "tool": True}),
        ("craft_ammo", ["shark"], {"ammo": 0, "materials": materials, "recipes": ("ammo_pack",), "workbench": True}),
        ("no_workbench", ["shark"], {"ammo": 0, "materials": materials, "recipes": ("ammo_pack",)}),
        ("no_materials", ["shark"], {"ammo": 0, "recipes": ("ammo_pack",), "workbench": True}),
        ("reload_from_drops", ["ambusher"] * 3, {}),
        ("three_explicit_misses", ["shark"], {"misses": (1, 2, 3)}),
        ("all_starting_rounds_miss", ["shark"], {"misses": tuple(range(1, s2["weapons"]["startingAmmo"] + 1))}),
    ):
        rows.append(dict(kind="combat_resource", scenario=name, assumptions=combat_scope,
                         **combat(s2, s1, targets, **options)))
    for recipe in s2["recipes"]:
        inventory = {a["itemId"]: a["quantity"] for a in recipe["inputs"]}
        before = inventory.copy()
        outcome = craft(s2, s1, inventory, recipe["id"], True)
        rows.append(dict(kind="recipe", scenario=recipe["id"], outcome=outcome, duration_s=recipe["productionSeconds"],
                         assumptions="exact_recipe_inputs_are_fixtures", fixture_items=json.dumps(before, sort_keys=True),
                         inventory_final=json.dumps(inventory, sort_keys=True)))
    return rows


class ModelRegressionTests(unittest.TestCase):
    def setUp(self):
        self.s2, self.s1 = load_configs(ROOT / "Assets/Data/S2/S2Config.json", ROOT / "Assets/Data/S1/S1Config.json")

    def rain(self, duration=300, **options):
        return thermal(self.s2, self.s1, [(0, duration, "rain")], **options)

    def test_dt_and_json_parameters(self):
        for dt in (0.1, 1, 5, 17, 1000):
            row = self.rain(dt=dt)
            self.assertAlmostEqual(row["temp_final"], 90, places=7)
            self.assertAlmostEqual(row["cold_seconds"], 180, places=7)
        self.s2["cold"]["rainDrainPerMin"] = 1
        self.assertAlmostEqual(self.rain()["temp_final"], 95)

    def test_min_rain_equality_triggers_cold(self):
        row = self.rain(120)
        self.assertAlmostEqual(row["temp_final"], 96)
        self.assertAlmostEqual(row["cold_onset_s"], 120)
        self.assertAlmostEqual(row["cold_seconds"], 0)
        self.assertAlmostEqual(self.rain(121)["cold_seconds"], 1)

    def test_coat_fire_and_severe_crossing(self):
        self.assertAlmostEqual(self.rain(coat=True)["temp_final"], 95)
        self.assertAlmostEqual(self.rain(fire=True)["temp_final"], 100)
        row = self.rain(initial_temp=71)
        self.assertAlmostEqual(row["severe_onset_s"], 30)
        self.assertAlmostEqual(row["weather_damage"], 6.75)

    def test_hp_causes_death_not_zero_temperature(self):
        row = self.rain(initial_temp=69, initial_hp=1)
        self.assertTrue(row["weather_death"])
        self.assertAlmostEqual(row["death_s"], 40)
        row = self.rain(120, initial_temp=0)
        self.assertFalse(row["weather_death"])
        self.assertAlmostEqual(row["hp_final"], 97)

    def test_weather_seed_and_dt(self):
        schedule = list(weather_schedule(self.s2, 2101, 1440))
        self.assertEqual(schedule, list(weather_schedule(self.s2, 2101, 1440)))
        self.assertEqual(next(x[0] for x in schedule if x[2] == "rain"), 510)
        reference = thermal(self.s2, self.s1, schedule, 1)
        for dt in (5, 17, 1000):
            row = thermal(self.s2, self.s1, schedule, dt)
            for key in ("temp_final", "temp_min", "cold_seconds", "hp_final", "rain_seconds"):
                self.assertAlmostEqual(reference[key], row[key], places=7, msg=key)

    def test_three_shots_three_seconds(self):
        for enemy in ("shark", "ambusher"):
            row = combat(self.s2, self.s1, [enemy])
            self.assertEqual(row["shots_fired"], 3)
            self.assertEqual(row["duration_s"], 3)

    def test_melee_and_exhaustion(self):
        row = combat(self.s2, self.s1, ["shark"], ammo=0, tool=True)
        self.assertEqual(row["melee_hits"], 6)
        self.assertEqual(row["duration_s"], 5)
        self.assertEqual(combat(self.s2, self.s1, ["shark"], ammo=0)["outcome"], "resource_exhausted")

    def test_reload_drops_misses(self):
        row = combat(self.s2, self.s1, ["ambusher"] * 3)
        self.assertEqual(row["reloads"], 1)
        self.assertEqual(row["duration_s"], 12.5)
        self.assertEqual(row["ammo_final"], 6)
        row = combat(self.s2, self.s1, ["shark"], misses=(1, 2, 3))
        self.assertEqual(row["shots_fired"], 6)
        self.assertEqual(row["shots_hit"], 3)

    def test_recipe_failure_is_atomic(self):
        for inventory, workbench, expected in (
            ({"metal": 1}, False, "missing_facility"),
            ({}, True, "insufficient_materials"),
            ({"metal": 1, "ammo": 30}, True, "inventory_full"),
        ):
            before = inventory.copy()
            self.assertEqual(craft(self.s2, self.s1, inventory, "ammo_pack", workbench), expected)
            self.assertEqual(inventory, before)

    def test_recipe_reads_changed_json(self):
        next(r for r in self.s2["recipes"] if r["id"] == "ammo_pack")["outputs"][0]["quantity"] = 4
        inventory = {"metal": 1}
        self.assertEqual(craft(self.s2, self.s1, inventory, "ammo_pack", True), "crafted")
        self.assertEqual(inventory, {"metal": 0, "ammo": 4})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", type=Path, default=ROOT / "Assets/Data/S2/S2Config.json")
    parser.add_argument("--s1-config", type=Path, default=ROOT / "Assets/Data/S1/S1Config.json")
    parser.add_argument("--output", type=Path, default=ROOT / "S2_Simulation.csv")
    parser.add_argument("--dt", type=float, default=5)
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    if args.self_test:
        result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(ModelRegressionTests))
        if not result.wasSuccessful():
            raise SystemExit(1)
        return
    s2, s1 = load_configs(args.config, args.s1_config)
    rows = experiments(s2, s1, args.dt)
    fingerprint = hashlib.sha256(json.dumps({"s1": s1, "s2": s2}, sort_keys=True, separators=(",", ":")).encode()).hexdigest()
    for row in rows:
        row.update(config_sha256=fingerprint, dt_s=args.dt, model="S2-parameter-experiments-v2")
    fields = ["kind", "scenario", "seed", "model", "config_sha256", "dt_s", "assumptions"]
    fields += sorted(set().union(*(r.keys() for r in rows)) - set(fields))
    with args.output.open("w", newline="", encoding="utf-8") as output:
        writer = csv.DictWriter(output, fieldnames=fields)
        writer.writeheader()
        for row in rows:
            writer.writerow({k: (format(v, ".6f") if isinstance(v, float) else
                                 str(v).lower() if isinstance(v, bool) else "" if v is None else v)
                             for k, v in row.items()})
    print(f"Wrote {len(rows)} deterministic parameter experiments to {args.output}")
    print("Model outcomes only: NOT playthroughs or novice completion rates.")
    print("Thermal HP excludes hunger/thirst/combat. Target kills exclude incoming attacks and movement.")
    for row in rows:
        if row["kind"] == "weather_boundary":
            print(f"{row['scenario']}: temp_min={row['temp_min']:.3f}, cold_s={row['cold_seconds']:.3f}, "
                  f"hp={row['hp_final']:.3f}, weather_death={row['weather_death']}")


if __name__ == "__main__":
    main()
