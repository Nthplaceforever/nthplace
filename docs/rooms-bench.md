# Measuring the room caps

How to run the measurements of `rooms-plan.md` section 1.13 with the room bench
(`body/Assets/Scripts/Rooms/RoomBench.cs`) and `FrameRate.cs`, over adb, with
nobody pressing anything in the headset. Commands are for Git Bash.

**State: not yet run on a headset or in the editor.** The code compiles against
the project's references. Do section 2 before trusting any number.

## 1. The bench

| Key | adb | Does |
|---|---|---|
| Insert | `adb shell input keyboard keyevent 124` | off: pressed **twice within 2 seconds**, switches the bench on at `tris` level 1. On: one press, next kind of load |
| Home | `adb shell input keyboard keyevent 122` | one level up |
| Scroll Lock | `adb shell input keyboard keyevent 116` | one level down; level 0 adds nothing |
| Pause/Break | `adb shell input keyboard keyevent 121` | off; removes everything |

To start over adb, send both presses in one command,
`adb shell input keyboard keyevent 124 124`: two separate commands can be more
than 2 seconds apart. Also "Room bench: on or off" in the command list, which
needs no second press. A new kind starts at level 1.
After `worst` comes `tris` again. While on, the frame-rate readout and its log
are on too, and every second the log gets:

```
[Nthplace] bench type=tris level=3 value=60000 tris=60000 draws=4 parts=0 lights=0
```

`tris`, `draws`, `parts` and `lights` are only what the bench added. The agents,
the interface and the sky are on top. Each change also logs
`[Nthplace] bench built type=.. level=.. ms=.. desk=0|1`.

The load appears where the head faces when the bench is switched on or the kind
changes, 4 m or more away, and stays there.

| type | `value` is | Levels 1, 2, 3 ... |
|---|---|---|
| `tris` | unlit triangles | 15k, 30k, 60k, 120k, 240k, 480k, 960k, 1.92M |
| `littris` | lit triangles | 6k, 12k, 24k, 48k, 96k, 192k, 384k, 768k |
| `draws` | extra draw calls | 25, 50, 100, 200, 400, 800, 1600, 3200 |
| `particles` | particles, 0.015 m | 250, 500, 1k, 2k, 4k, 8k, 16k, 32k |
| `partsize` | size in metres, 1500 particles | 0.0375, 0.053, 0.075, 0.106, 0.15, 0.21, 0.3, 0.42, 0.6, 0.85 |
| `glow` | cover (plan 1.12) | 0.5, 1, 2, 4, 8, 16, 32, 64 |
| `lights` | point lights on 19.8k lit triangles | 0, 1, 2, 4, 8, 16, 24, 32 |
| `worst` | budget points (about 99.7) | one level |

Particle cover at each level: `partsize` 0.10, 0.21, 0.42, 0.83, 1.7, 3.3, 6.7,
13, 27, 53. `particles` stays under 0.4.

What the numbers mean, and where they differ from a real room:

- Triangles are boxes merged into one mesh, four when over 10,000, as the plan's
  builder will do (no GPU instancing). All are in view: nothing is culled.
- `draws` breaks every kind of batching on purpose (own material and property
  block each). A real room's layers can use URP's SRP batcher, so this is the
  dear case. Each also adds 2 triangles.
