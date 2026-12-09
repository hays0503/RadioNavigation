#!/usr/bin/env python3
"""
Generates authentic 1939 Kriegsmarine U-boat radio room Morse notepad textures
layered over Books/morse-notepad/src/Sol.png into Books/morse-notepad/compiled/:
  - sheet_ru.jpg, sheet_de.jpg, sheet_en.jpg (1024x1440 pre-baked aged 1939 forms)
  - sheet_back.jpg (1024x1440 reverse parchment for flip/tear animations)
  - font_atlas.png (512x384 anti-aliased vintage typewriter glyph atlas, 16x8 cells of 32x48)
  - binding_cloth.png, backboard_cardboard.png, paper_edge.png, staple_metal.png
  - pencil_wood.png, pencil_cone.png, pencil_ferrule.png
"""
import math
import os
import random
from PIL import Image, ImageDraw, ImageEnhance, ImageFilter, ImageFont

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
SRC_SOL = os.path.join(REPO_ROOT, "Books", "morse-notepad", "src", "Sol.png")
SRC_FRAKTUR = os.path.join(REPO_ROOT, "Books", "morse-notepad", "src", "font_atlas_fraktur.png")
OUT_DIR = os.path.join(REPO_ROOT, "Books", "morse-notepad", "compiled")
FONTS_DIR = r"C:\Windows\Fonts"

TEX_W = 1024
TEX_H = 1440

# Shared verbatim with NotepadPageRenderer.cs
ATLAS_COLS = 16
ATLAS_ROWS = 8
CELL_W = 32
CELL_H = 48
ATLAS_CHARSET = (
    " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
    "\u0410\u0411\u0412\u0413\u0414\u0415\u0401\u0416\u0417\u0418\u0419\u041a\u041b\u041c\u041d\u041e\u041f"
    "\u0420\u0421\u0422\u0423\u0424\u0425\u0426\u0427\u0428\u0429\u042a\u042b\u042c\u042d\u042e\u042f"
    "\u00c4\u00d6\u00dc:.-/()+=,\u00b7!?"
)


def load_font(filename, size):
    path = os.path.join(FONTS_DIR, filename)
    return ImageFont.truetype(path, size)


