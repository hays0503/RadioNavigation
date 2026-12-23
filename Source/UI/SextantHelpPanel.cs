using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// On-screen F-Tafel legend (SEXTANT_PLAN v2.2), toggled by the P key
    /// while the sextant is open. Explains the worksheet fields, the sight
    /// workflow, the SH5 lower-limb chain and the other bodies' assumptions,
    /// plus — since 2026-11-04 — the full key list (the
    /// old bottom hint line was overlapped by the game's own bottom UI).
    /// Built once with the overlay and hidden until asked for. Legacy UI.Text
    /// + the shared overlay font.
    /// </summary>
    internal static class SextantHelpPanel
    {
        private const float PanelWidth = 1200f;
        private const float MarginY = 24f;

        private const string HelpTextRu =
            "\u0411\u041B\u0410\u041D\u041A F-TAFEL \u2014 \u0421\u041F\u0420\u0410\u0412\u041A\u0410\n" +
            "\n" +
            "\u041F\u041E\u0421\u041B\u0415\u0414\u041E\u0412\u0410\u0422\u0415\u041B\u042C\u041D\u041E\u0421\u0422\u042C\n" +
            "1. \u041D\u0430\u0432\u0435\u0434\u0438\u0442\u0435 \u0441\u0432\u0435\u0442\u0438\u043B\u043E \u0432 \u0446\u0435\u043D\u0442\u0440 \u043E\u043A\u0443\u043B\u044F\u0440\u0430 \u0438 \u0434\u0435\u0440\u0436\u0438\u0442\u0435 2.5 \u0441 \u2014 \u043F\u043E\u044F\u0432\u0438\u0442\u0441\u044F \u0438\u043C\u044F.\n" +
            "2. I \u2014 \u0437\u0430\u043F\u0438\u0441\u0430\u0442\u044C \u043D\u0430\u0431\u043B\u044E\u0434\u0435\u043D\u0438\u0435 (\u0421\u043E\u043B\u043D\u0446\u0435, \u041B\u0443\u043D\u0430, \u043F\u043B\u0430\u043D\u0435\u0442\u0430 \u0438\u043B\u0438 \u0437\u0432\u0435\u0437\u0434\u0430).\n" +
            "3. \u0417\u0430\u043F\u0438\u0448\u0438\u0442\u0435 \u0435\u0449\u0451 \u0441\u0432\u0435\u0442\u0438\u043B\u0430: 2-\u0435 \u2014 \u0433\u0440\u0443\u0431\u044B\u0439 \u0444\u0438\u043A\u0441, 3-\u0435 \u2014 \u0443\u0442\u043E\u0447\u043D\u0451\u043D\u043D\u044B\u0439 (\u0442\u0440\u0435\u0443\u0433\u043E\u043B\u044C\u043D\u0438\u043A).\n" +
            "4. O \u2014 \u043D\u043E\u0432\u0430\u044F \u0441\u0435\u0440\u0438\u044F.\n" +
            "\n" +
            "\u041F\u041E\u041B\u042F \u0411\u041B\u0410\u041D\u041A\u0410\n" +
            "\u03B3 \u2014 \u0437\u0432\u0451\u0437\u0434\u043D\u043E\u0435 \u0432\u0440\u0435\u043C\u044F (GHA Aries)\n" +
            "SHA \u2014 \u0437\u0432\u0451\u0437\u0434\u043D\u044B\u0439 \u0447\u0430\u0441\u043E\u0432\u043E\u0439 \u0443\u0433\u043E\u043B \u0441\u0432\u0435\u0442\u0438\u043B\u0430\n" +
            "GHA \u2014 \u0433\u0440\u0438\u043D\u0432\u0438\u0447\u0441\u043A\u0438\u0439 \u0447\u0430\u0441\u043E\u0432\u043E\u0439 \u0443\u0433\u043E\u043B \u0441\u0432\u0435\u0442\u0438\u043B\u0430\n" +
            "\u03BBg \u2014 \u0434\u043E\u043B\u0433\u043E\u0442\u0430 \u0441\u0447\u0438\u0441\u043B\u0438\u043C\u043E\u0433\u043E \u043C\u0435\u0441\u0442\u0430\n" +
            "LHA \u2014 \u043C\u0435\u0441\u0442\u043D\u044B\u0439 \u0447\u0430\u0441\u043E\u0432\u043E\u0439 \u0443\u0433\u043E\u043B; \u043A\u0432. \u2014 \u043A\u0432\u0430\u0434\u0440\u0430\u043D\u0442, W/O = \u0432\u0435\u0441\u0442/\u043E\u0441\u0442\n" +
            "\u03B4 \u2014 \u0441\u043A\u043B\u043E\u043D\u0435\u043D\u0438\u0435 \u0441\u0432\u0435\u0442\u0438\u043B\u0430\n" +
            "hb \u2014 \u0438\u0437\u043C\u0435\u0440\u0435\u043D\u043D\u0430\u044F \u0432\u044B\u0441\u043E\u0442\u0430, h1 \u2014 \u0432\u044B\u0447\u0438\u0441\u043B\u0435\u043D\u043D\u0430\u044F \u0432\u044B\u0441\u043E\u0442\u0430\n" +
            "Az \u2014 \u0430\u0437\u0438\u043C\u0443\u0442, a \u2014 \u0438\u043D\u0442\u0435\u0440\u0446\u0435\u043F\u0442 (hb\u2212h1), NM\n" +
            "\n" +
            "\u0424\u0418\u041A\u0421\n" +
            "FIX \u2014 \u0448\u0438\u0440\u043E\u0442\u0430 \u0438 \u0434\u043E\u043B\u0433\u043E\u0442\u0430 \u043F\u0435\u0440\u0435\u0441\u0435\u0447\u0435\u043D\u0438\u044F \u0434\u0432\u0443\u0445 \u043B\u0438\u043D\u0438\u0439.\n" +
            "\u0394 \u043E\u0442 \u043C\u0435\u0441\u0442\u0430 \u0438\u0433\u0440\u044B (\u043F\u0440\u043E\u0432\u0435\u0440\u043A\u0430) \u2014 \u0440\u0430\u0441\u0445\u043E\u0436\u0434\u0435\u043D\u0438\u0435 \u0444\u0438\u043A\u0441\u0430 \u0441 \u043F\u043E\u0437\u0438\u0446\u0438\u0435\u0439 \u0438\u0433\u0440\u044B; \u044D\u0442\u043E \u0441\u0430\u043C\u043E\u043F\u0440\u043E\u0432\u0435\u0440\u043A\u0430 \u0437\u0430\u043C\u0435\u0440\u043E\u0432, \u0430 \u043D\u0435 \u043D\u0430\u0432\u0438\u0433\u0430\u0446\u0438\u043E\u043D\u043D\u0430\u044F \u043D\u0435\u043E\u0431\u0445\u043E\u0434\u0438\u043C\u043E\u0441\u0442\u044C.\n" +
            "\u0413\u0435\u043E\u043C\u0435\u0442\u0440\u0438\u044F \u2014 \u0443\u0433\u043E\u043B \u043F\u0435\u0440\u0435\u0441\u0435\u0447\u0435\u043D\u0438\u044F \u043B\u0438\u043D\u0438\u0439: >30\u00B0 \u0445\u043E\u0440\u043E\u0448\u043E, 15\u201330\u00B0 \u043F\u043E\u0441\u0440\u0435\u0434\u0441\u0442\u0432\u0435\u043D\u043D\u043E, <15\u00B0 \u0441\u043B\u0430\u0431\u043E.\n" +
            "\n" +
            "\u0414\u041E\u041F\u0423\u0429\u0415\u041D\u0418\u042F \u0418\u0413\u0420\u042B\n" +
            "\u0421\u043E\u043B\u043D\u0446\u0435: \u043D\u0438\u0436\u043D\u0438\u0439 \u043A\u0440\u0430\u0439 \u043A \u043C\u043E\u0440\u0441\u043A\u043E\u043C\u0443 \u0433\u043E\u0440\u0438\u0437\u043E\u043D\u0442\u0443; \u0413\u043B\u0430\u0437 0\u201314 \u043C, h 3\u201390\u00B0.\n" +
            "Hs \u2192 \u0418\u041F \u2192 h \u2192 F VIII \u2192 Ho \u0446\u0435\u043D\u0442\u0440\u0430. SD/dip/\u0440\u0435\u0444\u0440\u0430\u043A\u0446\u0438\u044F \u0443\u0436\u0435 \u0432 F VIII: \u043D\u0435 \u0434\u043E\u0431\u0430\u0432\u043B\u044F\u0442\u044C \u043F\u043E\u0432\u0442\u043E\u0440\u043D\u043E.\n" +
            "\u042D\u0444\u0435\u043C\u0435\u0440\u0438\u0434\u0430 \u041B\u0443\u043D\u044B: \u00B10.1\u00B0, \u043F\u0430\u0440\u0430\u043B\u043B\u0430\u043A\u0441 \u0443\u0447\u0442\u0451\u043D.\n" +
            "GHA/\u03B4 \u0421\u043E\u043B\u043D\u0446\u0430 \u0438 \u041B\u0443\u043D\u044B: GMT \u0431\u0435\u0437 \u0394t/SUNDRIFT, \u043A\u0430\u043A \u0432 \u0435\u0436\u0435\u0433\u043E\u0434\u043D\u0438\u043A\u0435; \u0441\u0442\u0430\u0440\u044B\u0435 \u0437\u0430\u043F\u0438\u0441\u0438 \u0421\u043E\u043B\u043D\u0446\u0430 \u0441\u043E\u0445\u0440\u0430\u043D\u044F\u044E\u0442 \u043F\u0440\u0435\u0436\u043D\u044E\u044E \u043C\u043E\u0434\u0435\u043B\u044C.\n" +
            "\u0417\u0432\u0451\u0437\u0434\u044B/\u043F\u043B\u0430\u043D\u0435\u0442\u044B/\u041B\u0443\u043D\u0430: \u0440\u0435\u0444\u0440\u0430\u043A\u0446\u0438\u0438 \u043D\u0435\u0442; \u043D\u0430\u043A\u043B\u043E\u043D\u0435\u043D\u0438\u0435 \u0433\u043E\u0440\u0438\u0437\u043E\u043D\u0442\u0430 \u043C\u043E\u0434 \u0432\u044B\u0447\u0438\u0442\u0430\u0435\u0442 \u0441\u0430\u043C \u043F\u043E \u0432\u044B\u0441\u043E\u0442\u0435 \u0433\u043B\u0430\u0437\u0430 (\u043D\u0430 \u043A\u0430\u0440\u0442\u043E\u0447\u043A\u0435 \u00ABdip\u00BB). \u0421\u0442\u0430\u0440\u0430\u044F \u0441\u043E\u043B\u043D\u0435\u0447\u043D\u0430\u044F \u0441\u0435\u0440\u0438\u044F \u2014 \u043D\u043E\u0432\u0430\u044F \u0441\u0435\u0440\u0438\u044F \u0447\u0435\u0440\u0435\u0437 O.\n" +
            "\u0417\u0432\u0451\u0437\u0434\u044B \u2014 \u043A\u0430\u0442\u0430\u043B\u043E\u0433 1926.0 + \u043F\u0440\u0435\u0446\u0435\u0441\u0441\u0438\u044F, \u043D\u0443\u0442\u0430\u0446\u0438\u044F, \u0430\u0431\u0435\u0440\u0440\u0430\u0446\u0438\u044F \u043A \u0434\u0430\u0442\u0435; \u0437\u0430\u043C\u0435\u0440 \u0433\u0435\u043E\u0446\u0435\u043D\u0442\u0440\u0438\u0447\u0435\u0441\u043A\u0438\u0439.\n" +
            "\u041F\u043B\u0430\u043D\u0435\u0442\u044B (\u0412\u0435\u043D\u0435\u0440\u0430, \u041C\u0430\u0440\u0441, \u042E\u043F\u0438\u0442\u0435\u0440, \u0421\u0430\u0442\u0443\u0440\u043D): \u043A\u0430\u043A \u0437\u0432\u0435\u0437\u0434\u0430; GHA/\u03B4 \u2014 \u0441\u0442\u0440\u0430\u043D\u0438\u0446\u044B \u043F\u043B\u0430\u043D\u0435\u0442 (00/12 GMT, DE421); \u043F\u0430\u0440\u0430\u043B\u043B\u0430\u043A\u0441 HP\u00B7cos Ho \u0443\u0447\u0442\u0451\u043D.\n" +
            "\n" +
            "\u0423\u041F\u0420\u0410\u0412\u041B\u0415\u041D\u0418\u0415\n" +
            "\u0421\u0442\u0440\u0435\u043B\u043A\u0438 \u2014 \u0443\u0433\u043E\u043B; Shift \u2014 \u0431\u044B\u0441\u0442\u0440\u0435\u0435; Ctrl+\u0421\u0442\u0440\u0435\u043B\u043A\u0438 \u2014 \u0442\u043E\u0447\u043D\u043E (0,1\u2032)\n" +
            "\u2190\u2192 \u2014 \u043F\u043E\u0432\u043E\u0440\u043E\u0442; Shift+\u2190\u2192 \u2014 \u0431\u044B\u0441\u0442\u0440\u0435\u0435; Ctrl+\u2190\u2192 \u2014 \u0442\u043E\u0447\u043D\u043E (0,05\u00B0)\n" +
            "1\u20133 \u2014 \u0444\u0438\u043B\u044C\u0442\u0440 \u043F\u0440\u0430\u0432\u044B\u0439; Ctrl+1\u20133 \u2014 \u043B\u0435\u0432\u044B\u0439; 0 \u2014 \u0441\u043D\u044F\u0442\u044C\n" +
            "4 \u2014 \u043B\u0438\u043D\u0437\u0430 Sternspreizglas (\u0437\u0432\u0435\u0437\u0434\u0430 \u0432 \u0433\u043E\u0440\u0438\u0437\u043E\u043D\u0442\u0430\u043B\u044C\u043D\u044B\u0439 \u0448\u0442\u0440\u0438\u0445); \u0434\u043B\u0438\u043D\u0430 \u2014 RadioNav.SternspreizLengthDeg\n" +
            "R \u2014 0\u00B0 \u0438 \u0446\u0435\u043D\u0442\u0440; +/\u2212 \u2014 \u0437\u0443\u043C; I \u2014 \u0437\u0430\u043C\u0435\u0440; O \u2014 \u0441\u0435\u0440\u0438\u044F; P \u2014 \u0441\u043F\u0440\u0430\u0432\u043A\u0430; Z \u2014 \u0432\u044B\u0445\u043E\u0434";

        private const string HelpTextDe =
            "F-TAFEL-VORDRUCK — HILFE\n" +
            "\n" +
            "ABLAUF\n" +
            "1. Gestirn in die Okularmitte bringen und 2,5 s halten — der Name erscheint.\n" +
            "2. I — Beobachtung eintragen (Sonne, Mond, Planet oder Stern).\n" +
            "3. Weitere Gestirne eintragen: Das 2. ergibt einen groben Ort, das 3. einen genaueren (Fehlerdreieck).\n" +
            "4. O — neue Messreihe.\n" +
            "\n" +
            "FELDER DES VORDRUCKS\n" +
            "γ — Sternzeit (GHA Aries)\n" +
            "SHA — Sternwinkel des Gestirns\n" +
            "GHA — Greenwicher Stundenwinkel des Gestirns\n" +
            "λg — Länge des gegissten Ortes\n" +
            "LHA — Ortsstundenwinkel; Qu. — Quadrant, W/O = West/Ost\n" +
            "δ — Abweichung (Deklination)\n" +
            "hb — beobachtete Höhe, h1 — berechnete Höhe\n" +
            "Az — Azimut, a — Höhenunterschied (hb−h1), NM\n" +
            "\n" +
            "ORT\n" +
            "FIX — Breite und Länge des Schnittpunkts der Standlinien.\n" +
            "Δ zum wahren Schiffsort im Spiel — nur zur Selbstkontrolle der Messungen.\n" +
            "Geometrie — Schnittwinkel der Standlinien: >30° gut, 15–30° mäßig, <15° schwach.\n" +
            "\n" +
            "ANNAHMEN DES MODELLS\n" +
            "Sonne: Unterrand auf der Kimm; Augenhöhe 0–14 m, h 3–90°.\n" +
            "Hs → Indexberichtigung (IB) → h → F VIII → Ho (Mittelpunkt). Halbmesser, Kimmtiefe und Refraktion stecken schon in F VIII: nicht noch einmal anbringen.\n" +
            "Mondephemeride: ±0,1°, Parallaxe berücksichtigt.\n" +
            "GHA/δ von Sonne und Mond: GMT ohne Δt/SUNDRIFT wie im Jahrbuch; alte Sonneneinträge behalten das frühere Modell.\n" +
            "Sterne/Planeten/Mond: keine Refraktion; die Kimmtiefe zieht der Mod nach der Augenhöhe selbst ab („dip“ auf der Karte). Eine alte Sonnenreihe mit O neu beginnen.\n" +
            "Sterne — Katalog 1926.0 + Präzession, Nutation, Aberration zum Datum; Messung geozentrisch.\n" +
            "Planeten (Venus, Mars, Jupiter, Saturn): wie ein Stern; GHA/δ aus den Planetenseiten (00/12 GMT, DE421); Parallaxe HP·cos Ho berücksichtigt.\n" +
            "\n" +
            "BEDIENUNG\n" +
            "Auf/Ab — Winkel; Umschalt — schneller; Strg+Auf/Ab — fein (0,1′)\n" +
            "Links/Rechts — drehen; Umschalt+Links/Rechts — schneller; Strg+Links/Rechts — fein (0,05°)\n" +
            "1–3 — rechter Filter; Strg+1–3 — linker Filter; 0 — Filter entfernen\n" +
            "4 — Sternspreizglas (zieht den Stern zu einem waagerechten Strich); Länge — RadioNav.SternspreizLengthDeg\n" +
            "R — 0° und Mitte; +/− — Zoom; I — Messung; O — neue Reihe; P — Hilfe; Z — beenden";

        private const string HelpTextEn =
            "F-TAFEL WORKSHEET \u2014 HELP\n" +
            "\n" +
            "WORKFLOW\n" +
            "1. Center a celestial body in the ocular and hold 2.5 s to identify it.\n" +
            "2. I \u2014 record sight (Sun, Moon, planet, or star).\n" +
            "3. Record additional bodies: 2nd gives a 2-LOP fix, 3rd refines it (cocked hat).\n" +
            "4. O \u2014 start a new sight series.\n" +
            "\n" +
            "WORKSHEET FIELDS\n" +
            "\u03B3 \u2014 GHA Aries\n" +
            "SHA \u2014 sidereal hour angle of the body\n" +
            "GHA \u2014 Greenwich hour angle of the body\n" +
            "\u03BBg \u2014 assumed / DR longitude\n" +
            "LHA \u2014 local hour angle; quad. \u2014 quadrant, W/O = West/East\n" +
            "\u03B4 \u2014 declination\n" +
            "hb \u2014 observed altitude, h1 \u2014 computed altitude\n" +
            "Az \u2014 azimuth, a \u2014 intercept (hb\u2212h1), NM\n" +
            "\n" +
            "FIX\n" +
            "FIX \u2014 latitude and longitude of the LOP intersection.\n" +
            "\u0394 from game position (check) \u2014 offset vs true game position; self-check only.\n" +
            "Geometry \u2014 LOP crossing angle: >30\u00B0 good, 15\u201330\u00B0 fair, <15\u00B0 weak.\n" +
            "\n" +
            "MODEL ASSUMPTIONS\n" +
            "Sun: lower limb on sea horizon; Eye 0\u201314 m, h 3\u201390\u00B0.\n" +
            "Hs \u2192 IE \u2192 h \u2192 F VIII \u2192 Ho center. SD/dip/refraction are inside F VIII: do not re-apply.\n" +
            "Moon ephemeris: \u00B10.1\u00B0, parallax included.\n" +
            "Sun and Moon GHA/\u03B4: GMT without \u0394t/SUNDRIFT, as in the almanac; legacy Sun entries keep the previous model.\n" +
            "Stars/planets/Moon: no refraction; the mod subtracts the horizon dip itself from the eye height (\"dip\" on the card). Start a fresh Sun series with O if upgrading.\n" +
            "Stars \u2014 epoch 1926.0 catalog + precession, nutation, aberration to date; geocentric sight.\n" +
            "Planets (Venus, Mars, Jupiter, Saturn): sight like a star; GHA/\u03B4 from the planet pages (00/12 GMT, DE421); parallax HP\u00B7cos Ho included.\n" +
            "\n" +
            "CONTROLS\n" +
            "Up/Down \u2014 arc angle; Shift \u2014 faster; Ctrl+Up/Down \u2014 fine (0.1\u2032)\n" +
            "Left/Right \u2014 yaw trim; Shift+Left/Right \u2014 faster; Ctrl+Left/Right \u2014 fine (0.05\u00B0)\n" +
            "1\u20133 \u2014 right shade; Ctrl+1\u20133 \u2014 left shade; 0 \u2014 clear shades\n" +
            "4 \u2014 Sternspreizglas lens (stretches star into horizontal streak); RadioNav.SternspreizLengthDeg\n" +
            "R \u2014 0\u00B0 & center; +/\u2212 \u2014 zoom; I \u2014 sight; O \u2014 new series; P \u2014 help; Z \u2014 exit";

        internal static string GetHelpText(string language)
        {
            return GameText.Pick(language, HelpTextRu, HelpTextDe, HelpTextEn);
        }

        internal static void RefreshLanguage(GameObject panel)
        {
            if (panel == null)
                return;
            Text text = panel.GetComponentInChildren<Text>(true);
            if (text != null)
                Fill(panel.GetComponent<RectTransform>(), text);
        }

        /// <summary>The translations differ in length: the panel is as tall as its text.</summary>
        private static void Fill(RectTransform panel, Text text)
        {
            text.text = GetHelpText(GameLanguageResolver.GetCurrentLanguage());
            panel.sizeDelta = new Vector2(PanelWidth, text.preferredHeight + MarginY * 2f);
        }

        /// <summary>Builds the hidden help panel under the overlay canvas.</summary>
        public static GameObject Build(GameObject canvasRoot)
        {
            GameObject panel = new GameObject("HelpPanel", typeof(Image));
            panel.transform.SetParent(canvasRoot.transform, false);
            RectTransform rect = panel.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(PanelWidth, 720f);
            rect.anchoredPosition = Vector2.zero;

            Image background = panel.GetComponent<Image>();
            background.color = new Color(0f, 0f, 0f, 0.93f);
            background.raycastTarget = true;

            Text text = SextantColumnsBuilder.MakeLabel(canvasRoot, "HelpText", 16,
                TextAnchor.UpperLeft, new Color(0.9f, 0.92f, 0.9f));
            // The legend is a printed sheet, not the navigator's notes.
            text.font = OverlayStyle.Font();
            text.lineSpacing = OverlayStyle.LineSpacing(text.font);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.rectTransform.SetParent(rect, false);
            RectTransform textRect = text.rectTransform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(30f, MarginY);
            textRect.offsetMax = new Vector2(-30f, -MarginY);
            Fill(rect, text);

            panel.SetActive(false);
            return panel;
        }
    }
}
