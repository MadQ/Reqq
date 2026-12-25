"""Makes the icons and the README's banner from reqq_icon.png and reqq_banner.png. Run it again when one of them changes:

	python -m pip install pillow
	python resources/make-icons.py

It writes to resources/icons/ (what is what: README.md there), resources/banner.png, and the two copies that must be somewhere else:
editors/vscode/icon.png and site/public/favicon.png.
"""
import io
import pathlib
import struct

from PIL import Image, ImageDraw

HERE = pathlib.Path(__file__).parent
OUT = HERE / "icons"

# The sizes Windows asks for at 100 to 250 % scaling, the ones of Linux's hicolor theme, and macOS' with their type codes.
WINDOWS = (16, 20, 24, 32, 40, 48, 64, 256)
LINUX = (16, 24, 32, 48, 64, 128, 256, 512)
MAC = (("ic11", 32), ("ic12", 64), ("ic07", 128), ("ic08", 256), ("ic09", 512))
# Up to this size, the crown alone: the pieces that fly off are specks there, and take the room that the crown needs.
CROWN_ONLY = 32


def cropped(image):
	"""The picture without its margins. Alpha below 16 is dirt: too faint to see, but it would keep the margins."""
	alpha = image.getchannel("A").point(lambda a: a if a > 15 else 0)
	image.putalpha(alpha)
	return image.crop(alpha.getbbox())


def square(image):
	side = max(image.size)
	result = Image.new("RGBA", (side, side))
	result.paste(image, ((side - image.width) // 2, (side - image.height) // 2))
	return result


def crown(image):
	"""The part of the picture that hangs together at its middle."""
	mask = image.getchannel("A").point(lambda a: 255 if a > 127 else 0)
	ImageDraw.floodfill(mask, (image.width * 6 // 10, image.height // 2), 128)
	# 255 is what the fill didn't reach. Its soft edge goes with it, so that no halo stays behind: keep what is near the crown.
	near = mask.point(lambda a: 255 if a == 128 else 0)
	small = near.resize((image.width // 4, image.height // 4), Image.Resampling.BOX).point(lambda a: 255 if a else 0)
	near = small.resize(image.size, Image.Resampling.NEAREST)
	result = image.copy()
	result.putalpha(Image.composite(image.getchannel("A"), Image.new("L", image.size), near))
	return cropped(result)


def png(image):
	buffer = io.BytesIO()
	image.save(buffer, "PNG", optimize=True)
	return buffer.getvalue()


def bitmap(image):
	"""An icon's bitmap: a header with twice the height, the rows from the bottom up, and a mask that alpha makes useless."""
	size = image.width
	rows = image.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
	mask = bytes((size + 31) // 32 * 4 * size)
	return struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, len(rows) + len(mask), 0, 0, 0, 0) + rows + mask


def ico(images):
	"""PNG for 256 only, as Windows' own icons do: some programs that read icons know it for no other size."""
	data = [png(i) if i.width == 256 else bitmap(i) for i in images]
	header, offset = struct.pack("<HHH", 0, 1, len(images)), 6 + 16 * len(images)
	for image, content in zip(images, data):
		header += struct.pack("<BBBBHHII", image.width % 256, image.height % 256, 0, 0, 1, 32, len(content), offset)
		offset += len(content)
	return header + b"".join(data)


def icns(images):
	chunks = b"".join(code.encode() + struct.pack(">I", len(content) + 8) + content for code, content in images)
	return b"icns" + struct.pack(">I", len(chunks) + 8) + chunks


source = Image.open(HERE / "reqq_icon.png").convert("RGBA")
whole = square(cropped(source))
alone = square(crown(source))


def icon(size):
	return (alone if size <= CROWN_ONLY else whole).resize((size, size), Image.Resampling.LANCZOS)


OUT.mkdir(exist_ok=True)
(OUT / "reqq.ico").write_bytes(ico([icon(size) for size in WINDOWS]))
(OUT / "reqq.icns").write_bytes(icns([(code, png(icon(size))) for code, size in MAC]))
for size in LINUX:
	(OUT / f"reqq-{size}.png").write_bytes(png(icon(size)))

# An extension's icon must be in its folder, and a page's in the folder that the site takes as it is.
(HERE.parent / "site/public").mkdir(exist_ok=True)
(HERE.parent / "editors/vscode/icon.png").write_bytes(png(icon(256)))
(HERE.parent / "site/public/favicon.png").write_bytes(png(icon(32)))

banner = cropped(Image.open(HERE / "reqq_banner.png").convert("RGBA"))
(HERE / "banner.png").write_bytes(png(banner.resize((960, banner.height * 960 // banner.width), Image.Resampling.LANCZOS)))