def build_base_aged_parchment(sol_path, flip_h=False):
    sol = Image.open(sol_path).convert("RGBA")
    if flip_h:
        sol = sol.transpose(Image.FLIP_LEFT_RIGHT)
    sol = sol.resize((TEX_W, TEX_H), Image.Resampling.LANCZOS)

    # Composite Sol.png over warm aged 1939 rag-paper base so deckled edges blend cleanly
    bg = Image.new("RGBA", (TEX_W, TEX_H), (176, 165, 138, 255))
    base = Image.alpha_composite(bg, sol)

    base_rgb = base.convert("RGB")
    base_rgb = ImageEnhance.Contrast(base_rgb).enhance(1.08)
    base_rgb = ImageEnhance.Brightness(base_rgb).enhance(0.95)
    r, g, b = base_rgb.split()
    r = r.point(lambda v: min(255, int(v * 1.02)))
    g = g.point(lambda v: min(255, int(v * 0.985)))
    b = b.point(lambda v: min(255, int(v * 0.905)))
    aged = Image.merge("RGBA", (r, g, b, Image.new("L", (TEX_W, TEX_H), 255)))

    overlay = Image.new("RGBA", (TEX_W, TEX_H), (0, 0, 0, 0))
    od = ImageDraw.Draw(overlay)
    rng = random.Random(19390903 if not flip_h else 19390904)

    # 1. Soft shadow falling just below the 3D top cloth binding strip (binding covers y=0..133)
    for y in range(0, 178):
        if y < 132:
            alpha = 155
        else:
            t = 1.0 - (y - 132) / 46.0
            alpha = int((t ** 1.7) * 120)
        od.line([(0, y), (TEX_W, y)], fill=(34, 26, 18, alpha))

    # 2. Subtle coffee / enamel mug ring stain (bottom-left margin, understated)
    if not flip_h:
        stain = Image.new("RGBA", (TEX_W, TEX_H), (0, 0, 0, 0))
        sd = ImageDraw.Draw(stain)
        cx, cy, rad = 166, 1152, 108
        for step in range(360):
            ang = math.radians(step)
            wob = 1.0 + 0.035 * math.sin(ang * 3.0) + 0.02 * math.cos(ang * 7.0)
            rr = rad * wob
            px = cx + math.cos(ang) * rr
            py = cy + math.sin(ang) * rr
            thickness = 3.5 + 2.5 * math.sin(ang * 2.0 + 1.1)
            a = int(20 + 14 * max(0.0, math.sin(ang + 0.5)))
            sd.ellipse((px - thickness, py - thickness, px + thickness, py + thickness), fill=(112, 74, 34, a))
        stain = stain.filter(ImageFilter.GaussianBlur(3.2))
        overlay = Image.alpha_composite(overlay, stain)
        od = ImageDraw.Draw(overlay)

    # 3. Greasy thumb-smudge at bottom-right page-flip corner
    smudge = Image.new("RGBA", (TEX_W, TEX_H), (0, 0, 0, 0))
    smd = ImageDraw.Draw(smudge)
    smd.ellipse((745, 1120, 1085, 1495), fill=(72, 54, 34, 42))
    smd.ellipse((830, 1210, 1065, 1465), fill=(58, 44, 28, 34))
    smudge = smudge.filter(ImageFilter.GaussianBlur(42))
    overlay = Image.alpha_composite(overlay, smudge)
    od = ImageDraw.Draw(overlay)

    # 4. Subtle upper damp watermarks
    damp = Image.new("RGBA", (TEX_W, TEX_H), (0, 0, 0, 0))
    dd = ImageDraw.Draw(damp)
    dd.ellipse((-45, 115, 260, 360), fill=(92, 72, 46, 24))
    dd.ellipse((770, 95, 1070, 330), fill=(88, 68, 44, 20))
    damp = damp.filter(ImageFilter.GaussianBlur(36))
    overlay = Image.alpha_composite(overlay, damp)
    od = ImageDraw.Draw(overlay)

    # 5. Subtle handling crease near lower-right corner
    crease = Image.new("RGBA", (TEX_W, TEX_H), (0, 0, 0, 0))
    cd = ImageDraw.Draw(crease)
    cd.line([(760, 1440), (1024, 1170)], fill=(64, 50, 34, 34), width=3)
    cd.line([(764, 1440), (1024, 1174)], fill=(232, 224, 200, 24), width=2)
    crease = crease.filter(ImageFilter.GaussianBlur(2.0))
    overlay = Image.alpha_composite(overlay, crease)
    od = ImageDraw.Draw(overlay)

    # 6. Organic foxing age specks
    for _ in range(135):
        fx = rng.randint(14, TEX_W - 14)
        fy = rng.randint(140, TEX_H - 14)
        fr = rng.uniform(1.0, 3.6)
        fa = rng.randint(14, 36)
        fc = (rng.randint(110, 138), rng.randint(76, 98), rng.randint(40, 58), fa)
        od.ellipse((fx - fr, fy - fr, fx + fr, fy + fr), fill=fc)

    # 7. Edge darkening patina
    for edge in range(28):
        t = 1.0 - edge / 28.0
        a = int((t ** 1.8) * 58)
        od.line([(edge, 0), (edge, TEX_H)], fill=(48, 38, 26, a))
        od.line([(TEX_W - 1 - edge, 0), (TEX_W - 1 - edge, TEX_H)], fill=(48, 38, 26, a))
        od.line([(0, TEX_H - 1 - edge), (TEX_W, TEX_H - 1 - edge)], fill=(48, 38, 26, a))

    aged = Image.alpha_composite(aged, overlay)

    # 8. Visible perforated top tear slots just below the 3D binding strip (y = 144)
    perf = Image.new("RGBA", (TEX_W, TEX_H), (0, 0, 0, 0))
    pd = ImageDraw.Draw(perf)
    for x in range(24, TEX_W - 24, 20):
        pd.rounded_rectangle((x, 143, x + 10, 147), radius=1, fill=(46, 36, 25, 175))
        pd.line([(x + 1, 148), (x + 9, 148)], fill=(224, 214, 190, 95), width=1)
    aged = Image.alpha_composite(aged, perf)
    return aged


