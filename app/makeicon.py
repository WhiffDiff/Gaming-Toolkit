# Draws the app icon (keyboard and gaming mouse) and writes app.ico.
import io, struct
from PIL import Image, ImageDraw

def draw(size):
    S = 1024
    small = size <= 32                       # fewer, bolder shapes at small sizes
    im = Image.new('RGBA', (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle([8, 8, S-8, S-8], radius=200, fill=(52, 28, 94, 255))
    cyan, pink, white, body = (40, 205, 255), (255, 70, 235), (240, 236, 250), (20, 14, 36)
    # keyboard
    kb = [60, 330, 660, 760] if small else [80, 360, 660, 730]
    d.rounded_rectangle(kb, radius=60, fill=body, outline=cyan, width=34 if small else 18)
    cols, rows = (3, 2) if small else (6, 3)
    pad, gap = (70, 40) if small else (45, 18)
    x0, y0, x1, y1 = kb[0]+pad, kb[1]+pad, kb[2]-pad, kb[3]-pad
    bottom = 0 if small else 70              # space bar row
    w = (x1-x0-gap*(cols-1))/cols
    h = (y1-y0-bottom-gap*(rows-1))/rows
    for r in range(rows):
        for c in range(cols):
            x, y = x0+c*(w+gap), y0+r*(h+gap)
            wasd = (r, c) in ([(0, 1), (1, 0), (1, 1), (1, 2)] if not small else [(0, 1), (1, 0), (1, 1), (1, 2)])
            d.rounded_rectangle([x, y, x+w, y+h], radius=16, fill=pink if wasd else white)
    if not small:
        d.rounded_rectangle([x0+110, y1-48, x1-110, y1], radius=16, fill=white)
    # mouse
    m = [690, 250, 970, 780] if small else [715, 290, 945, 750]
    cx = (m[0]+m[2])//2
    d.rounded_rectangle(m, radius=(m[2]-m[0])//2, fill=body, outline=pink, width=34 if small else 18)
    split = m[1]+200
    if not small:
        d.line([m[0]+14, split, m[2]-14, split], fill=pink, width=12)
        d.line([cx, m[1]+14, cx, split], fill=pink, width=12)
    d.rounded_rectangle([cx-28, m[1]+70, cx+28, m[1]+180], radius=28, fill=cyan)
    # cable
    d.line([(cx, m[1]), (cx, 190), (cx-40, 150), (420, 150), (370, 190), (370, kb[1])],
           fill=cyan, width=44 if small else 24, joint='curve')
    return im.resize((size, size), Image.LANCZOS)

def encode(im):
    n = im.width
    if n == 256:
        b = io.BytesIO(); im.save(b, 'PNG'); return b.getvalue()
    head = struct.pack('<IiiHHIIiiII', 40, n, n*2, 1, 32, 0, 0, 0, 0, 0, 0)
    pixels = im.transpose(Image.FLIP_TOP_BOTTOM).tobytes('raw', 'BGRA')
    mask = bytes(((n+31)//32)*4*n)
    return head + pixels + mask

sizes = [16, 24, 32, 48, 64, 128, 256]
images = [encode(draw(n)) for n in sizes]
offset = 6 + 16*len(sizes)
out = struct.pack('<HHH', 0, 1, len(sizes))
for n, data in zip(sizes, images):
    out += struct.pack('<BBBBHHII', n % 256, n % 256, 0, 0, 1, 32, len(data), offset); offset += len(data)
open('app.ico', 'wb').write(out + b''.join(images))
draw(256).save('icon-preview.png')
