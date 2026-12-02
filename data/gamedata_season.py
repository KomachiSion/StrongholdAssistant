"""独立生成器与一键更新均使用策略目录中记录的当期赛季。"""
import json
from pathlib import Path


def season_key():
    return json.loads(Path(__file__).with_name("strategies.json").read_bytes())["season"].split("/")