def draw_printed_form(base_img, lang):
    form = Image.new("RGBA", (TEX_W, TEX_H), (0, 0, 0, 0))
    d = ImageDraw.Draw(form)

    ink_dark = (34, 28, 21, 228)
    ink_mid = (54, 45, 35, 202)
    ink_soft = (74, 64, 50, 168)
    rule_h = (80, 84, 76, 120)
    rule_group = (96, 86, 72, 62)
    margin_red = (132, 62, 54, 148)

    f_micro = load_font("times.ttf", 15)
    f_title = load_font("georgiab.ttf", 34)
    f_label = load_font("timesbd.ttf", 22)
    f_row = load_font("times.ttf", 19)
    f_foot_small = load_font("timesi.ttf", 15)

    if lang == "ru":
        top_code = "\u041a\u0420\u0418\u0413\u0421\u041c\u0410\u0420\u0418\u041d\u0415 \u00b7 \u0424\u041e\u0420\u041c\u0410 39 \u00b7 \u0420\u0410\u0414\u0418\u041e\u0420\u0423\u0411\u041a\u0410"
        title = "\u0420\u0410\u0414\u0418\u041e\u0411\u041b\u041e\u041a\u041d\u041e\u0422"
        sheet_lbl = "\u041b\u0418\u0421\u0422:"
        session_lbl = "\u042d\u0424\u0418\u0420:"
        dot_lbl = "\u0422\u041e\u0427\u041a\u0418:"
        dash_lbl = "\u0422\u0418\u0420\u0415:"
        df_lbl = "\u041f\u0415\u041b\u0415\u041d\u0413:"
        dec_lbl = "\u0420\u0410\u0421\u0428\u0418\u0424\u0420\u041e\u0412\u041a\u0410:"
        foot_note = "\u041c.\u0414\u0412. 906 \u00b7 1939"
        sheet_x = 740
        dot_x, dash_x, df_x = 54, 340, 610
        dot_line_x, dash_line_x, df_line_x = 160, 424, 728
        dec_line_x = 264
    elif lang == "de":
        top_code = "KRIEGSMARINE \u00b7 VORDRUCK 39 \u00b7 FUNKRAUM"
        title = "FUNK-NOTIZBLOCK"
        sheet_lbl = "BLATT:"
        session_lbl = "FUNK:"
        dot_lbl = "PUNKTE:"
        dash_lbl = "STRICHE:"
        df_lbl = "PEILUNG:"
        dec_lbl = "KLARTEXT:"
        foot_note = "M.DV. 906 \u00b7 1939"
        sheet_x = 724
        dot_x, dash_x, df_x = 54, 340, 620
        dot_line_x, dash_line_x, df_line_x = 166, 462, 744
        dec_line_x = 212
    else:
        top_code = "KRIEGSMARINE \u00b7 FORM 39 \u00b7 RADIO ROOM"
        title = "RADIO NOTEPAD"
        sheet_lbl = "SHEET:"
        session_lbl = "LOG:"
        dot_lbl = "DOTS:"
        dash_lbl = "DASHES:"
        df_lbl = "DF BAR:"
        dec_lbl = "DECODED:"
        foot_note = "M.DV. 906 \u00b7 1939"
        sheet_x = 728
        dot_x, dash_x, df_x = 54, 330, 618
        dot_line_x, dash_line_x, df_line_x = 136, 444, 728
        dec_line_x = 200

    fraktur_alpha = Image.open(SRC_FRAKTUR).convert("RGBA").split()[3] if os.path.isfile(SRC_FRAKTUR) else None

    # Outer classic 1939 thin naval ledger frame (clear below perforation y=144)
    d.rectangle((34, 158, 990, 1410), outline=(66, 56, 44, 134), width=2)
    d.rectangle((39, 163, 985, 1405), outline=(66, 56, 44, 74), width=1)

    # Header band (y = 166..244)
    if fraktur_alpha is not None:
        draw_fraktur_text(form, fraktur_alpha, 54, 161, top_code, 26, ink_soft)
        draw_fraktur_text(form, fraktur_alpha, 54, 181, title, 56, ink_dark)
        sheet_end = draw_fraktur_text(form, fraktur_alpha, sheet_x, 195, sheet_lbl, 34, ink_mid)
        d.line([(max(sheet_end + 8, sheet_x + 88), 230), (972, 230)], fill=rule_h, width=1)
    else:
        d.text((54, 166), top_code, font=f_micro, fill=ink_soft)
        d.text((54, 190), title, font=f_title, fill=ink_dark)
        d.text((sheet_x, 202), sheet_lbl, font=f_label, fill=ink_mid)
        d.line([(sheet_x + 92, 230), (972, 230)], fill=rule_h, width=1)

    # Double letterpress rule under header
    d.line([(40, 240), (984, 240)], fill=ink_dark, width=3)
    d.line([(40, 246), (984, 246)], fill=ink_soft, width=1)

    # Session info row (y = 250..304)
    if fraktur_alpha is not None:
        sess_end = draw_fraktur_text(form, fraktur_alpha, 54, 256, session_lbl, 34, ink_mid)
    else:
        d.text((54, 264), session_lbl, font=f_label, fill=ink_mid)
        sess_end = 136
    d.line([(40, 304), (984, 304)], fill=ink_mid, width=2)

    # Left vertical crimson-sepia ledger margin line (runs through Morse area)
    d.line([(98, 304), (98, 1244)], fill=margin_red, width=2)

    # 14 ruled Morse rows (FirstMorseRowY = 342, RowStepPx = 64 — matches NotepadPageRenderer.cs)
    first_row_y = 342
    row_step = 64
    left_morse_x = 112
    right_morse_x = 972
    cell_w = float(right_morse_x - left_morse_x) / 26.0

    # Faint vertical 5-character Enigma/Morse telegraph group guides
    for col in (5, 10, 15, 20, 25):
        gx = int(left_morse_x + col * cell_w)
        d.line([(gx, 306), (gx, 1242)], fill=rule_group, width=1)

    for r in range(14):
        cy = first_row_y + r * row_step
        line_y = cy + 20
        d.line([(40, line_y), (984, line_y)], fill=rule_h, width=1)
        num = f"{r + 1:02d}"
        if fraktur_alpha is not None:
            draw_fraktur_text(form, fraktur_alpha, 54, cy - 16, num, 30, ink_soft)
        else:
            d.text((56, cy - 11), num, font=f_row, fill=ink_soft)

    # Double letterpress rule above footer summary box
    d.line([(40, 1244), (984, 1244)], fill=ink_dark, width=3)
    d.line([(40, 1250), (984, 1250)], fill=ink_soft, width=1)

    # Footer row 1: counts (dot / dash / df)
    if fraktur_alpha is not None:
        d_end = draw_fraktur_text(form, fraktur_alpha, dot_x, 1260, dot_lbl, 34, ink_mid)
        s_end = draw_fraktur_text(form, fraktur_alpha, dash_x, 1260, dash_lbl, 34, ink_mid)
        f_end = draw_fraktur_text(form, fraktur_alpha, df_x, 1260, df_lbl, 34, ink_mid)
        d.line([(max(dot_line_x, d_end + 8), 1296), (dash_x - 24, 1296)], fill=rule_h, width=1)
        d.line([(max(dash_line_x, s_end + 8), 1296), (df_x - 24, 1296)], fill=rule_h, width=1)
        d.line([(max(df_line_x, f_end + 8), 1296), (968, 1296)], fill=rule_h, width=1)
        d.line([(40, 1312), (984, 1312)], fill=rule_h, width=1)
        dec_end = draw_fraktur_text(form, fraktur_alpha, 54, 1322, dec_lbl, 34, ink_mid)
        d.line([(max(dec_line_x, dec_end + 10), 1360), (968, 1360)], fill=rule_h, width=1)
        draw_fraktur_text(form, fraktur_alpha, 774, 1372, foot_note, 26, (84, 74, 58, 146))
        print(f"[{lang}] end_x -> sheet:{sheet_end} sess:{sess_end} dot:{d_end} dash:{s_end} df:{f_end} dec:{dec_end}")
    else:
        d.text((dot_x, 1268), dot_lbl, font=f_label, fill=ink_mid)
        d.line([(dot_line_x, 1296), (dash_x - 24, 1296)], fill=rule_h, width=1)
        d.text((dash_x, 1268), dash_lbl, font=f_label, fill=ink_mid)
        d.line([(dash_line_x, 1296), (df_x - 24, 1296)], fill=rule_h, width=1)
        d.text((df_x, 1268), df_lbl, font=f_label, fill=ink_mid)
        d.line([(df_line_x, 1296), (968, 1296)], fill=rule_h, width=1)
        d.line([(40, 1312), (984, 1312)], fill=rule_h, width=1)
        d.text((54, 1330), dec_lbl, font=f_label, fill=ink_mid)
        d.line([(dec_line_x, 1360), (968, 1360)], fill=rule_h, width=1)
        d.text((788, 1378), foot_note, font=f_foot_small, fill=(84, 74, 58, 136))

    form = form.filter(ImageFilter.GaussianBlur(0.35))
    merged = Image.alpha_composite(base_img, form)
    return merged.convert("RGB")


