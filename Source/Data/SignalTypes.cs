namespace UBOAT.Mods.RadioNavigation
{
    public enum SignalCharType : byte
    {
        Callsign = 0,
        Dot = 1,
        Dash = 2,
        Equisignal = 3,
        Separator = 4
    }

    public struct SignalEntry
    {
        public char Ch;
        public SignalCharType Type;

        public SignalEntry(char ch, SignalCharType type)
        {
            Ch = ch;
            Type = type;
        }
    }
}
