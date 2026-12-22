namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>Words of the sextant card in the three languages of the mod; symbols and units stay as they are.</summary>
    internal sealed class FixCardWords
    {
        private static readonly FixCardWords Russian = new FixCardWords
        {
            Language = "Russian",
            Title = "АСТРОНАВИГАЦИЯ",
            Sight = "НАБЛЮДЕНИЕ",
            Number = "№",
            Recorded = "ЗАПИСАНО",
            AwaitSecond = "Запишите второе наблюдение (I)",
            FirstHint = "Наведите светило в центр, 2.5 с, затем I",
            Minutes = "мин",
            Quadrant = "кв.",
            Calibration = "Калибровка",
            CalibrationNotForSun = "Δt: не применяется к табличному Солнцу",
            Eye = "Глаз",
            Metres = "м",
            IndexError = "ИП",
            LowAltitude = "низко — грубо",
            MoonAccuracy = "Луна ±0.1°",
            Assumptions = "LL: F VIII; звёзды/планеты/Луна −dip авто, без рефракции · Луна ±0.1° (параллакс учтён) · P: справка",
            AdviceTime = "разнесите замеры по времени",
            AdviceAzimuth = "разнесите светила по азимуту",
            Coincident = "Линии совпадают",
            RecommendThird = "Рекомендуем 3-й замер — фикс уточнится",
            AtLeast = "мин",
            Triangle = "ТРЕУГОЛЬНИК",
            Good = "хорошо",
            Fair = "посредственно",
            Rough = "грубо",
            Weak = "слабо",
            Sides = "стороны",
            Area = "площадь",
            BestPair = "ФИКС по лучшей паре (треугольник грубый)",
            BurstRejected = "отбр",
            BurstRough = "качка — грубо",
            Rejected = "ОТКЛОНЕНО",
            BlockLow = "низко (<10°)",
            BlockDaylight = "днём",
            BlockMoonNew = "новая Луна",
            BlockMoonSet = "Луна под горизонтом",
            BlockBodySet = "тело под горизонтом",
            BlockSun = "F VIII: нужен нижний край, Глаз 0–14 м, h 3–90° и рабочий источник; старую серию начните заново (O)",
            NoSight = "НЕТ НАБЛЮДЕНИЯ",
            NoHorizon = "НЕТ ГОРИЗОНТА",
            NoPosition = "НЕТ ПОЗИЦИИ",
            NewSeries = "НОВАЯ СЕРИЯ",
            Run = "ВЕРСЕТЦУНГ",
            Course = "Курс",
            Speed = "Скор",
            Transfer = "Перенос",
            Geometry = "Геометрия",
            CheckAim = "Проверьте наведение",
            DeltaFromGame = "Δ от места игры (проверка)"
        };

        private static readonly FixCardWords German = new FixCardWords
        {
            Language = "German",
            Title = "ASTRONOMISCHE NAVIGATION",
            Sight = "BEOBACHTUNG",
            Number = "Nr. ",
            Recorded = "EINGETRAGEN",
            AwaitSecond = "Zweite Beobachtung eintragen (I)",
            FirstHint = "Gestirn in die Mitte, 2.5 s halten, dann I",
            Minutes = "min",
            Quadrant = "Qu.",
            Calibration = "Kalibrierung",
            CalibrationNotForSun = "Δt: gilt nicht für Sonne nach Jahrbuch",
            Eye = "Auge",
            Metres = "m",
            IndexError = "IB",
            LowAltitude = "geringe Höhe — grob",
            MoonAccuracy = "Mond ±0.1°",
            Assumptions = "LL: F VIII; Sterne/Planeten/Mond: −dip automatisch, ohne Refraktion · Mond ±0.1° (mit Parallaxe) · P: Hilfe",
            AdviceTime = "mehr Zeit zwischen den Messungen",
            AdviceAzimuth = "größeren Azimutabstand wählen",
            Coincident = "Standlinien fallen zusammen",
            RecommendThird = "3. Messung empfohlen",
            AtLeast = "min",
            Triangle = "FEHLERDREIECK",
            Good = "gut",
            Fair = "mäßig",
            Rough = "grob",
            Weak = "schwach",
            Sides = "Seiten",
            Area = "Fläche",
            BestPair = "FIX aus bestem Paar (Dreieck zu groß)",
            BurstRejected = "gestr.",
            BurstRough = "Schlingern — grob",
            Rejected = "ABGELEHNT",
            BlockLow = "Höhe zu gering (<10°)",
            BlockDaylight = "Tageslicht",
            BlockMoonNew = "Neumond",
            BlockMoonSet = "Mond unter dem Horizont",
            BlockBodySet = "Gestirn unter dem Horizont",
            BlockSun = "F VIII: Unterrand, Auge 0–14 m, h 3–90° und gültige Tafel nötig; alte Reihe neu beginnen (O)",
            NoSight = "KEINE BEOBACHTUNG",
            NoHorizon = "KEINE KIMM",
            NoPosition = "KEIN SCHIFFSORT",
            NewSeries = "NEUE MESSREIHE",
            Run = "VERSEGELUNG",
            Course = "Kurs",
            Speed = "Fahrt",
            Transfer = "Weg",
            Geometry = "Geometrie",
            CheckAim = "Messung prüfen",
            DeltaFromGame = "Δ zum wahren Ort (Kontrolle)"
        };

        private static readonly FixCardWords English = new FixCardWords
        {
            Language = "English",
            Title = "CELESTIAL NAVIGATION",
            Sight = "SIGHT",
            Number = "No. ",
            Recorded = "RECORDED",
            AwaitSecond = "Record a second sight (I)",
            FirstHint = "Center a body, hold 2.5 s, then I",
            Minutes = "min",
            Quadrant = "quad.",
            Calibration = "Calibration",
            CalibrationNotForSun = "Δt: not applied to the almanac Sun",
            Eye = "Eye",
            Metres = "m",
            IndexError = "IE",
            LowAltitude = "low — rough",
            MoonAccuracy = "Moon ±0.1°",
            Assumptions = "LL: F VIII; stars/planets/Moon: −dip auto, no refraction · Moon ±0.1° (parallax included) · P: help",
            AdviceTime = "space the sights out in time",
            AdviceAzimuth = "pick bodies further apart in azimuth",
            Coincident = "LOPs coincide",
            RecommendThird = "Take a 3rd sight",
            AtLeast = "min",
            Triangle = "COCKED HAT",
            Good = "good",
            Fair = "fair",
            Rough = "rough",
            Weak = "weak",
            Sides = "sides",
            Area = "area",
            BestPair = "FIX from best pair (cocked hat too large)",
            BurstRejected = "rej.",
            BurstRough = "rolling — rough",
            Rejected = "REJECTED",
            BlockLow = "too low (<10°)",
            BlockDaylight = "daylight",
            BlockMoonNew = "new Moon",
            BlockMoonSet = "Moon below the horizon",
            BlockBodySet = "body below the horizon",
            BlockSun = "F VIII: needs the lower limb, Eye 0–14 m, h 3–90° and a working source; restart an old series (O)",
            NoSight = "NO SIGHT",
            NoHorizon = "NO HORIZON",
            NoPosition = "NO POSITION",
            NewSeries = "NEW SERIES",
            Run = "RUN BETWEEN SIGHTS",
            Course = "Course",
            Speed = "Speed",
            Transfer = "Run",
            Geometry = "Geometry",
            CheckAim = "Check your aim",
            DeltaFromGame = "Δ from game position (check)"
        };

        internal string Language;
        internal string Title;
        internal string Sight;
        internal string Number;
        internal string Recorded;
        internal string AwaitSecond;
        internal string FirstHint;
        internal string Minutes;
        internal string Quadrant;
        internal string Calibration;
        internal string CalibrationNotForSun;
        internal string Eye;
        internal string Metres;
        internal string IndexError;
        internal string LowAltitude;
        internal string MoonAccuracy;
        // SH5 Sun uses the total F VIII lower-limb reduction; the other bodies keep
        // the instrument-only convention. The lunar parallax is modelled (topocentric).
        internal string Assumptions;
        internal string AdviceTime;
        internal string AdviceAzimuth;
        internal string Coincident;
        internal string RecommendThird;
        internal string AtLeast;
        internal string Triangle;
        internal string Good;
        internal string Fair;
        internal string Rough;
        internal string Weak;
        internal string Sides;
        internal string Area;
        // A rough cocked hat publishes the best pair instead of its centre.
        internal string BestPair;
        internal string BurstRejected;
        internal string BurstRough;
        internal string Rejected;
        internal string BlockLow;
        internal string BlockDaylight;
        internal string BlockMoonNew;
        internal string BlockMoonSet;
        internal string BlockBodySet;
        internal string BlockSun;
        internal string NoSight;
        internal string NoHorizon;
        internal string NoPosition;
        internal string NewSeries;
        internal string Run;
        internal string Course;
        internal string Speed;
        internal string Transfer;
        internal string Geometry;
        internal string CheckAim;
        internal string DeltaFromGame;

        private FixCardWords()
        {
        }

        internal static FixCardWords For(string language)
        {
            return GameText.Pick(language, Russian, German, English);
        }

        /// <summary>A recorded sight keeps the body's Russian name; the card shows it in its own language.</summary>
        internal string BodyName(SextantObservation sight)
        {
            return CelestialBody.LocalizeName(sight.BodyName, Language);
        }
    }
}
