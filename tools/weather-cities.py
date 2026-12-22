"""Generate the offline weather index from https://download.geonames.org/export/dump/CN.zip.
GeoNames, CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/).
Run python tools/weather-cities.py CN.zip from the repository root.
"""
import gzip
import re
import sys
import zipfile
from pathlib import Path

provinces = "安徽 浙江 江西 江苏 吉林 青海 福建 黑龙江 河南 河北 湖南 湖北 新疆 西藏 甘肃 广西 - 贵州 辽宁 内蒙古 宁夏 北京 上海 山西 山东 陕西 - 天津 云南 广东 海南 四川 重庆".split()
areas = {}
cities = []
with zipfile.ZipFile(sys.argv[1]) as archive:
    for line in archive.open("CN.txt"):
        f = line.decode().split("\t")
        kind = f[7]
        if kind not in ("PPLC", "PPLA", "PPLA2", "PPLA3", "PPLA4", "ADM2", "ADM3", "ADM4", "PPL"):
            continue
        names = [n for n in f[3].split(",") if re.fullmatch("[一-鿿]{2,32}", n)]
        if not names or not f[10].isdigit() or not 1 <= int(f[10]) <= len(provinces):
            continue
        name = next((n for n in names if n.endswith(("市", "区", "县", "镇", "乡", "街道"))), names[0])
        if kind == "PPL" and not name.endswith(("镇", "乡", "街道")):
            continue
        if kind in ("ADM2", "ADM3"):
            areas[tuple(f[10:12 if kind == "ADM2" else 13])] = name
        cities.append((kind, name, f[2].replace(" ", "").lower(), *f[10:13], f[4], f[5]))

rows = {}
for kind, name, pinyin, province, city, county, lat, lon in sorted(cities, key=lambda r: (r[0].startswith("ADM"), r[0])):
    region = provinces[int(province)-1]
    for key in [(province, city), (province, city, county)]:
        area = areas.get(key, "")
        if area and area != name and not area.startswith(region):
            region += " · " + area
    rows.setdefault((name, region), "\t".join((name, region, pinyin, lat, lon)))
data = "\n".join(rows.values()).encode()
Path("src/Island.App/Assets/WeatherCities.tsv.gz").write_bytes(gzip.compress(data, mtime=0))
print(len(rows))
