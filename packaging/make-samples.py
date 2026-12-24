"""Makes the files in packaging/samples: one in every format WorksThere opens, all of them made up.

They are kept in the repository, so this only has to run again when a format is added:
    python packaging/make-samples.py
It needs FFmpeg (or its path in WORKSTHERE_FFMPEG), heif-enc, LibreOffice, and the Python packages
pillow, python-docx, python-pptx and openpyxl.
"""
import datetime
import io
import math
import os
import random
import shutil
import struct
import subprocess
import tempfile
import wave
import zipfile
from pathlib import Path

import docx
import openpyxl
import pptx
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = Path(__file__).parent
OUT = HERE / "samples"
FFMPEG = os.environ.get("WORKSTHERE_FFMPEG", "ffmpeg")
FONT = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
WORK = Path(tempfile.mkdtemp())
LONG_AGO = datetime.datetime(2026, 1, 1)
random.seed(1)


def folder(name):
    path = OUT / name
    path.mkdir(parents=True, exist_ok=True)
    return path


def ffmpeg(*arguments):
    subprocess.run([FFMPEG, "-v", "error", "-y", *map(str, arguments)], check=True)


# Photos

def scene(width, height, label=None):
    """Hills at sunset, with enough detail to judge quality by."""
    image = Image.new("RGB", (width, height))
    draw = ImageDraw.Draw(image)
    for y in range(height):
        t = y / height
        draw.line([(0, y), (width, y)], fill=(int(60 + 190 * t), int(110 + 70 * t), int(190 - 60 * t)))
    sun = min(width, height) // 9
    draw.ellipse([width * 0.7 - sun, height * 0.42 - sun, width * 0.7 + sun, height * 0.42 + sun], fill=(255, 236, 170))
    for layer, color in enumerate([(92, 104, 140), (58, 92, 96), (34, 70, 52)]):
        base = height * (0.55 + layer * 0.13)
        hills = [(x, base + math.sin(x / width * (5 + layer * 3) + layer * 2) * height * 0.06
                  + math.sin(x / width * 31 + layer) * height * 0.008) for x in range(0, width + 8, 8)]
        draw.polygon([(0, height), *hills, (width + 8, height)], fill=color)
    for _ in range(width * height // 6000):
        x, y = random.randrange(width), int(height * random.uniform(0.84, 1))
        draw.line([(x, y), (x + random.randint(-3, 3), y - random.randint(6, 18))], fill=(60, random.randint(90, 150), 60), width=2)
    if label:
        font = ImageFont.truetype(FONT, min(width, height) // 9)
        draw.text((width / 2, height * 0.16), label, font=font, fill="white", anchor="mm", stroke_width=3, stroke_fill=(30, 50, 80))
    return image.filter(ImageFilter.SMOOTH)


def metadata():
    """Made-up details for trying Remove Metadata. The place is the Eiffel Tower."""
    exif = Image.Exif()
    exif[0x010F], exif[0x0110], exif[0x0131] = "Sample Maker", "Sample Camera", "WorksThere samples"
    exif[0x013B], exif[0x0132] = "Sample Person", "2026:01:01 12:00:00"
    exif.get_ifd(0x8769)[0x9003] = "2026:01:01 12:00:00"
    exif.get_ifd(0x8825).update({1: "N", 2: (48.0, 51.0, 29.6), 3: "E", 4: (2.0, 17.0, 40.2)})
    return exif


def photos():
    out = folder("Photos")

    def save(label, extension, **options):
        scene(1200, 900, label).save(out / f"{label} photo{extension}", **options)

    for label, extension in [("JPG", ".jpg"), ("JPEG", ".jpeg"), ("JFIF", ".jfif")]:
        save(label, extension, format="JPEG", quality=92, exif=metadata())
    save("PNG", ".png", optimize=True)
    save("WebP", ".webp", quality=88, exif=metadata())
    save("AVIF", ".avif", quality=80, exif=metadata())
    save("TIF", ".tif", compression="tiff_lzw")
    save("TIFF", ".tiff", compression="tiff_lzw")
    save("BMP", ".bmp")
    for label, extension in [("HEIC", ".heic"), ("HEIF", ".heif"), ("HIF", ".hif")]:
        source, made = WORK / "photo.jpg", WORK / "photo.heic"
        scene(1200, 900, label).save(source, quality=97, exif=metadata())
        subprocess.run(["heif-enc", "-q", "75", "-o", made, source], check=True, stdout=subprocess.DEVNULL)
        shutil.copyfile(made, out / f"{label} photo{extension}")

    scene(900, 1800, "Tall").save(out / "Tall photo to crop.jpg", quality=90)
    clear = Image.new("RGBA", (600, 600), (0, 0, 0, 0))
    ImageDraw.Draw(clear).ellipse([60, 60, 540, 540], fill=(14, 110, 90, 255), outline=(255, 255, 255, 160), width=24)
    clear.save(out / "See-through picture.png", optimize=True)


# Sound

def melody():
    path = WORK / "melody.wav"
    rate = 44100
    notes = [261.63, 329.63, 392.0, 523.25, 392.0, 329.63, 349.23, 440.0, 392.0, 261.63]
    with wave.open(str(path), "wb") as file:
        file.setnchannels(2)
        file.setsampwidth(2)
        file.setframerate(rate)
        frames = bytearray()
        for note in notes:
            for i in range(rate // 2):
                t = i / rate
                level = 0.35 * min(1, t * 60) * math.exp(-4 * t)
                left = level * (math.sin(2 * math.pi * note * t) + 0.3 * math.sin(4 * math.pi * note * t))
                right = level * (math.sin(2 * math.pi * note * t) + 0.3 * math.sin(6 * math.pi * note * t))
                frames += struct.pack("<hh", int(left * 24000), int(right * 24000))
        file.writeframes(bytes(frames))
    return path


def sounds(source):
    out = folder("Sound")
    cover = WORK / "cover.jpg"
    scene(500, 500, "Cover").save(cover, quality=88)
    tags = ["-metadata", "title=Sample Song", "-metadata", "artist=Sample Person", "-metadata", "album=WorksThere Samples"]
    covered = ["-i", source, "-i", cover, "-map", "0:a", "-map", "1:v", "-c:v", "copy", "-disposition:v:0", "attached_pic", *tags]
    ffmpeg(*covered, "-id3v2_version", "3", "-b:a", "160k", out / "MP3 song.mp3")
    ffmpeg(*covered, "-b:a", "160k", "-f", "ipod", out / "M4A song.m4a")
    ffmpeg(*covered, out / "FLAC song.flac")
    plain = ["-i", source, *tags]
    for name, options in {
        "WAV sound.wav": [], "AAC sound.aac": [], "OGG sound.ogg": ["-c:a", "libvorbis"], "OGA sound.oga": ["-c:a", "libvorbis"],
        "Opus sound.opus": ["-c:a", "libopus"], "WMA sound.wma": [], "AIF sound.aif": ["-f", "aiff"], "AIFF sound.aiff": [],
        "M4B audiobook.m4b": ["-f", "ipod"], "MKA sound.mka": ["-c:a", "aac"], "WebA sound.weba": ["-c:a", "libopus", "-f", "webm"],
        "CAF sound.caf": [], "AMR voice memo.amr": ["-c:a", "libopencore_amrnb", "-ar", "8000", "-ac", "1", "-b:a", "12.2k"],
        "QTA voice memo.qta": ["-c:a", "aac", "-f", "mov"],
    }.items():
        ffmpeg(*plain, *options, out / name)


# Videos

def videos(source):
    out = folder("Videos")

    def make(name, label, *options, size=(1280, 720), seconds=5):
        width, height = size
        back = WORK / "back.png"
        scene(width * 5 // 4, height).save(back)
        moving = (f"crop={width}:{height}:x='(iw-ow)*t/{seconds}':y=0,"
                  f"drawtext=fontfile={FONT}:text='{label}':fontsize={min(size) // 9}:fontcolor=white:borderw=3:x=(w-tw)/2:y=h*0.12,"
                  f"drawtext=fontfile={FONT}:text='%{{pts\\:hms}}':fontsize={min(size) // 14}:fontcolor=white:borderw=2:x=(w-tw)/2:y=h*0.85,format=yuv420p")
        ffmpeg("-loop", "1", "-framerate", "30", "-i", back, "-i", source, "-t", seconds, "-vf", moving, *options, out / name)

    h264 = ["-c:v", "libx264", "-crf", "24", "-c:a", "aac", "-b:a", "128k"]
    details = ["-metadata", "title=Sample Video", "-metadata", "artist=Sample Person", "-metadata", "creation_time=2026-01-01T12:00:00Z",
               "-metadata", "location=+48.8582+002.2945/"]
    small = {"size": (640, 360)}
    make("MP4 video.mp4", "MP4", *h264, *details)
    make("MOV phone video, H.265.mov", "MOV", "-c:v", "libx265", "-crf", "27", "-tag:v", "hvc1", "-x265-params", "log-level=error",
         "-c:a", "aac", *details, size=(720, 1280))
    make("M4V video.m4v", "M4V", *h264, "-f", "mp4", **small)
    make("MKV video.mkv", "MKV", *h264, **small)
    make("WebM video.webm", "WebM", "-c:v", "libvpx-vp9", "-crf", "34", "-b:v", "0", "-c:a", "libopus", **small)
    make("AVI video.avi", "AVI", "-c:v", "mpeg4", "-q:v", "5", "-c:a", "libmp3lame", **small)
    make("WMV video.wmv", "WMV", "-c:v", "wmv2", "-b:v", "900k", "-c:a", "wmav2", **small)
    mpeg = ["-c:v", "mpeg2video", "-b:v", "1200k", "-c:a", "mp2", "-f", "vob"]
    make("MPG video.mpg", "MPG", *mpeg, **small)
    make("MPEG video.mpeg", "MPEG", *mpeg, **small)
    make("MTS camera video.mts", "MTS", *h264, "-f", "mpegts", **small)
    make("M2TS camera video.m2ts", "M2TS", *h264, "-f", "mpegts", "-mpegts_m2ts_mode", "1", **small)
    make("3GP old phone video.3gp", "3GP", "-c:v", "h263", "-b:v", "300k", "-c:a", "libopencore_amrnb", "-ar", "8000", "-ac", "1", "-b:a", "12.2k",
         size=(352, 288))
    make("FLV video.flv", "FLV", "-c:v", "flv", "-b:v", "800k", "-c:a", "libmp3lame", **small)
    gif(out)


def gif(out):
    frames = []
    back = scene(400, 180)
    font = ImageFont.truetype(FONT, 24)
    for i in range(30):
        frame = back.crop((i * 2, 0, i * 2 + 320, 180))
        ImageDraw.Draw(frame).text((160, 28), f"GIF {i / 10:.1f}", font=font, fill="white", anchor="mm", stroke_width=2, stroke_fill="black")
        frames.append(frame.quantize(64))
    frames[0].save(out / "GIF animation.gif", save_all=True, append_images=frames[1:], duration=100, loop=0)


# Documents

def retype(source, target, before, after):
    """Saves a copy that says it's another kind of the same file."""
    with zipfile.ZipFile(source) as old, zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as new:
        for item in old.infolist():
            data = old.read(item)
            if item.filename == "[Content_Types].xml":
                assert before.encode() in data
                data = data.replace(before.encode(), after.encode())
            new.writestr(item, data)


def office(source, extension, target):
    subprocess.run(["soffice", f"-env:UserInstallation={(WORK / 'office').as_uri()}", "--headless", "--convert-to", extension, "--outdir", WORK, source],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    shutil.move(WORK / f"{Path(source).stem}.{extension}", target)


def sign(properties):
    properties.author, properties.title, properties.comments = "Sample Person", "Sample", "Made up for testing WorksThere"
    properties.last_modified_by = "Sample Person"
    properties.created = properties.modified = LONG_AGO


def documents():
    out = folder("Documents")
    picture = WORK / "picture.jpg"
    scene(900, 500).save(picture, quality=88)

    letter = docx.Document()
    letter.add_heading("Sample Letter", 0)
    letter.add_paragraph("This is a made-up file for testing WorksThere. As a PDF it should look the same as it does in Word.")
    letter.add_heading("A List", 1)
    for item in ("Apples", "Bread", "Coffee"):
        letter.add_paragraph(item, style="List Bullet")
    letter.add_heading("A Table", 1)
    table = letter.add_table(rows=3, cols=2)
    table.style = "Light Grid Accent 1"
    for row, cells in enumerate((("Day", "Cost"), ("Monday", "5.00"), ("Tuesday", "7.50"))):
        for column, text in enumerate(cells):
            table.cell(row, column).text = text
    letter.add_page_break()
    letter.add_heading("A Picture", 1)
    letter.add_picture(str(picture), width=docx.shared.Inches(5))
    sign(letter.core_properties)
    word = out / "Word letter.docx"
    letter.save(word)
    main = "application/vnd.openxmlformats-officedocument.{}.main+xml"
    retype(word, out / "Word letter with macros allowed.docm", main.format("wordprocessingml.document"), "application/vnd.ms-word.document.macroEnabled.main+xml")
    office(word, "doc", out / "Old Word letter.doc")
    office(word, "rtf", out / "RTF letter.rtf")
    office(word, "odt", out / "LibreOffice letter.odt")

    slides = pptx.Presentation()
    first = slides.slides.add_slide(slides.slide_layouts[0])
    first.shapes.title.text, first.placeholders[1].text = "Sample Slides", "Made up for testing WorksThere"
    second = slides.slides.add_slide(slides.slide_layouts[5])
    second.shapes.title.text = "A Picture"
    second.shapes.add_picture(str(picture), pptx.util.Inches(1.5), pptx.util.Inches(2), width=pptx.util.Inches(7))
    sign(slides.core_properties)
    power = out / "PowerPoint slides.pptx"
    slides.save(power)
    kind = main.format("presentationml.presentation")
    retype(power, out / "PowerPoint slides with macros allowed.pptm", kind, "application/vnd.ms-powerpoint.presentation.macroEnabled.main+xml")
    retype(power, out / "PowerPoint show.ppsx", kind, main.format("presentationml.slideshow"))
    office(power, "ppt", out / "Old PowerPoint slides.ppt")
    office(power, "odp", out / "LibreOffice slides.odp")
    office(word, "pdf", out / "PDF letter.pdf")
    office(power, "pdf", out / "PDF slides.pdf")


ROWS = [("Name", "Postal Code", "Cost", "Day", "Paid"),
        ("José", "01234", 5.5, datetime.date(2026, 1, 1), True),
        ("Smith, Ana", "98765", 12, datetime.date(2026, 1, 2), False),
        ("李雷", "00501", 1234.25, datetime.date(2026, 1, 3), True)]


def spreadsheets():
    out = folder("Spreadsheets")
    book = openpyxl.Workbook()
    sheet = book.active
    sheet.title = "Orders"
    for row in ROWS:
        sheet.append(row)
    sheet["C5"] = "=SUM(C2:C4)"
    other = book.create_sheet("Notes")
    other.append(["This second sheet becomes its own CSV file."])
    book.properties.creator, book.properties.created, book.properties.modified = "Sample Person", LONG_AGO, LONG_AGO
    plain = WORK / "book.xlsx"
    book.save(plain)
    # LibreOffice works out the sum, which openpyxl leaves empty.
    excel = out / "Excel orders.xlsx"
    (WORK / "again").mkdir()
    subprocess.run(["soffice", f"-env:UserInstallation={(WORK / 'office').as_uri()}", "--headless", "--convert-to", "xlsx", "--outdir", WORK / "again", plain],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    shutil.move(WORK / "again" / "book.xlsx", excel)
    retype(excel, out / "Excel orders with macros allowed.xlsm", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml",
           "application/vnd.ms-excel.sheet.macroEnabled.main+xml")
    office(excel, "xls", out / "Old Excel orders.xls")
    binary(out / "Excel binary orders.xlsb")

    def text(cell):
        return str(cell).upper() if isinstance(cell, bool) else f'"{cell}"' if "," in str(cell) else str(cell)
    (out / "CSV orders.csv").write_text("\r\n".join(",".join(map(text, row)) for row in ROWS) + "\r\n", "utf-8", newline="")
    (out / "TSV orders.tsv").write_text("\r\n".join("\t".join(text(c).strip('"') for c in row) for row in ROWS) + "\r\n", "utf-8", newline="")


def binary(path):
    """A small .xlsb, which no free program saves. Follows Microsoft's [MS-XLSB]."""
    def record(kind, data=b""):
        head = bytes([kind]) if kind < 128 else bytes([kind & 0x7F | 0x80, kind >> 7])
        size, length = len(data), b""
        while True:
            size, part = size >> 7, size & 0x7F
            length += bytes([part | (0x80 if size else 0)])
            if not size:
                return head + length + data

    def wide(text):
        data = text.encode("utf-16-le")
        return struct.pack("<I", len(data) // 2) + data

    cells = b""
    for number, row in enumerate(ROWS):
        cells += record(0, struct.pack("<IIH3sI", number, 0, 300, b"\0\0\0", 1) + struct.pack("<II", 0, len(row) - 1))
        for column, cell in enumerate(row):
            place = struct.pack("<II", column, 0)
            if isinstance(cell, bool):
                cells += record(4, place + bytes([cell]))
            elif isinstance(cell, (int, float)):
                cells += record(5, place + struct.pack("<d", cell))
            else:
                cells += record(6, place + wide(str(cell)))
    links = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
    relations = '<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{}</Relationships>'
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as file:
        file.writestr("[Content_Types].xml", '<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
                      '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
                      '<Override PartName="/xl/workbook.bin" ContentType="application/vnd.ms-excel.sheet.binary.macroEnabled.main"/>'
                      '<Override PartName="/xl/worksheets/sheet1.bin" ContentType="application/vnd.ms-excel.worksheet"/></Types>')
        file.writestr("_rels/.rels", relations.format(f'<Relationship Id="rId1" Type="{links}/officeDocument" Target="xl/workbook.bin"/>'))
        file.writestr("xl/_rels/workbook.bin.rels", relations.format(f'<Relationship Id="rId1" Type="{links}/worksheet" Target="worksheets/sheet1.bin"/>'))
        file.writestr("xl/workbook.bin", record(131) + record(143) + record(156, struct.pack("<II", 0, 1) + wide("rId1") + wide("Orders"))
                      + record(144) + record(132))
        file.writestr("xl/worksheets/sheet1.bin", record(129) + record(145) + cells + record(146) + record(130))


NOTES = """---
title: Sample Notes
author: Sample Person
---

# Sample Notes

This is a **made-up** Markdown file for testing WorksThere. See [the costs](#costs).

![A sunset](sunset.jpg)

## Shopping

- [x] Apples
- [ ] Bread

## Costs

| Day     | Cost |
| ------- | ---- |
| Monday  | 5.00 |
| Tuesday | 7.50 |

> Try saving it as HTML, EPUB or plain text.
"""

PAGE = """<!DOCTYPE html>
<html lang="en">
<head><meta charset="utf-8"><title>Sample Page</title><meta name="author" content="Sample Person"></head>
<body>
<h1>Sample Page</h1>
<p>This is a <strong>made-up</strong> web page for testing WorksThere.</p>
<p><img src="sunset.jpg" alt="A sunset" width="400"></p>
<h2>A List</h2>
<ol><li>One</li><li>Two</li></ol>
</body>
</html>
"""


def texts():
    out = folder("Text and Ebooks")

    def write(name, text):
        (out / name).write_text(text, "utf-8", newline="\n")
    scene(600, 340).save(out / "sunset.jpg", quality=85)
    write("Markdown notes.md", NOTES)
    write("Markdown notes 2.markdown", NOTES)
    write("Web page.html", PAGE)
    write("Web page 2.htm", PAGE)
    write("Plain text.txt", "Sample Text\n\nThis is a made-up text file for testing WorksThere.\nIt has two paragraphs, and accents: café, naïve, 李雷.\n")
    cover = io.BytesIO()
    scene(600, 900, "Sample").save(cover, "JPEG", quality=85)

    def chapter(title, body):
        return f'<?xml version="1.0" encoding="utf-8"?>\n<html xmlns="http://www.w3.org/1999/xhtml"><head><title>{title}</title></head><body>{body}</body></html>'
    with zipfile.ZipFile(out / "Ebook.epub", "w", zipfile.ZIP_DEFLATED) as book:
        book.writestr("mimetype", "application/epub+zip", zipfile.ZIP_STORED)
        book.writestr("META-INF/container.xml", '<?xml version="1.0"?><container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">'
                      '<rootfiles><rootfile full-path="OEBPS/book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>')
        book.writestr("OEBPS/book.opf", """<?xml version="1.0" encoding="utf-8"?>
<package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id">
<metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:identifier id="id">urn:uuid:5a3c1e0e-0000-4000-8000-000000000001</dc:identifier>
<dc:title>Sample Book</dc:title><dc:creator>Sample Person</dc:creator><dc:language>en</dc:language>
<meta property="dcterms:modified">2026-01-01T00:00:00Z</meta></metadata>
<manifest><item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
<item id="cover" href="cover.xhtml" media-type="application/xhtml+xml"/><item id="picture" href="cover.jpg" media-type="image/jpeg" properties="cover-image"/>
<item id="one" href="one.xhtml" media-type="application/xhtml+xml"/><item id="two" href="two.xhtml" media-type="application/xhtml+xml"/></manifest>
<spine><itemref idref="cover"/><itemref idref="one"/><itemref idref="two"/></spine></package>""")
        book.writestr("OEBPS/nav.xhtml", chapter("Contents", '<nav xmlns:epub="http://www.idpf.org/2007/ops" epub:type="toc"><ol>'
                      '<li><a href="one.xhtml">Chapter One</a></li><li><a href="two.xhtml">Chapter Two</a></li></ol></nav>'))
        book.writestr("OEBPS/cover.xhtml", chapter("Cover", '<p><img src="cover.jpg" alt="Cover"/></p>'))
        book.writestr("OEBPS/cover.jpg", cover.getvalue())
        book.writestr("OEBPS/one.xhtml", chapter("Chapter One", '<h1>Chapter One</h1><p>It was a made-up day. The story goes on in <a href="two.xhtml#end">chapter two</a>.</p>'))
        book.writestr("OEBPS/two.xhtml", chapter("Chapter Two", '<h1>Chapter Two</h1><p id="end">And that was the end.</p>'))


def broken():
    out = folder("Should Not Open")
    (out / "Text named like a video.mp4").write_text("This is only text, so WorksThere should say that it isn't a video.\n", "utf-8", newline="\n")
    whole = (OUT / "Photos" / "JPG photo.jpg").read_bytes()
    (out / "Damaged photo.jpg").write_bytes(b"\0" * 2000 + whole[2000:4000])


if __name__ == "__main__":
    if OUT.exists():
        shutil.rmtree(OUT)
    photos()
    tune = melody()
    sounds(tune)
    videos(tune)
    documents()
    spreadsheets()
    texts()
    broken()
    shutil.rmtree(WORK)
