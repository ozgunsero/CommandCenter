"""Sıvı cam widget arka planı (9-patch, xxhdpi): hafif koyu ton + kenardan içe sönen ışık kenarı."""
# Kullanım: python tools/widget-glass/glass9.py android/app/src/main/res
import math, struct, sys, zlib

def png(path, w, h, px):
    raw = b''.join(b'\x00' + bytes(v for p in px[y*w:(y+1)*w] for v in p) for y in range(h))
    def chunk(t, d): return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
    open(path, 'wb').write(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0))
                           + chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b''))

def glass(path, R_dp, tint_rgb, tint_a, rim_peak, glow, scale=3):
    R = R_dp * scale
    S = 6                                  # esneyen orta bant
    n = 2 * R + S                          # iç boyut
    W = H = n + 2                          # 9-patch kenar pikselleri
    hw = hh = n / 2
    px = []
    for Y in range(H):
        for X in range(W):
            if X == 0 or Y == 0 or X == W - 1 or Y == H - 1:
                # üst/sol: esneme bandı; sağ/alt: içerik dolgusu tüm alan (dolgu = 0)
                mark = False
                if Y == 0 and 1 + R <= X < 1 + R + S: mark = True
                if X == 0 and 1 + R <= Y < 1 + R + S: mark = True
                if X == W - 1 and 1 <= Y < H - 1: mark = True
                if Y == H - 1 and 1 <= X < W - 1: mark = True
                px.append((0, 0, 0, 255) if mark else (0, 0, 0, 0)); continue
            x = X - 1 + 0.5 - hw; y = Y - 1 + 0.5 - hh
            qx = abs(x) - (hw - R); qy = abs(y) - (hh - R)
            out = math.hypot(max(qx, 0), max(qy, 0)) + min(max(qx, qy), 0) - R
            cov = min(max(0.5 - out, 0.0), 1.0)
            if cov <= 0: px.append((0, 0, 0, 0)); continue
            d = max(-out, 0.0) / scale    # kenardan içeri dp
            if qx > 0 and qy > 0:
                l = math.hypot(qx, qy); ny = (qy / l) * (1 if y > 0 else -1)
            elif qy > qx: ny = 1 if y > 0 else -1
            else: ny = 0.0
            # Işık yukarıdan: üst kenar en parlak, alt kenar orta, yanlar sönük
            f = 0.35 + 0.65 * abs(ny)
            f *= 1.0 if ny < 0 else 0.7
            aw = min(1.0, f * (rim_peak * math.exp(-d / 0.9) + glow * math.exp(-d / 7.0)))
            af = tint_a
            a = aw + af * (1 - aw)
            r, g, b = [(255 * aw + c * af * (1 - aw)) / a if a > 0 else 0 for c in tint_rgb]
            px.append((round(r), round(g), round(b), round(a * cov * 255)))
    png(path, W, H, px)

res = sys.argv[1]
glass(res + '/drawable-xxhdpi/widget_bg.9.png', 34, (8, 12, 20), 0.16, 1.0, 0.32)
glass(res + '/drawable-night-xxhdpi/widget_bg.9.png', 34, (6, 8, 14), 0.24, 0.95, 0.28)
print('ok')
