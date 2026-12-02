# Nthplace

**AI coding agents in VR.** Nthplace puts your Claude Code agents around your
desk on a Meta Quest 3. You see all of them at once, answer the one that needs
you, review what each one changed, and can ask an agent to build the room you
work in. Free and open source.

[![A room an agent built from one sentence, recorded in the headset](https://nthplace.com/library/video/readme.gif)](https://nthplace.com/#clip)

[Try it in your browser](https://nthplace.com/try/) · [Watch the 40-second clip](https://nthplace.com/#clip) · [Website](https://nthplace.com) · [Download for Windows](https://github.com/Nthplaceforever/nthplace/releases/latest/download/Nthplace-windows.zip) · [Download the headset app](https://github.com/Nthplaceforever/nthplace/releases/latest/download/Nthplace-quest3.apk)

No headset? The PC program has a web dashboard with the same agents,
approvals, teams and review queue, so you can use Nthplace with a browser
alone. [Try a demo of it now](https://nthplace.com/try/): three example agents,
nothing to install.

## What it does

| | |
|---|---|
| ![Three agents with terminals in the headset](https://nthplace.com/library/interface/agents.jpg) | **See every agent at once.** Each agent is a shape with its own terminal. A row of buttons says what each one is doing. |
| ![An agent asking to write a file, with Allow and Deny](https://nthplace.com/library/interface/approval.jpg) | **Know when one needs you.** An agent that needs an answer turns orange and puts Allow and Deny under its terminal. Nothing is approved for you. |
| ![The catch-up screen](https://nthplace.com/library/interface/catch-up.jpg) | **Catch up after a break.** One screen says what needs you, what went wrong, what finished and what is still working. |
| ![Nine rooms](https://nthplace.com/library/rooms-grid.jpg) | **Ask for the room.** Type a sentence and an agent builds the room around you in about a minute. |

Also in it: teams (a lead agent hands tasks to workers and brings you one
package to approve), a review queue with file counts and test results, and
agents that work in their own copies of your code so nothing reaches your main
code until you approve it.

The interface pictures use example agents with scripted words. The interface
and the rooms are recorded in the headset as they are.

## What you need

- A Windows PC (nothing to install first: the download carries its own Node)
- Claude Code, signed in with your own subscription
- For VR: a Meta Quest 3 with developer mode on, on the same Wi-Fi as the PC,
  and a Bluetooth keyboard

## Install

1. Download [`Nthplace-windows.zip`](https://github.com/Nthplaceforever/nthplace/releases/latest/download/Nthplace-windows.zip)
   and unpack it.
2. Double-click `Nthplace.cmd` in the unpacked folder. The first start
   downloads what it needs (about a minute), then starts the PC program and
   opens the dashboard in your browser. If Windows shows "Windows protected
   your PC", choose More info, then Run anyway: the file is not signed yet.
   You can stop here and use it without a headset.
3. Download [`Nthplace-quest3.apk`](https://github.com/Nthplaceforever/nthplace/releases/latest/download/Nthplace-quest3.apk)
   and install it on the Quest 3 with SideQuest or `adb install -r Nthplace-quest3.apk`.
4. Pair the keyboard to the headset and open Nthplace in it. It finds the PC
   and shows a four-digit number. Click Allow next to the same number on the
   dashboard. After that it connects by itself.

Step by step, with more detail:
[How to use Claude Code on a Meta Quest 3](https://nthplace.com/guides/claude-code-on-quest-3/).
Other guides: [running several AI coding agents at once](https://nthplace.com/guides/running-several-coding-agents/)
and [coding in VR in 2026](https://nthplace.com/guides/coding-in-vr/).

## What it does not do

- It sends nothing to us. There are no Nthplace servers that receive your code,
  and Nthplace collects nothing. The agent talks to its model provider exactly
  as Claude Code does in a terminal. The headset app is built with Unity, which
  may send Unity anonymous hardware statistics when the app starts.
- Claude Code is the main agent. Gemini (through Google's Antigravity CLI) and
  Kiro agents run beside it, started from the dashboard; only a Claude Code
  agent can lead a team for now. Codex is planned, not built.
- Quest 3 and Windows only. Other headsets and systems have not been tried.
- To remove it: delete the folder, uninstall the app from the headset, and
  delete the settings folder (`~/.nthplace`).

## Status

Early, and built by one person. Problems and ideas are welcome in
[Issues](https://github.com/Nthplaceforever/nthplace/issues).

## For developers

- `brain/`: the PC program, a local Node service that runs agents over the
  Agent Client Protocol and serves the dashboard
- `body/`: the headset app (Unity 6, OpenXR)
- `docs/`: the messages between the two

Run the PC program by hand (from the source, with [Node](https://nodejs.org) 22.18 or newer):

```
cd brain
npm install
npm start -- backend=C:\path\to\repo frontend=C:\path\to\other
```

Then open http://127.0.0.1:4477. Each `name=folder` starts one Claude agent in
that folder.

Build the headset app yourself:

1. Install Unity 6 (6000.6) with Android build support.
2. With the Unity editor closed, from this folder:

   ```
   Unity.exe -batchmode -quit -projectPath body -buildTarget Android -executeMethod Nthplace.EditorTools.NthplaceSetup.BuildQuest -logFile body/Logs/quest-build.log
   ```

   It takes about four minutes and writes `body/Builds/Nthplace.apk`.
3. Connect the headset by USB and run `adb install -r body/Builds/Nthplace.apk`.
   The adb program comes with the Android support in Unity.

The project was first called Orrery. A PC set up back then keeps its settings
in `~/.orrery`; a new one uses `~/.nthplace`. "Nebula" is the name of a room.

## License

[MIT](LICENSE.md).
