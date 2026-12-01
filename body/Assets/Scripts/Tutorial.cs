namespace Nthplace
{
    // The words of the tutorial, one page per entry: a title and a body. It is
    // plain text shown by the home screen, so it costs no tokens and works with
    // no brain connected. Keep each body to about ten short lines, and keep it
    // in step with the interface when that changes.
    public static class Tutorial
    {
        public static readonly string[][] Pages =
        {
            new[] { "Look or point, then pinch",
                "Look at a button. A white dot shows where you are pointing,\n" +
                "and the button lights up.\n" +
                "Or point a finger at it: while you point, your finger aims.\n\n" +
                "Pinch thumb and index finger together to press it.\n" +
                "(On panels like this one, the arrow keys and Enter work too.)\n\n" +
                "The keyboard is for words: telling an agent what to do.\n" +
                "You never need to remember a shortcut.\n\n" +
                "Try it: look at Next and pinch." },

            new[] { "Agents",
                "Each agent is a floating shape with a screen under it.\n" +
                "The screen shows what the agent says. Its steps fold into one\n" +
                "dim line; a step that failed shows in red.\n\n" +
                "Look at an agent, pinch and let go to select it. Type what you\n" +
                "want and press Enter. Esc lets go of it.\n\n" +
                "A selected agent grows buttons under its screen: Stop, Changes,\n" +
                "Bigger, Smaller, Collapse, Steps (every step; Words goes back),\n" +
                "Remove, and replies such as Keep going.\n" +
                "Collapse leaves only its shape and name; Expand brings it back.\n\n" +
                "To move an agent: pinch it and move your hand." },

            new[] { "When an agent needs you",
                "An agent asks before it changes a file or runs a command.\n" +
                "You hear it ask, its shape changes colour, and two buttons\n" +
                "appear under it:  Allow  and  Deny.\n\n" +
                "Look at one and pinch. That is all.\n\n" +
                "The Inbox button on the dock shows how many answers are\n" +
                "waiting. Above the dock is a tab for each agent: an orange\n" +
                "tab needs you. Press a tab and that agent swings round to\n" +
                "face you." },

            new[] { "Starting work",
                "Home, then Start coding.\n\n" +
                "1. Pick a project (type to find it), or press New project.\n" +
                "2. Type what should be done.\n" +
                "3. Choose One agent, or A team.\n\n" +
                "One agent works in your code and asks before each change.\n\n" +
                "A team is a lead and its workers; there can be several.\n" +
                "Under a lead, Team shows its workers' screens. Collapse folds\n" +
                "that team into one shape with a label, orange when it needs\n" +
                "you; press the label to open it.\n" +
                "Workers use their own copies. When a team finishes, the\n" +
                "Inbox holds its package: the notes and every changed line.\n" +
                "Approve it and it goes into your code, or Reject it and\n" +
                "nothing changes. Several packages are listed, one per lead." },

            new[] { "The dock",
                "Look down. The row of buttons there is always with you.\n" +
                "(F1 to F7 press them from the keyboard.)\n\n" +
                "Home       start something new, or come back to this tour\n" +
                "Inbox      everything waiting for your answer\n" +
                "Board      what every agent is doing\n" +
                "Rooms      choose the room around you, or your real room\n" +
                "Recenter   bring everything back in front of you\n" +
                "Sound      voices on or off\n" +
                "Commands   everything else\n\n" +
                "Take the headset off whenever you like. Put it back on and a\n" +
                "screen tells you what needs you and what finished meanwhile.\n\n" +
                "That is the whole thing. Press Done, then Start coding." },
        };
    }
}
