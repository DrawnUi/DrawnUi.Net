"""compare_post.py REFERENCE_FOLDER FOLDER...: the post pictures of each folder against the reference (needs Pillow).

Fails when a picture is missing or more than 1% of its pixels differ from the reference by over 24 of 255.
"""
import pathlib
import sys

from PIL import Image, ImageChops


def pixels(path):
    return Image.alpha_composite(Image.new("RGBA", (512, 512), (40, 44, 52, 255)), Image.open(path).convert("RGBA")).convert("RGB")


reference, *folders = map(pathlib.Path, sys.argv[1:])
names = sorted(p.name for p in reference.glob("*.png"))
assert names and folders, __doc__
bad = 0
for folder in folders:
    for name in names:
        if not (folder / name).exists():
            print(folder.name, name, "MISSING")
            bad += 1
            continue
        r, g, b = ImageChops.difference(pixels(reference / name), pixels(folder / name)).split()
        histogram = ImageChops.lighter(ImageChops.lighter(r, g), b).histogram()
        total = sum(histogram)
        off = sum(histogram[25:]) / total * 100
        mean = sum(i * n for i, n in enumerate(histogram)) / total
        failed = off > 1
        bad += failed
        print(f"{folder.name} {name} mean {mean:.2f}, {off:.2f}% off", "FAIL" if failed else "ok")
sys.exit(bad > 0)