def draw_fraktur_text(canvas, src_alpha, start_x, top_y, text, cell_h_px, color_rgba):
    cw = src_alpha.width / float(ATLAS_COLS)
    ch = src_alpha.height / float(ATLAS_ROWS)
    scale = cell_h_px / ch
    x = float(start_x)
    r, g, b, a_max = color_rgba

    for ch_sym in text.upper():
        if ch_sym == " ":
            x += cell_h_px * 0.28
            continue
        idx = ATLAS_CHARSET.find(ch_sym)
        if idx < 0:
            x += cell_h_px * 0.28
            continue
        col = idx % ATLAS_COLS
        row = idx // ATLAS_COLS
        x0 = int(round(col * cw))
        y0 = int(round(row * ch))
        x1 = int(round((col + 1) * cw))
        y1 = int(round((row + 1) * ch))
        cell_a = src_alpha.crop((x0, y0, x1, y1))
        bb = cell_a.point(lambda v: 255 if v > 16 else 0).getbbox()
        if bb is None:
            continue
        # Crop horizontally to actual glyph ink width for authentic proportional letterpress kerning
        glyph_a = cell_a.crop((bb[0], 0, bb[2], cell_a.height))
        gw = max(1, int(round(glyph_a.width * scale)))
        gh = max(1, int(round(glyph_a.height * scale)))
        resized_a = glyph_a.resize((gw, gh), Image.Resampling.LANCZOS)
        if a_max < 255:
            resized_a = resized_a.point(lambda v: int(v * a_max / 255))
        tint = Image.new("RGBA", (gw, gh), (r, g, b, 255))
        tint.putalpha(resized_a)
        canvas.alpha_composite(tint, (int(round(x)), int(round(top_y))))
        x += gw + max(1.5, cell_h_px * 0.055)
    return int(round(x))


