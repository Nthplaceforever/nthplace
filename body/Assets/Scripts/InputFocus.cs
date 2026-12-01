namespace Nthplace
{
    // Who the keyboard belongs to right now. Normally nobody holds it and
    // AgentSelector handles typing, Tab, Enter and Esc. A menu that needs those
    // keys (the command palette, the approval inbox, the launcher) takes the
    // focus while it is open, and AgentSelector stands aside.
    public static class InputFocus
    {
        static object owner;

        public static bool Taken => owner != null;

        public static void Take(object who) { owner = who; }

        public static void Release(object who)
        {
            if (ReferenceEquals(owner, who)) owner = null;
        }
    }
}
