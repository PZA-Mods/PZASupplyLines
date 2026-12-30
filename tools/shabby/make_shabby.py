#!/usr/bin/env python3
"""Worn versions of the wall, roof and trim textures town houses are drawn with. Author: PZA. Licence: GPLv3 or later (the script; the pictures
it makes are derived from the game's own and are for use with Kenshi only).
  python make_shabby.py <Kenshi folder> <records.jsonl from `kmod records gamedata.base`> <out folder> [--sheet sheet.png] [--size 1024]
Writes one DDS per texture and shabby.tsv: material string id, field, file. Same UVs, alpha kept; grime is tileable, so walls do not show seams.
"""
import json, struct, sys, zlib, io
from pathlib import Path
import numpy as np
from PIL import Image

MATERIALS = ["742-gamedata.base", "743-gamedata.base", "745-gamedata.base", "705-gamedata.base",
             "3386-TwoStorey.mod", "3391-TwoStorey.mod", "3388-TwoStorey.mod", "5287-D-TwoStorey.mod", "5289-TwoStorey.mod", "5196-TwoStorey.mod", "5246-TwoStorey.mod"]
COLLECTIONS = ["728-gamedata.base"]


def resize(im, size, how):
    """Channel by channel: Pillow multiplies RGBA by its alpha first, and these textures keep gloss, not opacity, there (black walls, 2026-12-28)."""
    return Image.merge("RGBA", [c.resize(size, how) for c in im.split()])


def noise(n, cells, rng):
    """Tileable smooth noise 0..1, n x n."""
    g = rng.random((cells, cells))
    t = np.arange(n) * cells / n
    i = t.astype(int); f = t - i; f = f * f * (3 - 2 * f)
    a, b = g[i % cells], g[(i + 1) % cells]
    rows = a * (1 - f)[:, None] + b * f[:, None]
    return rows[:, i % cells] * (1 - f) + rows[:, (i + 1) % cells] * f


def fbm(n, start, octaves, rng):
    s = sum(noise(n, start * 2 ** o, rng) / 2 ** o for o in range(octaves))
    return (s - s.min()) / (s.max() - s.min())


def shabby(im, seed):
    a = np.asarray(im.convert("RGBA")).astype(np.float32) / 255
    rgb, alpha = a[..., :3], a[..., 3:]
    n = max(rgb.shape[:2]); rng = np.random.default_rng(seed)
    crop = lambda x: x[:rgb.shape[0], :rgb.shape[1], None]
    grey = rgb.mean(axis=2, keepdims=True)
    out = grey + (rgb - grey) * 0.45                                           # faded
    soot = np.clip((crop(fbm(n, 3, 6, rng)) - 0.42) * 3.2, 0, 1)               # broad dark stains
    dust = np.clip((crop(fbm(n, 4, 5, rng)) - 0.55) * 3.5, 0, 1)               # pale sandy patches
    spots = np.clip((crop(fbm(n, 24, 4, rng)) - 0.60) * 6, 0, 1)               # chips and flecks
    ridge = 1 - np.abs(crop(fbm(n, 5, 6, rng)) - 0.5) * 2
    cracks = np.clip((ridge - 0.965) * 40, 0, 1)
    out = out * np.array([1.02, 0.94, 0.80])
    out *= 1 - 0.30 * soot
    out = out * (1 - 0.5 * dust) + np.array([0.46, 0.38, 0.27]) * 0.5 * dust * (0.35 + 1.1 * grey)
    out *= 1 - 0.30 * spots
    out *= 1 - 0.60 * cracks
    return Image.fromarray((np.clip(np.concatenate([out, alpha], 2), 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA")


def save_dds(im, path):
    """BC1 or BC3 with all mips."""
    opaque = im.getchannel("A").getextrema()[0] >= 250
    fmt, block = ("DXT1", 8) if opaque else ("DXT5", 16)
    data, w, h, mips = [], *im.size, 0
    lvl = im
    while True:
        lw, lh = max(w >> mips, 1), max(h >> mips, 1)
        lvl = resize(lvl, (lw, lh), Image.BOX) if mips else im
        pad = Image.new("RGBA", ((lw + 3) // 4 * 4, (lh + 3) // 4 * 4)); pad.paste(resize(lvl, pad.size, Image.NEAREST) if pad.size != lvl.size else lvl)
        buf = io.BytesIO(); (pad.convert("RGB") if opaque else pad).save(buf, "DDS", pixel_format=fmt)
        size = pad.size[0] // 4 * (pad.size[1] // 4) * block
        data.append(buf.getvalue()[-size:]); mips += 1
        if lw == lh == 1:
            break
    head = struct.pack("<4s7I44x", b"DDS ", 124, 0x000A1007, h, w, len(data[0]), 0, mips) + struct.pack("<2I4s5I", 32, 4, fmt.encode(), 0, 0, 0, 0, 0)
    head += struct.pack("<5I", 0x401008, 0, 0, 0, 0)
    assert len(head) == 128
    path.write_bytes(head + b"".join(data))


def main():
    kenshi, records, out = map(Path, sys.argv[1:4])
    size = int(sys.argv[sys.argv.index("--size") + 1]) if "--size" in sys.argv else 1024
    recs = {r["id"]: r for r in map(json.loads, records.read_text(encoding="utf-8-sig").splitlines())}
    ids = list(MATERIALS)
    for c in COLLECTIONS:
        ids += [x.split("=")[0] for x in recs[c]["r"]["material"]]
    out.mkdir(parents=True, exist_ok=True)
    made, rows, sheet = {}, [], []
    for i in dict.fromkeys(ids):
        r = recs.get(i)
        if r is None or r["t"] != "MaterialSpec":
            print("skipped", i, "not a material"); continue
        for field in ("texture map", "texture map 2"):
            p = r["f"].get(field, "").removeprefix('file:').strip('"').replace("\\\\", "\\")
            if not p:
                continue
            if p.lower() not in made:
                src = kenshi / p.lstrip(".\\").replace("\\", "/")
                im = Image.open(src).convert("RGBA")
                if max(im.size) > size:
                    k = size / max(im.size); im = resize(im, (round(im.width * k), round(im.height * k)), Image.LANCZOS)
                name = "shabby_" + src.stem.strip().replace(" ", "_").lower() + ".dds"
                worn = shabby(im, zlib.crc32(name.encode()))
                save_dds(worn, out / name)
                made[p.lower()] = name; sheet.append((im, worn, r["n"]))
            rows.append(f"{i}\t{field}\t{made[p.lower()]}")
    (out / "shabby.tsv").write_text("\n".join(rows) + "\n", encoding="utf-8", newline="\n")
    print(len(made), "textures,", len(rows), "rows,", sum(f.stat().st_size for f in out.iterdir()) // 1024, "KB")
    if "--sheet" in sys.argv:
        s = Image.new("RGB", (220 * len(sheet), 440))
        for k, (a, b, _) in enumerate(sheet):
            s.paste(a.convert("RGB").resize((218, 218)), (220 * k, 0)); s.paste(b.convert("RGB").resize((218, 218)), (220 * k, 220))
        s.save(sys.argv[sys.argv.index("--sheet") + 1])


main()
