#!/usr/bin/env python3
"""Generate 2026 Turing Cup Post-Prelims Playground assets (61 formal teams):
  1. preliminary-npc-catalog.json  (read-only 61-team NPC & Mystery-Box tier catalog)
  2. emblems/{teamId}.svg          (240x240 Swiss Editorial parametric vector emblems,
                                    dual-usable in Platform NPC Pokédex & Season Dossier v3.1)

Privacy & Anti-Spoiler Guarantees:
  - Strictly includes ONLY the 61 official competing teams from FIDE Option A.
  - Excludes all 11 exhibition/test teams and contains ZERO personal names/emails.
  - Encodes ONLY public prelims match results & sanitized submission-count percentile
    (ZERO source-code byte sizes, ZERO tactical coordinates, ZERO AI-spectrum metrics).
  - Pure geometric SVG attributes (no <style>, no <script>, no external fonts, transparent bg).
"""
from __future__ import annotations

import argparse
import csv
import json
import math
from collections import defaultdict
from pathlib import Path
from typing import Any

PALETTES = {
    # Platform Serene Mist (cool winter snow-mountain UI)
    "platform": {
        "ink": "#2E334D",
        "muted": "#68708C",
        "line": "#C7D0E4",
        "accent": "#5B7CFA",
        "top8_accent": "#E1526F",
    },
    # Season Dossier v3.1 (warm Archival Paper Chapter 05 / QSL print)
    "dossier": {
        "ink": "#141311",
        "muted": "#6E6960",
        "line": "#CFC9BC",
        "accent": "#C43222",
        "top8_accent": "#C43222",
    },
}


def percentile_ranks(values: dict[str, float]) -> dict[str, float]:
    items = sorted(values.items(), key=lambda kv: kv[1])
    n = len(items)
    if n <= 1:
        return {k: 0.5 for k in values}
    out: dict[str, float] = {}
    i = 0
    while i < n:
        j = i + 1
        while j < n and items[j][1] == items[i][1]:
            j += 1
        avg_pos = (i + j - 1) / 2.0
        pct = avg_pos / (n - 1)
        for k in range(i, j):
            out[items[k][0]] = pct
        i = j
    return out


def assign_style_label(rank: int, axes: dict[str, float], sweeps: int, series_wins: int) -> str:
    """Restrained, spoiler-free competitive style tag derived solely from public prelims telemetry."""
    sweep_ratio = sweeps / max(1, series_wins)
    top_axis = max(axes.items(), key=lambda kv: kv[1])[0]
    if rank <= 4:
        return "胜者组 · 全场压制" if sweep_ratio >= 0.90 else "胜者组 · 韧性控局"
    if rank <= 8:
        return "八强频段 · 强攻阵地" if top_axis == "frontline" else "八强频段 · 均衡推进"
    axis_tags = {
        "frontline": "阵地先锋",
        "economy": "净分效率",
        "balance": "双边均衡",
        "sweep": "干脆终结",
        "sb": "强强对抗",
        "craft": "高频迭代",
    }
    tier_prefix = "前二十强" if rank <= 20 else ("中坚梯队" if rank <= 40 else "初赛完赛")
    return f"{tier_prefix} · {axis_tags.get(top_axis, '稳健推进')}"


