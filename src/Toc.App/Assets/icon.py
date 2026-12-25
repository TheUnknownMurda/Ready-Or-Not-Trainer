# Dessine l'icône : un losange « hostile » au crayon gras dans un viseur, sur encre de nuit.
from PIL import Image, ImageDraw
import sys
S = 1024
im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
d.rounded_rectangle((32, 32, S - 32, S - 32), 190, fill=(16, 26, 36, 255), outline=(42, 59, 74, 255), width=18)
c, y, r = S // 2, (242, 193, 78, 255), 300
w = 66
d.arc((c - r, c - r, c + r, c + r), 20, 70, fill=y, width=w)
d.arc((c - r, c - r, c + r, c + r), 110, 160, fill=y, width=w)
d.arc((c - r, c - r, c + r, c + r), 200, 250, fill=y, width=w)
d.arc((c - r, c - r, c + r, c + r), 290, 340, fill=y, width=w)
k = 150
d.polygon([(c, c - k), (c + k, c), (c, c + k), (c - k, c)], fill=(255, 107, 87, 255))
im.save(sys.argv[1], sizes=[(n, n) for n in (16, 20, 24, 32, 40, 48, 64, 128, 256)])
im.resize((256, 256), Image.LANCZOS).save(sys.argv[2])
