"""列出游戏表无法替维护者作决定的本次变动。"""
from generate import index
from report import changes, show
from source import read


def review(data, old, new):
    model = read(data / "models/garrison-sp3/catalog.json")
    rows = []
    known_characters = {entry.get("charId") for entry in model["operators"]}
    names = {entry["charId"]: name for name, entry in read(data / "codex_extra.json")["operators"].items()}
    for cid in sorted(new.pool.keys() - old.pool.keys() - known_characters):
        rows.append(f"- 进池干员 {names.get(cid, cid)}（{cid}）：商店模型未收录角色编号，交 garrison-rl 作者核对。")
    for key, title, known in (
        ("charShopChessDatas", "棋子", {v["id"] for v in model["operators"]}),
        ("trapShopChessDatas", "装备", {v["id"] for v in model["items"]}),
        ("bondInfoDict", "盟约", {v["id"] for v in model["covenants"]}),
        ("stageDatasDict", "地图", set(model["maps"])),
        ("bossInfoDict", "首领", set(model["bosses"])),
        ("bandDataListDict", "策略", set(model["initialHp"])),
    ):
        added = new.season[key].keys() - old.season[key].keys()
        for ident in sorted(added - known):
            rows.append(f"- {title} {ident}：商店模型目录未收录，交 garrison-rl 作者核对。")

    for key in ("diyChessDict", "diyChessInfoDict"):
        for field, a, b in changes(old.season[key], new.season[key]):
            rows.append(f"- 自选干员名额 {field}：{show(a)} → {show(b)}；对照自选名单复核。")

    maps = index(read(data / "garrison_maps.json")["maps"], "id")
    for stage in new.season["stageDatasDict"]:
        if stage.removeprefix(new.act + "_") not in maps:
            rows.append(f"- 地图 {stage}：补 garrison_maps.json 的名称、格子和镜头标定。")

    categories = read(data / "equipment_categories.json")["categories"]
    for item in read(data / "equipment.json")["equipment"]:
        if item["name"] not in categories:
            rows.append(f"- {item['name']}：补 equipment_categories.json 的装备分类。")

    for bond_id, bond in new.season["bondInfoDict"].items():
        prev = old.season["bondInfoDict"].get(bond_id, {})
        def effect(t, b):
            eid = b.get("effectId")
            return [b.get("desc"), b.get("activeCount"), t.season["effectBuffInfoDataDict"].get(eid),
                    t.season["effectDescParamDataDict"].get(eid)]
        if effect(old, prev) != effect(new, bond):
            rows.append(f"- {bond['name']}：复核 covenant_effects.json 的手工说明与阈值。")

    return ["## 需要人工补的目录字段与编号", "", *(rows or ["本次未检出新的目录字段或模型编号缺口。"]), ""]
