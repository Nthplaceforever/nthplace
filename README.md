# Nthplace

Nthplace is a free, open-source app for Meta Quest 3 that runs AI coding agents in VR. Each agent,
such as Claude Code, appears as a shape with its own terminal around your desk.
You type on a real keyboard, approve what agents changed one card at a time,
and can ask an agent to build the room around you.

A local service on your Windows PC (the "brain") runs the agents under your own
subscription and streams their state; the headset app (the "body") draws it, so
everything also works from a plain web dashboard with no headset at all. Claude
Code is supported today; Codex and Gemini CLI are planned.

Guides: [How to use Claude Code on a Meta Quest 3](https://nthplace.com/guides/claude-code-on-quest-3/),
[running several AI coding agents at once](https://nthplace.com/guides/running-several-coding-agents/),
and [coding in VR in 2026](https://nthplace.com/guides/coding-in-vr/).

The website's source is in `site/` (`node site/build.mjs https://nthplace.com`
writes the pages for a web server; `node site/guides/build-guides.mjs` adds the
guides).

## Layout

- `brain/`: local Node service that runs agents over the Agent Client Protocol
- `body/`: Unity (OpenXR) PC VR app
- `docs/`: the protocol between the two

## Start it

Double-click `Nthplace.cmd`. It starts the brain and opens the dashboard. Then open
Nthplace in the headset: it finds the PC on your Wi-Fi and shows a four-digit number,
and you click Allow next to the same number on the dashboard. After that it
connects by itself.

## Try the brain by hand

Needs Node 22.6 or newer and a logged-in Claude Code.

```
cd brain
npm install
npm start -- backend=C:\path\to\repo frontend=C:\path\to\other
```

Then open http://127.0.0.1:4477. Each `name=folder` starts one Claude agent in
that folder. Every action an agent wants approved shows up as Yes / No buttons;
nothing is approved for you.

## Put the headset app on a Quest 3

The quick way: download `Nthplace-quest3.apk` from the
[latest release](https://github.com/Nthplaceforever/nthplace/releases/latest),
switch on developer mode on the headset, and install it with SideQuest or
`adb install -r Nthplace-quest3.apk`. Then pair a Bluetooth keyboard, start
`Nthplace.cmd` on the PC and open the app in the headset.

To build it yourself instead:

1. Install Unity 6 (6000.6) with Android build support, and switch on developer
   mode on the headset.
2. With the Unity editor closed, from this folder:

   ```
   Unity.exe -batchmode -quit -projectPath body -buildTarget Android -executeMethod Nthplace.EditorTools.NthplaceSetup.BuildQuest -logFile body/Logs/quest-build.log
   ```

   It takes about four minutes and writes `body/Builds/Nthplace.apk`.
3. Connect the headset by USB and run `adb install -r body/Builds/Nthplace.apk`.
   The adb program comes with the Android support in Unity.
4. Pair a Bluetooth keyboard to the headset, start `Nthplace.cmd` on the PC and
   open the app in the headset.

The project was first called Orrery. A PC set up back then keeps its settings
in `~/.orrery`; a new one uses `~/.nthplace`. "Nebula" is the name of a room.

## Status

Early, and built by one person. It works with Claude Code agents on a Meta
Quest 3 and a Windows PC on the same Wi-Fi. Codex and Gemini CLI are not
supported yet, and other headsets have not been tried.

## License

[MIT](LICENSE.md).
