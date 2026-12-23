"""Rebuild the embedded zhCN card index. No network is needed for ordinary builds."""
import gzip
import json
import re
from pathlib import Path
import sys
from urllib.request import urlopen

source = "https://api.hearthstonejson.com/v1/latest/zhCN/cards.json"
raw = Path(sys.argv[1]).read_bytes() if len(sys.argv) > 1 else urlopen(source, timeout=90).read()
cards = json.loads(raw)
rows = []
for card in sorted(cards, key=lambda x: x["dbfId"]):
    hero = card.get("cardClass", "") if card.get("type") == "HERO" else ""
    name = " ".join((card.get("name") or card["id"]).split())
    text = re.sub(r"<[^>]+>|\[x\]|[$#]", "", card.get("text", ""))
    text = " ".join(text.split())
    rows.append(f'{card["dbfId"]}\t{card["id"]}\t{hero}\t{name}\t{card.get("cost", -1)}\t{card.get("rarity", "")}\t{text}\n')
if len(rows) < 30000 or len({x["dbfId"] for x in cards}) != len(rows):
    raise ValueError("Unexpected card index")
path = Path(__file__).resolve().parents[1] / "src" / "Cards.tsv.gz"
path.write_bytes(gzip.compress("".join(rows).encode("utf8"), mtime=0))
print(len(rows), "cards", path.stat().st_size, "bytes")
