#!/usr/bin/env python3
"""
Generate Books/nautisches-jahrbuch/book.json and locales/{de,ru,en}.json.

The volume reprints the SH5 Nautical Almanac 1939-1945 and the Nautical Twilight tables
(documents-readonly/celestian-navigation-sh5). Page order, TOC targets and the worked example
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
    extract_sun_pages,
    extract_twilight_pages,
)

REPO_ROOT = Path(__file__).resolve().parent.parent
BOOK_DIR = REPO_ROOT / "Books" / "nautisches-jahrbuch"
YEARS = list(range(1939, 1946))
FRONT_PAGES = 6  # inside cover, title, toc, three instruction pages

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
    gdeg, gmin, ddeg, dmin = row["cells"][YEARS.index(year)]
    gmin = float(gmin)
    dmin = float(dmin)
    d_per_4h = float(row["d"])
    dt_h = (hh - base_h) + mm / 60.0
    inc_h = 15.0 * (hh - base_h)          # Sun increment for whole hours (deg)
    inc_m = 15.0 * mm / 60.0              # Sun increment for minutes (deg)
    gha = (gdeg + gmin / 60.0 + inc_h + inc_m) % 360.0
    dec_sign = -1.0 if str(ddeg).startswith("-") else 1.0
    dec0 = dec_sign * (abs(int(ddeg)) + dmin / 60.0)
    d_corr = d_per_4h * dt_h / 4.0        # arc minutes
    dec = dec0 + d_corr / 60.0
    lon_w = 25.0
    lha = (gha - lon_w) % 360.0
    return {
        "page_printed": sun_first + pi,
        "gha0": _fmt(gdeg, gmin), "base_h": f"{base_h:02d}",
        "dec0": _fmt(dec0, 0.0, True), "d": f"{d_per_4h:+.1f}′",
        "inc_h": _fmt(inc_h, 0.0), "inc_m": _fmt(inc_m, 0.0),
        "gha": _fmt(gha, 0.0), "d_corr": f"{d_corr:+.1f}′",
        "dec": _fmt(dec, 0.0, True), "lha": _fmt(lha, 0.0),
        "dt": f"{hh - base_h}h{mm:02d}m",
    }


def build():
    aries = extract_aries_pages()
    sun = extract_sun_pages()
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
        chapter("aries1", "toc.aries1", aries_first),
        chapter("aries2", "toc.aries2", aries_jul),
    ]
    for m in range(1, 13):
        chapters.append(chapter(f"sun{m:02d}", f"toc.sun{m:02d}", sun_first + _page_with_date(sun_starts, m, 1)))
    moon_jul = moon_first + moon_calendar().index((7, 1)) // MOON_DAYS_PER_PAGE
    chapters.append(chapter("moon1", "toc.moon1", moon_first))
    chapters.append(chapter("moon2", "toc.moon2", moon_jul))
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
        "moon": f"{moon_first}–{twn_first - 1}",
        "moon_ex": str(moon_first + moon_calendar().index((3, 1)) // MOON_DAYS_PER_PAGE),
        "twn": f"{twn_first}–{tws_first - 1}",
        "tws": f"{tws_first}–{tws_first + len(tw_s) - 1}",
    }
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
        "p1.subtitle": "SONNE · MOND · FRÜHLINGSPUNKT γ · NAUTISCHE DÄMMERUNG",
        "p1.desc": "Greenwicher Stundenwinkel des Frühlingspunktes, Greenwicher Stundenwinkel und Abweichung der Sonne in vierstündigen Abständen, Ort und Horizontalparallaxe des Mondes alle sechs Stunden sowie Beginn und Ende der nautischen Dämmerung für nördliche und südliche Breiten.",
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
        "p5.n7": "Gemessen wird die **Mitte der Mondscheibe** an der Kimm. Ho = Hs + IB/60; Kimmtiefe, Strahlenbrechung und Halbmesser werden nicht angebracht. Die Tafel gibt den Mondort für den Erdmittelpunkt; deshalb die **Parallaxe P = HP × cos Ho** zu Ho addieren und mit dieser Höhe gegen Hc rechnen.",
        "p5.n8": "Hc und Azimut wie bei der Sonne mit Tafel A/B nach M.Dv. Nr. 655, S. 26–29: LHA = GHA + λ Ost (− λ West). Höhenunterschied **a = (Ho + P) − Hc**.",
        "p5.ex_title": f"Beispiel: Mond am 1. März 1942, 22h30m GMT, Koppelort 47°00′ N 20°00′ W (S. {ranges['moon_ex']})",
        "p5.ex_rows": [
            ["GHA ☾ 18h / 00h (2. März)", "282°10,5′ / 9°10,4′"],
            ["δ ☾ 18h / 00h · HP", "+11°36,5′ / +10°46,2′ · 56,7′"],
            ["f = 4h30m / 6h = 0,75", "ΔGHA 86°59,9′ · Δδ −50,3′"],
            ["GHA ☾ = 282°10,5′ + 65°14,9′", "347°25,4′"],
            ["δ ☾ = 11°36,5′ − 37,7′", "+10°58,8′"],
            ["LHA = 347°25,4′ − 20° W", "327°25,4′"],
            ["Hc · Az (Tafel A/B)", "44°42,4′ · 132,0°"],
            ["Hs = Ho (IB 0) · P = 56,7′ × cos Ho", "43°55,5′ · +40,8′"],
            ["a = (Ho + P) − Hc", "44°36,3′ − 44°42,4′ = −6,1 sm (vom Mond weg)"],
        ],
        "p5.callout": "Die Mondtafeln sind aus derselben Ephemeride berechnet, mit der das Bordgerät den Mond auswertet. Die Handrechnung nach dieser Tafel stimmt mit dem Beobachtungsbuch auf etwa 1′ überein.",
        "p3.title": "I. Frühlingspunkt und Sonne",
        "p3.s1": "Stundenwinkel und Abweichung",
        "p3.n1": f"**Frühlingspunkt γ** (S. {ranges['aries']}): GHA γ für 00, 04, 08, 12, 16 und 20 Uhr GMT, je eine Spalte für 1939 bis 1945. Für die Zwischenzeit den Zuwachs **15°02,5′ je Stunde** aus M.Dv. Nr. 655, Anlage IX, addieren. **LHA Stern = GHA γ + λ Ost (− λ West) + SHA Stern.**",
        "p3.n2": f"**Sonne** (S. {ranges['sun']}): GHA und Abweichung δ alle 4 Stunden, rechts die Änderung **d je 4 Stunden** und oben der Halbmesser SD. GHA wächst um **15°00′ je Stunde**; δ [°] = δ₀ [°] + d [′] × τ [h] / 240.",
        "p3.n3": "Das Vorzeichen von d gibt an, ob die Abweichung zunimmt (+) oder abnimmt (−). LHA Sonne = GHA + λ Ost (− λ West); Höhe und Azimut danach mit Tafel A/B nach M.Dv. Nr. 655, S. 26–29.",
        "p3.ex_title": "Beispiel: Sonne am 15. Juni 1942, 14h37m00s GMT, λ = 25° W",
        "p3.ex_rows": [
            [f"GHA um {ex['base_h']} Uhr (S. {ex['page_printed']}, Spalte 1942)", ex["gha0"]],
            ["Zuwachs 2 Stunden", ex["inc_h"]],
            ["Zuwachs 37 Minuten", ex["inc_m"]],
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
        "p1.subtitle": "СОЛНЦЕ · ЛУНА · ТОЧКА ОВНА γ · НАВИГАЦИОННЫЕ СУМЕРКИ",
        "p1.desc": "Гринвичский часовой угол точки Овна, гринвичский часовой угол и склонение Солнца через 4 часа, место и горизонтальный параллакс Луны через 6 часов, начало и конец навигационных сумерек для северных и южных широт.",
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
        "p5.n7": "Измеряется **центр диска Луны** над горизонтом. Ho = Hs + ИП/60; наклон горизонта, рефракция и полудиаметр не вносятся. Таблица даёт место Луны для центра Земли, поэтому к Ho прибавьте **параллакс P = HP × cos Ho** и сравнивайте с Hc уже эту высоту.",
        "p5.n8": "Hc и азимут — как для Солнца, по таблице A/B (M.Dv. Nr. 655, с. 26–29): LHA = GHA + λ E (− λ W). Интерцепт **a = (Ho + P) − Hc**.",
        "p5.ex_title": f"Пример: Луна 1 марта 1942 г., 22ч30м GMT, счислимое место 47°00′ N 20°00′ W (с. {ranges['moon_ex']})",
        "p5.ex_rows": [
            ["GHA ☾ 18 ч / 00 ч (2 марта)", "282°10.5′ / 9°10.4′"],
            ["δ ☾ 18 ч / 00 ч · HP", "+11°36.5′ / +10°46.2′ · 56.7′"],
            ["f = 4ч30м / 6 ч = 0.75", "ΔGHA 86°59.9′ · Δδ −50.3′"],
            ["GHA ☾ = 282°10.5′ + 65°14.9′", "347°25.4′"],
            ["δ ☾ = 11°36.5′ − 37.7′", "+10°58.8′"],
            ["LHA = 347°25.4′ − 20° W", "327°25.4′"],
            ["Hc · Az (таблица A/B)", "44°42.4′ · 132.0°"],
            ["Hs = Ho (ИП 0) · P = 56.7′ × cos Ho", "43°55.5′ · +40.8′"],
            ["a = (Ho + P) − Hc", "44°36.3′ − 44°42.4′ = −6.1 мили (ОТ Луны)"],
        ],
        "p5.callout": "Лунные таблицы рассчитаны по той же эфемериде, по которой бортовой расчёт обрабатывает Луну. Ручной расчёт по ним сходится с журналом наблюдений примерно до 1′.",
        "p3.title": "I. Точка Овна и Солнце",
        "p3.s1": "Часовой угол и склонение",
        "p3.n1": f"**Точка Овна γ** (с. {ranges['aries']}): GHA γ на 00, 04, 08, 12, 16 и 20 ч GMT, по столбцу на каждый год 1939–1945. Для промежуточного момента прибавьте приращение **15°02.5′ в час** по M.Dv. Nr. 655, Приложение IX. **LHA звезды = GHA γ + λ E (− λ W) + SHA звезды.**",
        "p3.n2": f"**Солнце** (с. {ranges['sun']}): GHA и склонение δ через 4 часа, справа изменение **d за 4 часа**, вверху полудиаметр SD. GHA растёт на **15°00′ в час**; δ [°] = δ₀ [°] + d [′] × τ [ч] / 240.",
        "p3.n3": "Знак d показывает, растёт склонение (+) или убывает (−). LHA Солнца = GHA + λ E (− λ W); высоту и азимут затем находят по таблице A/B, M.Dv. Nr. 655, с. 26–29.",
        "p3.ex_title": "Пример: Солнце 15 июня 1942 г., 14ч37м00с GMT, λ = 25° W",
        "p3.ex_rows": [
            [f"GHA на {ex['base_h']} ч (с. {ex['page_printed']}, столбец 1942)", ex["gha0"]],
            ["Приращение за 2 часа", ex["inc_h"]],
            ["Приращение за 37 минут", ex["inc_m"]],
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
        "p1.subtitle": "SUN · MOON · FIRST POINT OF ARIES γ · NAUTICAL TWILIGHT",
        "p1.desc": "Greenwich hour angle of Aries, Greenwich hour angle and declination of the Sun at four-hour intervals, the Moon’s place and horizontal parallax every six hours, and the beginning and end of nautical twilight for northern and southern latitudes.",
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
        "p5.n7": "Measure the **centre of the Moon’s disc** on the horizon. Ho = Hs + IE/60; no dip, refraction or semi-diameter is applied. The table gives the Moon’s place for the Earth’s centre, so add the **parallax P = HP × cos Ho** to Ho and compare that altitude with Hc.",
        "p5.n8": "Find Hc and azimuth as for the Sun with Table A/B, M.Dv. Nr. 655, pp. 26–29: LHA = GHA + λ E (− λ W). Intercept **a = (Ho + P) − Hc**.",
        "p5.ex_title": f"Example: Moon on 1 March 1942, 22h30m GMT, DR 47°00′ N 20°00′ W (p. {ranges['moon_ex']})",
        "p5.ex_rows": [
            ["GHA ☾ 18h / 00h (2 March)", "282°10.5′ / 9°10.4′"],
            ["δ ☾ 18h / 00h · HP", "+11°36.5′ / +10°46.2′ · 56.7′"],
            ["f = 4h30m / 6h = 0.75", "ΔGHA 86°59.9′ · Δδ −50.3′"],
            ["GHA ☾ = 282°10.5′ + 65°14.9′", "347°25.4′"],
            ["δ ☾ = 11°36.5′ − 37.7′", "+10°58.8′"],
            ["LHA = 347°25.4′ − 20° W", "327°25.4′"],
            ["Hc · Az (Table A/B)", "44°42.4′ · 132.0°"],
            ["Hs = Ho (IE 0) · P = 56.7′ × cos Ho", "43°55.5′ · +40.8′"],
            ["a = (Ho + P) − Hc", "44°36.3′ − 44°42.4′ = −6.1 NM (AWAY)"],
        ],
        "p5.callout": "The Moon tables are computed from the same ephemeris the ship’s reduction uses for the Moon. A hand reduction from them agrees with the sight logbook to about 1′.",
        "p3.title": "I. Aries and the Sun",
        "p3.s1": "Hour Angle and Declination",
        "p3.n1": f"**Aries γ** (pp. {ranges['aries']}): GHA γ for 00, 04, 08, 12, 16 and 20 h GMT, one column for each year 1939 to 1945. For the time in between add the increment **15°02.5′ per hour** from M.Dv. Nr. 655, Appendix IX. **LHA star = GHA γ + λ E (− λ W) + SHA star.**",
        "p3.n2": f"**Sun** (pp. {ranges['sun']}): GHA and declination δ every 4 hours, the change **d per 4 hours** on the right and the semi-diameter SD at the top. GHA grows **15°00′ per hour**; δ [°] = δ₀ [°] + d [′] × τ [h] / 240.",
        "p3.n3": "The sign of d shows whether declination increases (+) or decreases (−). LHA Sun = GHA + λ E (− λ W); then find altitude and azimuth with Table A/B, M.Dv. Nr. 655, pp. 26–29.",
        "p3.ex_title": "Example: Sun on 15 June 1942, 14h37m00s GMT, λ = 25° W",
        "p3.ex_rows": [
            [f"GHA at {ex['base_h']} h (p. {ex['page_printed']}, column 1942)", ex["gha0"]],
            ["Increment for 2 hours", ex["inc_h"]],
            ["Increment for 37 minutes", ex["inc_m"]],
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
    return L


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
