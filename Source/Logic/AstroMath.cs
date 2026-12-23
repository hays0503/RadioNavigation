using System;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Чистая астрономическая математика для STAR_SKY (ADR-020).
    /// Без Unity, без IO — тестируется в Tests/. Формулы — Meeus гл.7,12,21,22.
    /// Best practice: double точность, без аллокаций, без кэша.
    /// </summary>
    public static class AstroMath
    {
        private const double Deg2Rad = Math.PI / 180.0;

        /// <summary>Earth equatorial radius (km) — parallax and topocentric
        /// corrections (P2).</summary>
        private const double EarthRadiusKm = 6378.14;

        /// <summary>JD из UTC DateTime (Meeus гл.7). 2000-01-01 12:00 = 2451545.0</summary>
        public static double ToJulianDay(DateTime utc)
        {
            // Упрощённо через Ticks — достаточно для 1939-1945 (±0.5с)
            DateTime j2000 = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            double days = ((utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : utc) - j2000).TotalDays;
            return 2451545.0 + days;
        }

        /// <summary>GMST градусы 0-360 (Meeus гл.12, 12.4).</summary>
        public static double GmstDeg(double jd)
        {
            double t = (jd - 2451545.0) / 36525.0;
            double gmst = 280.46061837 + 360.98564736629 * (jd - 2451545.0)
                          + 0.000387933 * t * t - t * t * t / 38710000.0;
            gmst %= 360.0;
            if (gmst < 0) gmst += 360.0;
            return gmst;
        }

        /// <summary>
        /// Истинное (видимое) гринвичское звёздное время, градусы 0-360:
        /// GMST + уравнение равноденствий Δψ·cos ε (до ±1.1 с = 0.29′).
        /// Все RA мода — видимые места даты (нутация включена), поэтому
        /// часовой угол обязан считаться от GAST, как в альманахе
        /// (GHA = GAST − RA); от GMST он расходится до 0.29′.
        /// </summary>
        public static double GastDeg(double jd)
        {
            double t = (jd - 2451545.0) / 36525.0;
            double l0 = NormalizeDegrees(280.46646 + 36000.76983 * t + 0.0003032 * t * t);
            NutationLowPrecision(t, l0 * Deg2Rad, out double dPsiArcsec, out double dEpsArcsec);
            double eps = (23.4392911 - 0.0130042 * t) * Deg2Rad + dEpsArcsec / 3600.0 * Deg2Rad;
            return NormalizeDegrees(GmstDeg(jd) + dPsiArcsec / 3600.0 * Math.Cos(eps));
        }

        /// <summary>Местное истинное звёздное время (GAST + восточная долгота).</summary>
        public static double LstDeg(double jd, double lonDeg) // восточная долгота
        {
            double lst = GastDeg(jd) + lonDeg;
            lst %= 360.0;
            if (lst < 0) lst += 360.0;
            return lst;
        }

        /// <summary>RA/Dec (рад) → ENU + alt/az (рад, az 0=север +восток). Формула STAR_SKY_PLAN §7.3.</summary>
        public static void RaDecToEnu(double raRad, double decRad, double lstDeg, double latDeg,
            out double altRad, out double azRad, out double e, out double n, out double u)
        {
            double lst = lstDeg * Deg2Rad;
            double lat = latDeg * Deg2Rad;
            double h = lst - raRad;
            double sinDec = Math.Sin(decRad), cosDec = Math.Cos(decRad);
            double sinLat = Math.Sin(lat), cosLat = Math.Cos(lat);
            double sinH = Math.Sin(h), cosH = Math.Cos(h);
            e = -cosDec * sinH;
            n = sinDec * cosLat - cosDec * cosH * sinLat;
            u = sinDec * sinLat + cosDec * cosH * cosLat;
            altRad = Math.Asin(Math.Max(-1.0, Math.Min(1.0, u)));
            azRad = Math.Atan2(e, n);
            if (azRad < 0) azRad += 2 * Math.PI;
        }

        /// <summary>
        /// Видимые геоцентрические RA/Dec планеты на дату (рад).
        /// planetId: 0=Венера, 1=Марс, 2=Юпитер, 3=Сатурн.
        /// Кеплеровы элементы Standish (JPL) заданы в эклиптике и равноденствии
        /// J2000. Поэтому положение строится в J2000, затем прецессируется к дате,
        /// получает нутацию и годичную аберрацию; световое время учтено.
        /// Сверка с DE421 за 1939–1945: Венера/Марс ≤1.7′, Юпитер/Сатурн ≤5′
        /// (остаток — взаимные возмущения, которых нет в средних элементах).
        /// Прежняя версия считала J2000-элементы как элементы даты: до 2.9°.
        /// </summary>
        public static bool PlanetRaDec(int planetId, double jd, out double raRad, out double decRad)
        {
            raRad = 0;
            decRad = 0;
            if (planetId < 0 || planetId > 3 || double.IsNaN(jd) || double.IsInfinity(jd)) return false;

            PlanetVectorsJ2000(planetId, jd, out _, out _, out _, out double x, out double y, out double z);

            const double eps0 = 23.4392911 * Deg2Rad;
            double yEq = y * Math.Cos(eps0) - z * Math.Sin(eps0);
            double zEq = y * Math.Sin(eps0) + z * Math.Cos(eps0);
            double ra2000 = Math.Atan2(yEq, x);
            double dec2000 = Math.Atan2(zEq, Math.Sqrt(x * x + yEq * yEq));
            Precess(ra2000, dec2000, 2451545.0, jd, out double raMean, out double decMean);
            ApplyNutationAberration(raMean, decMean, jd, out raRad, out decRad);
            return true;
        }

        /// <summary>Planet from the Sun (sx, sy, sz) and from the Earth (x, y, z):
        /// ecliptic J2000, AU, light time included. The caller checks the index
        /// and the date.</summary>
        internal static void PlanetVectorsJ2000(int planetId, double jd,
            out double sx, out double sy, out double sz, out double x, out double y, out double z)
        {
            double T = (jd - 2451545.0) / 36525.0;
            EarthHeliocentricJ2000(T, out double xe, out double ye, out double ze);
            sx = sy = sz = x = y = z = 0;
            double lightTimeCenturies = 0;
            for (int i = 0; i < 3; i++)
            {
                PlanetHeliocentricJ2000(planetId, T - lightTimeCenturies, out sx, out sy, out sz);
                x = sx - xe;
                y = sy - ye;
                z = sz - ze;
                // 0.0057755 сут на а.е. (время света).
                lightTimeCenturies = Math.Sqrt(x * x + y * y + z * z) * 0.0057755 / 36525.0;
            }
        }

        /// <summary>Гелиоцентрическое положение барицентра Земля–Луна, эклиптика J2000 (а.е.).</summary>
        private static void EarthHeliocentricJ2000(double T, out double x, out double y, out double z)
        {
            KeplerToEcliptic(1.00000261 + 0.00000562 * T, 0.01671123 - 0.00004392 * T,
                100.46457166 + 35999.37244981 * T, 102.93768193 + 0.32327364 * T,
                0.0, -0.00001531 - 0.01294668 * T, out x, out y, out z);
        }

        /// <summary>Гелиоцентрическое положение планеты, эклиптика J2000 (а.е.), элементы Standish.</summary>
        private static void PlanetHeliocentricJ2000(int planetId, double T, out double x, out double y, out double z)
        {
            switch (planetId)
            {
                case 0: // Венера
                    KeplerToEcliptic(0.72333566 + 0.00000390 * T, 0.00677672 - 0.00004107 * T,
                        181.97909950 + 58517.81538729 * T, 131.60246718 + 0.00268329 * T,
                        76.67984255 - 0.27769418 * T, 3.39467605 - 0.00078890 * T, out x, out y, out z);
                    return;
                case 1: // Марс
                    KeplerToEcliptic(1.52371034 + 0.00001847 * T, 0.09339410 + 0.00007882 * T,
                        -4.55343205 + 19140.30268499 * T, -23.94362959 + 0.44441088 * T,
                        49.55953891 - 0.29257343 * T, 1.84969142 - 0.00813131 * T, out x, out y, out z);
                    return;
                case 2: // Юпитер
                    KeplerToEcliptic(5.20288700 - 0.00011607 * T, 0.04838624 - 0.00013253 * T,
                        34.39644051 + 3034.74612775 * T, 14.72847983 + 0.21252668 * T,
                        100.47390909 + 0.20469106 * T, 1.30439695 - 0.00183714 * T, out x, out y, out z);
                    return;
                default: // Сатурн
                    KeplerToEcliptic(9.53667594 - 0.00125060 * T, 0.05386179 - 0.00050991 * T,
                        49.95424423 + 1222.49362201 * T, 92.59887831 - 0.41897216 * T,
                        113.66242448 - 0.28867794 * T, 2.48599187 + 0.00193609 * T, out x, out y, out z);
                    return;
            }
        }

        /// <summary>Элементы орбиты (а, e, L, ϖ, Ω, i в градусах) → гелиоцентрические x, y, z.</summary>
        private static void KeplerToEcliptic(double a, double e, double meanLongitudeDeg,
            double perihelionDeg, double nodeDeg, double inclinationDeg,
            out double x, out double y, out double z)
        {
            SolveKepler(e, meanLongitudeDeg - perihelionDeg, out double v);
            double r = a * (1 - e * e) / (1 + e * Math.Cos(v));
            double node = nodeDeg * Deg2Rad;
            double inclination = inclinationDeg * Deg2Rad;
            double argument = v + (perihelionDeg - nodeDeg) * Deg2Rad;
            double cosNode = Math.Cos(node), sinNode = Math.Sin(node);
            double cosArgument = Math.Cos(argument), sinArgument = Math.Sin(argument);
            double cosInclination = Math.Cos(inclination);
            x = r * (cosNode * cosArgument - sinNode * sinArgument * cosInclination);
            y = r * (sinNode * cosArgument + cosNode * sinArgument * cosInclination);
            z = r * sinArgument * Math.Sin(inclination);
        }

        /// <summary>
        /// Среднее место на дату → видимое: нутация (Meeus 23.1, четыре члена
        /// <see cref="NutationLowPrecision"/>) и годичная аберрация (Meeus 23.3,
        /// с членом эксцентриситета). Сверка звёзд мода с DE421 + Gaia за
        /// 1939–1945: без этой поправки до 0.66′, с ней ≤0.2′.
        /// </summary>
        public static void ApplyNutationAberration(double raRad, double decRad, double jd,
            out double raOut, out double decOut)
        {
            double t = (jd - 2451545.0) / 36525.0;
            double l0 = NormalizeDegrees(280.46646 + 36000.76983 * t + 0.0003032 * t * t);
            double m = NormalizeDegrees(357.52911 + 35999.05029 * t - 0.0001537 * t * t) * Deg2Rad;
            double center = (1.914602 - 0.004817 * t - 0.000014 * t * t) * Math.Sin(m)
                          + (0.019993 - 0.000101 * t) * Math.Sin(2.0 * m)
                          + 0.000289 * Math.Sin(3.0 * m);
            double sunLon = (l0 + center) * Deg2Rad;
            NutationLowPrecision(t, l0 * Deg2Rad, out double dPsiArcsec, out double dEpsArcsec);
            double dPsi = dPsiArcsec / 3600.0 * Deg2Rad;
            double dEps = dEpsArcsec / 3600.0 * Deg2Rad;
            double eps = (23.4392911 - 0.0130042 * t) * Deg2Rad + dEps;

            double sinA = Math.Sin(raRad), cosA = Math.Cos(raRad);
            double sinD = Math.Sin(decRad), cosD = Math.Cos(decRad), tanD = Math.Tan(decRad);
            double sinE = Math.Sin(eps), cosE = Math.Cos(eps), tanE = Math.Tan(eps);
            double dRa = (cosE + sinE * sinA * tanD) * dPsi - cosA * tanD * dEps;
            double dDec = sinE * cosA * dPsi + sinA * dEps;

            const double kappa = 20.49552 / 3600.0 * Deg2Rad;
            double ecc = 0.016708634 - 0.000042037 * t;
            double peri = (102.93735 + 1.71946 * t) * Deg2Rad;
            double common = tanE * cosD - sinA * sinD;
            dRa += (-kappa * (cosA * Math.Cos(sunLon) * cosE + sinA * Math.Sin(sunLon))
                   + ecc * kappa * (cosA * Math.Cos(peri) * cosE + sinA * Math.Sin(peri))) / cosD;
            dDec += -kappa * (Math.Cos(sunLon) * cosE * common + cosA * sinD * Math.Sin(sunLon))
                    + ecc * kappa * (Math.Cos(peri) * cosE * common + cosA * sinD * Math.Sin(peri));

            raOut = raRad + dRa;
            if (raOut < 0) raOut += 2 * Math.PI;
            else if (raOut >= 2 * Math.PI) raOut -= 2 * Math.PI;
            decOut = decRad + dDec;
        }

        /// <summary>
        /// Геоцентрические RA/Dec Луны (Meeus гл.47, усечённый ряд): основные
        /// фундаменты L′, D, M, M′, F и старшие члены таблиц 47.A/47.B.
        /// Точность ~0.05° (против ~1–2° у прежней кеплеровой базы, которая
        /// теряла Evection 76′ и Variation 40′). Вход — TT/UT jd.
        /// </summary>
        public static bool MoonRaDec(double jd, out double raRad, out double decRad)
        {
            return MoonRaDec(jd, false, out raRad, out decRad);
        }

        /// <summary>Complete Meeus 47 series for the isolated world kernel.
        /// Existing callers deliberately retain the legacy truncation.</summary>
        internal static bool MoonRaDecComplete(double jdTt, out double raRad, out double decRad)
        {
            return MoonRaDec(jdTt, true, out raRad, out decRad);
        }

        private static bool MoonRaDec(double jd, bool completeSeries, out double raRad, out double decRad)
        {
            raRad = 0;
            decRad = 0;
            if (double.IsNaN(jd) || double.IsInfinity(jd)) return false;

            double t = (jd - 2451545.0) / 36525.0;
            double lp, d, m, mp, f;
            MoonFundamentals(t, out lp, out d, out m, out mp, out f);
            double e = 1.0 - 0.002516 * t - 0.0000074 * t * t;

            double longitudeSum = MoonLongitudeSum(d, m, mp, f, e);
            double latitudeSum = MoonLatitudeSum(d, m, mp, f, e);
            if (completeSeries)
            {
                longitudeSum += MoonSeriesSum(MoonExtraLTerms, d, m, mp, f, e, false);
                latitudeSum += MoonSeriesSum(MoonExtraBTerms, d, m, mp, f, e, false);
            }
            double lambda = lp + longitudeSum / 1000000.0;
            double beta = latitudeSum / 1000000.0;

            // Meeus 47 additive terms (planetary + figure effects), degrees.
            double a1 = 119.75 + 131.849 * t;
            double a2 = 53.09 + 479264.290 * t;
            double a3 = 313.45 + 481266.484 * t;
            lambda += (3958.0 * Math.Sin(a1 * Deg2Rad)
                     + 1962.0 * Math.Sin((lp - f) * Deg2Rad)
                     + 318.0 * Math.Sin(a2 * Deg2Rad)) / 1000000.0;
            beta += (-2235.0 * Math.Sin(lp * Deg2Rad)
                   + 382.0 * Math.Sin(a3 * Deg2Rad)
                   + 175.0 * Math.Sin((a1 - f) * Deg2Rad)
                   + 175.0 * Math.Sin((a1 + f) * Deg2Rad)
                   + 127.0 * Math.Sin((lp - mp) * Deg2Rad)
                   - 115.0 * Math.Sin((lp + mp) * Deg2Rad)) / 1000000.0;

            // Видимое место: нутация в долготе и истинный наклон эклиптики.
            double dPsi, dEps;
            NutationLowPrecision(t, NormalizeDegrees(280.46646 + 36000.76983 * t) * Deg2Rad,
                out dPsi, out dEps);
            lambda += dPsi / 3600.0;
            double eps = (23.4392911 - 0.0130042 * t + dEps / 3600.0) * Deg2Rad;

            double lamRad = lambda * Deg2Rad;
            double betRad = beta * Deg2Rad;
            double cosBet = Math.Cos(betRad);
            double sinBet = Math.Sin(betRad);
            double cosEps = Math.Cos(eps);
            double sinEps = Math.Sin(eps);

            raRad = Math.Atan2(Math.Sin(lamRad) * cosEps - Math.Tan(betRad) * sinEps,
                Math.Cos(lamRad));
            if (raRad < 0) raRad += 2 * Math.PI;
            decRad = Math.Asin(Math.Sin(betRad) * cosEps
                + cosBet * sinEps * Math.Sin(lamRad));
            return true;
        }

        /// <summary>Fundamentals of Meeus ch.47 (degrees).</summary>
        private static void MoonFundamentals(double t, out double lp, out double d,
            out double m, out double mp, out double f)
        {
            lp = NormalizeDegrees(218.3164477 + 481267.88123421 * t - 0.0015786 * t * t
                + t * t * t / 538841.0 - t * t * t * t / 65194000.0);
            d = NormalizeDegrees(297.8501921 + 445267.1114034 * t - 0.0018819 * t * t
                + t * t * t / 545868.0 - t * t * t * t / 113065000.0);
            m = NormalizeDegrees(357.5291092 + 35999.0502909 * t - 0.0001536 * t * t
                + t * t * t / 24490000.0);
            mp = NormalizeDegrees(134.9633964 + 477198.8675055 * t + 0.0087414 * t * t
                + t * t * t / 69699.0 - t * t * t * t / 14712000.0);
            f = NormalizeDegrees(93.2720950 + 483202.0175233 * t - 0.0036539 * t * t
                - t * t * t / 3526000.0 + t * t * t * t / 863310000.0);
        }

        private struct MoonTerm
        {
            public readonly int D;
            public readonly int M;
            public readonly int Mp;
            public readonly int F;
            public readonly double Coeff;

            public MoonTerm(int d, int m, int mp, int f, double coeff)
            {
                D = d; M = m; Mp = mp; F = f; Coeff = coeff;
            }
        }

        /// <summary>Meeus table 47.A (longitude, units 1e-6 degrees), top terms.
        /// The eccentricity factor E multiplies terms containing M.</summary>
        private static readonly MoonTerm[] MoonLTerms =
        {
            new MoonTerm(0, 0, 1, 0, 6288774),
            new MoonTerm(2, 0, -1, 0, 1274027),
            new MoonTerm(2, 0, 0, 0, 658314),
            new MoonTerm(0, 0, 2, 0, 213618),
            new MoonTerm(0, 1, 0, 0, -185116),
            new MoonTerm(0, 0, 0, 2, -114332),
            new MoonTerm(2, 0, -2, 0, 58793),
            new MoonTerm(2, -1, -1, 0, 57066),
            new MoonTerm(2, 0, 1, 0, 53322),
            new MoonTerm(2, -1, 0, 0, 45758),
            new MoonTerm(0, 1, -1, 0, -40923),
            new MoonTerm(1, 0, 0, 0, -34720),
            new MoonTerm(0, 1, 1, 0, -30383),
            new MoonTerm(2, 0, 0, -2, 15327),
            new MoonTerm(0, 0, 1, 2, -12528),
            new MoonTerm(0, 0, 1, -2, 10980),
            new MoonTerm(4, 0, -1, 0, 10675),
            new MoonTerm(0, 0, 3, 0, 10034),
            new MoonTerm(4, 0, -2, 0, 8548),
            new MoonTerm(2, 1, -1, 0, -7888),
        };

        /// <summary>Meeus table 47.B (latitude, units 1e-6 degrees), top terms.</summary>
        private static readonly MoonTerm[] MoonBTerms =
        {
            new MoonTerm(0, 0, 0, 1, 5128122),
            new MoonTerm(0, 0, 1, 1, 280602),
            new MoonTerm(0, 0, 1, -1, 277693),
            new MoonTerm(2, 0, 0, -1, 173237),
            new MoonTerm(2, 0, -1, 1, 55413),
            new MoonTerm(2, 0, -1, -1, 46271),
            new MoonTerm(2, 0, 0, 1, 32573),
            new MoonTerm(0, 0, 2, 1, 17198),
            new MoonTerm(2, 0, 1, -1, 9266),
            new MoonTerm(0, 0, 2, -1, 8822),
            new MoonTerm(2, -1, 0, -1, 8216),
            new MoonTerm(2, 0, -2, -1, 4324),
            new MoonTerm(2, 0, 1, 1, 4200),
            new MoonTerm(2, 1, 0, -1, -3359),
        };

        /// <summary>Meeus table 47.C (distance, units 1e-3 km), top terms.
        /// NOTE: this table is summed with the COSINE (Meeus 47.6).</summary>
        private static readonly MoonTerm[] MoonRTerms =
        {
            new MoonTerm(0, 0, 1, 0, -20905355),
            new MoonTerm(2, 0, -1, 0, -3699111),
            new MoonTerm(2, 0, 0, 0, -2955968),
            new MoonTerm(0, 0, 2, 0, -569925),
            new MoonTerm(0, 1, 0, 0, 48888),
            new MoonTerm(0, 0, 0, 2, -3149),
            new MoonTerm(2, 0, -2, 0, 246158),
            new MoonTerm(2, -1, -1, 0, -152138),
            new MoonTerm(2, 0, 1, 0, -170733),
            new MoonTerm(2, -1, 0, 0, -204586),
            new MoonTerm(0, 1, -1, 0, -129620),
            new MoonTerm(1, 0, 0, 0, 108743),
            new MoonTerm(0, 1, 1, 0, 104755),
            new MoonTerm(2, 0, 0, -2, 10321),
            new MoonTerm(0, 0, 1, -2, 79661),
            new MoonTerm(4, 0, -1, 0, -34782),
            new MoonTerm(0, 0, 3, 0, -23210),
            new MoonTerm(4, 0, -2, 0, -21636),
            new MoonTerm(2, 1, -1, 0, 24208),
            new MoonTerm(2, 1, 0, 0, 30824),
            new MoonTerm(1, 0, -1, 0, -8379),
            new MoonTerm(1, 1, 0, 0, -16675),
            new MoonTerm(2, -1, 1, 0, -12831),
            new MoonTerm(2, 0, 2, 0, -10445),
            new MoonTerm(4, 0, 0, 0, -11650),
            new MoonTerm(2, 0, -3, 0, 14403),
            new MoonTerm(0, 1, -2, 0, -7003),
            new MoonTerm(2, -1, -2, 0, 10056),
            new MoonTerm(1, 0, 1, 0, 6322),
            new MoonTerm(2, -2, 0, 0, -9884),
            new MoonTerm(0, 1, 2, 0, 5751),
            new MoonTerm(2, -2, -1, 0, -4950),
            new MoonTerm(2, 0, 1, -2, 4130),
        };

        // Standard Meeus 47.A/B numerical facts: ONLY terms absent from legacy.
        // Provenance: sky-contract-phase1-20261015/source-provenance.json.
        private static readonly MoonTerm[] MoonExtraLTerms =
        {
            new MoonTerm(2, 1, 0, 0, -6766),
            new MoonTerm(1, 0, -1, 0, -5163),
            new MoonTerm(1, 1, 0, 0, 4987),
            new MoonTerm(2, -1, 1, 0, 4036),
            new MoonTerm(2, 0, 2, 0, 3994),
            new MoonTerm(4, 0, 0, 0, 3861),
            new MoonTerm(2, 0, -3, 0, 3665),
            new MoonTerm(0, 1, -2, 0, -2689),
            new MoonTerm(2, 0, -1, 2, -2602),
            new MoonTerm(2, -1, -2, 0, 2390),
            new MoonTerm(1, 0, 1, 0, -2348),
            new MoonTerm(2, -2, 0, 0, 2236),
            new MoonTerm(0, 1, 2, 0, -2120),
            new MoonTerm(0, 2, 0, 0, -2069),
            new MoonTerm(2, -2, -1, 0, 2048),
            new MoonTerm(2, 0, 1, -2, -1773),
            new MoonTerm(2, 0, 0, 2, -1595),
            new MoonTerm(4, -1, -1, 0, 1215),
            new MoonTerm(0, 0, 2, 2, -1110),
            new MoonTerm(3, 0, -1, 0, -892),
            new MoonTerm(2, 1, 1, 0, -810),
            new MoonTerm(4, -1, -2, 0, 759),
            new MoonTerm(0, 2, -1, 0, -713),
            new MoonTerm(2, 2, -1, 0, -700),
            new MoonTerm(2, 1, -2, 0, 691),
            new MoonTerm(2, -1, 0, -2, 596),
            new MoonTerm(4, 0, 1, 0, 549),
            new MoonTerm(0, 0, 4, 0, 537),
            new MoonTerm(4, -1, 0, 0, 520),
            new MoonTerm(1, 0, -2, 0, -487),
            new MoonTerm(2, 1, 0, -2, -399),
            new MoonTerm(0, 0, 2, -2, -381),
            new MoonTerm(1, 1, 1, 0, 351),
            new MoonTerm(3, 0, -2, 0, -340),
            new MoonTerm(4, 0, -3, 0, 330),
            new MoonTerm(2, -1, 2, 0, 327),
            new MoonTerm(0, 2, 1, 0, -323),
            new MoonTerm(1, 1, -1, 0, 299),
            new MoonTerm(2, 0, 3, 0, 294),
        };

        private static readonly MoonTerm[] MoonExtraBTerms =
        {
            new MoonTerm(2, -1, -1, 1, 2463),
            new MoonTerm(2, -1, 0, 1, 2211),
            new MoonTerm(2, -1, -1, -1, 2065),
            new MoonTerm(0, 1, -1, -1, -1870),
            new MoonTerm(4, 0, -1, -1, 1828),
            new MoonTerm(0, 1, 0, 1, -1794),
            new MoonTerm(0, 0, 0, 3, -1749),
            new MoonTerm(0, 1, -1, 1, -1565),
            new MoonTerm(1, 0, 0, 1, -1491),
            new MoonTerm(0, 1, 1, 1, -1475),
            new MoonTerm(0, 1, 1, -1, -1410),
            new MoonTerm(0, 1, 0, -1, -1344),
            new MoonTerm(1, 0, 0, -1, -1335),
            new MoonTerm(0, 0, 3, 1, 1107),
            new MoonTerm(4, 0, 0, -1, 1021),
            new MoonTerm(4, 0, -1, 1, 833),
            new MoonTerm(0, 0, 1, -3, 777),
            new MoonTerm(4, 0, -2, 1, 671),
            new MoonTerm(2, 0, 0, -3, 607),
            new MoonTerm(2, 0, 2, -1, 596),
            new MoonTerm(2, -1, 1, -1, 491),
            new MoonTerm(2, 0, -2, 1, -451),
            new MoonTerm(0, 0, 3, -1, 439),
            new MoonTerm(2, 0, 2, 1, 422),
            new MoonTerm(2, 0, -3, -1, 421),
            new MoonTerm(2, 1, -1, 1, -366),
            new MoonTerm(2, 1, 0, 1, -351),
            new MoonTerm(4, 0, 0, 1, 331),
            new MoonTerm(2, -1, 1, 1, 315),
            new MoonTerm(2, -2, 0, -1, 302),
            new MoonTerm(0, 0, 1, 3, -283),
            new MoonTerm(2, 1, 1, -1, -229),
            new MoonTerm(1, 1, 0, -1, 223),
            new MoonTerm(1, 1, 0, 1, 223),
            new MoonTerm(0, 1, -2, -1, -220),
            new MoonTerm(2, 1, -1, -1, -220),
            new MoonTerm(1, 0, 1, 1, -185),
            new MoonTerm(2, -1, -2, -1, 181),
            new MoonTerm(0, 1, 2, 1, -177),
            new MoonTerm(4, 0, -2, -1, 176),
            new MoonTerm(4, -1, -1, -1, 166),
            new MoonTerm(1, 0, 1, -1, -164),
            new MoonTerm(4, 0, 1, -1, 132),
            new MoonTerm(1, 0, -1, -1, -119),
            new MoonTerm(4, -1, 0, -1, 115),
            new MoonTerm(2, -2, 0, 1, 107),
        };

        private static readonly MoonTerm[] MoonExtraRTerms =
        {
            new MoonTerm(4, -1, -1, 0, -3958),
            new MoonTerm(3, 0, -1, 0, 3258),
            new MoonTerm(2, 1, 1, 0, 2616),
            new MoonTerm(4, -1, -2, 0, -1897),
            new MoonTerm(0, 2, -1, 0, -2117),
            new MoonTerm(2, 2, -1, 0, 2354),
            new MoonTerm(4, 0, 1, 0, -1423),
            new MoonTerm(0, 0, 4, 0, -1117),
            new MoonTerm(4, -1, 0, 0, -1571),
            new MoonTerm(1, 0, -2, 0, -1739),
            new MoonTerm(0, 0, 2, -2, -4421),
            new MoonTerm(0, 2, 1, 0, 1165),
            new MoonTerm(2, 0, -1, -2, 8752),
        };

        private static double MoonSeriesSum(MoonTerm[] terms, double d, double m,
            double mp, double f, double e, bool useCosine)
        {
            double sum = 0.0;
            for (int i = 0; i < terms.Length; i++)
            {
                MoonTerm term = terms[i];
                double argument = (term.D * d + term.M * m + term.Mp * mp + term.F * f) * Deg2Rad;
                double factor = 1.0;
                if (term.M == 1 || term.M == -1)
                    factor = e;
                else if (term.M == 2 || term.M == -2)
                    factor = e * e;
                sum += factor * term.Coeff
                    * (useCosine ? Math.Cos(argument) : Math.Sin(argument));
            }
            return sum;
        }

        private static double MoonLongitudeSum(double d, double m, double mp, double f, double e)
        {
            return MoonSeriesSum(MoonLTerms, d, m, mp, f, e, false);
        }

        private static double MoonLatitudeSum(double d, double m, double mp, double f, double e)
        {
            return MoonSeriesSum(MoonBTerms, d, m, mp, f, e, false);
        }

        /// <summary>Geocentric distance in km (Meeus 47.6 + table 47.C).
        /// NOTE: 47.C is a COSINE series (the table's arguments are arranged
        /// that way) — using sine puts the distance ~19 000 km off.</summary>
        public static double MoonDistanceKm(double jd)
        {
            return MoonDistanceKm(jd, false);
        }

        internal static double MoonDistanceKmComplete(double jdTt)
        {
            return MoonDistanceKm(jdTt, true);
        }

        private static double MoonDistanceKm(double jd, bool completeSeries)
        {
            double t = (jd - 2451545.0) / 36525.0;
            double lp, d, m, mp, f;
            MoonFundamentals(t, out lp, out d, out m, out mp, out f);
            double e = 1.0 - 0.002516 * t - 0.0000074 * t * t;
            double sum = MoonSeriesSum(MoonRTerms, d, m, mp, f, e, true);
            if (completeSeries)
                sum += MoonSeriesSum(MoonExtraRTerms, d, m, mp, f, e, true);
            return 385000.56 + sum / 1000.0;
        }

        /// <summary>Horizontal parallax of the Moon (degrees), from the
        /// distance: sin HP = a_earth / Δ (mean HP ≈ 57′).</summary>
        public static double MoonParallaxDeg(double jd)
        {
            double distance = MoonDistanceKm(jd);
            if (!(distance > 0.0) || double.IsInfinity(distance))
                return 0.0;
            return Math.Asin(Math.Min(1.0, EarthRadiusKm / distance)) / Deg2Rad;
        }

        /// <summary>
        /// Topocentric RA/Dec of the Moon (P2/R5): corrects the geocentric
        /// place for the observer's parallax (up to ~1° at the horizon, zero
        /// at the zenith). Vector method in the equatorial frame (x = vernal
        /// equinox, θ = local sidereal time): the observer sits at
        /// [cosφ·cosθ, cosφ·sinθ, sinφ] Earth radii. Render AND reduction must
        /// both use this, or the measured arc disagrees with Hc by up to 57′.
        /// </summary>
        public static bool MoonTopocentricRaDec(double jd, double latDeg, double lstDeg,
            out double raRad, out double decRad)
        {
            raRad = 0.0;
            decRad = 0.0;
            if (!MoonRaDec(jd, out double geoRa, out double geoDec))
                return false;

            double distanceKm = MoonDistanceKm(jd);
            if (distanceKm <= 0.0)
                return false;
            return TopocentricRaDec(geoRa, geoDec, distanceKm / EarthRadiusKm, latDeg, lstDeg,
                out raRad, out decRad);
        }

        /// <summary>
        /// Геоцентрическое место → топоцентрическое для наблюдателя на
        /// сферической Земле. delta — расстояние до тела в радиусах Земли
        /// (sin HP = 1/delta). Общий путь для Луны и планет.
        /// </summary>
        public static bool TopocentricRaDec(double geoRa, double geoDec, double delta,
            double latDeg, double lstDeg, out double raRad, out double decRad)
        {
            raRad = 0.0;
            decRad = 0.0;
            if (!(delta > 1.0) || double.IsInfinity(delta))
                return false;

            double theta = lstDeg * Deg2Rad;
            double phi = latDeg * Deg2Rad;
            double cosPhi = Math.Cos(phi);

            double gx = delta * Math.Cos(geoDec) * Math.Cos(geoRa);
            double gy = delta * Math.Cos(geoDec) * Math.Sin(geoRa);
            double gz = delta * Math.Sin(geoDec);

            double ox = cosPhi * Math.Cos(theta);
            double oy = cosPhi * Math.Sin(theta);
            double oz = Math.Sin(phi);

            double tx = gx - ox;
            double ty = gy - oy;
            double tz = gz - oz;
            double len = Math.Sqrt(tx * tx + ty * ty + tz * tz);
            if (!(len >= 1e-9) || double.IsInfinity(len))
                return false;

            raRad = Math.Atan2(ty, tx);
            if (raRad < 0) raRad += 2 * Math.PI;
            decRad = Math.Asin(Math.Max(-1.0, Math.Min(1.0, tz / len)));
            return true;
        }

        /// <summary>
        /// Illuminated fraction (0 = new, 1 = full) from the Moon–Sun
        /// elongation: k = (1 − cos ψ)/2 with ψ the geocentric elongation
        /// (Meeus ch.48, parallax term omitted — ~1% near quarter).
        /// </summary>
        public static double MoonIllumination(double jd)
        {
            if (!MoonRaDec(jd, out double raMoon, out double decMoon))
                return 0.0;
            SunRaDec(jd, out double raSun, out double decSun);

            double cosPsi = Math.Sin(decMoon) * Math.Sin(decSun)
                + Math.Cos(decMoon) * Math.Cos(decSun) * Math.Cos(raMoon - raSun);
            if (cosPsi > 1.0) cosPsi = 1.0;
            if (cosPsi < -1.0) cosPsi = -1.0;
            return 0.5 * (1.0 - cosPsi);
        }

        /// <summary>
        /// Геоцентрические RA/Dec Солнца, видимое место (Meeus гл.25 + гл.22):
        /// средняя долгота/аномалия с T², уравнение центра (3 члена), нутация
        /// (4 главных члена), аберрация −20.496″ и истинный наклон эклиптики.
        /// Точность ~0.002–0.005° против видимого места.
        /// Вход — TT (террестриальное время): вызывающий обязан передать
        /// jd + ΔT (CELESTIAL_REALISM_PLAN P1; ΔT даёт ~6′ GHA, если забыть).
        /// </summary>
        public static void SunRaDec(double jdTt, out double raRad, out double decRad)
        {
            double t = (jdTt - 2451545.0) / 36525.0;
            double l0 = NormalizeDegrees(280.46646 + 36000.76983 * t + 0.0003032 * t * t);
            double m = NormalizeDegrees(357.52911 + 35999.05029 * t - 0.0001537 * t * t);
            double mRad = m * Deg2Rad;
            double c = (1.914602 - 0.004817 * t - 0.000014 * t * t) * Math.Sin(mRad)
                     + (0.019993 - 0.000101 * t) * Math.Sin(2.0 * mRad)
                     + 0.000289 * Math.Sin(3.0 * mRad);
            double lambdaTrue = l0 + c;

            NutationLowPrecision(t, l0 * Deg2Rad, out double dPsiArcsec, out double dEpsArcsec);

            double eps0 = 23.4392911 - 0.0130042 * t - 0.000000164 * t * t
                          + 0.000000504 * t * t * t;
            double epsTrue = eps0 + dEpsArcsec / 3600.0;
            // Видимая долгота: нутация + годичная аберрация (Meeus 25.9/25.11).
            double lambdaApp = lambdaTrue + dPsiArcsec / 3600.0 - 0.005693;
            double lambdaRad = lambdaApp * Deg2Rad;
            double epsRad = epsTrue * Deg2Rad;

            raRad = Math.Atan2(Math.Cos(epsRad) * Math.Sin(lambdaRad), Math.Cos(lambdaRad));
            if (raRad < 0) raRad += 2 * Math.PI;
            decRad = Math.Asin(Math.Sin(epsRad) * Math.Sin(lambdaRad));
        }

        /// <summary>
        /// Усечённая нутация (Meeus гл.22, 4 главных члена; STAR_SKY_PLAN §7.4):
        /// Δψ ≈ −17.20″sinΩ − 1.32″sin2L☉ − 0.23″sin2L☾ + 0.21″sin2Ω,
        /// Δε ≈ +9.20″cosΩ + 0.57″cos2L☉ + 0.10″cos2L☾ − 0.09″cos2Ω.
        /// Точность ~0.5″; L☾ (средняя долгота Луны) считается здесь, а не
        /// подменяется аномалией Солнца (ревизия v3, m1).
        /// </summary>
        internal static void NutationLowPrecision(double t, double lSunRad,
            out double dPsiArcsec, out double dEpsArcsec)
        {
            double omegaRad = NormalizeDegrees(125.04452 - 1934.136261 * t) * Deg2Rad;
            double lMoonRad = NormalizeDegrees(218.3165 + 481267.8813 * t) * Deg2Rad;
            double sinOmega = Math.Sin(omegaRad);
            double cosOmega = Math.Cos(omegaRad);
            double sin2Sun = Math.Sin(2.0 * lSunRad);
            double cos2Sun = Math.Cos(2.0 * lSunRad);
            double sin2Moon = Math.Sin(2.0 * lMoonRad);
            double cos2Moon = Math.Cos(2.0 * lMoonRad);
            double sin2Omega = Math.Sin(2.0 * omegaRad);
            double cos2Omega = Math.Cos(2.0 * omegaRad);

            dPsiArcsec = -17.20 * sinOmega - 1.32 * sin2Sun - 0.23 * sin2Moon
                         + 0.21 * sin2Omega;
            dEpsArcsec = 9.20 * cosOmega + 0.57 * cos2Sun + 0.10 * cos2Moon
                         - 0.09 * cos2Omega;
        }

        /// <summary>
        /// Прецессия IAU-1976 (Meeus гл.21, формулы 21.2–21.4) из эпохи
        /// jdFrom в jdTo. Работает для произвольных эпох (T считается от
        /// J2000, t — от jdFrom). Проверено на примере Meeus 21.a.
        /// </summary>
        public static void Precess(double raRad, double decRad,
            double jdFrom, double jdTo, out double raRadOut, out double decRadOut)
        {
            double t0 = (jdFrom - 2451545.0) / 36525.0;
            double t = (jdTo - jdFrom) / 36525.0;
            double zeta = ((2306.2181 + 1.39656 * t0 - 0.000139 * t0 * t0) * t
                         + (0.30188 - 0.000344 * t0) * t * t
                         + 0.017998 * t * t * t) / 3600.0;
            double z = ((2306.2181 + 1.39656 * t0 - 0.000139 * t0 * t0) * t
                      + (1.09468 + 0.000066 * t0) * t * t
                      + 0.018203 * t * t * t) / 3600.0;
            double theta = ((2004.3109 - 0.85330 * t0 - 0.000217 * t0 * t0) * t
                          - (0.42665 + 0.000217 * t0) * t * t
                          - 0.041833 * t * t * t) / 3600.0;

            double zetaRad = zeta * Deg2Rad;
            double thetaRad = theta * Deg2Rad;
            double cosDec = Math.Cos(decRad);
            double sinDec = Math.Sin(decRad);
            double cosA = Math.Cos(raRad + zetaRad);
            double sinA = Math.Sin(raRad + zetaRad);

            double a = cosDec * sinA;
            double b = Math.Cos(thetaRad) * cosDec * cosA - Math.Sin(thetaRad) * sinDec;
            double c = Math.Sin(thetaRad) * cosDec * cosA + Math.Cos(thetaRad) * sinDec;

            raRadOut = Math.Atan2(a, b) + z * Deg2Rad;
            if (raRadOut < 0) raRadOut += 2 * Math.PI;
            if (raRadOut >= 2 * Math.PI) raRadOut -= 2 * Math.PI;
            decRadOut = Math.Asin(Math.Max(-1.0, Math.Min(1.0, c)));
        }

        private static void SolveKepler(double e, double M_deg, out double v)
        {
            // Упрощённое решение уравнения Кеплера (итерация Ньютона)
            double M_rad = NormalizeDegrees(M_deg) * Deg2Rad;
            double E = M_rad;
            for (int i = 0; i < 10; i++)
            {
                double dE = (E - e * Math.Sin(E) - M_rad) / (1 - e * Math.Cos(E));
                E -= dE;
                if (Math.Abs(dE) < 1e-10) break;
            }
            // Истинная аномалия
            v = 2 * Math.Atan2(Math.Sqrt(1 + e) * Math.Sin(E / 2), Math.Sqrt(1 - e) * Math.Cos(E / 2));
        }

        internal static double NormalizeDegrees(double degrees)
        {
            degrees %= 360.0;
            return degrees < 0 ? degrees + 360.0 : degrees;
        }
    }
}
