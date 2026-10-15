"""Create the OFL-licensed UI derivative with Noto's own typographic metrics.

Source: https://github.com/notofonts/noto-cjk/blob/main/Sans/OTF/SimplifiedChinese/NotoSansCJKsc-Regular.otf
Glyph shapes are unchanged. A separate family name identifies the modified font.
"""
from pathlib import Path
from fontTools.ttLib import TTFont

root = Path(__file__).resolve().parents[1]
font = TTFont(root / "ArtDirection/Fonts/NotoSansCJKsc-Regular.otf")
metrics = font["OS/2"]
metrics.version = max(4, metrics.version)
font["hhea"].ascent = metrics.sTypoAscender
font["hhea"].descent = metrics.sTypoDescender
font["hhea"].lineGap = metrics.sTypoLineGap
metrics.fsSelection |= 1 << 7
for family, postscript, file in [
    ("Aqua CJK SC", "AquaCjkSC-Regular", "AquaCjkSC-Regular.otf"),
    ("Aqua CJK World", "AquaCjkWorld-Regular", "AquaCjkSC-World.otf"),
]:
    names = {1: family, 2: "Regular", 3: family + " Regular 1.0",
             4: family + " Regular", 6: postscript, 16: family, 17: "Regular"}
    for record in font["name"].names:
        if record.nameID in names:
            record.string = names[record.nameID].encode(record.getEncoding())
    cff = font["CFF "].cff
    cff.fontNames = [postscript]
    cff.topDictIndex[0].FamilyName = family
    cff.topDictIndex[0].FullName = family + " Regular"
    font.save(root / "Assets/Resources/Fonts" / file)
