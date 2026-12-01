# The headset app (`body/`)

Read the repository's own `CLAUDE.md` first. This file is about the app as a
whole: Unity, checking it without wearing it, installing a build. The interface
code has its own file, `Assets/Scripts/CLAUDE.md`, and rooms theirs,
`Assets/Scripts/Rooms/CLAUDE.md`.

## Working on the body

- Unity 6000.6.11f1 (Unity 6.6), URP, OpenXR, new Input System.
- Use URP shaders only ("Universal Render Pipeline/Lit", ".../Unlit"). The built-in
  render pipeline drew nothing in the headset on this Unity version.
- MCP for Unity (CoplayDev/unity-mcp, pinned v10.3.0) is installed so an agent can press
  Play, read the console and take screenshots. Its telemetry is switched off in
  `Assets/Editor/McpTelemetryOff.cs`. Start its server from Window > MCP for Unity.
- `Assets/Scripts/Recenter.cs` puts content in front of the user at start (Ctrl+R to redo).
- Project setup is code: `body/Assets/Editor/NthplaceSetup.cs` (menu Nthplace > Set Up Project).
  Change settings there and re-run it, rather than clicking through editor windows.
- Package versions come from the editor's own recommended list. Do not guess them.
- Pressing Play always starts the Void scene.
- The agent cannot see inside the headset. Verify what it can from files and logs, and
  ask the user for the rest.

## Checking the interface without wearing the headset

The agent can see and drive the headset over adb, so interface work can be
checked without the user:

- Picture: `adb exec-out screencap -p > shot.png` (both eyes side by side, each
  canted about 21 degrees). The headset must be awake:
  `adb shell am broadcast -a com.oculus.vrpowermanager.prox_close` keeps it on
  (undo with `...automation_disable`). In a dark room the boundary check blocks
  the app: `adb shell setprop debug.oculus.guardian_pause 1` (set it back to 0
  afterwards; it protects the user).
- Keys: `adb shell input keyboard keyevent <code>` and `input keyboard text`.
  Ctrl combinations do not get through; F1 to F7 and F12 do (131 to 137, 142).
  The first key after the app starts is lost. F12 turns the room to face the
  headset as it lies, so everything is in the picture.
- Frame rate: F10 (keyevent 140) shows or hides a readout (`FrameRate.cs`); while on, `adb logcat -s Unity` gets an `[Nthplace] fps ...` line every second.
- Agents: `node brain/test/fakebrain.mjs --agents 3` is a stand-in brain with
  scripted agents, approvals, a team and a package, driven with
  `curl "http://127.0.0.1:4486/do?cmd=approval&agent=api"`. Point the headset at
  it with `adb reverse tcp:4477 tcp:4486` and undo with
  `adb reverse --remove-all`. Check its log for traffic before pressing
  anything: without the reverse the headset is on the user's real brain.
- "While you were out": `curl "http://127.0.0.1:4486/do?cmd=away"` (with
  `--agents 3`) scripts twelve minutes of work, then F11 (keyevent 141) opens
  the screen.
- Room bench: Insert twice within 2 seconds switches it on (keyevent `124 124`), then 124 steps to the next load, 122 raises it, 116 lowers it, 121 switches it off; `docs/rooms-bench.md` has the measuring procedure.

## Testing the body without the headset

- `node tools/unity.mjs <tool> <json>` calls the Unity editor (play, stop, read_console,
  execute_code, manage_camera screenshot). First screenshot after Play is often black;
  take a second.
- The editor only advances frames while its window is focused or a headset is active.

## Pushing an update to the headset

Use one command, and only this command, to build and install:

```
node tools/push.mjs            build, install on the headset, restart the app
node tools/push.mjs --status   what is connected, and what would be in the build
node tools/push.mjs --install  install the last build again without rebuilding
node tools/push.mjs --wifi     switch on installs over Wi-Fi (headset on USB once per headset restart)
```

- It refuses to build while the Unity editor is open, and while another push is
  running. Do not work around either: both corrupt the build.
- Whatever is in the folder ends up on the headset, including other agents'
  unfinished work. Run `--status` first and read the list of uncommitted changes.
- Several agents work in this folder at once. Commit your own finished work before
  pushing, never commit or revert files you did not change, and prefer adding a new
  file over editing `AgentView.cs`, `AgentField.cs` or `AgentSelector.cs`.
- Restarting the brain cuts off every agent's current turn (they keep their memory
  of the conversation). Ask the user first.

## Native Quest build and wireless

- Build: close the Unity editor, then
  `Unity.exe -batchmode -quit -projectPath body -buildTarget Android -executeMethod Nthplace.EditorTools.NthplaceSetup.BuildQuest -logFile body/Logs/quest-build.log`
  (about 4 minutes). Output: `body/Builds/Nthplace.apk`.
- Install: `adb install -r body/Builds/Nthplace.apk`. adb is in the editor's
  `Data/PlaybackEngines/AndroidPlayer/SDK/platform-tools`. Read the app's log with
  `adb logcat -s Unity`.
- The headset reaches the brain over Wi-Fi (brain started with `--lan`; `Nthplace.cmd`
  does that) or over USB with `adb reverse tcp:4477 tcp:4477`. `BrainClient.cs` tries
  itself, then the paired PC, then looks for a PC on the network and asks to pair.
- Pairing needs no typing in the headset: it finds the PC by UDP broadcast, shows a
  four-digit number, and the user clicks Allow next to that number on the dashboard.
  An earlier version made the user type an address and code in VR; he found it too
  hard, so do not bring that back.
- The brain keeps its secret and the agent list in `~/.nthplace/config.json`.
- Every socket the brain accepts needs an `error` handler. A headset dropping its
  connection mid-handshake once crashed the whole brain.
- Enabling Meta OpenXR features from code also needs the hidden
  `OpenXRLifeCycleFeature` and `OpenXRCompositionLayersFeature`; without them
  passthrough reports "not supported" or shows black.

## Desk mode (passthrough)

- Uses Unity's Meta OpenXR package (`com.unity.xr.meta-openxr`) with AR Foundation:
  an `ARSession`, an `ARCameraManager` on the camera, and a camera background with
  alpha 0. `ModeSwitch.cs` toggles it.
- Over Link it needs "Developer runtime features" and "Passthrough over Meta Horizon
  Link" switched on in the Link PC app. Passthrough never shows in the Game view or in
  screenshots, only in the headset.
- Keep URP post-processing and renderer features off (setup does this); they stop
  the transparent background reaching the headset.
