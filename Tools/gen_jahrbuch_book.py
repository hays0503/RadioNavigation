#!/usr/bin/env python3
"""
Generate Books/nautisches-jahrbuch/book.json and locales/{de,ru,en}.json.

Aries and Nautical Twilight tables come from documents-readonly/celestian-navigation-sh5;
the Sun and planet pages are generated from JPL DE421 (Tools/solar-sight/build_sun_ephemeris.py,
build_planet_ephemeris.py), the Moon pages from the mod's ephemeris (Dev/MoonAlmanacExport). Page order, TOC targets and the worked example
are derived from the extracted tables, so this script must be re-run whenever the extractor
(sh5_pdf_extract.py) changes. Table pages are "shared" (language-neutral, compiled once).

Usage: python Tools/gen_jahrbuch_book.py
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from almanac_book_pages import MOON_DAYS_PER_PAGE, moon_calendar, moon_page_count
from sh5_pdf_extract import (  # noqa: E402
    extract_aries_pages,
    extract_twilight_pages,
)
from almanac_book_pages import PLANET_DATA, PLANET_IDS, load_sun_pages  # noqa: E402

REPO_ROOT = Path(__file__).resolve().parent.parent
BOOK_DIR = REPO_ROOT / "Books" / "nautisches-jahrbuch"
YEARS = list(range(1939, 1946))
FRONT_PAGES = 7  # inside cover, title, toc, four instruction pages

MONTHS = {
    "de": ["Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August",
           "September", "Oktober", "November", "Dezember"],
    "ru": ["январь", "февраль", "март", "апрель", "май", "июнь", "июль", "август",
           "сентябрь", "октябрь", "ноябрь", "декабрь"],
    "en": ["January", "February", "March", "April", "May", "June", "July", "August",
           "September", "October", "November", "December"],
}


def _page_with_date(starts, month, day):
    """Index of the last page whose first date is <= (month, day)."""
    hit = 0
    for i, md in enumerate(starts):
        if md <= (month, day):
            hit = i
    return hit


def _fmt(deg, minutes, signed=False):
    sign = ""
    if signed:
        sign = "+" if deg >= 0 else "−"
    a = abs(deg)
    d = int(a)
    m = round((a - d) * 60.0 + minutes, 1)
    if m >= 60.0:
        d, m = d + 1, m - 60.0
    return f"{sign}{d}°{m:04.1f}′"


def worked_example(sun_pages, sun_first):
    """Sun GHA/Dec for 15 Jun 1942, 14h37m00s UTC, interpolated exactly as the book instructs."""
    month, day, year, hh, mm = 6, 15, 1942, 14, 37
    starts = [(p["days"][0]["month"], p["days"][0]["day"]) for p in sun_pages]
    pi = _page_with_date(starts, month, day)
    dd = next(d for d in sun_pages[pi]["days"] if (d["month"], d["day"]) == (month, day))
    base_h = (hh // 4) * 4
    row = next(r for r in dd["rows"] if r["hour"] == base_h)
    gha_t, dec_t = row["cells"][YEARS.index(year)]
    d_per_4h = row["d"] / 10.0            # arc minutes per 4 h (declination)
    g_per_4h = row["g"] / 10.0            # arc minutes per 4 h (GHA beyond 15 deg/h)
    dt_h = (hh - base_h) + mm / 60.0
    inc_h = 15.0 * (hh - base_h)          # Sun increment for whole hours (deg)
    inc_m = 15.0 * mm / 60.0              # Sun increment for minutes (deg)
    g_corr = g_per_4h * dt_h / 4.0        # arc minutes
    gha = (gha_t / 600.0 + inc_h + inc_m + g_corr / 60.0) % 360.0
    dec0 = dec_t / 600.0
    d_corr = d_per_4h * dt_h / 4.0        # arc minutes
    dec = dec0 + d_corr / 60.0
    lon_w = 25.0
    lha = (gha - lon_w) % 360.0
    return {
        "page_printed": sun_first + pi,
        "gha0": _fmt(gha_t / 600.0, 0.0), "g": f"{g_per_4h:+.1f}′", "g_corr": f"{g_corr:+.1f}′", "base_h": f"{base_h:02d}",
        "dec0": _fmt(dec0, 0.0, True), "d": f"{d_per_4h:+.1f}′",
        "inc_h": _fmt(inc_h, 0.0), "inc_m": _fmt(inc_m, 0.0),
        "gha": _fmt(gha, 0.0), "d_corr": f"{d_corr:+.1f}′",
        "dec": _fmt(dec, 0.0, True), "lha": _fmt(lha, 0.0),
        "dt": f"{hh - base_h}h{mm:02d}m",
    }


def planet_example():
    """Venus, 20 Apr 1940, 21h15m GMT, DR 47°30' N 18°15' W, read from the printed planet page.

    Hs is the topocentric altitude (DE421) plus the dip of a 5 m eye, so the
    worked reduction closes at a = 0.0 and proves the page and the rule."""
    import math
    data = json.loads(PLANET_DATA.read_text(encoding="utf-8"))
    venus = data["planets"][0]
    yi = YEARS.index(1940)
    g0, d0 = venus["months"][3]["days"][19]["rows"][1]["cells"][yi]
    g1, d1 = venus["months"][3]["days"][20]["rows"][0]["cells"][yi]
    f = (9 + 15 / 60) / 12
    dg = (g1 - g0) % 216000
    gha_t = round(g0 + f * dg) % 216000
    dec_t = round(d0 + f * (d1 - d0))
    lat, lon_w = 47.5, 18.25
    lha_t = (gha_t - round(lon_w * 600)) % 216000
    r = math.pi / 180
    dec, lha = dec_t / 600, lha_t / 600
    hc = math.degrees(math.asin(math.sin(lat * r) * math.sin(dec * r)
                                + math.cos(lat * r) * math.cos(dec * r) * math.cos(lha * r)))
    az = math.degrees(math.atan2(-math.cos(dec * r) * math.sin(lha * r),
                                 math.sin(dec * r) * math.cos(lat * r)
                                 - math.cos(dec * r) * math.sin(lat * r) * math.cos(lha * r))) % 360
    hp = data["hp"]["venus"][yi][(4 - 1) * 2 + 1] / 10.0
    ho_t = 29 * 600 + 59  # 29°05.9', DE421 topocentric 29°05.91'
    dip = 1.93 * math.sqrt(5.0)  # geometric, without terrestrial refraction: what the mod subtracts
    hs_t = ho_t + round(dip * 10)
    p_corr = hp * math.cos(ho_t / 600 * r)
    hc_t = round(hc * 600)
    a = (ho_t + round(p_corr * 10) - hc_t) / 10.0

    def dm(t, signed=False):
        sign = ("+" if t >= 0 else "−") if signed else ""
        deg, rem = divmod(abs(int(t)), 600)
        return f"{sign}{deg}°{rem / 10:04.1f}′"
    return {
        "gha0": dm(g0), "gha1": dm(g1), "dg": dm(dg), "f": f"{f:.4f}", "fdg": dm(round(f * dg)),
        "gha": dm(gha_t), "dec0": dm(d0, True), "dec1": dm(d1, True), "fdd": f"{f * (d1 - d0) / 10:+.1f}′",
        "dec": dm(dec_t, True), "lha": dm(lha_t), "hc": dm(hc_t), "az": f"{az:.1f}°",
        "hs": dm(hs_t), "dip": f"{dip:.1f}′", "ho": dm(ho_t), "hp": f"{hp:.1f}′", "p": f"{p_corr:+.1f}′",
        "hop": dm(ho_t + round(p_corr * 10)), "a": f"{a:+.1f}",
    }


def build():
    aries = extract_aries_pages()
    sun = load_sun_pages()
    tw_n = extract_twilight_pages("N")
    tw_s = extract_twilight_pages("S")

    pages = []

    def add(page):
        page["side"] = "left" if len(pages) % 2 == 0 else "right"
        page["printedPage"] = page.get("printedPage", str(len(pages)))
        pages.append(page)

    add({"kind": "inside_cover", "printedPage": "", "stampKey": "p0.stamp",
         "noticeTitleKey": "p0.notice_title", "noticeBodyKey": "p0.notice_body",
         "copyNoteKey": "p0.copy_note"})
    add({"kind": "title_page", "printedPage": "I", "topDocKey": "p1.doc_code",
         "editionKey": "p1.edition", "authorityKey": "p1.authority", "titleKey": "p1.title",
         "subtitleKey": "p1.subtitle", "descKey": "p1.desc", "footerKey": "p1.footer"})
    add({"kind": "toc_page", "headerKey": "hdr.book", "titleKey": "toc.heading", "hintKey": "toc.hint"})
    add({"kind": "article", "headerKey": "hdr.use", "titleKey": "p3.title", "blocks": [
        {"type": "subhead", "key": "p3.s1"},
        {"type": "numbered", "num": "1", "key": "p3.n1"},
        {"type": "numbered", "num": "2", "key": "p3.n2"},
        {"type": "numbered", "num": "3", "key": "p3.n3"},
        {"type": "example", "titleKey": "p3.ex_title", "rowsKey": "p3.ex_rows"},
        {"type": "callout", "key": "p3.callout"},
    ]})
    add({"kind": "article", "headerKey": "hdr.use", "titleKey": "p4.title", "blocks": [
        {"type": "subhead", "key": "p4.s1"},
        {"type": "numbered", "num": "4", "key": "p4.n4"},
        {"type": "numbered", "num": "5", "key": "p4.n5"},
        {"type": "kv_table", "headersKey": "p4.tz_hdr", "rowsKey": "p4.tz_rows"},
        {"type": "subhead", "key": "p4.s2"},
        {"type": "kv_table", "headersKey": "p4.idx_hdr", "rowsKey": "p4.idx_rows"},
        {"type": "footnote", "key": "p4.footnote"},
    ]})
    add({"kind": "article", "headerKey": "hdr.use", "titleKey": "p5.title", "blocks": [
        {"type": "subhead", "key": "p5.s1"},
        {"type": "numbered", "num": "6", "key": "p5.n6"},
        {"type": "numbered", "num": "7", "key": "p5.n7"},
        {"type": "numbered", "num": "8", "key": "p5.n8"},
        {"type": "example", "titleKey": "p5.ex_title", "rowsKey": "p5.ex_rows"},
        {"type": "callout", "key": "p5.callout"},
    ]})
    add({"kind": "article", "headerKey": "hdr.use", "titleKey": "p6.title", "blocks": [
        {"type": "subhead", "key": "p6.s1"},
        {"type": "numbered", "num": "9", "key": "p6.n9"},
        {"type": "numbered", "num": "10", "key": "p6.n10"},
        {"type": "numbered", "num": "11", "key": "p6.n11"},
        {"type": "example", "titleKey": "p6.ex_title", "rowsKey": "p6.ex_rows"},
        {"type": "callout", "key": "p6.callout"},
    ]})
    assert len(pages) == FRONT_PAGES

    aries_first = len(pages)
    for i in range(len(aries)):
        add({"kind": "almanac_aries", "shared": True, "ariesPageIndex": i})
    sun_first = len(pages)
    for i in range(len(sun)):
        add({"kind": "almanac_sun", "shared": True, "sunPageIndex": i})
    moon_first = len(pages)
    for i in range(moon_page_count()):
        add({"kind": "almanac_moon", "shared": True, "moonPageIndex": i})
    planet_first = len(pages)
    for pid in PLANET_IDS:
        for month in range(1, 13):
            add({"kind": "almanac_planet", "shared": True, "planet": pid, "month": month})
    twn_first = len(pages)
    for i in range(len(tw_n)):
        add({"kind": "almanac_twilight", "shared": True, "hemisphere": "N", "twilightPageIndex": i})
    tws_first = len(pages)
    for i in range(len(tw_s)):
        add({"kind": "almanac_twilight", "shared": True, "hemisphere": "S", "twilightPageIndex": i})
    if len(pages) % 2 == 1:
        add({"kind": "article", "headerKey": "hdr.book", "titleKey": "pEnd.title",
             "blocks": [{"type": "callout", "key": "pEnd.body"}]})

    aries_starts = [p["pairs"][0]["left_date"] for p in aries]
    sun_starts = [(p["days"][0]["month"], p["days"][0]["day"]) for p in sun]
    aries_jul = aries_first + _page_with_date(aries_starts, 7, 1)

    def chapter(cid, key, page_idx):
        return {"id": cid, "titleKey": key, "targetSpread": page_idx // 2,
                "printedPage": pages[page_idx]["printedPage"]}

    chapters = [
        chapter("title", "toc.title", 1),
        chapter("use", "toc.use", 3),
        chapter("moonuse", "toc.moonuse", 5),
        chapter("planetuse", "toc.planetuse", 6),
        chapter("aries1", "toc.aries1", aries_first),
        chapter("aries2", "toc.aries2", aries_jul),
    ]
    for m in range(1, 13):
        chapters.append(chapter(f"sun{m:02d}", f"toc.sun{m:02d}", sun_first + _page_with_date(sun_starts, m, 1)))
    moon_jul = moon_first + moon_calendar().index((7, 1)) // MOON_DAYS_PER_PAGE
    chapters.append(chapter("moon1", "toc.moon1", moon_first))
    chapters.append(chapter("moon2", "toc.moon2", moon_jul))
    for k, pid in enumerate(PLANET_IDS):
        chapters.append(chapter(pid, f"toc.{pid}", planet_first + 12 * k))
    chapters.append(chapter("twn", "toc.twn", twn_first))
    chapters.append(chapter("tws", "toc.tws", tws_first))

    book = {
        "id": "nautisches-jahrbuch",
        "pageWidth": 1024,
        "pageHeight": 1448,
        "coverTheme": "jahrbuch",
        "languages": ["de", "ru", "en"],
        "chapters": chapters,
        "pages": pages,
    }
    ex = worked_example(sun, sun_first)
    ranges = {
        "aries": f"{aries_first}–{sun_first - 1}",
        "sun": f"{sun_first}–{moon_first - 1}",
        "moon": f"{moon_first}–{planet_first - 1}",
        "planets": f"{planet_first}–{twn_first - 1}",
        "planet_ex": str(planet_first + 3),
        "moon_ex": str(moon_first + moon_calendar().index((3, 1)) // MOON_DAYS_PER_PAGE),
        "twn": f"{twn_first}–{tws_first - 1}",
        "tws": f"{tws_first}–{tws_first + len(tw_s) - 1}",
    }
    ex["planet"] = planet_example()
    return book, ex, ranges


def locales(ex, ranges):
    L = {}
    L["de"] = {
        "bookTitle": "Nautisches Jahrbuch 1939–1945",
        "cover.top": "DEUTSCHE SEEWARTE",
        "cover.main": "NAUTISCHES\nJAHRBUCH",
        "cover.sub": "1939 – 1945 · SONNE · MOND · FRÜHLINGSPUNKT · DÄMMERUNG",
        "cover.bottom": "KRIEGSMARINE · BORDEXEMPLAR",
        "hdr.book": "NAUTISCHES JAHRBUCH 1939–1945",
        "hdr.use": "GEBRAUCHSANWEISUNG",
        "p0.stamp": "NUR FÜR DEN DIENSTGEBRAUCH",
        "p0.notice_title": "Bordexemplar des Navigationsoffiziers",
        "p0.notice_body": "Das Jahrbuch liegt am Kartentisch der Zentrale neben M.Dv. Nr. 655. Alle Zeiten sind Weltzeit (GMT). Die Tafeln gelten für die Jahre 1939 bis 1945 nebeneinander; die Spalte des laufenden Jahres benutzen.",
        "p0.copy_note": "Bordexemplar · Zentrale · Unterseebootswaffe",
        "p1.doc_code": "Nautisches Jahrbuch",
        "p1.edition": "Siebenjahresausgabe 1939–1945",
        "p1.authority": "DEUTSCHE SEEWARTE · HAMBURG",
        "p1.title": "NAUTISCHES JAHRBUCH",
        "p1.subtitle": "SONNE · MOND · PLANETEN · FRÜHLINGSPUNKT γ · DÄMMERUNG",
        "p1.desc": "Greenwicher Stundenwinkel des Frühlingspunktes, Greenwicher Stundenwinkel und Abweichung der Sonne in vierstündigen Abständen, Ort und Horizontalparallaxe des Mondes alle sechs Stunden, Ort von Venus, Mars, Jupiter und Saturn alle zwölf Stunden sowie Beginn und Ende der nautischen Dämmerung für nördliche und südliche Breiten.",
        "p1.footer": "HAMBURG · DEUTSCHE SEEWARTE · 1939",
        "toc.heading": "INHALTSVERZEICHNIS",
        "toc.hint": "Kapitel anklicken zum Aufschlagen · Linke/Rechte Seite blättern · Esc schließt das Buch",
        "toc.title": "Titelblatt",
        "toc.use": "Gebrauchsanweisung und Beispiel",
        "toc.aries1": "Frühlingspunkt γ · Januar – Juni",
        "toc.aries2": "Frühlingspunkt γ · Juli – Dezember",
        "toc.twn": "Nautische Dämmerung · nördliche Breiten",
        "toc.tws": "Nautische Dämmerung · südliche Breiten",
        "toc.moonuse": "Mond: Gebrauch und Beispiel",
        "toc.moon1": "Mond · Januar – Juni",
        "toc.moon2": "Mond · Juli – Dezember",
        "p5.title": "III. Mond",
        "p5.s1": "Stundenwinkel, Abweichung und Horizontalparallaxe",
        "p5.n6": f"**Mond** (S. {ranges['moon']}): GHA und Abweichung δ um 00, 06, 12 und 18 Uhr GMT, je eine Spalte für 1939 bis 1945, darunter die Horizontalparallaxe **HP** des Tages. Der Mond läuft ungleichmäßig (14°19′ bis 14°33′ je Stunde), darum keine Zuwachstafel benutzen, sondern zwischen den beiden Zeilen um die Beobachtung linear einschalten: **GHA = GHA₀ + f × (GHA₁ − GHA₀)**, f = Zeit seit der Zeile / 6 h, ebenso δ.",
        "p5.n7": "Gemessen wird die **Mitte der Mondscheibe** an der Kimm. Ho = Hs + (IB − 1,93′ × √e) / 60: nur die Kimmtiefe wird abgezogen, e = Augeshöhe in Metern (M.Dv. Nr. 655, S. 13); Strahlenbrechung und Halbmesser werden nicht angebracht. Die Tafel gibt den Mondort für den Erdmittelpunkt; deshalb die **Parallaxe P = HP × cos Ho** zu Ho addieren und mit dieser Höhe gegen Hc rechnen.",
        "p5.n8": "Hc und Azimut wie bei der Sonne mit Tafel A/B nach M.Dv. Nr. 655, S. 26–29: LHA = GHA + λ Ost (− λ West). Höhenunterschied **a = (Ho + P) − Hc**.",
        "p5.ex_title": f"Beispiel: Mond am 1. März 1942, 22h30m GMT, Koppelort 47°00′ N 20°00′ W (S. {ranges['moon_ex']})",
        "p5.ex_rows": [
            ["GHA ☾ 18h / 00h (2. März)", "282°10,4′ / 9°10,3′"],
            ["δ ☾ 18h / 00h · HP", "+11°36,5′ / +10°46,2′ · 56,7′"],
            ["f = 4h30m / 6h = 0,75", "ΔGHA 86°59,9′ · Δδ −50,3′"],
            ["GHA ☾ = 282°10,4′ + 65°14,9′", "347°25,3′"],
            ["δ ☾ = 11°36,5′ − 37,7′", "+10°58,8′"],
            ["LHA = 347°25,3′ − 20° W", "327°25,3′"],
            ["Hc · Az (Tafel A/B)", "44°42,3′ · 132,0°"],
            ["Hs 43°59,7′ − Kimmtiefe 5 m 4,3′ (IB 0) = Ho", "43°55,4′"],
            ["P = 56,7′ × cos Ho", "+40,8′"],
            ["a = (Ho + P) − Hc", "44°36,3′ − 44°42,3′ = −6,0 sm (vom Mond weg)"],
        ],
        "p5.callout": "Die Mondtafeln sind aus derselben Ephemeride berechnet, mit der das Bordgerät den Mond auswertet. Die Handrechnung nach dieser Tafel stimmt mit dem Beobachtungsbuch auf etwa 1′ überein.",
        "p3.title": "I. Frühlingspunkt und Sonne",
        "p3.s1": "Stundenwinkel und Abweichung",
        "p3.n1": f"**Frühlingspunkt γ** (S. {ranges['aries']}): GHA γ für 00, 04, 08, 12, 16 und 20 Uhr GMT, je eine Spalte für 1939 bis 1945. Für die Zwischenzeit den Zuwachs **15°02,5′ je Stunde** aus M.Dv. Nr. 655, Anlage IX, addieren. **LHA Stern = GHA γ + λ Ost (− λ West) + SHA Stern.** SHA und δ des Sterns für den Beobachtungstag nach M.Dv. Nr. 655, S. 16.",
        "p3.n2": f"**Sonne** (S. {ranges['sun']}): GHA und Abweichung δ alle 4 Stunden, rechts die Änderungen **d** (Abweichung) und **g** (GHA über 15° je Stunde hinaus) **je 4 Stunden**, neben dem Datum der Halbmesser SD. GHA = GHA₀ + 15° × τ + g [′] × τ [h] / 4; δ = δ₀ + d [′] × τ [h] / 4.",
        "p3.n3": "Die Vorzeichen von d und g sind mitzunehmen: d (+) Abweichung nimmt zu, (−) nimmt ab; g (+) GHA läuft vor, (−) bleibt zurück. Die Werte sind aus der Ephemeride JPL DE421 berechnet (scheinbarer Ort, GMT). LHA Sonne = GHA + λ Ost (− λ West); Höhe und Azimut danach mit Tafel A/B nach M.Dv. Nr. 655, S. 26–29.",
        "p3.ex_title": "Beispiel: Sonne am 15. Juni 1942, 14h37m00s GMT, λ = 25° W",
        "p3.ex_rows": [
            [f"GHA um {ex['base_h']} Uhr (S. {ex['page_printed']}, Spalte 1942)", ex["gha0"]],
            ["Zuwachs 2 Stunden", ex["inc_h"]],
            ["Zuwachs 37 Minuten", ex["inc_m"]],
            [f"Beschickung g × {ex['dt']} / 4 h (g = {ex['g']})", ex["g_corr"]],
            ["GHA ☉ 14h37m", ex["gha"]],
            ["LHA = GHA − 25° W", ex["lha"]],
            [f"δ um {ex['base_h']} Uhr · d je 4 h", f"{ex['dec0']} · {ex['d']}"],
            [f"Beschickung d × {ex['dt']} / 4 h", ex["d_corr"]],
            ["δ ☉ 14h37m", ex["dec"]],
        ],
        "p3.callout": "Für eine Beobachtung nach Mitternacht Datum und Jahr am GMT-Chronometer ablesen. Die erste Tageszeile gehört zu 00 Uhr GMT.",
        "p4.title": "II. Dämmerung und Zeit",
        "p4.s1": "Nautische Dämmerung",
        "p4.n4": f"**Dämmerung** (N S. {ranges['twn']}, S S. {ranges['tws']}). Datum (TT.MM) und Breite aufsuchen. AM bezeichnet das Morgenfenster, PM das Abendfenster. Die Richtzeiten dienen zur Planung. Mit der Beobachtung beginnen, sobald Stern und Kimm zugleich sichtbar sind.",
        "p4.n5": "Zwischen den Breitenspalten interpolieren. Ein Strich bedeutet, dass keine Zeit angegeben ist. Für die Auswertung die GMT des tatsächlichen Kontakts am Chronometer ablesen.",
        "p4.tz_hdr": ["Länge", "LMT → GMT", "Beispiel AM 05:12 LMT"],
        "p4.tz_rows": [
            ["15° W", "+1h00m", "06:12 GMT"],
            ["30° W", "+2h00m", "07:12 GMT"],
            ["45° W", "+3h00m", "08:12 GMT"],
            ["10° O", "−0h40m", "04:32 GMT"],
            ["20° O", "−1h20m", "03:52 GMT"],
        ],
        "p4.s2": "Aufbau des Jahrbuchs",
        "p4.idx_hdr": ["Tafel", "Seiten", "Inhalt"],
        "p4.idx_rows": [
            ["Frühlingspunkt γ", ranges["aries"], "GHA γ · 16 Tage je Seite"],
            ["Sonne", ranges["sun"], "GHA, δ, d, SD · 8 Tage je Seite"],
            ["Mond", ranges["moon"], "GHA, δ alle 6 h, HP · 10 Tage je Seite"],
            ["Planeten", ranges["planets"], "GHA, δ alle 12 h, HP · ein Monat je Seite"],
            ["Dämmerung N", ranges["twn"], "AM/PM LMT · 0° – 65° N"],
            ["Dämmerung S", ranges["tws"], "AM/PM LMT · 0° – 65° S"],
        ],
        "p4.footnote": "Die Vorlage nennt für bestimmte Auslaufhäfen LMT = Tafelzeit + 1 h. Diese Hafenregel ist für UBOAT ungeprüft. Die Uhrzeit der Beobachtung stets am GMT-Chronometer ablesen.",
        "pEnd.title": "Notizen",
        "pEnd.body": "Leerseite für Bordnotizen.",
    }
    L["ru"] = {
        "bookTitle": "Морской астрономический ежегодник 1939–1945",
        "cover.top": "ГЕРМАНСКАЯ МОРСКАЯ ОБСЕРВАТОРИЯ",
        "cover.main": "МОРСКОЙ\nЕЖЕГОДНИК",
        "cover.sub": "1939 – 1945 · СОЛНЦЕ · ЛУНА · ТОЧКА ОВНА · СУМЕРКИ",
        "cover.bottom": "КРИГСМАРИНЕ · БОРТОВОЙ ЭКЗЕМПЛЯР",
        "hdr.book": "NAUTISCHES JAHRBUCH 1939–1945",
        "hdr.use": "ПОРЯДОК ПОЛЬЗОВАНИЯ",
        "p0.stamp": "ДЛЯ СЛУЖЕБНОГО ПОЛЬЗОВАНИЯ",
        "p0.notice_title": "Бортовой экземпляр штурмана",
        "p0.notice_body": "Ежегодник хранится на штурманском столе центрального поста рядом с M.Dv. Nr. 655. Все моменты даны по всемирному времени (GMT). Таблицы содержат 1939–1945 годы рядом; берите столбец текущего года.",
        "p0.copy_note": "Бортовой экземпляр · Центральный пост · Подводные силы",
        "p1.doc_code": "Nautisches Jahrbuch",
        "p1.edition": "Семилетнее издание 1939–1945",
        "p1.authority": "DEUTSCHE SEEWARTE · ГАМБУРГ",
        "p1.title": "МОРСКОЙ ЕЖЕГОДНИК",
        "p1.subtitle": "СОЛНЦЕ · ЛУНА · ПЛАНЕТЫ · ТОЧКА ОВНА γ · СУМЕРКИ",
        "p1.desc": "Гринвичский часовой угол точки Овна, гринвичский часовой угол и склонение Солнца через 4 часа, место и горизонтальный параллакс Луны через 6 часов, место Венеры, Марса, Юпитера и Сатурна через 12 часов, начало и конец навигационных сумерек для северных и южных широт.",
        "p1.footer": "ГАМБУРГ · ГЕРМАНСКАЯ МОРСКАЯ ОБСЕРВАТОРИЯ · 1939",
        "toc.heading": "ОГЛАВЛЕНИЕ",
        "toc.hint": "Нажмите на главу для перехода · Клик по левой/правой странице — листать · Esc — закрыть книгу",
        "toc.title": "Титульный лист",
        "toc.use": "Порядок пользования и пример",
        "toc.aries1": "Точка Овна γ · январь – июнь",
        "toc.aries2": "Точка Овна γ · июль – декабрь",
        "toc.twn": "Навигационные сумерки · северные широты",
        "toc.tws": "Навигационные сумерки · южные широты",
        "toc.moonuse": "Луна: порядок пользования и пример",
        "toc.moon1": "Луна · январь – июнь",
        "toc.moon2": "Луна · июль – декабрь",
        "p5.title": "III. Луна",
        "p5.s1": "Часовой угол, склонение и горизонтальный параллакс",
        "p5.n6": f"**Луна** (с. {ranges['moon']}): GHA и склонение δ на 00, 06, 12 и 18 ч GMT, по столбцу на каждый год 1939–1945, под ними горизонтальный параллакс **HP** на сутки. Луна движется неравномерно (от 14°19′ до 14°33′ в час), поэтому таблицу приращений не применяйте: интерполируйте линейно между двумя строками вокруг замера. **GHA = GHA₀ + f × (GHA₁ − GHA₀)**, f = время от строки / 6 ч; так же для δ.",
        "p5.n7": "Измеряется **центр диска Луны** над горизонтом. Ho = Hs + (ИП − 1,93′ × √e) / 60: вычитают только наклонение горизонта, e — высота глаза в метрах (M.Dv. Nr. 655, с. 13); рефракция и полудиаметр не вносятся. Таблица даёт место Луны для центра Земли, поэтому к Ho прибавьте **параллакс P = HP × cos Ho** и сравнивайте с Hc уже эту высоту.",
        "p5.n8": "Hc и азимут — как для Солнца, по таблице A/B (M.Dv. Nr. 655, с. 26–29): LHA = GHA + λ E (− λ W). Интерцепт **a = (Ho + P) − Hc**.",
        "p5.ex_title": f"Пример: Луна 1 марта 1942 г., 22ч30м GMT, счислимое место 47°00′ N 20°00′ W (с. {ranges['moon_ex']})",
        "p5.ex_rows": [
            ["GHA ☾ 18 ч / 00 ч (2 марта)", "282°10.4′ / 9°10.3′"],
            ["δ ☾ 18 ч / 00 ч · HP", "+11°36.5′ / +10°46.2′ · 56.7′"],
            ["f = 4ч30м / 6 ч = 0.75", "ΔGHA 86°59.9′ · Δδ −50.3′"],
            ["GHA ☾ = 282°10.4′ + 65°14.9′", "347°25.3′"],
            ["δ ☾ = 11°36.5′ − 37.7′", "+10°58.8′"],
            ["LHA = 347°25.3′ − 20° W", "327°25.3′"],
            ["Hc · Az (таблица A/B)", "44°42.3′ · 132.0°"],
            ["Hs 43°59.7′ − наклонение 5 м 4.3′ (ИП 0) = Ho", "43°55.4′"],
            ["P = 56.7′ × cos Ho", "+40.8′"],
            ["a = (Ho + P) − Hc", "44°36.3′ − 44°42.3′ = −6.0 мили (ОТ Луны)"],
        ],
        "p5.callout": "Лунные таблицы рассчитаны по той же эфемериде, по которой бортовой расчёт обрабатывает Луну. Ручной расчёт по ним сходится с журналом наблюдений примерно до 1′.",
        "p3.title": "I. Точка Овна и Солнце",
        "p3.s1": "Часовой угол и склонение",
        "p3.n1": f"**Точка Овна γ** (с. {ranges['aries']}): GHA γ на 00, 04, 08, 12, 16 и 20 ч GMT, по столбцу на каждый год 1939–1945. Для промежуточного момента прибавьте приращение **15°02.5′ в час** по M.Dv. Nr. 655, Приложение IX. **LHA звезды = GHA γ + λ E (− λ W) + SHA звезды.** SHA и δ звезды на день замера — по M.Dv. Nr. 655, с. 16.",
        "p3.n2": f"**Солнце** (с. {ranges['sun']}): GHA и склонение δ через 4 часа, справа изменения **d** (склонение) и **g** (GHA сверх 15° в час) **за 4 часа**, у даты полудиаметр SD. GHA = GHA₀ + 15° × τ + g [′] × τ [ч] / 4; δ = δ₀ + d [′] × τ [ч] / 4.",
        "p3.n3": "Знаки d и g берут как напечатано: d (+) склонение растёт, (−) убывает; g (+) GHA уходит вперёд, (−) отстаёт. Значения рассчитаны по эфемериде JPL DE421 (видимое место, GMT). LHA Солнца = GHA + λ E (− λ W); высоту и азимут затем находят по таблице A/B, M.Dv. Nr. 655, с. 26–29.",
        "p3.ex_title": "Пример: Солнце 15 июня 1942 г., 14ч37м00с GMT, λ = 25° W",
        "p3.ex_rows": [
            [f"GHA на {ex['base_h']} ч (с. {ex['page_printed']}, столбец 1942)", ex["gha0"]],
            ["Приращение за 2 часа", ex["inc_h"]],
            ["Приращение за 37 минут", ex["inc_m"]],
            [f"Поправка g × {ex['dt']} / 4 ч (g = {ex['g']})", ex["g_corr"]],
            ["GHA ☉ 14ч37м", ex["gha"]],
            ["LHA = GHA − 25° W", ex["lha"]],
            [f"δ на {ex['base_h']} ч · d за 4 ч", f"{ex['dec0']} · {ex['d']}"],
            [f"Поправка d × {ex['dt']} / 4 ч", ex["d_corr"]],
            ["δ ☉ 14ч37м", ex["dec"]],
        ],
        "p3.callout": "После полуночи дату и год берите по хронометру GMT. Первая строка суток соответствует 00:00 GMT.",
        "p4.title": "II. Сумерки и время",
        "p4.s1": "Навигационные сумерки",
        "p4.n4": f"**Сумерки** (север с. {ranges['twn']}, юг с. {ranges['tws']}). Выберите дату (день.месяц) и широту. AM — утреннее окно, PM — вечернее. По таблице планируйте вахту. Начинайте замер, когда одновременно различимы светило и морской горизонт.",
        "p4.n5": "Для промежуточной широты интерполируйте между столбцами. Прочерк означает, что время не указано. В расчёт наблюдения запишите GMT по хронометру в момент контакта.",
        "p4.tz_hdr": ["Долгота", "LMT → GMT", "Пример AM 05:12 LMT"],
        "p4.tz_rows": [
            ["15° W", "+1ч00м", "06:12 GMT"],
            ["30° W", "+2ч00м", "07:12 GMT"],
            ["45° W", "+3ч00м", "08:12 GMT"],
            ["10° E", "−0ч40м", "04:32 GMT"],
            ["20° E", "−1ч20м", "03:52 GMT"],
        ],
        "p4.s2": "Состав ежегодника",
        "p4.idx_hdr": ["Таблица", "Страницы", "Содержание"],
        "p4.idx_rows": [
            ["Точка Овна γ", ranges["aries"], "GHA γ · 16 дней на странице"],
            ["Солнце", ranges["sun"], "GHA, δ, d, SD · 8 дней на странице"],
            ["Луна", ranges["moon"], "GHA, δ через 6 ч, HP · 10 дней на странице"],
            ["Планеты", ranges["planets"], "GHA, δ через 12 ч, HP · месяц на странице"],
            ["Сумерки N", ranges["twn"], "AM/PM LMT · 0° – 65° N"],
            ["Сумерки S", ranges["tws"], "AM/PM LMT · 0° – 65° S"],
        ],
        "p4.footnote": "В исходных таблицах для ряда портов указано LMT = табличное время + 1 ч. Для UBOAT эта портовая поправка не проверена. Время самого замера берите с хронометра GMT.",
        "pEnd.title": "Заметки",
        "pEnd.body": "Чистая страница для бортовых заметок.",
    }
    L["en"] = {
        "bookTitle": "Nautical Almanac 1939–1945",
        "cover.top": "DEUTSCHE SEEWARTE",
        "cover.main": "NAUTICAL\nALMANAC",
        "cover.sub": "1939 – 1945 · SUN · MOON · ARIES · TWILIGHT",
        "cover.bottom": "KRIEGSMARINE · SHIPBOARD COPY",
        "hdr.book": "NAUTISCHES JAHRBUCH 1939–1945",
        "hdr.use": "EXPLANATION",
        "p0.stamp": "FOR OFFICIAL USE ONLY",
        "p0.notice_title": "Navigating Officer's Shipboard Copy",
        "p0.notice_body": "The almanac is kept at the control-room chart table next to M.Dv. Nr. 655. All times are GMT. The tables give 1939 to 1945 side by side; use the column of the current year.",
        "p0.copy_note": "Shipboard copy · Control room · U-boat arm",
        "p1.doc_code": "Nautisches Jahrbuch",
        "p1.edition": "Seven-year edition 1939–1945",
        "p1.authority": "DEUTSCHE SEEWARTE · HAMBURG",
        "p1.title": "NAUTICAL ALMANAC",
        "p1.subtitle": "SUN · MOON · PLANETS · FIRST POINT OF ARIES γ · TWILIGHT",
        "p1.desc": "Greenwich hour angle of Aries, Greenwich hour angle and declination of the Sun at four-hour intervals, the Moon’s place and horizontal parallax every six hours, the places of Venus, Mars, Jupiter and Saturn every twelve hours, and the beginning and end of nautical twilight for northern and southern latitudes.",
        "p1.footer": "HAMBURG · DEUTSCHE SEEWARTE · 1939",
        "toc.heading": "CONTENTS",
        "toc.hint": "Click a chapter to open it · Click left/right page to turn · Esc closes the book",
        "toc.title": "Title page",
        "toc.use": "Explanation and worked example",
        "toc.aries1": "First Point of Aries γ · January – June",
        "toc.aries2": "First Point of Aries γ · July – December",
        "toc.twn": "Nautical Twilight · northern latitudes",
        "toc.tws": "Nautical Twilight · southern latitudes",
        "toc.moonuse": "Moon: Use and Worked Example",
        "toc.moon1": "Moon · January – June",
        "toc.moon2": "Moon · July – December",
        "p5.title": "III. Moon",
        "p5.s1": "Hour angle, declination and horizontal parallax",
        "p5.n6": f"**Moon** (pp. {ranges['moon']}): GHA and declination δ at 00, 06, 12 and 18 h GMT, one column for each year 1939–1945, with the day's horizontal parallax **HP** below. The Moon moves unevenly (14°19′ to 14°33′ per hour), so do not use an increment table: interpolate linearly between the two rows around the sight. **GHA = GHA₀ + f × (GHA₁ − GHA₀)**, f = time since the row / 6 h; the same for δ.",
        "p5.n7": "Measure the **centre of the Moon’s disc** on the horizon. Ho = Hs + (IE − 1.93′ × √e) / 60: only the dip is subtracted, e is the eye height in metres (M.Dv. Nr. 655, p. 13); no refraction or semi-diameter is applied. The table gives the Moon’s place for the Earth’s centre, so add the **parallax P = HP × cos Ho** to Ho and compare that altitude with Hc.",
        "p5.n8": "Find Hc and azimuth as for the Sun with Table A/B, M.Dv. Nr. 655, pp. 26–29: LHA = GHA + λ E (− λ W). Intercept **a = (Ho + P) − Hc**.",
        "p5.ex_title": f"Example: Moon on 1 March 1942, 22h30m GMT, DR 47°00′ N 20°00′ W (p. {ranges['moon_ex']})",
        "p5.ex_rows": [
            ["GHA ☾ 18h / 00h (2 March)", "282°10.4′ / 9°10.3′"],
            ["δ ☾ 18h / 00h · HP", "+11°36.5′ / +10°46.2′ · 56.7′"],
            ["f = 4h30m / 6h = 0.75", "ΔGHA 86°59.9′ · Δδ −50.3′"],
            ["GHA ☾ = 282°10.4′ + 65°14.9′", "347°25.3′"],
            ["δ ☾ = 11°36.5′ − 37.7′", "+10°58.8′"],
            ["LHA = 347°25.3′ − 20° W", "327°25.3′"],
            ["Hc · Az (Table A/B)", "44°42.3′ · 132.0°"],
            ["Hs 43°59.7′ − dip 5 m 4.3′ (IE 0) = Ho", "43°55.4′"],
            ["P = 56.7′ × cos Ho", "+40.8′"],
            ["a = (Ho + P) − Hc", "44°36.3′ − 44°42.3′ = −6.0 NM (AWAY)"],
        ],
        "p5.callout": "The Moon tables are computed from the same ephemeris the ship’s reduction uses for the Moon. A hand reduction from them agrees with the sight logbook to about 1′.",
        "p3.title": "I. Aries and the Sun",
        "p3.s1": "Hour Angle and Declination",
        "p3.n1": f"**Aries γ** (pp. {ranges['aries']}): GHA γ for 00, 04, 08, 12, 16 and 20 h GMT, one column for each year 1939 to 1945. For the time in between add the increment **15°02.5′ per hour** from M.Dv. Nr. 655, Appendix IX. **LHA star = GHA γ + λ E (− λ W) + SHA star.** SHA and δ of the star for the day of the sight: M.Dv. Nr. 655, p. 16.",
        "p3.n2": f"**Sun** (pp. {ranges['sun']}): GHA and declination δ every 4 hours, the changes **d** (declination) and **g** (GHA beyond 15° per hour) **per 4 hours** on the right, and the semi-diameter SD beside the date. GHA = GHA₀ + 15° × τ + g [′] × τ [h] / 4; δ = δ₀ + d [′] × τ [h] / 4.",
        "p3.n3": "Keep the printed signs of d and g: d (+) declination increasing, (−) decreasing; g (+) GHA running ahead, (−) falling behind. Values are computed from the JPL DE421 ephemeris (apparent place, GMT). LHA Sun = GHA + λ E (− λ W); then find altitude and azimuth with Table A/B, M.Dv. Nr. 655, pp. 26–29.",
        "p3.ex_title": "Example: Sun on 15 June 1942, 14h37m00s GMT, λ = 25° W",
        "p3.ex_rows": [
            [f"GHA at {ex['base_h']} h (p. {ex['page_printed']}, column 1942)", ex["gha0"]],
            ["Increment for 2 hours", ex["inc_h"]],
            ["Increment for 37 minutes", ex["inc_m"]],
            [f"Correction g × {ex['dt']} / 4 h (g = {ex['g']})", ex["g_corr"]],
            ["GHA ☉ 14h37m", ex["gha"]],
            ["LHA = GHA − 25° W", ex["lha"]],
            [f"δ at {ex['base_h']} h · d per 4 h", f"{ex['dec0']} · {ex['d']}"],
            [f"Correction d × {ex['dt']} / 4 h", ex["d_corr"]],
            ["δ ☉ 14h37m", ex["dec"]],
        ],
        "p3.callout": "After midnight, read the date and year from the GMT chronometer. The first row of each date is for 00:00 GMT.",
        "p4.title": "II. Twilight and Time",
        "p4.s1": "Nautical Twilight",
        "p4.n4": f"**Twilight** (north pp. {ranges['twn']}, south pp. {ranges['tws']}). Find the date (day.month) and latitude. AM is the morning window and PM the evening window. Use these times to plan the watch. Take the sight when both body and sea horizon are visible.",
        "p4.n5": "Interpolate between latitude columns. A dash means no time is tabulated. For sight reduction, record the actual GMT of contact from the chronometer.",
        "p4.tz_hdr": ["Longitude", "LMT → GMT", "Example AM 05:12 LMT"],
        "p4.tz_rows": [
            ["15° W", "+1h00m", "06:12 GMT"],
            ["30° W", "+2h00m", "07:12 GMT"],
            ["45° W", "+3h00m", "08:12 GMT"],
            ["10° E", "−0h40m", "04:32 GMT"],
            ["20° E", "−1h20m", "03:52 GMT"],
        ],
        "p4.s2": "Arrangement of the Almanac",
        "p4.idx_hdr": ["Table", "Pages", "Contents"],
        "p4.idx_rows": [
            ["Aries γ", ranges["aries"], "GHA γ · 16 days per page"],
            ["Sun", ranges["sun"], "GHA, δ, d, SD · 8 days per page"],
            ["Moon", ranges["moon"], "GHA, δ every 6 h, HP · 10 days per page"],
            ["Planets", ranges["planets"], "GHA, δ every 12 h, HP · one month per page"],
            ["Twilight N", ranges["twn"], "AM/PM LMT · 0° – 65° N"],
            ["Twilight S", ranges["tws"], "AM/PM LMT · 0° – 65° S"],
        ],
        "p4.footnote": "The source gives LMT = table time + 1 h for certain departure ports. This port offset is unverified in UBOAT. Read the actual sight time from the GMT chronometer.",
        "pEnd.title": "Notes",
        "pEnd.body": "Blank page for shipboard notes.",
    }
    for lang, months in MONTHS.items():
        word = {"de": "Sonne", "ru": "Солнце", "en": "Sun"}[lang]
        for m, name in enumerate(months, start=1):
            L[lang][f"toc.sun{m:02d}"] = f"{word} · {name}"
    pe = ex["planet"]
    _add_planet_locales(L, pe, ranges)
    return L


def _add_planet_locales(L, pe, ranges):
    def c(v):  # German decimal comma
        return v.replace(".", ",")
    L["de"].update({
        "cover.sub": "1939 – 1945 · SONNE · MOND · PLANETEN · FRÜHLINGSPUNKT · DÄMMERUNG",
        "toc.planetuse": "Planeten: Gebrauch und Beispiel",
        "toc.venus": "♀ Venus · Januar – Dezember",
        "toc.mars": "♂ Mars · Januar – Dezember",
        "toc.jupiter": "♃ Jupiter · Januar – Dezember",
        "toc.saturn": "♄ Saturn · Januar – Dezember",
        "p6.title": "IV. Planeten",
        "p6.s1": "Venus, Mars, Jupiter und Saturn",
        "p6.n9": f"Die Planetentafeln (S. {ranges['planets']}) geben **GHA und Abweichung δ um 00h und 12h GMT** für jeden Tag, je eine Seite für Planet und Monat, sieben Jahrgänge nebeneinander. Die letzte Zeile wiederholt 00h des Monatsersten danach. Zwischenwerte: **f = τ / 12h**, GHA = GHA₀ + f × (GHA₁ − GHA₀), dabei 360° addieren, wenn GHA₁ kleiner ist; δ ebenso.",
        "p6.n10": "Der Planet wird wie ein Stern als Punkt oder Lichtstrich auf die Kimm gesetzt. Ho = Hs + (IB − 1,93′ × √e) / 60 wie beim Mond: Kimmtiefe abziehen, keine Strahlenbrechung, kein Halbmesser. Venus und Mars stehen der Erde nahe: **P = HP × cos Ho** (HP am Fuß der Seite, für den 1. und 16.) zu Ho addieren. Bei Jupiter und Saturn ist HP < 0,1′, P entfällt.",
        "p6.n11": "Hc und Azimut wie bei der Sonne: LHA = GHA + λ Ost (− λ West), Tafel A/B nach M.Dv. Nr. 655. **a = (Ho + P) − Hc**. Venus ist in der Dämmerung oft das erste Gestirn neben der Sonne und gibt mit ihr zusammen einen Schnitt.",
        "p6.ex_title": f"Beispiel: Venus am 20. April 1940, 21h15m GMT, Koppelort 47°30′ N 18°15′ W (S. {ranges['planet_ex']})",
        "p6.ex_rows": [
            ["GHA₀ (20.04. 12h) · GHA₁ (21.04. 00h)", f"{c(pe['gha0'])} · {c(pe['gha1'])}"],
            ["GHA₁ − GHA₀ + 360° · f = 9h15m / 12h", f"{c(pe['dg'])} · {c(pe['f'])}"],
            ["GHA ♀ = GHA₀ + f × Δ", f"{c(pe['gha0'])} + {c(pe['fdg'])} − 360° = {c(pe['gha'])}"],
            ["δ₀ · δ₁ · f × Δδ", f"{c(pe['dec0'])} · {c(pe['dec1'])} · {c(pe['fdd'])}"],
            ["δ ♀", c(pe["dec"])],
            ["LHA = GHA − 18°15′ W", c(pe["lha"])],
            ["Hc · Azimut", f"{c(pe['hc'])} · {c(pe['az'])}"],
            [f"Hs · Kimmtiefe 5 m · IB 0", f"{c(pe['hs'])} · −{c(pe['dip'])}"],
            [f"Ho · P = {c(pe['hp'])} × cos Ho", f"{c(pe['ho'])} · {c(pe['p'])}"],
            ["a = (Ho + P) − Hc", f"{c(pe['hop'])} − {c(pe['hc'])} = {c(pe['a'])} sm"],
        ],
        "p6.callout": "Die Tafeln sind aus der Ephemeride JPL DE421 gerechnet; mit der Regel f = τ/12 bleibt der Fehler unter 0,15′. Sterne, Planeten und Mond: Kimmtiefe abziehen, keine Strahlenbrechung.",
    })
    L["ru"].update({
        "cover.sub": "1939 – 1945 · СОЛНЦЕ · ЛУНА · ПЛАНЕТЫ · ТОЧКА ОВНА · СУМЕРКИ",
        "toc.planetuse": "Планеты: порядок пользования и пример",
        "toc.venus": "♀ Венера · январь – декабрь",
        "toc.mars": "♂ Марс · январь – декабрь",
        "toc.jupiter": "♃ Юпитер · январь – декабрь",
        "toc.saturn": "♄ Сатурн · январь – декабрь",
        "p6.title": "IV. Планеты",
        "p6.s1": "Венера, Марс, Юпитер и Сатурн",
        "p6.n9": f"Таблицы планет (с. {ranges['planets']}) дают **GHA и склонение δ на 00h и 12h GMT** каждого дня: одна страница на планету и месяц, семь лет рядом. Последняя строка повторяет 00h первого числа следующего месяца. Промежуточные значения: **f = τ / 12h**, GHA = GHA₀ + f × (GHA₁ − GHA₀), прибавив 360°, если GHA₁ меньше; δ так же.",
        "p6.n10": "Планету, как звезду, сажают на горизонт точкой или штрихом. Ho = Hs + (ИП − 1,93′ × √e) / 60, как у Луны: вычитают наклонение горизонта, рефракции и полудиаметра нет. Венера и Марс близки к Земле: **P = HP × cos Ho** (HP внизу страницы, на 1-е и 16-е) прибавить к Ho. У Юпитера и Сатурна HP < 0,1′, P не нужен.",
        "p6.n11": "Hc и азимут как для Солнца: LHA = GHA + λ Ост (− λ Вест), таблицы A/B по M.Dv. № 655. **a = (Ho + P) − Hc**. В сумерках Венера часто первое светило после Солнца и вместе с ним даёт пересечение.",
        "p6.ex_title": f"Пример: Венера 20 апреля 1940 г., 21h15m GMT, счислимое место 47°30′ N 18°15′ W (с. {ranges['planet_ex']})",
        "p6.ex_rows": [
            ["GHA₀ (20.04. 12h) · GHA₁ (21.04. 00h)", f"{pe['gha0']} · {pe['gha1']}"],
            ["GHA₁ − GHA₀ + 360° · f = 9h15m / 12h", f"{pe['dg']} · {pe['f']}"],
            ["GHA ♀ = GHA₀ + f × Δ", f"{pe['gha0']} + {pe['fdg']} − 360° = {pe['gha']}"],
            ["δ₀ · δ₁ · f × Δδ", f"{pe['dec0']} · {pe['dec1']} · {pe['fdd']}"],
            ["δ ♀", pe["dec"]],
            ["LHA = GHA − 18°15′ W", pe["lha"]],
            ["Hc · азимут", f"{pe['hc']} · {pe['az']}"],
            ["Hs · наклонение 5 м · ИП 0", f"{pe['hs']} · −{pe['dip']}"],
            [f"Ho · P = {pe['hp']} × cos Ho", f"{pe['ho']} · {pe['p']}"],
            ["a = (Ho + P) − Hc", f"{pe['hop']} − {pe['hc']} = {pe['a']} мили"],
        ],
        "p6.callout": "Таблицы рассчитаны по эфемериде JPL DE421; по правилу f = τ/12 ошибка меньше 0,15′. Звёзды, планеты и Луна: вычесть наклонение горизонта, рефракции нет.",
    })
    L["en"].update({
        "cover.sub": "1939 – 1945 · SUN · MOON · PLANETS · ARIES · TWILIGHT",
        "toc.planetuse": "Planets: Use and Worked Example",
        "toc.venus": "♀ Venus · January – December",
        "toc.mars": "♂ Mars · January – December",
        "toc.jupiter": "♃ Jupiter · January – December",
        "toc.saturn": "♄ Saturn · January – December",
        "p6.title": "IV. Planets",
        "p6.s1": "Venus, Mars, Jupiter and Saturn",
        "p6.n9": f"The planet tables (pp. {ranges['planets']}) give **GHA and declination δ at 00h and 12h GMT** for every day, one page per planet and month, seven years side by side. The last row repeats 00h of the next month's 1st. In between: **f = τ / 12h**, GHA = GHA₀ + f × (GHA₁ − GHA₀), adding 360° when GHA₁ is smaller; δ likewise.",
        "p6.n10": "A planet is brought down to the horizon like a star, as a point or a streak. Ho = Hs + (IE − 1.93′ × √e) / 60 as for the Moon: subtract the dip, no refraction, no semi-diameter. Venus and Mars are close to the Earth: add **P = HP × cos Ho** (HP at the foot of the page, for the 1st and 16th) to Ho. For Jupiter and Saturn HP < 0.1′, P is dropped.",
        "p6.n11": "Hc and azimuth as for the Sun: LHA = GHA + λ East (− λ West), tables A/B after M.Dv. No. 655. **a = (Ho + P) − Hc**. At twilight Venus is often the first body after the Sun and crosses its line well.",
        "p6.ex_title": f"Example: Venus, 20 April 1940, 21h15m GMT, DR 47°30′ N 18°15′ W (p. {ranges['planet_ex']})",
        "p6.ex_rows": [
            ["GHA₀ (20.04. 12h) · GHA₁ (21.04. 00h)", f"{pe['gha0']} · {pe['gha1']}"],
            ["GHA₁ − GHA₀ + 360° · f = 9h15m / 12h", f"{pe['dg']} · {pe['f']}"],
            ["GHA ♀ = GHA₀ + f × Δ", f"{pe['gha0']} + {pe['fdg']} − 360° = {pe['gha']}"],
            ["δ₀ · δ₁ · f × Δδ", f"{pe['dec0']} · {pe['dec1']} · {pe['fdd']}"],
            ["δ ♀", pe["dec"]],
            ["LHA = GHA − 18°15′ W", pe["lha"]],
            ["Hc · azimuth", f"{pe['hc']} · {pe['az']}"],
            ["Hs · dip 5 m · IE 0", f"{pe['hs']} · −{pe['dip']}"],
            [f"Ho · P = {pe['hp']} × cos Ho", f"{pe['ho']} · {pe['p']}"],
            ["a = (Ho + P) − Hc", f"{pe['hop']} − {pe['hc']} = {pe['a']} nm"],
        ],
        "p6.callout": "The tables are computed from the JPL DE421 ephemeris; with the rule f = τ/12 the error stays below 0.15′. Stars, planets and Moon: subtract dip, no refraction.",
    })


def main():
    book, ex, ranges = build()
    BOOK_DIR.mkdir(parents=True, exist_ok=True)
    (BOOK_DIR / "locales").mkdir(exist_ok=True)
    (BOOK_DIR / "book.json").write_text(json.dumps(book, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for lang, loc in locales(ex, ranges).items():
        (BOOK_DIR / "locales" / f"{lang}.json").write_text(
            json.dumps(loc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"[jahrbuch] {len(book['pages'])} pages, {len(book['chapters'])} chapters (worked example on p. 3)")


if __name__ == "__main__":
    main()
