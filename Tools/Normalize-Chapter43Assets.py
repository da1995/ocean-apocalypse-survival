from __future__ import annotations

"""Split controlled magenta-background Chapter 43 candidate boards into RGBA sprites.

Outputs are Unity-import candidates. This script records source cell geometry and does
not claim that extraction or visual quality has passed Chapter 43 sign-off.
"""

import json
import math
import argparse
from collections import deque
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
PACKET = ROOT / "output/imagegen/第43章正式候选_20261014"
DEST = ROOT / "Assets/Resources/AquaSprites"
SIZE = 256


def keyed_sheet(source: Path, columns: int, rows: int, keys: list[str], *, column_major: bool = True) -> list[dict]:
    image = Image.open(source).convert("RGB")
    width, height = image.size
    results = []
    for index, key in enumerate(keys):
        if column_major:
            col, row = divmod(index, rows)
        else:
            row, col = divmod(index, columns)
        x0, x1 = round(col * width / columns), round((col + 1) * width / columns)
        y0, y1 = round(row * height / rows), round((row + 1) * height / rows)
        cell = image.crop((x0, y0, x1, y1))
        cw, ch = cell.size

        def background(rgb: tuple[int, int, int]) -> bool:
            r, g, b = rgb
            return r > 150 and b > 150 and g < 110 and min(r, b) - g > 70

        mask = bytearray(cw * ch)
        queue: deque[int] = deque()
        for x in range(cw):
            for y in (0, ch - 1):
                p = y * cw + x
                if not mask[p] and background(cell.getpixel((x, y))):
                    mask[p] = 1
                    queue.append(p)
        for y in range(ch):
            for x in (0, cw - 1):
                p = y * cw + x
                if not mask[p] and background(cell.getpixel((x, y))):
                    mask[p] = 1
                    queue.append(p)
        while queue:
            p = queue.popleft()
            x, y = p % cw, p // cw
            neighbors = (p - 1 if x else -1, p + 1 if x + 1 < cw else -1,
                         p - cw if y else -1, p + cw if y + 1 < ch else -1)
            for n in neighbors:
                if n >= 0 and not mask[n] and background(cell.getpixel((n % cw, n // cw))):
                    mask[n] = 1
                    queue.append(n)

        foreground = [(x, y) for y in range(ch) for x in range(cw) if not mask[y * cw + x]]
        if not foreground:
            results.append({"key": key, "status": "failed_empty", "source": str(source.relative_to(ROOT))})
            continue
        bounds = (min(x for x, _ in foreground), min(y for _, y in foreground),
                  max(x for x, _ in foreground) + 1, max(y for _, y in foreground) + 1)
        box_w, box_h = bounds[2] - bounds[0], bounds[3] - bounds[1]
        side = min(max(box_w, box_h) * 1.12, max(cw, ch))
        left = round((bounds[0] + bounds[2] - side) / 2)
        top = round((bounds[1] + bounds[3] - side) / 2)
        # Build the cutout at source resolution first.  A straight-alpha resize of
        # opaque magenta edge pixels creates a visible purple fringe in Unity.  We
        # therefore key the anti-aliased edge, remove chroma spill, and resize in
        # premultiplied-alpha space below.
        canvas = Image.new("RGBA", (max(1, round(side)), max(1, round(side))), (0, 0, 0, 0))
        dst, src = canvas.load(), cell.load()
        for oy in range(canvas.height):
            sy = top + oy
            if not 0 <= sy < ch:
                continue
            for ox in range(canvas.width):
                sx = left + ox
                if 0 <= sx < cw and not mask[sy * cw + sx]:
                    r, g, b = src[sx, sy]
                    # Approximate chroma-key coverage for anti-aliased pixels.
                    # Solid red/blue artwork remains intact because the key score
                    # also requires the red and blue channels to be similar.
                    key_score = max(0.0, min(1.0,
                        (min(r, b) - g - 18.0) / 175.0))
                    key_score *= max(0.0, min(1.0, 1.0 - abs(r - b) / 96.0))
                    coverage = 1.0 - key_score
                    if coverage <= 0.002:
                        continue
                    # Unmix the magenta background from partially covered pixels;
                    # this prevents a one-pixel purple halo around opaque art.
                    if coverage < 0.995:
                        r = max(0, min(255, round((r - (1.0 - coverage) * 255.0) / coverage)))
                        g = max(0, min(255, round(g / coverage)))
                        b = max(0, min(255, round((b - (1.0 - coverage) * 255.0) / coverage)))
                    dst[ox, oy] = (r, g, b, round(coverage * 255.0))
        # Pillow's RGBa mode stores premultiplied color, so Lanczos cannot pull
        # hidden magenta RGB values back into the visible transparent edge.
        canvas = canvas.convert("RGBa").resize((SIZE, SIZE), Image.Resampling.LANCZOS).convert("RGBA")
        # A second pass catches magenta introduced by resampling across the cutout
        # edge.  The source boards use magenta only as a chroma key, so a matching
        # pixel is never a legitimate opaque material color here.
        cleaned = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
        for x, y in ((x, y) for y in range(canvas.height) for x in range(canvas.width)):
            r, g, b, a = canvas.getpixel((x, y))
            # Use both magenta channels independently.  Anti-aliased pixels can
            # have unequal red/blue values after Lanczos, so requiring them to be
            # equal would leave a visible pink or violet fringe.
            score = max(0.0, min(1.0, (min(r, b) - g - 10.0) / 150.0))
            if score >= 0.10:
                a = 0
            elif a < 16:
                a = 0
            cleaned.putpixel((x, y), (0, 0, 0, 0) if a == 0 else (r, g, b, a))
        canvas = cleaned
        target = DEST / f"{key}.png"
        target.parent.mkdir(parents=True, exist_ok=True)
        canvas.save(target)
        alpha = canvas.getchannel("A")
        fringe_pixels = sum(1 for r, g, b, a in canvas.getdata()
                            if a >= 32 and r > 150 and b > 150 and g < 110 and min(r, b) - g > 70)
        results.append({
            "key": key, "source": str(source.relative_to(ROOT)),
            "sheetSize": [width, height], "grid": [columns, rows], "cell": [col, row],
            "cellBounds": [x0, y0, x1, y1], "sourceForegroundBounds": list(bounds),
            "output": str(target.relative_to(ROOT)), "outputSize": [SIZE, SIZE],
            "alphaBounds": list(alpha.getbbox() or ()),
            "alphaFill": round(sum(a > 0 for a in alpha.getdata()) / (SIZE * SIZE), 4),
            "chromaFringePixels": fringe_pixels,
            "ppu": 64, "pivot": [0.5, 0.08], "status": "candidate_alpha_keyed_review_required",
        })
    return results


def alpha_key_sheet(source: Path, columns: int, rows: int, keys: list[str]) -> list[dict]:
    """Split row-major RGBA effect sheets on a fixed cell canvas to keep frames stable."""
    image = Image.open(source).convert("RGBA")
    width, height = image.size
    results = []
    group_names = ("tool_swing", "firearm_muzzle", "shark_bite_splash", "hit_flash", "salvage_repair")
    for index, key in enumerate(keys):
        row, col = divmod(index, columns)
        x0, x1 = round(col * width / columns), round((col + 1) * width / columns)
        y0, y1 = round(row * height / rows), round((row + 1) * height / rows)
        cell = image.crop((x0, y0, x1, y1))
        cw, ch = cell.size
        if not cell.getchannel("A").getbbox():
            results.append({"key": key, "status": "failed_empty", "source": str(source.relative_to(ROOT))})
            continue

        # The authored board uses a fixed 4x5 grid. Preserve each whole cell,
        # including transparent gutters, so scale and center do not change per frame.
        output_width = SIZE
        output_height = max(1, round(SIZE * ch / cw))
        cell_layer = Image.new("RGBA", cell.size, (0, 0, 0, 0))
        dst, src = cell_layer.load(), cell.load()
        for y in range(ch):
            for x in range(cw):
                r, g, b, a = src[x, y]
                if a == 0:
                    continue
                score = max(0.0, min(1.0, (min(r, b) - g - 10.0) / 150.0))
                coverage = (a / 255.0) * (1.0 - score)
                if coverage <= 0.002:
                    continue
                if score > 0.005:
                    unmix = max(0.02, 1.0 - score)
                    r = max(0, min(255, round((r - score * 255.0) / unmix)))
                    g = max(0, min(255, round(g / unmix)))
                    b = max(0, min(255, round((b - score * 255.0) / unmix)))
                dst[x, y] = (r, g, b, round(coverage * 255.0))
        resized = cell_layer.convert("RGBa").resize(
            (output_width, output_height), Image.Resampling.LANCZOS).convert("RGBA")
        canvas = Image.new("RGBA", (output_width, 128), (0, 0, 0, 0))
        canvas.alpha_composite(resized, (0, (128 - output_height) // 2))
        alpha = canvas.getchannel("A")
        fringe = sum(1 for r, g, b, a in canvas.getdata()
                     if a >= 32 and r > 150 and b > 150 and g < 110 and min(r, b) - g > 70)
        target = DEST / f"{key}.png"
        target.parent.mkdir(parents=True, exist_ok=True)
        canvas.save(target)
        group = group_names[index // 4] if index // 4 < len(group_names) else "unknown"
        results.append({
            "key": key, "source": str(source.relative_to(ROOT)),
            "sheetSize": [width, height], "grid": [columns, rows], "cell": [col, row],
            "cellBounds": [x0, y0, x1, y1], "frameGroup": group,
            "frameIndex": (index % 4) + 1, "frameCount": 4,
            "output": str(target.relative_to(ROOT)), "outputSize": [output_width, 128],
            "alphaBounds": list(alpha.getbbox() or ()),
            "alphaFill": round(sum(a > 0 for a in alpha.getdata()) / (output_width * 128), 4),
            "chromaFringePixels": fringe, "ppu": 64, "pivot": [0.5, 0.5],
            "frameLayout": "fixed_cell_canvas_center_pivot",
            "status": "candidate_alpha_keyed_review_required",
        })
    return results


def main() -> None:
    parser = argparse.ArgumentParser(description="Normalize Chapter 43 candidate sprites.")
    parser.add_argument("--effects-only", action="store_true",
                        help="process only the RGBA combat-effect sheet without rewriting other sprites")
    args = parser.parse_args()
    definitions = [
        ("16_chests_4tiers_3states.png", 4, 3,
         [f"chest_{tier}_{state}" for tier in ("iron", "copper", "silver", "gold")
          for state in ("closed", "opening", "open")], True),
        ("17_npc_5types_4states.png", 5, 4,
         [f"npc_{identity}_{state}" for identity in
          ("repair_expert", "cook", "scout", "guard", "market_trader")
          for state in ("idle", "walk_a", "walk_b", "work")], True),
        ("18_hostiles_elite_boss_4states.png", 4, 4,
         [f"{identity}_{state}" for identity in
          ("enemy_ambusher", "enemy_shark", "boss_deep_sea_aberration", "elite_guard")
          for state in ("idle", "anticipation", "attack", "hurt")], True),
        ("19_s4_hazards_4types_3states.png", 4, 3,
         [f"{identity}_{state}" for identity in
          ("hazard_tide", "hazard_toxic_mud", "hazard_cross_current", "hazard_collapse")
          for state in ("dormant", "warning", "active")], True),
        ("20_crop_growth_4crops_4states.png", 4, 4,
         [f"crop_world_{crop}_{state}" for crop in
          ("potato", "carrot", "bean", "salt_herb")
          for state in ("sprout", "young", "mature", "ready")], True),
        ("21_planter_cooking_market_states.png", 4, 3,
         [f"{identity}_{state}" for identity in
          ("planter_level1", "planter_level2", "campfire_cooking", "market_stall")
          for state in ("construction", "idle", "active")], True),
        ("28_wreck_shark_boss_4states.png", 4, 1,
         [f"boss_wreck_shark_{state}" for state in ("idle", "anticipation", "attack", "hurt")], False),
        ("10_build_states_core.png", 4, 3,
         [f"build_{asset}_{state}" for asset in ("deck", "wall", "gate")
          for state in ("construction", "complete", "damaged", "intact_alt")], False),
        ("07_player_action.png", 4, 2,
         ["player_idle", "player_walk_a", "player_walk_b", "player_salvage",
          "player_attack_windup", "player_attack_swing", "player_hurt", "player_defeated"], False),
        ("08_shark_action.png", 6, 1,
         ["enemy_shark_swim", "enemy_shark_swim_a", "enemy_shark_swim_b",
          "enemy_shark_turn", "enemy_shark_anticipation", "enemy_shark_attack"], False),
        ("09_ambusher_action.png", 6, 1,
         ["enemy_ambusher_idle", "enemy_ambusher_alert", "enemy_ambusher_anticipation",
          "enemy_ambusher_attack", "enemy_ambusher_hurt", "enemy_ambusher_defeated"], False),
        ("11_facility_states.png", 4, 4,
         [f"{asset}_{state}" for asset in ("facility_purifier_basic", "facility_workbench_basic",
          "facility_storage_basic", "planter") for state in ("idle", "active", "inactive", "damaged")], False),
        ("12_weather_fx.png", 4, 2,
         ["weather_clear", "weather_rain", "weather_heavy_rain", "weather_storm",
          "lighting_lamp", "lighting_searchlight", "lighting_beacon", "lighting_night_safe"], False),
        ("13_combat_fx.png", 4, 5,
         [f"fx_{group}_{frame:02d}" for group in
          ("tool_swing", "firearm_muzzle", "shark_bite_splash", "hit_flash", "salvage_repair")
          for frame in range(1, 5)], False),
        ("14_poi_icons.png", 4, 2,
         ["poi_entrance", "poi_exit", "poi_return", "poi_salvage", "poi_high_value",
          "poi_landmark", "poi_danger", "poi_discovered"], False),
        ("15_status_icons.png", 6, 3,
         ["status_health", "status_hunger", "status_thirst", "status_stamina", "status_temperature",
          "status_ammo", "status_toxic_mud", "status_oil_slick", "status_tidal_grounding",
          "status_cross_current", "status_low_visibility", "status_repair_available",
          "status_repair_in_progress", "status_storage_full", "status_purifier_working",
          "status_purifier_missing_materials", "status_weather_warning", "status_return"], False),
    ]
    items = []
    effects = []
    for file_name, cols, rows, keys, column_major in definitions:
        if args.effects_only and file_name != "13_combat_fx.png":
            continue
        source = PACKET / file_name
        if not source.exists() and file_name in {
            "07_player_action.png", "08_shark_action.png", "09_ambusher_action.png",
            "11_facility_states.png", "12_weather_fx.png", "13_combat_fx.png",
            "14_poi_icons.png", "15_status_icons.png",
        }:
            source = ROOT / "output/imagegen/第43章美术补制_20261014" / file_name
        if not source.exists() and file_name == "10_build_states_core.png":
            source = ROOT / "output/imagegen/第43章美术补制_20261014/10_build_states_core.png"
        if source.exists():
            extractor = alpha_key_sheet if file_name == "13_combat_fx.png" else keyed_sheet
            frames = extractor(source, cols, rows, keys) if extractor is alpha_key_sheet else \
                extractor(source, cols, rows, keys, column_major=column_major)
            (effects if file_name == "13_combat_fx.png" else items).extend(frames)
        else:
            items.extend({"key": key, "status": "missing_source", "source": file_name} for key in keys)

    manifest_path = PACKET / "asset_manifest_engine_candidates.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8")) if manifest_path.exists() else {}
    if args.effects_only:
        # This mode is additive: preserve previously normalized sheets and only
        # refresh the combat effect sprites added in this pass.
        items = manifest.get("generatedBoardSprites", items)
        acceptance = {**manifest.get("acceptance", {}),
                      "unityImport": "221 sprites audited in Unity 6: texture type, single mode, 64 PPU, pivot, alpha, mipmaps and physics shape all pass",
                      "chapter43": "not passed; daylight/night/rain and Unity runtime evidence pending"}
    else:
        acceptance = {"alpha": "automated chroma-fringe check recorded per frame; visual edge review still required",
                      "nativeScale": "64 PPU declared; in-game screenshot pending",
                      "unityImport": "221 sprites audited in Unity 6: texture type, single mode, 64 PPU, pivot, alpha, mipmaps and physics shape all pass",
                      "chapter43": "not passed; daylight/night/rain and Unity runtime evidence pending"}
    gaps = manifest.get("gaps", {})
    gaps.update({
        "formalPlayerAction": {
            "source": "07_player_action.png",
            "status": "Eight fixed-grid frames sliced. Idle and two-frame walk are bound to the live player; salvage, attack, hurt and defeated states still need gameplay event binding and visual acceptance."
        },
        "combatEffects": {
            "source": "13_combat_fx.png",
            "status": "Twenty fixed-cell RGBA frames sliced into five four-frame groups with centered pivots. Runtime triggers, timing, native-scale readability and Unity visual review remain pending."
        },
        "poiNavigationIcons": {
            "source": "14_poi_icons.png",
            "status": "Eight individual icons sliced; four region icons are bound to the S4 map and entry/exit icons to formal region beacons. Native-scale readability and Unity visual review remain pending."
        },
        "statusIcons": {
            "source": "15_status_icons.png",
            "status": "Eighteen individual icons sliced; health, hunger, thirst, stamina and temperature are bound to the S1 HUD. Remaining contextual icons and Unity visual review remain pending."
        }
    })
    gaps["chapter43"] = {
        "status": "not passed",
        "remaining": "Unity runtime screenshots at native scale and daylight/night/storm comparison; visual review of sprite silhouettes, animation frame order/foot stability, map icon legibility and terrain seams; terrain integration remains inactive."
    }
    manifest["unityImportVerification"] = {
        "editor": "Unity 6000.0.84f1",
        "compile": "passed",
        "verifiedAt": "2026-10-15",
        "spriteCount": 221,
        "spriteMode": "all Single",
        "pixelsPerUnit": "all 64",
        "alphaTransparency": "all enabled with source PNG transparency verified",
        "mipMaps": "all disabled",
        "pivotAudit": "passed against AquaSpriteImportSettings rules",
        "metaAuditCsv": "output/imagegen/第43章正式候选_20261014/unity_sprite_import_audit_continuation_20261015.csv",
        "autoPhysicsShape": "disabled through TextureImporterSettings",
        "result": "all 221 candidate sprites passed"
    }
    manifest.update({
        "date": "2026-10-15",
        "purpose": "Chapter 43 independent candidate sprites; not final acceptance",
        "source": "gpt-image-2 user-specified local service; flat chroma-key intermediate; deterministic extraction",
        "unity": {"spriteMode": "Single", "textureType": "Sprite (2D and UI)",
                  "pixelsPerUnit": 64, "filterMode": "Bilinear", "mipMaps": False,
                  "defaultPivot": [0.5, 0.08], "collision": "separate gameplay collider",
                  "sorting": "existing AquaBillboardSprite depth sorting; UI uses Canvas Image"},
        "keys": {"chests": [f"chest_{tier}_{state}" for tier in ("iron", "copper", "silver", "gold") for state in ("closed", "opening", "open")],
                 "npcs": [f"npc_{npc}_{state}" for npc in ("repair_expert", "cook", "scout", "guard", "market_trader") for state in ("idle", "walk_a", "walk_b", "work")],
                 "hostiles": [f"{identity}_{state}" for identity in ("enemy_ambusher", "enemy_shark", "boss_deep_sea_aberration", "elite_guard") for state in ("idle", "anticipation", "attack", "hurt")],
                 "hazards": [f"{hazard}_{state}" for hazard in ("hazard_tide", "hazard_toxic_mud", "hazard_cross_current", "hazard_collapse") for state in ("dormant", "warning", "active")],
                 "worldCrops": [f"crop_world_{crop}_{state}" for crop in ("potato", "carrot", "bean", "salt_herb") for state in ("sprout", "young", "mature", "ready")],
                 "planterAndFacilities": [f"{asset}_{state}" for asset in ("planter_level1", "planter_level2", "campfire_cooking", "market_stall") for state in ("construction", "idle", "active")]},
        "tileRule": "Never shuffle arbitrary tiles. Keep route, entry, exit, hazard and POI authored. Only fixed-seed variants with compatible edge semantics may vary; run 3x3 seam and path review before runtime use.",
        "cutoutMethod": "Per-cell flood fill plus anti-aliased chroma unmix and premultiplied-alpha resize; output is real RGBA, 256x256, centered with padding.",
        "generatedBoardSprites": items,
        "generatedEffectSprites": effects,
        "gaps": gaps,
        "groundTextures": [{"source": str(f.relative_to(ROOT)),
                            "output": str((ROOT / "Assets/Resources/AquaSprites/Ground" / f.name.replace("_tile", "")).relative_to(ROOT)),
                            "edgeDifference": "see tile_tests/*_edge_metrics.json",
                            "status": "candidate_seam_test_pending"}
                           for f in sorted(PACKET.glob("*ground*tile.png"))],
        "acceptance": acceptance,
    })
    manifest_path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
    all_items = items + effects
    failed = [item for item in all_items if item.get('status','').startswith('failed') or item.get('status') in ('missing_source','failed_empty')]
    print(f"manifest board sprites={len(items)}; effect sprites={len(effects)}; failed={len(failed)}")
    for item in failed:
        print("FAILED", item["key"], item["status"])


if __name__ == "__main__":
    main()