def build_font_atlas():
    atlas_w = ATLAS_COLS * CELL_W
    atlas_h = ATLAS_ROWS * CELL_H
    if os.path.isfile(SRC_FRAKTUR):
        src = Image.open(SRC_FRAKTUR).convert("RGBA")
        src_alpha = src.split()[3]
        cw = src.width / float(ATLAS_COLS)
        ch = src.height / float(ATLAS_ROWS)
        atlas = Image.new("RGBA", (atlas_w, atlas_h), (255, 255, 255, 0))
        for idx, ch_sym in enumerate(ATLAS_CHARSET):
            if idx >= ATLAS_COLS * ATLAS_ROWS or ch_sym == " ":
                continue
            col = idx % ATLAS_COLS
            row = idx // ATLAS_COLS
            x0 = int(round(col * cw))
            y0 = int(round(row * ch))
            x1 = int(round((col + 1) * cw))
            y1 = int(round((row + 1) * ch))
            cell_a = src_alpha.crop((x0, y0, x1, y1))
            bb = cell_a.getbbox()
            if bb is None:
                continue
            # Keep exact vertical baseline while horizontally centering inside 32x48 cell with 1px padding
            glyph_strip = cell_a.crop((bb[0], 0, bb[2], cell_a.height))
            scale = min((CELL_W - 2.0) / float(max(1, glyph_strip.width)), CELL_H / float(cell_a.height))
            nw = max(1, int(round(glyph_strip.width * scale)))
            nh = max(1, int(round(glyph_strip.height * scale)))
            scaled_a = glyph_strip.resize((nw, nh), Image.Resampling.LANCZOS)
            white = Image.new("RGBA", (nw, nh), (255, 255, 255, 255))
            white.putalpha(scaled_a)
            dx = col * CELL_W + (CELL_W - nw) // 2
            dy = row * CELL_H + (CELL_H - nh) // 2
            atlas.alpha_composite(white, (dx, dy))
        return atlas

    atlas = Image.new("RGBA", (atlas_w, atlas_h), (255, 255, 255, 0))
    d = ImageDraw.Draw(atlas)
    font = load_font("courbd.ttf", 30)

    # Shared typographical baseline so '.', ',', ':', '-', and capitals align naturally
    ref_bbox = d.textbbox((0, 0), "A", font=font)
    ref_h = ref_bbox[3] - ref_bbox[1]
    shared_oy_offset = (CELL_H - ref_h) // 2 - ref_bbox[1] - 1

    for idx, ch in enumerate(ATLAS_CHARSET):
        if idx >= ATLAS_COLS * ATLAS_ROWS:
            break
        col = idx % ATLAS_COLS
        row = idx // ATLAS_COLS
        cx = col * CELL_W
        cy = row * CELL_H
        if ch == " ":
            continue
        bbox = d.textbbox((0, 0), ch, font=font)
        gw = bbox[2] - bbox[0]
        ox = cx + (CELL_W - gw) // 2 - bbox[0]
        oy = cy + shared_oy_offset
        d.text((ox, oy), ch, font=font, fill=(255, 255, 255, 255))

    return atlas