- `lights` level 1 (no lights) is the cost of the lit wall alone. All lights
  reach the whole wall (range 15 m, the plan's longest). URP draws at most 32
  on a headset.
- `worst`: 19.8k lit triangles, 18 draws, 1000 particles at cover 0.05, 2 point
  lights, glow cover 2.5, plus 16 points for the Nebula sky already on screen.
  It is a guess at the costliest mix. After step 2, edit the `Worst...` numbers
  at the top of `RoomBench.cs` towards whatever cost most per point.

## 2. Before the first run

**Build** (from the main folder, once this is merged; Unity editor closed):

```
node tools/push.mjs
```

**Check the build log**, `body/Logs/quest-build.log`:

- No error naming `RoomBenchUnlit`, `RoomBenchAdd` or `RoomBenchLit`.
- Find the "Compiling shader" blocks for `Universal Render Pipeline/Unlit` and
  `Universal Render Pipeline/Lit`. Both should be there, with a variant count
  above zero after stripping in the ForwardLit (Lit) and Unlit passes.

The three materials were written by hand, without the Unity editor. When the
editor or the build first imports them it may add properties to the `.mat`
files; commit that. Open each once in the editor: Unlit opaque; Unlit,
Transparent, Additive, both faces; Lit opaque.

**Set up the headset:**

```bash
ADB="/c/Program Files/Unity/Hub/Editor/6000.6.11f1/Editor/Data/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb.exe"
adb() { "$ADB" "$@"; }
key() { adb shell input keyboard keyevent "$1"; sleep 1; }
start() { adb shell input keyboard keyevent 124 124; sleep 1; }   # bench on (only when it is off)

adb shell am broadcast -a com.oculus.vrpowermanager.prox_close   # stays awake off the head
adb shell setprop debug.oculus.guardian_pause 1                  # only with nobody wearing it
adb reverse tcp:4477 tcp:4486                                    # the stand-in brain, not the real one
```

Put the headset where it will not move, on charge, facing level.

**Start the stand-in brain** in a second terminal (section 3, step 1), then start
the app and check in its log that it is talking to the stand-in **before pressing
anything**.

```bash
adb shell am force-stop com.nthplace.app
adb shell am start -n com.nthplace.app/com.unity3d.player.UnityPlayerGameActivity
adb logcat -c
adb logcat -s Unity | grep --line-buffered '\[Nthplace\]' | tee bench.log    # third terminal
```

**Void, sky, view.** The first key after the app starts is lost.

```bash
key 142                      # F12: agents in front of the headset
key 134                      # F4: Room (switches Desk and Void) - only if in Desk
start                        # bench on: the log must say desk=0
key 121                      # off
key 137; adb shell input text sky; key 66    # command list > Change the sky; repeat until it says Nebula
```

**Prove each material draws on the headset:**

```bash
start;   adb exec-out screencap -p > tris.png               # a wall of grey-blue boxes
key 124; adb exec-out screencap -p > littris.png            # boxes with lighter and darker faces
for i in 1 2 3 4; do key 124; done                          # glow
adb exec-out screencap -p > glow.png                        # a faint blue haze, not solid squares
key 124; adb exec-out screencap -p > lights0.png            # lit wall
for i in 1 2 3 4; do key 122; done
adb exec-out screencap -p > lights8.png                     # clearly coloured by the lights
key 124; adb exec-out screencap -p > worst.png              # also soft orange dots, rising
key 121
```

If the lights change nothing, or the glow is solid or missing, the variant is not
in the build: stop. If a key does nothing (no `bench built` line), note which.

## 3. The measurements

Discard the first 3 seconds after every change. `FrameRate` and the bench each
count their own seconds.

This summary drops them and gives one row per step:

```bash
summary() { awk '
  function out() { if (n) printf "%-10s %2s  value=%-9s fps=%.1f  worst_ms=%.1f  s=%d\n", t, l, v, sum/n, max, n; n=0; sum=0; max=0 }
  /bench built/ { out(); skip=3; t=""; next }
  /bench off/   { out(); t=""; next }
  / bench type=/ { match($0,/type=[a-z]+/); t=substr($0,RSTART+5,RLENGTH-5); match($0,/level=[0-9]+/); l=substr($0,RSTART+6,RLENGTH-6); match($0,/value=[0-9.]+/); v=substr($0,RSTART+6,RLENGTH-6) }
  / fps avg=/ { if (skip>0) { skip--; next } if (t=="") next; match($0,/avg=[0-9.]+/); a=substr($0,RSTART+4,RLENGTH-4)+0; match($0,/worst_ms=[0-9.]+/); w=substr($0,RSTART+9,RLENGTH-9)+0; n++; sum+=a; if (w>max) max=w }
  END { out() }' "$@"; }
```

### 1. Baseline: 0, 3, 8 and 16 agents

In the second terminal, from the main folder:

```bash
node brain/test/fakebrain.mjs --agents 0        # 0 agents (the guide only); Ctrl+C, then:
node brain/test/fakebrain.mjs --agents 3        # 3 agents
```

For 8 and 16, leave the 3-agent one running and add more from the first terminal:

```bash
add() { for i in $(seq $1 $2); do curl -s "http://127.0.0.1:4486/do?cmd=add&name=a$i" >/dev/null; done; }
add 4 8      # 8 agents
add 9 16     # 16 agents
```

At each count, with the bench off:

```bash
key 142                               # agents in view
key 140                               # F10: frame rate on, once (it switches: no fps lines means press again)
adb logcat -c; sleep 35
adb logcat -d -s Unity | grep 'fps avg'
```

The `agents=` figure counts what is showing; note it. Check `refresh=72`.

### 2. Raise one load at a time, 8 agents

Restart the stand-in brain with `--agents 3`, `add 4 8`, `key 142`. Then:

```bash
run() {   # run <levels>: measures every level of the kind now showing, from level 1
  for l in $(seq 1 $1); do sleep 23; [ $l -lt $1 ] && key 122; done; sleep 1
}
start;   run 8        # tris
key 124; run 8        # littris
key 124; run 8        # draws
key 124; run 8        # particles
key 124; run 10       # partsize
key 124; run 8        # glow
key 124; run 8        # lights
key 121
summary bench.log
```

A kind has broken at the first level with average under **71**. Stop it early if
the headset stalls (Pause/Break, 121). If heat builds up, wait a few minutes
between kinds and repeat the first kind at the end to see whether it moved. If
the top level still holds, write "over" and the value, and add levels. To narrow
a break between two levels, edit the table in `Levels`.

### 3. Set each cap to 70 percent of where it broke

Use the last value that held, or a value between it and the break if narrowed.
Fill in the table and update `rooms-plan.md` section 1.12.

### 4. Worst legal recipe, 15 minutes, 8 agents, one printing long output

After updating the `Worst...` numbers if step 2 says so (needs a rebuild). From a
fresh start (bench off), switch it on; seven more presses of `124` reach `worst`:

```bash
start; for i in $(seq 1 7); do key 124; done   # check: the log says type=worst
curl -s "http://127.0.0.1:4486/do?cmd=working&agent=api" >/dev/null
( end=$((SECONDS+900)); n=0
  while [ $SECONDS -lt $end ]; do n=$((n+1))
    curl -s -G "http://127.0.0.1:4486/do" --data-urlencode "cmd=say" --data-urlencode "agent=api" \
      --data-urlencode "text=Step $n: reading the code, making the change, running the tests.
src/server/routes/login.ts   +12 -0
test/login.test.ts           +20 -0" >/dev/null
    sleep 1
  done )
adb logcat -d -s Unity > worst15.log           # or use bench.log
key 121
```

### 5. Pass or fail

Pass: average at least 71, and no second with `worst_ms` over 28, after a
60-second warm-up.

```bash
awk '/type=worst/ {on=1} /bench off/ {on=0}
  on && /fps avg=/ { if (++s<=60) next; match($0,/avg=[0-9.]+/); a=substr($0,RSTART+4,RLENGTH-4)+0; match($0,/worst_ms=[0-9.]+/); w=substr($0,RSTART+9,RLENGTH-9)+0; n++; sum+=a; if (w>28) bad++; if (w>m) m=w }
  END { if (n) printf "seconds=%d avg=%.2f worst_ms=%.1f seconds_over_28=%d\n", n, sum/n, m, bad }' bench.log
```

(Start `bench.log` afresh before step 4, or use `worst15.log`.)

### 6. Build time

**Only a stand-in.** No room builder exists yet. `bench built ... ms=` is the
time to make the worst load in one go; the `worst_ms` of the next `fps` line is
the slowest frame. Switch to `worst` five times and note both. Measure the real
thing again in phase 3.

```bash
grep -A3 'bench built type=worst' bench.log
```

### 7. Again without depth and opaque textures

This changes a project setting, so it is not part of the bench: ask the user
first. In `body/Assets/Settings/PC_RPAsset.asset` set `m_RequireDepthTexture: 0`
and `m_RequireOpaqueTexture: 0`, build, repeat steps 1 and 4, then keep or
revert. Look at every screen once: terminals, menus, passthrough.

### Afterwards

```bash
key 121
adb reverse --remove-all
adb shell setprop debug.oculus.guardian_pause 0                          # it protects the user
adb shell am broadcast -a com.oculus.vrpowermanager.automation_disable
```

## 4. Results

Date: ______  Build (commit): ______  refresh: ______  Sky: Nebula / Stars

**1 and 7. Baseline (bench off)**

| Agents | `agents=` | fps | worst_ms | fps, textures off | worst_ms, textures off |
|---|---|---|---|---|---|
| 0 | | | | | |
| 3 | | | | | |
| 8 | | | | | |
| 16 | | | | | |

**2 and 3. Limits, 8 agents**

| Load | Plan cap now ("start") | Last value holding 71 | First value under 71 (fps) | New cap (70 %) |
|---|---|---|---|---|
| Triangles | 120,000 | | | |
| Lit triangles | 20,000 | | | |
| Draw calls | 24 (room) | | | |
| Particles | 1,500 | | | |
| Particle size / cover | cover 0.05 | | | |
| Glow cover | 2.5 | | | |
| Point lights | 2 | | | |

**4, 5 and 7. Worst legal recipe, 15 minutes**

| Textures | avg fps | worst worst_ms | Seconds over 28 | Pass? |
|---|---|---|---|---|
| on | | | | |
| off | | | | |

**6. Building (stand-in)**

| Try | built ms | worst_ms that second |
|---|---|---|
| 1 | | |
| 2 | | |
| 3 | | |
| 4 | | |
| 5 | | |
