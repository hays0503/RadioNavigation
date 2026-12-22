namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Kind of celestial body the sextant can sight (SEXTANT_PLAN v2.2).
    /// Stars, planets and the Moon are rendered by the mod's own ephemeris;
    /// the Sun is rendered by the game and therefore carries the SUNDRIFT
    /// time shift. Values are persisted in saves: append only.
    /// </summary>
    public enum CelestialBodyKind
    {
        None = 0,
        Sun = 1,
        Moon = 2,
        Star = 3,
        Planet = 4
    }

    /// <summary>
    /// A sightable body identity carried from identification
    /// (SextantStarId) into the worksheet observation. Pure value type: the
    /// ephemeris itself is resolved by CelestialEphemeris at record time.
    /// Cyrillic display names are u-escaped like the rest of the mod (game
    /// compiler encoding safety); AsciiName feeds the map tooltip, whose TMP
    /// font has no Cyrillic glyphs.
    /// </summary>
    public struct CelestialBody
    {
        public CelestialBodyKind Kind;
        public string Name;
        /// <summary>Catalog number: HIP for a star, the planet index
        /// (0 Venus, 1 Mars, 2 Jupiter, 3 Saturn) for a planet.</summary>
        public int Hip;

        public bool IsNone
        {
            get { return Kind == CelestialBodyKind.None; }
        }

        public string DisplayName
        {
            get { return string.IsNullOrEmpty(Name) ? "?" : Name; }
        }

        /// <summary>Latin-only name for the nav-map tooltip (TMP font).</summary>
        public string AsciiName
        {
            get
            {
                switch (Kind)
                {
                    case CelestialBodyKind.Sun: return "Sun";
                    case CelestialBodyKind.Moon: return "Moon";
                    case CelestialBodyKind.Planet: return PlanetAsciiName(Hip);
                    default: return DisplayName;
                }
            }
        }

        /// <summary>Name shown to the player; stars keep their catalogue name.</summary>
        internal string NameFor(string language)
        {
            string german = AsciiName;
            if (Kind == CelestialBodyKind.Sun)
                german = "Sonne";
            else if (Kind == CelestialBodyKind.Moon)
                german = "Mond";
            return GameText.Pick(language, DisplayName, german, AsciiName);
        }

        /// <summary>Player-facing form of a name frozen in a recorded sight.</summary>
        internal static string LocalizeName(string name, string language)
        {
            if (name == Sun().Name)
                return Sun().NameFor(language);
            if (name == Moon().Name)
                return Moon().NameFor(language);
            for (int planetId = 0; planetId < PlanetCount; planetId++)
            {
                if (name == Planet(planetId).Name)
                    return Planet(planetId).NameFor(language);
            }
            return name;
        }

        public static CelestialBody None()
        {
            return new CelestialBody();
        }

        public static CelestialBody Sun()
        {
            CelestialBody body = new CelestialBody();
            body.Kind = CelestialBodyKind.Sun;
            body.Name = "\u0421\u043E\u043B\u043D\u0446\u0435";
            return body;
        }

        public static CelestialBody Moon()
        {
            CelestialBody body = new CelestialBody();
            body.Kind = CelestialBodyKind.Moon;
            body.Name = "\u041B\u0443\u043D\u0430";
            return body;
        }

        public static CelestialBody Star(int hip, string name)
        {
            CelestialBody body = new CelestialBody();
            body.Kind = CelestialBodyKind.Star;
            body.Hip = hip;
            body.Name = name;
            return body;
        }

        public const int PlanetCount = 4;

        /// <summary>Navigational planet by index; None for an unknown index.</summary>
        public static CelestialBody Planet(int planetId)
        {
            if (planetId < 0 || planetId >= PlanetCount)
                return None();
            CelestialBody body = new CelestialBody();
            body.Kind = CelestialBodyKind.Planet;
            body.Hip = planetId;
            switch (planetId)
            {
                case 0: body.Name = "\u0412\u0435\u043D\u0435\u0440\u0430"; break; // Venus
                case 1: body.Name = "\u041C\u0430\u0440\u0441"; break; // Mars
                case 2: body.Name = "\u042E\u043F\u0438\u0442\u0435\u0440"; break; // Jupiter
                default: body.Name = "\u0421\u0430\u0442\u0443\u0440\u043D"; break; // Saturn
            }
            return body;
        }

        public static string PlanetAsciiName(int planetId)
        {
            switch (planetId)
            {
                case 0: return "Venus";
                case 1: return "Mars";
                case 2: return "Jupiter";
                case 3: return "Saturn";
                default: return "?";
            }
        }
    }
}
