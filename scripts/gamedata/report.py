"""将干员原表、卡池与产品目录的实际变化写进更新报告。"""
import html
import json
import re
import unicodedata

from generate import index
from source import read


def show(value):
    text = value if isinstance(value, str) else json.dumps(value, ensure_ascii=False, separators=(",", ":"))
    return html.escape(text).replace("|", "&#124;").replace("\n", "<br>")


def changes(old, new, path=""):
    if old == new:
        return
    if isinstance(old, dict) and isinstance(new, dict):
        for key in dict.fromkeys([*old, *new]):
            name = f"{path}.{key}".lstrip(".")
            if key not in old or key not in new:
                yield name, old.get(key, "（无此字段）"), new.get(key, "（无此字段）")
            else:
                yield from changes(old[key], new[key], name)
    elif isinstance(old, list) and isinstance(new, list) and len(old) == len(new):
        for i, (a, b) in enumerate(zip(old, new)):
            label = a.get("key", i) if isinstance(a, dict) else i
            yield from changes(a, b, f"{path}[{label}]")
    else:
        yield path, old, new


def snapshot(t, cid):
    chars = t.table("character_table")
    if cid not in chars:
        return {}
    shop = t.shops.get(cid, {})
    char = t.table("char_patch_table")["patchChars"][shop["tmplId"]] if shop.get("tmplId") else chars[cid]
    skills = {s["skillId"]: t.table("skill_table")[s["skillId"]] for s in char.get("skills") or []}
    ranges = {p["rangeId"] for p in char["phases"]}
    ranges.update(level["rangeId"] for skill in skills.values() for level in skill["levels"])
    states = {key: t.season["charChessDataDict"][shop[field]] for key, field in
              (("普通", "chessId"), ("精锐", "goldenChessId")) if shop.get(field) in t.season["charChessDataDict"]}
    bonuses = {g: t.season["garrisonDataDict"][g] for c in states.values() for g in c["garrisonIds"]}
    tier = shop.get("chessLevel")
    prices = t.season["shopCharChessInfoData"].get(str(tier), [])
    costs = {"精锐" if p["isGolden"] else "普通": {"购买": p["purchasePrice"], "出售": p["chessSoldPrice"]} for p in prices}
    skins = {k: s["displaySkin"]["skinName"] for k, s in t.table("skin_table")["charSkins"].items() if s["charId"] == cid}
    return {"阶数": tier, "费用": costs, "皮肤": skins, "职业": char["profession"], "分支": char["subProfessionId"],
            "商店": shop, "棋子": states, "卫戍效果": bonuses, "技能": skills, "天赋": char["talents"],
            "部署位置": char["position"], "属性与阻挡": char["phases"], "潜能": char.get("potentialRanks"),
            "攻击范围": {r: t.table("range_table").get(r) for r in sorted(r for r in ranges if r)}}


def notes(node):
    if isinstance(node, dict):
        for key, value in node.items():
            if key == "notes":
                yield from value
            else:
                yield from notes(value)
    if isinstance(node, list):
        for v in node:
            yield from notes(v)


def pool_row(t, cid):
    if cid not in t.pool:
        return "—"
    tier = t.pool[cid]["chessLevel"]
    prices = t.season["shopCharChessInfoData"][str(tier)]
    price = next(p["purchasePrice"] for p in prices if not p["isGolden"])
    return f"{tier} 阶 / {price} 费"