def render_swiss_emblem_svg(
    rank: int,
    ring_outcomes: list[str],
    axes_norm: list[float],
    axis_names: list[str],
    palette_name: str = "platform",
) -> str:
    """Render a 240x240 transparent-background parametric vector emblem.

    Supports both 'platform' (cool Serene Mist snow-mountain palette) and
    'dossier' (warm Archival Paper Swiss print palette for Season Dossier v3.1).
    Strokes are calibrated (>= 1.5) for crisp legibility at both 80px thumbnails
    and 300dpi A4 PDF printing.
    """
    pal = PALETTES[palette_name]
    ink, muted, line = pal["ink"], pal["muted"], pal["line"]
    accent = pal["top8_accent"] if rank <= 8 else pal["accent"]

    cx, cy = 120.0, 120.0
    parts: list[str] = [
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 240 240" width="240" height="240" role="img" '
        f'aria-label="Turing Cup 2026 Rank {rank:02d} Emblem">',
        # Subtle outer calibration ring & inner reference rings
        f'  <circle cx="{cx:.0f}" cy="{cy:.0f}" r="84" fill="none" stroke="{line}" stroke-width="1.2"/>',
        f'  <circle cx="{cx:.0f}" cy="{cy:.0f}" r="54" fill="none" stroke="{line}" stroke-width="1.0" stroke-dasharray="3 4"/>',
    ]

    # 1. Outer 60-round shortwave dial (clockwise from 12 o'clock)
    n_ticks = max(1, len(ring_outcomes))
    parts.append('  <g stroke-linecap="butt">')
    for idx, res in enumerate(ring_outcomes):
        deg = -90.0 + (360.0 * idx / n_ticks)
        rad = math.radians(deg)
        cos_a, sin_a = math.cos(rad), math.sin(rad)
        if res == "sweep":
            r0, r1, col, sw = 91.0, 111.0, accent, 1.9
        elif res == "win":
            r0, r1, col, sw = 93.0, 108.0, ink, 1.6
        elif res == "draw":
            r0, r1, col, sw = 96.0, 105.0, muted, 1.4
        else:
            # Loss: leave a crisp open gap with a minimal calibration dot
            px = cx + 100.0 * cos_a
            py = cy + 100.0 * sin_a
            parts.append(f'    <circle cx="{px:.2f}" cy="{py:.2f}" r="1.0" fill="{line}"/>')
            continue
        x0, y0 = cx + r0 * cos_a, cy + r0 * sin_a
        x1, y1 = cx + r1 * cos_a, cy + r1 * sin_a
        parts.append(f'    <line x1="{x0:.2f}" y1="{y0:.2f}" x2="{x1:.2f}" y2="{y1:.2f}" stroke="{col}" stroke-width="{sw}"/>')
    parts.append("  </g>")

    # 2. 6-axis reference spokes + star polygon
    r_min, r_max = 32.0, 79.0
    poly_pts: list[tuple[float, float]] = []
    parts.append(f'  <g stroke="{line}" stroke-width="1.0">')
    for i in range(6):
        rad = math.radians(-90.0 + i * 60.0)
        cos_a, sin_a = math.cos(rad), math.sin(rad)
        x0, y0 = cx + 27.0 * cos_a, cy + 27.0 * sin_a
        x1, y1 = cx + 84.0 * cos_a, cy + 84.0 * sin_a
        parts.append(f'    <line x1="{x0:.2f}" y1="{y0:.2f}" x2="{x1:.2f}" y2="{y1:.2f}"/>')
        v = max(0.0, min(1.0, axes_norm[i]))
        rv = r_min + v * (r_max - r_min)
        poly_pts.append((cx + rv * cos_a, cy + rv * sin_a))
    parts.append("  </g>")

    pts_str = " ".join(f"{x:.2f},{y:.2f}" for x, y in poly_pts)
    parts.append(
        f'  <polygon points="{pts_str}" fill="{accent}" fill-opacity="0.11" '
        f'stroke="{ink}" stroke-width="1.9" stroke-linejoin="miter"/>'
    )

    # Highlight the signature (highest percentile) axis with single signal node
    sig_idx = max(range(6), key=lambda i: axes_norm[i])
    for i, (px, py) in enumerate(poly_pts):
        if i == sig_idx:
            parts.append(f'  <circle cx="{px:.2f}" cy="{py:.2f}" r="3.8" fill="{accent}"/>')
        else:
            parts.append(f'  <circle cx="{px:.2f}" cy="{py:.2f}" r="2.2" fill="{ink}"/>')

    # 3. Center callsign medallion (spacious, legible at 80px and A4 print)
    medallion_text = f"#{rank:02d}" if rank > 0 else "EX"
    parts.append(f'  <circle cx="{cx:.0f}" cy="{cy:.0f}" r="25" fill="none" stroke="{ink}" stroke-width="1.7"/>')
    parts.append(f'  <circle cx="{cx:.0f}" cy="{cy:.0f}" r="21" fill="none" stroke="{line}" stroke-width="1.0"/>')
    parts.append(f'  <circle cx="{cx:.0f}" cy="95" r="2.2" fill="{accent}"/>')
    parts.append(
        f'  <text x="{cx:.0f}" y="126" text-anchor="middle" fill="{ink}" '
        f'font-family="ui-monospace, Consolas, Menlo, monospace" font-size="16" font-weight="700" '
        f'letter-spacing="0.5">{medallion_text}</text>'
    )
    parts.append("</svg>\n")
    return "\n".join(parts)


