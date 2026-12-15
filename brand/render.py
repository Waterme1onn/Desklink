from pathlib import Path

from PIL import Image, ImageDraw


ROOT = Path(__file__).parent


def icon(size):
    side = size * 3
    scale = side / 256
    image = Image.new("RGBA", (side, side))
    pixels = image.load()
    for y in range(side):
        for x in range(side):
            ramp = (x * 0.35 + y * 0.65) / side
            glow = max(0.0, 1.0 - ((x / side - 0.73) ** 2 + (y / side - 0.28) ** 2) * 4)
            pixels[x, y] = (int(42 + glow * 68 - ramp * 20), int(80 + glow * 66 - ramp * 22),
                            int(177 + glow * 73 - ramp * 36), 255)
    mask = Image.new("L", image.size)
    pad = round(8 * scale)
    ImageDraw.Draw(mask).rounded_rectangle((pad, pad, side - pad - 1, side - pad - 1),
                                           radius=round(56 * scale), fill=255)
    image.putalpha(mask)
    draw = ImageDraw.Draw(image)

    def points(values):
        return [(round(x * scale), round(y * scale)) for x, y in values]

    # Open brackets interlock at the centre. The silhouette stays legible at 16 px.
    mark_a = [(54, 84), (106, 50), (148, 76), (128, 89),
              (106, 76), (77, 95), (77, 129), (104, 147),
              (86, 160), (54, 139)]
    mark_b = [(202, 172), (150, 206), (108, 180), (128, 167),
              (150, 180), (179, 161), (179, 127), (152, 109),
              (170, 96), (202, 117)]
    draw.polygon(points(mark_a), fill="#F7FAFF")
    draw.polygon(points(mark_b), fill="#A9DFFF")
    draw.polygon(points([(94, 145), (147, 108), (162, 118), (109, 156)]), fill="#DAE6FF")
    return image.resize((size, size), Image.Resampling.LANCZOS)


if __name__ == "__main__":
    sizes = (16, 20, 24, 32, 40, 48, 64, 128, 256)
    layers = [icon(size) for size in sizes]
    layers[-1].save(ROOT / "DoveDesk.png")
    layers[-1].save(ROOT / "DoveDesk.ico", sizes=[(n, n) for n in sizes],
                    append_images=layers[:-1], bitmap_format="bmp")