def operator_report(base, data, old, new):
    extra = read(data / "codex_extra.json")["operators"]
    ids = {v["charId"]: k for k, v in extra.items()}
    chars = new.table("character_table")
    calibration = read(data / "operator_output_calibration.json")["entries"]
    overrides = read(data / "chess_skill_overrides.json")["skills"]
    profiles = read(data / "operator_profiles.json")["operators"]
    model = read(data / "models/garrison-sp3/catalog.json")
    known = {op.get("charId") for op in model["operators"]}
    decision_ids = {p.name: set(re.findall(r"char_[a-zA-Z0-9_]+", p.read_text(encoding="utf-8")))
                    for p in (data / "decision").glob("*.json")}
    previous_profiles = read(base / "data/operator_profiles.json")["operators"]
    source_files = [(p, p.read_text(encoding="utf-8-sig").splitlines())
                    for p in (base / "src/ASPAssistant.Core/Placement").rglob("*.cs")]
    pool, sections = [], []
    for cid in sorted(old.pool.keys() | new.pool.keys() | ids.keys()):
        name = ids.get(cid) or chars.get(cid, old.table("character_table").get(cid, {})).get("name", cid)
        a, b = pool_row(old, cid), pool_row(new, cid)
        if a != b:
            kind = "进池" if a == "—" else "出池" if b == "—" else "阶数或费用变化"
            pool.append(f"| {name} | {cid} | {kind} | {a} | {b} |")
        diffs = list(changes(snapshot(old, cid), snapshot(new, cid)))
        if name in previous_profiles and name in profiles:
            for field in ("profession", "subProfession", "blockCount", "normalRange", "eliteRange", "normalSkill", "eliteSkill"):
                diffs.extend(changes(previous_profiles[name].get(field), profiles[name].get(field), "生成资料." + field))
        if not diffs and a == b:
            continue
        sections += [f"### {name}（{cid}）", ""]
        groups = {}
        for field, prev, value in diffs:
            if isinstance(prev, str) and isinstance(value, str):
                strip = lambda s: "".join(c for c in s if not c.isspace() and not unicodedata.category(c).startswith("P"))
                group = "仅标点或空白" if strip(prev) == strip(value) else "文字与编号"
            else:
                group = "数值与结构"
            groups.setdefault(group, []).append(f"- {show(field)}　{show(prev)} → {show(value)}")
        for group, rows in groups.items():
            sections += [f"**{group}**", "", *rows, ""]
        if a == b and all(field.startswith("皮肤.") for field, _, _ in diffs):
            sections += ["**素材复核**", "", "- 核对新增皮肤的界面头像与识别模板，详见下方素材清单。", ""]
            continue
        hits = [f"{p.name}:{i}" for p, lines in source_files for i, line in enumerate(lines, 1)
                if name in line or cid in line]
        unsupported = list(dict.fromkeys(notes(profiles.get(name, {}))))
        referenced = [file for file, referenced_ids in decision_ids.items() if cid in referenced_ids]
        sections += ["**人工复核**", "",
                     f"- data/decision/ 显式引用编号的模型：{'、'.join(referenced) or '未检出'}。",
                     f"- talent_effects.py 未解析分句：{'、'.join(map(show, unsupported)) or '无'}",
                     f"- chess_skill_overrides.json：{overrides.get(name, '未覆盖，核对游戏实际技能')}；"
                     f"operator_output_calibration.json：{'已有校准，重核' if name in calibration else '无校准'}。",
                     "- 核对 build_combat_effects.py 生成的装备与策略效果是否仍适用于该干员。",
                     f"- 站位专属规则：{'、'.join(hits) or '未检索到姓名或编号'}。",
                     f"- 交 garrison-rl 作者复估 data/decision/ 与 data/models/；商店模型"
                     f"{'收录该编号，估值需复核' if cid in known else '未收录该编号'}。", ""]
    return ["## 卡池进出与阶数", "", "| 干员 | 编号 | 变动 | 原来 | 现在 |", "|---|---|---|---|---|",
            *(pool or ["| — | — | 无变化 | — | — |"]), "", "## 干员效果", "", *(sections or ["无变化。", ""])]


def catalogs(data):
    result = {}
    for title, file, group, key in [("干员", "operators", "operators", "name"), ("盟约", "covenants", "covenants", "name"),
                                    ("装备", "equipment", "equipment", "name"), ("策略", "strategies", "strategies", "id"),
                                    ("首领", "bosses", "bosses", "enemyId"), ("地图", "garrison_maps", "maps", "id"),
                                    ("敌人", "enemies", None, "id"), ("悬赏", "bounties", None, "id"),
                                    ("原型", "prototypes", "prototypes", "charId")]:
        doc = read(data / (file + ".json"))
        result[title] = index(doc[group] if group else doc, key)
    return result


def catalog_report(original, updated, old, new):
    left, right = catalogs(original), catalogs(updated)
    # 棋盘格由实际截图标定；未标定的新地图也必须出现在报告里。
    for side, tables in ((left, old), (right, new)):
        side["地图"] = {k: v for k, v in side["地图"].items() if tables.act + "_" + k in tables.season["stageDatasDict"]}
        for stage, obj in tables.season["stageDatasDict"].items():
            side["地图"].setdefault(stage.removeprefix(tables.act + "_"), {}).update({"stage": obj})
        for bond in tables.season["bondInfoDict"].values():
            entry = side["盟约"].setdefault(bond["name"], {})
            entry["赛季参数"] = bond
            effect = bond["effectId"]
            entry["效果数值"] = tables.season["effectBuffInfoDataDict"].get(effect)
            entry["效果描述参数"] = tables.season["effectDescParamDataDict"].get(effect)
        extra = read((original if side is left else updated) / "codex_extra.json")
        for enemy_id, row in side["首领"].items():
            row["血量"] = extra["bosses"].get(enemy_id)
        for slot in read((original if side is left else updated) / "prototypes.json")["slots"]:
            name = slot["name"]
            side["原型"]["卡位/" + name] = slot
    lines = ["## 目录差异", ""]
    for category, rows in right.items():
        prev = left[category]
        lines += [f"### {category}", ""]
        count = 0
        for k in dict.fromkeys([*prev, *rows]):
            a, b = prev.get(k), rows.get(k)
            if a == b:
                continue
            count += 1
            row = b or a
            label = row.get("name", str(k))
            if a is None or b is None:
                fields = {f: row[f] for f in ("tier", "id", "charId", "bondType", "activateCount", "kind", "stage") if f in row}
                lines.append(f"- {'新增' if b else '删除'} {show(label)}（{show(k)}） {show(fields)}")
            else:
                for field, x, y in changes(a, b):
                    lines.append(f"- 修改 {show(label)}（{show(k)}） {show(field)}　{show(x)} → {show(y)}")
        lines += ([] if count else ["无变化。"]) + [""]
    return lines