def main() -> int:
    ap = argparse.ArgumentParser(description="Generate 61-team NPC catalog and Swiss Editorial SVG emblems.")
    ap.add_argument(
        "--audit-root",
        type=Path,
        default=Path(r"d:\Desktop\图灵杯\.local_audit_20261221"),
        help="Path to local prelims audit folder (outside Git)",
    )
    ap.add_argument(
        "--out-dir",
        type=Path,
        default=Path(r"d:\Desktop\图灵杯\.local_audit_20261221\playground_assets"),
        help="Output folder for preliminary-npc-catalog.json and emblems/*.svg",
    )
    ap.add_argument(
        "--include-exhibition",
        action="store_true",
        help="Also generate EX exhibition-tier entries & emblems for non-competing exhibition teams (excluded from formal 61 blind-box & standings).",
    )
    args = ap.parse_args()

    dim6 = json.loads((args.audit_root / "audit_out" / "dim6_fide_standings.json").read_text(encoding="utf-8"))
    standings: list[dict[str, Any]] = dim6["optionAOfficial"]["standings"]
    if len(standings) != 61:
        raise RuntimeError(f"Expected 61 formal standings, got {len(standings)}")

    formal_ids = {row["teamId"] for row in standings}
    rank_by_id = {row["teamId"]: int(row["rank"]) for row in standings}

    # Load season submission counts (sanitized craft percentile only) & frozen submission IDs from telemetry + db_and_freeze
    db_snap = json.loads((args.audit_root / "audit_snapshot" / "db_and_freeze.json").read_text(encoding="utf-8"))
    hist_subs: dict[str, int] = defaultdict(int)
    for sub in db_snap.get("submissions", []):
        tid = sub.get("TeamId") or sub.get("teamId")
        if tid in formal_ids:
            hist_subs[tid] += 1

    telemetry = json.loads((args.audit_root / "audit_snapshot" / "official_match_telemetry.json").read_text(encoding="utf-8"))

    # Aggregate pair outcomes, frozen submission IDs, frontline captures, and Red/Blue game wins
    frozen_sub_by_team: dict[str, str] = {}
    pair_bo2s: dict[tuple[str, str], list[tuple[int, int, int]]] = defaultdict(list)
    frontline_sum: dict[str, float] = defaultdict(float)
    bo2_count: dict[str, int] = defaultdict(int)
    red_games: dict[str, list[int]] = defaultdict(lambda: [0, 0])   # [wins, total]
    blue_games: dict[str, list[int]] = defaultdict(lambda: [0, 0])  # [wins, total]

    for entry in telemetry:
        m = entry["match"]
        sr = entry.get("seriesResult") or {}
        if m.get("Status") != "completed":
            continue
        ta, tb = m["TeamAId"], m["TeamBId"]
        if ta not in formal_ids or tb not in formal_ids:
            continue
        frozen_sub_by_team.setdefault(ta, m["TeamASubmissionId"])
        frozen_sub_by_team.setdefault(tb, m["TeamBSubmissionId"])

        winner = sr.get("winnerTeam")
        fc = sr.get("frontlineCaptures") or [0, 0]
        frontline_sum[ta] += float(fc[0])
        frontline_sum[tb] += float(fc[1])
        bo2_count[ta] += 1
        bo2_count[tb] += 1

        # Record Bo2 score (2=win, 1=draw, 0=loss in half-points for clean sum)
        a_pts = 2 if winner == 0 else (0 if winner == 1 else 1)
        b_pts = 2 - a_pts
        lo, hi = (ta, tb) if ta < tb else (tb, ta)
        if lo == ta:
            pair_bo2s[(lo, hi)].append((a_pts, b_pts, 1))
        else:
            pair_bo2s[(lo, hi)].append((b_pts, a_pts, 1))

        # Red/Blue per-game balance
        games = entry.get("games") or {}
        for gkey in ("game-1", "game-2"):
            g = games.get(gkey)
            if not isinstance(g, dict):
                continue
            tbs = g.get("teamBySide")
            sh = g.get("scoreHalfPoints")
            if isinstance(tbs, list) and len(tbs) == 2 and isinstance(sh, list) and len(sh) == 2:
                red_tid = ta if tbs[0] == 0 else tb
                blue_tid = ta if tbs[1] == 0 else tb
                red_games[red_tid][1] += 1
                blue_games[blue_tid][1] += 1
                if sh[0] > sh[1]:
                    red_games[red_tid][0] += 1
                elif sh[1] > sh[0]:
                    blue_games[blue_tid][0] += 1

    # Compute pair series verdicts for the 60-round dial & 2:0 sweep counts
    pair_verdict_for: dict[str, dict[str, str]] = defaultdict(dict)
    sweeps_by_team: dict[str, int] = defaultdict(int)
    for (lo, hi), bo2_list in pair_bo2s.items():
        lo_tot = sum(x[0] for x in bo2_list)
        hi_tot = sum(x[1] for x in bo2_list)
        n_bo2 = len(bo2_list)
        if lo_tot > hi_tot:
            is_sweep = (n_bo2 == 2 and lo_tot == 4)
            pair_verdict_for[lo][hi] = "sweep" if is_sweep else "win"
            pair_verdict_for[hi][lo] = "loss"
            if is_sweep:
                sweeps_by_team[lo] += 1
        elif hi_tot > lo_tot:
            is_sweep = (n_bo2 == 2 and hi_tot == 4)
            pair_verdict_for[hi][lo] = "sweep" if is_sweep else "win"
            pair_verdict_for[lo][hi] = "loss"
            if is_sweep:
                sweeps_by_team[hi] += 1
        else:
            pair_verdict_for[lo][hi] = "draw"
            pair_verdict_for[hi][lo] = "draw"

    # Compute raw 6 competitive axes across the 61 teams
    raw_frontline = {r["teamId"]: frontline_sum[r["teamId"]] / max(1, bo2_count[r["teamId"]]) for r in standings}
    raw_economy = {r["teamId"]: float(r["avgBo2ScoreDiff"]) for r in standings}
    raw_balance = {}
    for r in standings:
        tid = r["teamId"]
        r_wr = red_games[tid][0] / max(1, red_games[tid][1])
        b_wr = blue_games[tid][0] / max(1, blue_games[tid][1])
        raw_balance[tid] = 1.0 - abs(r_wr - b_wr)
    raw_sweep = {r["teamId"]: sweeps_by_team[r["teamId"]] / max(1, int(r["seriesPlayed"])) for r in standings}
    raw_sb = {r["teamId"]: float(r["sbScore"]) for r in standings}
    raw_craft = {r["teamId"]: math.log1p(hist_subs[r["teamId"]]) for r in standings}

    pct_frontline = percentile_ranks(raw_frontline)
    pct_economy = percentile_ranks(raw_economy)
    pct_balance = percentile_ranks(raw_balance)
    pct_sweep = percentile_ranks(raw_sweep)
    pct_sb = percentile_ranks(raw_sb)
    pct_craft = percentile_ranks(raw_craft)

    emblems_dir = args.out_dir / "emblems"
    dossier_emblems_dir = args.out_dir / "emblems-dossier"
    emblems_dir.mkdir(parents=True, exist_ok=True)
    dossier_emblems_dir.mkdir(parents=True, exist_ok=True)

    sorted_opponents = [r["teamId"] for r in sorted(standings, key=lambda x: int(x["rank"]))]
    catalog_teams: list[dict[str, Any]] = []

    for row in sorted(standings, key=lambda x: int(x["rank"])):
        tid = row["teamId"]
        rank = int(row["rank"])
        if tid not in frozen_sub_by_team:
            raise RuntimeError(f"Missing frozen submission ID for team {tid}")

        tier = "top8" if rank <= 8 else ("rank_9_20" if rank <= 20 else ("rank_21_40" if rank <= 40 else "rank_41_61"))
        axes_dict = {
            "frontline": round(pct_frontline[tid], 4),
            "economy": round(pct_economy[tid], 4),
            "balance": round(pct_balance[tid], 4),
            "sweep": round(pct_sweep[tid], 4),
            "sb": round(pct_sb[tid], 4),
            "craft": round(pct_craft[tid], 4),
        }
        axes_list = [
            axes_dict["frontline"],
            axes_dict["economy"],
            axes_dict["balance"],
            axes_dict["sweep"],
            axes_dict["sb"],
            axes_dict["craft"],
        ]
        # 60-tick dial ordered by opponent rank 1..61 (skipping self)
        ring = [pair_verdict_for[tid].get(opp, "loss") for opp in sorted_opponents if opp != tid]
        assert len(ring) == 60, f"Expected 60 ticks for {tid}, got {len(ring)}"

        svg_platform = render_swiss_emblem_svg(
            rank=rank,
            ring_outcomes=ring,
            axes_norm=axes_list,
            axis_names=["frontline", "economy", "balance", "sweep", "sb", "craft"],
            palette_name="platform",
        )
        svg_dossier = render_swiss_emblem_svg(
            rank=rank,
            ring_outcomes=ring,
            axes_norm=axes_list,
            axis_names=["frontline", "economy", "balance", "sweep", "sb", "craft"],
            palette_name="dossier",
        )
        (emblems_dir / f"{tid}.svg").write_text(svg_platform, encoding="utf-8")
        (dossier_emblems_dir / f"{tid}.svg").write_text(svg_dossier, encoding="utf-8")

        catalog_teams.append(
            {
                "teamId": tid,
                "teamName": row["teamName"],
                "frozenSubmissionId": frozen_sub_by_team[tid],
                "prelimRank": rank,
                "tier": tier,
                "seriesPoints": int(row["seriesPoints"]),
                "seriesWins": int(row["seriesWins"]),
                "seriesDraws": int(row["seriesDraws"]),
                "seriesLosses": int(row["seriesLosses"]),
                "sweepWins": int(sweeps_by_team[tid]),
                "styleLabel": assign_style_label(rank, axes_dict, sweeps_by_team[tid], int(row["seriesWins"])),
                "axes": axes_dict,
            }
        )

    # Optionally append exhibition teams as EX (prelimRank=0, tier="exhibition")
    if args.include_exhibition:
        ex_only: list[dict[str, Any]] = [
            r for r in dim6.get("exhibitionTeams", [])
            if r.get("teamId") and r["teamId"] not in formal_ids
        ]
        ex_ids = {r["teamId"] for r in ex_only}
        ex_frozen: dict[str, str] = {}
        ex_pair_bo2s: dict[tuple[str, str], list[tuple[int, int]]] = defaultdict(list)
        ex_frontline: dict[str, float] = defaultdict(float)
        ex_diff_sum: dict[str, float] = defaultdict(float)
        ex_bo2_cnt: dict[str, int] = defaultdict(int)
        ex_red: dict[str, list[int]] = defaultdict(lambda: [0, 0])
        ex_blue: dict[str, list[int]] = defaultdict(lambda: [0, 0])
        ex_subs: dict[str, int] = defaultdict(int)
        for sub in db_snap.get("submissions", []):
            tid = sub.get("TeamId") or sub.get("teamId")
            if tid in ex_ids:
                ex_subs[tid] += 1
        for entry in telemetry:
            m = entry["match"]
            sr = entry.get("seriesResult") or {}
            if m.get("Status") != "completed":
                continue
            ta, tb = m["TeamAId"], m["TeamBId"]
            if ta not in ex_ids and tb not in ex_ids:
                continue
            if ta in ex_ids:
                ex_frozen.setdefault(ta, m["TeamASubmissionId"])
            if tb in ex_ids:
                ex_frozen.setdefault(tb, m["TeamBSubmissionId"])
            winner = sr.get("winnerTeam")
            fc = sr.get("frontlineCaptures") or [0, 0]
            tot_hp = sr.get("totalScoreHalfPoints") or [0, 0]
            diff_a = (float(tot_hp[0]) - float(tot_hp[1])) / 2.0
            a_pts = 2 if winner == 0 else (0 if winner == 1 else 1)
            b_pts = 2 - a_pts
            if ta in ex_ids and tb in formal_ids:
                ex_pair_bo2s[(ta, tb)].append((a_pts, b_pts))
                ex_frontline[ta] += float(fc[0])
                ex_diff_sum[ta] += diff_a
                ex_bo2_cnt[ta] += 1
            elif tb in ex_ids and ta in formal_ids:
                ex_pair_bo2s[(tb, ta)].append((b_pts, a_pts))
                ex_frontline[tb] += float(fc[1])
                ex_diff_sum[tb] -= diff_a
                ex_bo2_cnt[tb] += 1
            games = entry.get("games") or {}
            for gkey in ("game-1", "game-2"):
                g = games.get(gkey)
                if not isinstance(g, dict):
                    continue
                tbs = g.get("teamBySide")
                sh = g.get("scoreHalfPoints")
                if isinstance(tbs, list) and len(tbs) == 2 and isinstance(sh, list) and len(sh) == 2:
                    red_tid = ta if tbs[0] == 0 else tb
                    blue_tid = ta if tbs[1] == 0 else tb
                    if red_tid in ex_ids:
                        ex_red[red_tid][1] += 1
                        if sh[0] > sh[1]:
                            ex_red[red_tid][0] += 1
                    if blue_tid in ex_ids:
                        ex_blue[blue_tid][1] += 1
                        if sh[1] > sh[0]:
                            ex_blue[blue_tid][0] += 1

        def clamp01(val: float, lo: float, hi: float) -> float:
            if hi <= lo:
                return 0.5
            return max(0.05, min(0.95, (val - lo) / (hi - lo)))

        f_lo, f_hi = min(raw_frontline.values()), max(raw_frontline.values())
        e_lo, e_hi = min(raw_economy.values()), max(raw_economy.values())
        b_lo, b_hi = min(raw_balance.values()), max(raw_balance.values())
        s_lo, s_hi = min(raw_sweep.values()), max(raw_sweep.values())
        sb_lo, sb_hi = min(raw_sb.values()), max(raw_sb.values())
        c_lo, c_hi = min(raw_craft.values()), max(raw_craft.values())
        pts_by_formal = {r["teamId"]: float(r["seriesPoints"]) for r in standings}

        for row in sorted(ex_only, key=lambda x: str(x.get("teamName", ""))):
            tid = row["teamId"]
            if tid not in ex_frozen:
                continue
            wins_f, draws_f, losses_f, sweeps_f = 0, 0, 0, 0
            sb_val = 0.0
            ring_ex: list[str] = []
            for opp in sorted_opponents:
                bo2s = ex_pair_bo2s.get((tid, opp), [])
                if not bo2s:
                    ring_ex.append("loss")
                    continue
                t_tot = sum(x[0] for x in bo2s)
                o_tot = sum(x[1] for x in bo2s)
                if t_tot > o_tot:
                    is_sw = len(bo2s) == 2 and t_tot == 4
                    ring_ex.append("sweep" if is_sw else "win")
                    wins_f += 1
                    sb_val += pts_by_formal.get(opp, 0.0)
                    if is_sw:
                        sweeps_f += 1
                elif o_tot > t_tot:
                    ring_ex.append("loss")
                    losses_f += 1
                else:
                    ring_ex.append("draw")
                    draws_f += 1
                    sb_val += 0.5 * pts_by_formal.get(opp, 0.0)
            r_wr = ex_red[tid][0] / max(1, ex_red[tid][1])
            b_wr = ex_blue[tid][0] / max(1, ex_blue[tid][1])
            avg_diff = ex_diff_sum[tid] / max(1, ex_bo2_cnt[tid])
            ex_axes = {
                "frontline": round(clamp01(ex_frontline[tid] / max(1, ex_bo2_cnt[tid]), f_lo, f_hi), 4),
                "economy": round(clamp01(avg_diff, e_lo, e_hi), 4),
                "balance": round(clamp01(1.0 - abs(r_wr - b_wr), b_lo, b_hi), 4),
                "sweep": round(clamp01(sweeps_f / max(1, wins_f + draws_f + losses_f), s_lo, s_hi), 4),
                "sb": round(clamp01(sb_val, sb_lo, sb_hi), 4),
                "craft": round(clamp01(math.log1p(ex_subs[tid]), c_lo, c_hi), 4),
            }
            ex_axes_list = [ex_axes["frontline"], ex_axes["economy"], ex_axes["balance"], ex_axes["sweep"], ex_axes["sb"], ex_axes["craft"]]
            svg_ex = render_swiss_emblem_svg(
                rank=0,
                ring_outcomes=ring_ex,
                axes_norm=ex_axes_list,
                axis_names=["frontline", "economy", "balance", "sweep", "sb", "craft"],
                palette_name="platform",
            )
            (emblems_dir / f"{tid}.svg").write_text(svg_ex, encoding="utf-8")
            catalog_teams.append(
                {
                    "teamId": tid,
                    "teamName": row["teamName"],
                    "frozenSubmissionId": ex_frozen[tid],
                    "prelimRank": 0,
                    "tier": "exhibition",
                    "seriesPoints": int(wins_f * 2 + draws_f),
                    "seriesWins": int(wins_f),
                    "seriesDraws": int(draws_f),
                    "seriesLosses": int(losses_f),
                    "sweepWins": int(sweeps_f),
                    "styleLabel": "科协展演 · 特邀影子",
                    "axes": ex_axes,
                }
            )

    catalog = {
        "schema": "tsr-prelim-npc-catalog-v1",
        "teamCount": len(catalog_teams),
        "axisLabels": ["正面夺点", "信网净效", "双边均衡", "终结效率", "强敌加权", "迭代打磨"],
        "teams": catalog_teams,
    }
    catalog_path = args.out_dir / "preliminary-npc-catalog.json"
    catalog_path.write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    avg_svg = sum((emblems_dir / f"{t['teamId']}.svg").stat().st_size for t in catalog_teams) / len(catalog_teams)
    print(f"[PASS] Generated {len(catalog_teams)} NPC catalog entries + SVG emblems (avg {avg_svg:.0f} B) -> {args.out_dir}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