def build_binding_cloth():
    w, h = 512, 128
    img = Image.new("RGB", (w, h), (38, 36, 31))
    px = img.load()
    rng = random.Random(19391)
    for y in range(h):
        edge_wear = max(0.0, 1.0 - y / 18.0) * 22.0 + max(0.0, (y - (h - 14)) / 14.0) * 14.0
        for x in range(w):
            weave = ((x & 3) == 0) * 5 + ((y & 3) == 0) * 4 + (((x + y) & 1) * 3)
            grain = rng.randint(-6, 6)
            r = int(max(12, min(255, 42 + weave + grain + edge_wear)))
            g = int(max(12, min(255, 39 + weave + grain + edge_wear * 0.92)))
            b = int(max(12, min(255, 33 + weave + grain + edge_wear * 0.78)))
            px[x, y] = (r, g, b)

    rgba = img.convert("RGBA")
    ov = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    od = ImageDraw.Draw(ov)
    for sx in (int(w * 0.24), int(w * 0.76)):
        od.ellipse((sx - 28, h // 2 - 14, sx + 28, h // 2 + 14), fill=(96, 52, 26, 58))
        od.ellipse((sx - 16, h // 2 - 8, sx + 16, h // 2 + 8), fill=(72, 34, 16, 72))
    for _ in range(18):
        x0 = rng.randint(0, w - 40)
        y0 = rng.randint(6, h - 6)
        od.line([(x0, y0), (x0 + rng.randint(15, 55), y0 + rng.randint(-3, 3))], fill=(118, 108, 90, 26), width=1)
    ov = ov.filter(ImageFilter.GaussianBlur(2.0))
    return Image.alpha_composite(rgba, ov).convert("RGB")


def build_paper_edge():
    w, h = 512, 128
    img = Image.new("RGB", (w, h), (186, 174, 146))
    px = img.load()
    rng = random.Random(19392)
    row_tint = [rng.randint(-18, 12) for _ in range(h)]
    for y in range(h):
        seam = -16 if (y % 5 == 0) else 0
        for x in range(w):
            thumb = -22.0 * math.exp(-(((x - w * 0.72) / 95.0) ** 2))
            g = rng.randint(-4, 4) + row_tint[y] + seam + thumb
            r = int(max(40, min(230, 188 + g)))
            gr = int(max(36, min(220, 175 + g * 0.96)))
            b = int(max(28, min(198, 144 + g * 0.88)))
            px[x, y] = (r, gr, b)
    return img.filter(ImageFilter.GaussianBlur(0.5))


def build_backboard_cardboard():
    w, h = 512, 512
    img = Image.new("RGB", (w, h), (76, 65, 50))
    px = img.load()
    rng = random.Random(19393)
    for y in range(h):
        for x in range(w):
            v = rng.randint(-12, 12)
            if rng.random() < 0.03:
                v += rng.randint(-26, 22)
            r = int(max(24, min(160, 78 + v)))
            g = int(max(20, min(145, 66 + v * 0.92)))
            b = int(max(16, min(125, 50 + v * 0.82)))
            px[x, y] = (r, g, b)
    rgba = img.convert("RGBA")
    ov = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    od = ImageDraw.Draw(ov)
    for e in range(20):
        a = int(((1.0 - e / 20.0) ** 1.7) * 70)
        od.rectangle((e, e, w - 1 - e, h - 1 - e), outline=(34, 26, 18, a))
    return Image.alpha_composite(rgba, ov).convert("RGB")


def build_staple_metal():
    w, h = 128, 64
    img = Image.new("RGB", (w, h), (108, 102, 92))
    px = img.load()
    rng = random.Random(19394)
    for y in range(h):
        for x in range(w):
            rust = 1.0 if rng.random() < 0.14 else 0.0
            n = rng.randint(-12, 12)
            r = int(max(30, min(200, 114 + n + rust * 24)))
            g = int(max(24, min(180, 106 + n - rust * 22)))
            b = int(max(18, min(170, 96 + n - rust * 38)))
            px[x, y] = (r, g, b)
    return img.filter(ImageFilter.GaussianBlur(0.8))


def build_pencil_wood():
    w, h = 256, 256
    img = Image.new("RGB", (w, h), (44, 58, 66))
    px = img.load()
    rng = random.Random(19395)
    for y in range(h):
        for x in range(w):
            facet_edge = abs(((x / (w / 6.0)) % 1.0) - 0.5)
            chip = 1.0 if (facet_edge > 0.44 and rng.random() < 0.35) else 0.0
            grain = int(6 * math.sin(y * 0.25 + x * 0.08)) + rng.randint(-5, 5)
            if chip > 0.5:
                r = int(max(30, min(210, 142 + grain)))
                g = int(max(26, min(190, 118 + grain)))
                b = int(max(20, min(160, 86 + grain)))
            else:
                r = int(max(18, min(160, 44 + grain)))
                g = int(max(22, min(165, 58 + grain)))
                b = int(max(26, min(170, 66 + grain)))
            px[x, y] = (r, g, b)
    d = ImageDraw.Draw(img)
    d.line([(0, 214), (w, 214)], fill=(154, 130, 74), width=3)
    d.line([(0, 222), (w, 222)], fill=(140, 118, 68), width=2)
    return img


def build_pencil_cone():
    w, h = 128, 128
    img = Image.new("RGB", (w, h), (168, 134, 96))
    px = img.load()
    rng = random.Random(19396)
    for y in range(h):
        tip_dark = max(0.0, 1.0 - y / 34.0) * 48.0
        for x in range(w):
            streak = int(10 * math.sin(x * 0.45 + y * 0.05)) + rng.randint(-5, 5)
            r = int(max(40, min(225, 168 + streak - tip_dark)))
            g = int(max(32, min(200, 134 + streak * 0.9 - tip_dark)))
            b = int(max(24, min(170, 96 + streak * 0.8 - tip_dark * 0.8)))
            px[x, y] = (r, g, b)
    return img


def build_pencil_ferrule():
    w, h = 128, 64
    img = Image.new("RGB", (w, h), (132, 108, 62))
    px = img.load()
    rng = random.Random(19397)
    for y in range(h):
        crimp = -24 if (y in (14, 15, 28, 29, 44, 45)) else (14 if (y in (16, 30, 46)) else 0)
        for x in range(w):
            tarnish = int(14 * math.sin(x * 0.14 + y * 0.2)) + rng.randint(-7, 7) + crimp
            r = int(max(30, min(215, 136 + tarnish)))
            g = int(max(24, min(195, 112 + tarnish * 0.9)))
            b = int(max(14, min(145, 64 + tarnish * 0.7)))
            px[x, y] = (r, g, b)
    return img


def main():
    if not os.path.isfile(SRC_SOL):
        raise FileNotFoundError(f"Missing source parchment: {SRC_SOL}")
    os.makedirs(OUT_DIR, exist_ok=True)

    # Remove stale PNG sheets if switching to compact JPEG Q92
    for stale in ("sheet_ru.png", "sheet_de.png", "sheet_en.png", "sheet_back.png"):
        sp = os.path.join(OUT_DIR, stale)
        if os.path.isfile(sp):
            os.remove(sp)

    base_front = build_base_aged_parchment(SRC_SOL, flip_h=False)
    for lang in ("ru", "de", "en"):
        sheet = draw_printed_form(base_front, lang)
        out_path = os.path.join(OUT_DIR, f"sheet_{lang}.jpg")
        sheet.save(out_path, "JPEG", quality=92, optimize=True)
        print(f"Wrote {out_path} ({os.path.getsize(out_path)} bytes)")

    sheet_back = build_base_aged_parchment(SRC_SOL, flip_h=True).convert("RGB")
    back_path = os.path.join(OUT_DIR, "sheet_back.jpg")
    sheet_back.save(back_path, "JPEG", quality=92, optimize=True)
    print(f"Wrote {back_path} ({os.path.getsize(back_path)} bytes)")

    atlas = build_font_atlas()
    atlas_path = os.path.join(OUT_DIR, "font_atlas.png")
    atlas.save(atlas_path, "PNG", optimize=True)
    print(f"Wrote {atlas_path} ({os.path.getsize(atlas_path)} bytes)")

    extras = {
        "binding_cloth.png": build_binding_cloth(),
        "paper_edge.png": build_paper_edge(),
        "backboard_cardboard.png": build_backboard_cardboard(),
        "staple_metal.png": build_staple_metal(),
        "pencil_wood.png": build_pencil_wood(),
        "pencil_cone.png": build_pencil_cone(),
        "pencil_ferrule.png": build_pencil_ferrule(),
    }
    for name, im in extras.items():
        p = os.path.join(OUT_DIR, name)
        im.save(p, "PNG", optimize=True)
        print(f"Wrote {p} ({os.path.getsize(p)} bytes)")


if __name__ == "__main__":
    main()
