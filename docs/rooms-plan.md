# Nthplace rooms plan

A room is the space around the user and the agents. The user picks or
describes one, and an agent builds it while they stand in it.

**A room is data, not code.** The headset app cannot load new program code.
It ships a fixed set of builders. A recipe (one JSON file) tells them what to
build. An agent writes the file. The headset loads it live.

This began as a plan. Built so far (2026-11-30): the sky, delivery from the PC
with live reload, ground, haze, geometry, mirrors, caps, the guard, motion,
`lit` shading with point lights, particles and sound (phases 1 to 4). Not
built: agent tints and the calm zone, the dashboard preview, the designer
agent. The brain refuses a recipe that uses a part that is not built. As
built, `lit` is the app's own small shader (not URP Lit), a disc ground is lit
by point lights too, and a sound bed does not yet lower while an agent speaks. Every number marked
"start" is still a guess to be replaced by a measurement (section 1.13).

## 1. The room recipe format

### 1.1 Rules for the whole file

- JSON, UTF-8, at most **64 KB** (256 KB since 2026-12-02, when meshes, tubes and terrain given as data were added; FORMAT.md describes them).
- Units: metres, degrees, seconds. `y` is up, `y = 0` is the floor.
- `x` is right and `z` is ahead, as set by Recenter. "Bearing" is degrees
  right of ahead. "Elevation" is degrees above the horizon.
- A **colour** is `[r, g, b]`, each 0 to 1, as it appears on screen.
- A **point** or **size** is `[x, y, z]`.
- Every field is optional unless marked required. A left-out field takes its
  default.
- An unknown field is an error. A wrong type is an error.
- A number outside its range is clamped, and a warning says so.
- A total over a hard cap (section 1.12) is an error. Nothing is trimmed
  silently.
- Lists hold objects or numbers, never lists. Unity's `JsonUtility` cannot
  read a list of lists.

### 1.2 Top level

| Field | Type | Range | Default |
|---|---|---|---|
| `format` | int | 1 | required |
| `id` | string | `[a-z0-9-]`, 1 to 32 | required |
| `name` | string | 1 to 40 characters | required |
| `description` | string | 0 to 200 | `""` |
| `seed` | int | 0 to 1000000 | 4477 |
| `background` | colour | each 0 to 0.2 | `[0.012, 0.014, 0.022]` |
| `keepClear` | number | 3 to 10 | 3.5 |
| `grade` | object | 1.3 | no change |
| `sky` | object | 1.4 | plain background |
| `ground` | object | 1.5 | none |
| `haze` | object | 1.6 | none |
| `geometry` | list | 0 to 16 layers, 1.7 | `[]` |
| `particles` | list | 0 to 6 emitters, 1.9 | `[]` |
| `lights` | object | 1.10 | soft white |
| `sound` | list | 0 to 2 beds, 1.11 | `[]` |
| `agents` | object | 1.11 | today's colours |

`keepClear` is the radius of an empty column around the user, from 0.5 m below
the floor to 3.5 m above it. Any shape or particle region that would enter it
is left out. The ground is the one exception.

### 1.3 `grade`

URP post-processing stays off, because it breaks passthrough. So the grade is
applied by the builder to every room colour before it is drawn. It never
touches terminals, menus or passthrough.

| Field | Type | Range | Default |
|---|---|---|---|
| `exposure` | number | 0.5 to 1.5 | 1 |
| `saturation` | number | 0 to 1.5 | 1 |
| `tint` | colour | each 0.5 to 1 | `[1, 1, 1]` |

### 1.4 `sky`

The sky follows the head, so it cannot be walked up to. It is drawn first, on a
sphere of radius 70 m. It is made of up to six parts.

| Field | Type | Range | Default |
|---|---|---|---|
| `gradient` | list of `{at, color}` | 0 to 8; `at` is elevation -90 to 90, rising | `[]` |
| `turnDegPerSecond` | number | 0 to 1 | 0 |
| `glow` | object | below | off |
| `clouds` | object | below | off |
| `stars` | object | below | none |
| `band` | object | below | none |
| `bright` | object | below | none |
| `shooting` | object | below | off |

The gradient replaces `background` as the base colour. Stars, band, bright
stars and clouds turn together about the band's pole.

**`glow`**, a soft line at the horizon:

| Field | Type | Range | Default |
|---|---|---|---|
| `color` | colour | | `[0.034, 0.045, 0.072]` |
| `heightDeg` | number | 0 to 45 (0 is off) | 0 |

**`clouds`**, smooth noise mixed over the base colour:

| Field | Type | Range | Default |
|---|---|---|---|
| `brightness` | number | 0 to 0.3 (0 is off) | 0 |
| `detail` | number, higher is smaller shapes | 0.5 to 5 | 1.8 |
| `octaves` | int | 1 to 5 | 5 |
| `starts` | number, noise below is empty | -0.5 to 0.5 | 0 |
| `full` | number, noise above is brightest | `starts`+0.05 to 0.8 | 0.32 |
| `colourDetail` | number | 0.3 to 4 | 1.1 |
| `colours` | list of `{at, color}` | 1 to 6; `at` -1 to 1, rising | one blue |
| `bandBoost` | number, thicker along the band | 0 to 0.4 | 0 |
| `thinning` | number, thinner everywhere | 0 to 0.2 | 0 |
| `bandWidthDeg` | number | 4 to 60 | 18 |

**`stars`**, spread evenly over the sky:

| Field | Type | Range | Default |
|---|---|---|---|
| `count` | int | 0 to 6000 | 0 |
| `sizeMin`, `sizeMax` | metres at 70 m | 0.04 to 0.3 | 0.08, 0.18 |
| `levelMin`, `levelMax` | brightness | 0 to 0.7 | 0.13, 0.45 |
| `sizeFollowsBrightness` | number | 0 to 1 | 0.6 |
| `tints` | list of `{color, share}` | 1 to 3; the first takes what the others leave | white |

**`band`**, a galaxy seen edge-on. It uses the tints of `stars`.

| Field | Type | Range | Default |
|---|---|---|---|
| `count` | int | 0 to 6000 | 0 |
| `sizeMin`, `sizeMax` | metres | 0.04 to 0.3 | 0.065, 0.12 |
| `levelMin`, `levelMax` | brightness | 0 to 0.7 | 0.08, 0.28 |
| `bearingDeg` | where it is highest | -180 to 180 | 0 |
| `tiltDeg` | how high it gets | 0 to 90 | 55 |
| `spreadDeg` | thickness | 1 to 30 | 6 |
| `wideShare` | share of stars spread further | 0 to 0.5 | 0.25 |
| `wideFactor` | how much further | 1 to 4 | 2.2 |

**`bright`**, a few stars with soft arms:

| Field | Type | Range | Default |
|---|---|---|---|
| `count` | int | 0 to 24 | 0 |
| `apartDeg` | least angle between two | 10 to 60 | 35 |
| `scaleMin`, `scaleMax` | number | 0.3 to 2 | 0.75, 1.15 |
| `levelMin`, `levelMax` | brightness | 0 to 0.7 | 0.5, 0.66 |

If `apartDeg` leaves no room, the builder stops after 1000 tries.

**`shooting`**, a streak now and then:

| Field | Type | Range | Default |
|---|---|---|---|
| `enabled` | bool | | false |
| `waitMin`, `waitMax` | seconds | 10 to 600 | 40, 90 |
| `seconds` | length of one | 0.5 to 3 | 1 |
| `lengthDeg` | number | 1 to 15 | 6 |
| `travelDeg` | number | 2 to 40 | 14 |
| `width` | metres | 0.05 to 0.3 | 0.14 |
| `level` | brightness | 0 to 0.7 | 0.62 |
| `clearAheadDeg` | none this close to ahead | 30 to 150 | 60 |

**The generator is part of the format.** To match today's sky exactly, the
builder keeps `VoidSky.cs`'s method: `System.Random(seed)` for stars,
`seed + 1` for cloud noise and dither, `seed + 2` for shooting stars; random
numbers drawn in the same order; field, then band, then bright stars; the same
octave offsets, hue offset, Perlin noise and 512 x 256 cloud texture. When
`sizeFollowsBrightness` is 1, as for the band, no extra size number is drawn.

### 1.5 `ground`

| Field | Type | Range | Default |
|---|---|---|---|
| `type` | `none`, `disc`, `grid` | | `none` |
| `radius` | number | 5 to 60 | 30 |
| `color` | colour | each 0 to 0.35 | `[0.03, 0.03, 0.035]` |
| `edgeColor` | colour at the rim | each 0 to 0.35 | `background` |
| `patchiness` | noise in the colour (`disc`) | 0 to 1 | 0 |
| `lineColor` | colour (`grid`) | each 0 to 0.5 | `[0.1, 0.12, 0.16]` |
| `spacing` | between lines (`grid`) | 0.5 to 5 | 1 |
| `lineWidth` | metres (`grid`) | 0.01 to 0.1 | 0.02 |

`grid` draws lines only. The space between them is empty.

### 1.6 `haze`

Distance fade. It is **baked into colours** when the room is built, measured
from the room's centre. It does not use Unity's fog. Reasons: the current
scene has no fog, so a build would likely drop the fog shader variants; and
baked haze costs nothing per frame. It is slightly wrong on layers that move,
and approximate on `lit` layers.

| Field | Type | Range | Default |
|---|---|---|---|
| `color` | colour | each 0 to 0.35 | `background` |
| `start` | number | 3 to 60 | 20 |
| `end` | number | `start`+1 to 70 | 60 |
| `amount` | number | 0 to 1 | 0 (off) |

Haze affects ground and geometry. It does not affect the sky.

### 1.7 `geometry`: repeated shapes

Each layer is one shape, copied by a layout. The builder merges the copies into
one static mesh (a large layer into four, so the half behind the head can be
skipped). It does not use GPU instancing. Motion moves a whole layer.

| Field | Type | Range | Default |
|---|---|---|---|
| `name` | string | 1 to 32, unique | required |
| `shape` | see below | | required |
| `size` | size | each 0.01 to 40 | `[1, 1, 1]` |
| `segments` | int, round shapes | 3 to 16 (`ring` 3 to 64) | 8 |
| `thickness` | bars of `frame`, tube of `ring` | 0.005 to 1 | 0.05 |
| `color` | colour | each 0 to 1 | `[0.2, 0.2, 0.22]` |
| `color2` | second colour, mixed per copy | | `color` |
| `shading` | `flat`, `shaded`, `lit` | | `shaded` |
| `blend` | `solid`, `add` (glows; always `flat`) | | `solid` |
| `layout` | object | below | one at the centre |
| `jitter` | object | below | none |
| `mirror` | object | below | none |
| `motion` | list | 0 to 2, section 1.8 | `[]` |

- `flat` is one colour. `shaded` bakes light from `lights.sun` into each face.
  Both use URP Unlit. `lit` uses URP Lit and reacts to point lights; it costs
  more and has its own cap.

Shapes and their triangles per copy:

| `shape` | What it is | Triangles |
|---|---|---|
| `box` | a solid box | 12 |
| `frame` | the 12 edges of a box as bars | 144 |
| `cylinder` | upright, with caps | 4 x segments |
| `cone` | upright, with base | 2 x segments |
| `ball` | a rough sphere | 2 x segments x (segments / 2, rounded down, at least 2) |
| `crystal` | eight faces | 8 |
| `ring` | an upright hoop (a gate), facing along z, with a four-sided tube; `size` x and y are its width and height | 8 x segments |
| `card` | a flat rectangle | 2 |
| `blade` | one upright triangle | 1 |
| `tree` | trunk and two cones | 48 |

`card` and `blade` are seen from both sides.

**`layout`:**

| Field | Used by | Type | Range | Default |
|---|---|---|---|---|
| `type` | all | `single`, `grid`, `ring`, `scatter` | | `single` |
| `center` | all | point | each -60 to 60 | `[0, 0, 0]` |
| `count` | grid | three ints | each 1 to 40 | `[1, 1, 1]` |
| `spacing` | grid | size | each 0.1 to 30 | `[2, 2, 2]` |
| `number` | ring, scatter | int | 1 to 2000 | 12 |
| `radius` | ring, scatter (outer) | number | 3 to 60 | 8 |
| `innerRadius` | scatter | number | 0 to `radius` | 0 |
| `bearingDeg` | ring: middle of the arc | number | -180 to 180 | 0 |
| `arcDeg` | ring | number | 10 to 360 | 360 |
| `faceCenter` | ring | bool | | true |

A shape's `center` is placed at the layout position. A grid is centred on
`center`. Ring and scatter place the copy's base at `center`'s height. No copy
may reach further than 60 m from the room's centre.

**`jitter`**, random changes per copy, from `seed` and the layer's name:

| Field | Type | Range | Default |
|---|---|---|---|
| `position` | size | each 0 to 5 | `[0, 0, 0]` |
| `yawDeg` | number | 0 to 180 | 0 |
| `tiltDeg` | number | 0 to 30 | 0 |
| `scaleMin`, `scaleMax` | number | 0.25 to 4 | 1, 1 |

**`mirror`**, reflected copies for an "endless" look. There are no real
reflections: the builder draws a flipped, dimmer copy.

| Field | Type | Range | Default |
|---|---|---|---|
| `axes` | string | `""`, `x`, `y`, `z`, or a mix | `""` |
| `at` | the mirror planes' position | point, each -30 to 30 | `[0, 0, 0]` |
| `dim` | brightness of each reflection | 0 to 1 | 0.6 |

Each axis doubles the layer's triangles. `keepClear` applies to reflections too. Reflections below the floor are only
seen with `ground.type` of `none` or `grid`.

An endless look comes from three things together: a large `grid`, `haze` with
`amount` 1 fading to the background, and `mirror`.

### 1.8 `motion`

| `type` | What happens | `speed` | `amount` |
|---|---|---|---|
| `drift` | the layer slides along `axis` and wraps | 0 to 0.2 m/s | wrap distance, 0.5 to 20 m |
| `rotate` | turns about `axis` through `layout.center` | 0 to 6 deg/s | unused |
| `pulse` | brightness breathes | 0 to 1 per second | 0 to 0.5 |
| `flicker` | uneven brightness | 0 to 3 per second | 0 to 0.35 |

| Field | Type | Range | Default |
|---|---|---|---|
| `type` | one of the above | | required |
| `axis` | point, a direction | each -1 to 1 | `[0, 1, 0]` |
| `speed` | number | per type | 0 |
| `amount` | number | per type | 0 |
| `phase` | number | 0 to 1 | 0 |

- `pulse` and `flicker` only dim, from 1 down to 1 - `amount`. So brightness
  limits still hold.
- The limits are for comfort: slow movement, to avoid motion sickness, and no
  more than three changes a second, to avoid harmful flashing.
- `drift` looks seamless only if `amount` is a multiple of the layout spacing.
- A moving layer that would enter `keepClear` at any time is refused.

### 1.9 `particles`

| Field | Type | Range | Default |
|---|---|---|---|
| `kind` | `ember`, `firefly`, `snow`, `dust` | | required |
| `count` | int | 0 to 800 | 100 |
| `color` | colour | | by kind |
| `size` | metres | 0.005 to 0.15 | 0.03 |
| `region` | object | below | box 10 x 4 x 10 |
| `velocity` | metres per second | each -1 to 1 | by kind |
| `wander` | sideways play, metres | 0 to 0.5 | by kind |
| `lifeMin`, `lifeMax` | seconds | 1 to 30 | 4, 8 |
| `twinkle` | brightness change | 0 to 1 | by kind |

`region`:

| Field | Type | Range | Default |
|---|---|---|---|
| `shape` | `box`, `ring`, `disc` | | `box` |
| `center` | point | each -30 to 30 | `[0, 2, 0]` |
| `size` | box only | each 0.5 to 40 | `[10, 4, 10]` |
| `radius` | ring, disc | 1 to 30 | 8 |
| `thickness` | ring width and height | 0.1 to 5 | 1 |

| Kind | `color` | `velocity` | `wander` | `twinkle` |
|---|---|---|---|---|
| `ember` | `[1, 0.45, 0.1]` | `[0, 0.5, 0]` | 0.1 | 0.5 |
| `firefly` | `[0.75, 0.9, 0.35]` | `[0, 0, 0]` | 0.4 | 0.9 |
| `snow` | `[0.8, 0.85, 0.9]` | `[0, -0.3, 0]` | 0.15 | 0 |
| `dust` | `[0.4, 0.38, 0.35]` | `[0.03, 0.01, 0]` | 0.1 | 0.2 |

Particles are soft dots that add light, in one mesh per emitter, moved by our
own code. They do not use Unity's particle shaders, which are not URP Lit or
Unlit. `twinkle` obeys the three-per-second limit.

### 1.10 `lights`

No shadows, ever.

| Field | Type | Range | Default |
|---|---|---|---|
| `ambient` | colour | | `[0.22, 0.22, 0.25]` |
| `sun.color` | colour | | `[0.9, 0.93, 1]` |
| `sun.intensity` | number | 0 to 1.5 | 0.9 |
| `sun.bearingDeg` | where it comes from | -180 to 180 | 150 |
| `sun.elevationDeg` | number | -10 to 90 | 50 |
| `points` | list | 0 to 2 | `[]` |
| `points[].position` | point | each -30 to 30 | required |
| `points[].color` | colour | | white |
| `points[].intensity` | number | 0 to 3 | 1 |
| `points[].range` | metres | 0.5 to 15 | 6 |
| `points[].flicker` | dims by up to this | 0 to 0.35 | 0 |
| `points[].speed` | per second | 0 to 3 | 2 |

Point lights only affect `lit` layers.

### 1.11 `sound` and `agents`

`sound` is a list of beds. The app makes them in code, as it does its cues.
No audio files travel.

| Field | Type | Range | Default |
|---|---|---|---|
| `bed` | `wind`, `fire`, `crickets`, `rain`, `stream`, `hum`, `chimes` | | required |
| `volume` | number | 0 to 0.5 | 0.25 |

The shared volume setting and the headset's quiet switch also apply. A bed
lowers to a third while an agent speaks or a cue plays.

`agents` tints the agents so they sit in the room and stay readable:

| Field | Type | Range | Default |
|---|---|---|---|
| `terminalTop` | colour | luminance at most 0.012 | `[0.062, 0.067, 0.08]` |
| `terminalBottom` | colour | luminance at most 0.012 | `[0.04, 0.043, 0.052]` |
| `frameIdle` | colour | | `[0.2, 0.212, 0.25]` |
| `shapeIdle` | colour | luminance at least 0.12 | `[0.45, 0.45, 0.47]` |
| `calmHalfAngleDeg` | number | 45 to 90 | 60 |
| `calmBrightness` | brightest channel ahead | 0.05 to 0.2 | 0.18 |

Luminance here is linear relative luminance, as used for contrast ratios.

Readability rules, enforced by the app and not by trust:

- Terminal opacity stays at 0.97. It is not in the recipe.
- Text colours are not in the recipe.
- The app checks body text against each terminal colour. Below 7 to 1 contrast,
  it uses the default colour.
- State colours (amber needs approval, red error, green done, bright working)
  never change. Only idle is tinted.
- **The calm zone.** Within `calmHalfAngleDeg` of ahead, from 30 degrees below
  to 40 above eye level, no room colour is brighter than `calmBrightness`.
  The edge fades over 20 degrees. This covers sky colours, ground, geometry
  and particles, but not the sky's star dots. It protects the labels that have no panel behind them.
- Bright warm colours ahead would look like "needs approval". The calm zone
  stops that too.

### 1.12 Hard caps

A cap limits one thing. The **budget** limits the mix, so a recipe cannot take
every maximum at once. The brain checks both. The headset checks both again.

| Cap (all "start" values) | Limit | Why this number |
|---|---|---|
| Triangles, after mirroring | 120,000 | a small part of what I believe a Quest 3 handles, leaving room for agents and text |
| Of those, `lit` | 20,000 | lit costs more per pixel and vertex |
| Shape copies | 3,000 | keeps build time and memory small |
| Draw calls for the room | 24 | each costs CPU time for two eyes |
| Particles | 1,500 | our own code rewrites them every frame |
| Particle cover | 0.05 | overlapping glow costs fill; see below |
| Glow-layer cover | 2.5 | same, for `blend: add` geometry |
| Point lights | 2 | each adds work to every lit pixel |
| Field plus band stars | 10,000 | today uses 8,000 |
| Cloud texture | 512 x 256, 5 octaves | today's; builds a few rows per frame |
| File size | 64 KB | the brain accepts 1 MB; an agent never needs more |

A **draw call** here is: one per geometry layer (four if it is over 10,000
triangles), one per emitter, one for the ground, and one each for the sky's
base (gradient or glow), clouds, stars and shooting star.

**Cover** estimates how much of the view is painted with glow: the sum of
`copies x width x height / distance squared`. For particles, width and height
are `size`, and distance is from the user to the region (for a ring or disc,
its radius), never under 3 m. For ring and scatter layers it is `radius`.

**Budget: 100 points.**

| Item | Points |
|---|---|
| Geometry triangles | 1 per 2,000 |
| `lit` triangles, extra | 1 per 1,000 |
| Draw calls | 1 each |
| Particles | 1 per 50 |
| Point lights | 8 each |
| Clouds | 5 |
| Stars | 1 per 1,000 |

**The caps cannot promise 72 frames a second by themselves.** Heat, agent
count and long output also cost time. So there is a **guard** in the headset:

- While a room shows, it measures its own frame times.
- Under 69 fps on average for 5 seconds: turn off particles.
- Still under 5 seconds later: turn off point lights and moving layers.
- Still under: show Nebula and say why.
- It reports this to the brain, so the room's maker hears of it.
- It stays at the lower level until the room is chosen again.

If Nebula itself is under 69, the room is not the cause. The guard says so and
stops.

### 1.13 What must be measured with `FrameRate.cs`

`FrameRate.cs` logs `fps avg=... worst_ms=... agents=... refresh=...` once a
second (F10, read with `adb logcat -s Unity`). It saturates at the refresh
rate, so it cannot show spare time. Find each limit by raising one thing until
the average drops.

1. Baseline: today's Nebula with 0, 3, 8 and 16 agents (stand-in brain).
2. With 8 agents, raise one at a time until under 71 fps: triangles, lit
   triangles, draw calls, particles, particle size, glow cover, point lights.
3. Set each cap to **70 percent** of where it broke.
4. Build the "worst legal recipe": the budget spent on the costliest mix. Run
   it 15 minutes with 8 agents, one printing long output.
5. Pass: average at least 71, no second with `worst_ms` over 28, after warm-up.
6. Time how long a room takes to build, and the slowest frame while it does.
7. Repeat 1 and 4 with the URP asset's depth and opaque textures off. Both are
   on now. I know of nothing that needs them; check, since off may buy room.

Check that the headset really runs at 72 and note the `refresh` value.

## 2. Four example recipes

Costs are estimates from the rules above.

| Room | Triangles | Particles | Budget |
|---|---|---|---|
| Nebula | 0 | 0 | about 16 |
| Silver Lattice | about 36,000 | 200 | about 29 |
| Ember Ring | about 3,300 | 740 | about 43 |
| Dusk Grove | about 11,400 | 340 | about 21 |

### 2.1 Nebula

It must look like today's. Values are copied from `VoidSky.cs`. The horizon
glow is off, as it is today in the Nebula skin. (Today's `Stars` skin is this
recipe with `clouds.brightness` 0 and `glow.heightDeg` 14.)

The calm zone's default (0.18) is above the clouds' 0.16, so they are not
dimmed. Stars are brighter than that today: **the calm zone does not dim the
sky's star dots**, only clouds, gradient and glow.

```json
{
  "format": 1,
  "id": "nebula",
  "name": "Nebula",
  "description": "Soft coloured clouds along a band of stars.",
  "seed": 4477,
  "background": [0.012, 0.014, 0.022],
  "sky": {
    "turnDegPerSecond": 0.12,
    "clouds": {
      "brightness": 0.16, "detail": 1.8, "octaves": 5,
      "starts": 0, "full": 0.32, "colourDetail": 1.1,
      "colours": [
        { "at": -0.45, "color": [0.14, 0.72, 0.70] },
        { "at": -0.12, "color": [0.20, 0.34, 1.00] },
        { "at": 0.22, "color": [0.60, 0.28, 0.95] },
        { "at": 0.55, "color": [0.90, 0.22, 0.62] }
      ],
      "bandBoost": 0.16, "thinning": 0.03, "bandWidthDeg": 18
    },
    "stars": {
      "count": 3000, "sizeMin": 0.08, "sizeMax": 0.18,
      "levelMin": 0.13, "levelMax": 0.45, "sizeFollowsBrightness": 0.6,
      "tints": [
        { "color": [0.93, 0.96, 1.00], "share": 0.72 },
        { "color": [0.70, 0.82, 1.00], "share": 0.16 },
        { "color": [1.00, 0.80, 0.58], "share": 0.12 }
      ]
    },
    "band": {
      "count": 5000, "sizeMin": 0.065, "sizeMax": 0.12,
      "levelMin": 0.08, "levelMax": 0.28,
      "bearingDeg": 0, "tiltDeg": 55, "spreadDeg": 6,
      "wideShare": 0.25, "wideFactor": 2.2
    },
    "bright": {
      "count": 12, "apartDeg": 35, "scaleMin": 0.75, "scaleMax": 1.15,
      "levelMin": 0.5, "levelMax": 0.66
    },
    "shooting": {
      "enabled": true, "waitMin": 40, "waitMax": 90, "seconds": 1,
      "lengthDeg": 6, "travelDeg": 14, "width": 0.14, "level": 0.62,
      "clearAheadDeg": 60
    }
  }
}
```

### 2.2 Silver Lattice (the endless mirrored room)

```json
{
  "format": 1,
  "id": "silver-lattice",
  "name": "Silver Lattice",
  "description": "Pale frames and small lights repeating in every direction.",
  "background": [0.008, 0.010, 0.016],
  "keepClear": 4,
  "haze": { "color": [0.008, 0.010, 0.016], "start": 5, "end": 28, "amount": 1 },
  "geometry": [
    {
      "name": "frames", "shape": "frame", "size": [2.4, 2.4, 2.4],
      "thickness": 0.03, "color": [0.42, 0.46, 0.55], "shading": "shaded",
      "layout": { "type": "grid", "center": [0, 1.4, 0], "count": [7, 5, 7], "spacing": [6, 5, 6] }
    },
    {
      "name": "lights", "shape": "crystal", "size": [0.12, 0.2, 0.12],
      "color": [0.55, 0.75, 1.0], "color2": [0.85, 0.7, 1.0], "blend": "add",
      "layout": { "type": "grid", "center": [0, 3.9, 0], "count": [6, 4, 6], "spacing": [6, 5, 6] },
      "motion": [ { "type": "pulse", "speed": 0.15, "amount": 0.4 } ]
    },
    {
      "name": "rails", "shape": "box", "size": [0.02, 0.02, 40],
      "color": [0.2, 0.24, 0.34], "shading": "flat",
      "layout": { "type": "grid", "center": [9, 0, 0], "count": [2, 1, 1], "spacing": [6, 1, 1] },
      "mirror": { "axes": "xy", "at": [0, 1.4, 0], "dim": 0.6 }
    }
  ],
  "particles": [
    {
      "kind": "dust", "count": 200, "size": 0.012, "color": [0.45, 0.55, 0.75],
      "region": { "shape": "box", "center": [0, 2, 0], "size": [20, 8, 20] }
    }
  ],
  "sound": [ { "bed": "hum", "volume": 0.12 } ],
  "agents": { "terminalTop": [0.055, 0.065, 0.085], "frameIdle": [0.24, 0.27, 0.34] }
}
```

### 2.3 Ember Ring (the fire room)

The ring is open ahead, so the flames never sit behind the terminals.

```json
{
  "format": 1,
  "id": "ember-ring",
  "name": "Ember Ring",
  "description": "A ring of low flames at your back and sides, under a dark sky.",
  "background": [0.014, 0.008, 0.008],
  "keepClear": 4,
  "sky": {
    "gradient": [
      { "at": -10, "color": [0.05, 0.016, 0.008] },
      { "at": 5, "color": [0.07, 0.022, 0.012] },
      { "at": 40, "color": [0.014, 0.008, 0.012] }
    ],
    "stars": { "count": 600, "levelMin": 0.08, "levelMax": 0.3 }
  },
  "ground": {
    "type": "disc", "radius": 25, "color": [0.05, 0.028, 0.02],
    "edgeColor": [0.014, 0.008, 0.008], "patchiness": 0.4
  },
  "geometry": [
    {
      "name": "flames-deep", "shape": "cone", "segments": 6, "size": [0.6, 1.2, 0.6],
      "color": [0.45, 0.07, 0.01], "color2": [0.6, 0.12, 0.02], "blend": "add",
      "layout": { "type": "ring", "number": 40, "radius": 6.6, "bearingDeg": 180, "arcDeg": 220 },
      "jitter": { "position": [0.25, 0, 0.25], "scaleMin": 0.7, "scaleMax": 1.3 },
      "motion": [ { "type": "flicker", "speed": 2.3, "amount": 0.35 } ]
    },
    {
      "name": "flames-bright", "shape": "cone", "segments": 6, "size": [0.35, 0.8, 0.35],
      "color": [0.7, 0.28, 0.03], "color2": [0.8, 0.45, 0.08], "blend": "add",
      "layout": { "type": "ring", "number": 40, "radius": 6.4, "bearingDeg": 180, "arcDeg": 220 },
      "jitter": { "position": [0.3, 0, 0.3], "scaleMin": 0.6, "scaleMax": 1.4 },
      "motion": [ { "type": "flicker", "speed": 3, "amount": 0.35, "phase": 0.4 } ]
    },
    {
      "name": "stones", "shape": "ball", "segments": 8, "size": [0.6, 0.35, 0.6],
      "color": [0.18, 0.14, 0.13], "shading": "lit",
      "layout": { "type": "ring", "number": 36, "radius": 5.8 },
      "jitter": { "position": [0.2, 0, 0.2], "yawDeg": 180, "scaleMin": 0.6, "scaleMax": 1.2 }
    }
  ],
  "particles": [
    {
      "kind": "ember", "count": 500, "size": 0.035,
      "region": { "shape": "ring", "center": [0, 1.2, 0], "radius": 6.5, "thickness": 1.2 },
      "lifeMin": 2, "lifeMax": 5
    },
    {
      "kind": "dust", "count": 240, "size": 0.015, "color": [0.4, 0.2, 0.12],
      "region": { "shape": "box", "center": [0, 2.5, 0], "size": [16, 5, 16] }
    }
  ],
  "lights": {
    "ambient": [0.12, 0.07, 0.06],
    "sun": { "color": [1, 0.5, 0.3], "intensity": 0.25, "bearingDeg": 180, "elevationDeg": 15 },
    "points": [
      { "position": [-5.5, 0.9, -2], "color": [1, 0.42, 0.1], "intensity": 1.8, "range": 7, "flicker": 0.3 },
      { "position": [5.5, 0.9, -2], "color": [1, 0.35, 0.08], "intensity": 1.8, "range": 7, "flicker": 0.3, "speed": 2.6 }
    ]
  },
  "sound": [ { "bed": "fire", "volume": 0.3 } ],
  "agents": {
    "terminalTop": [0.075, 0.06, 0.058], "terminalBottom": [0.048, 0.038, 0.037],
    "frameIdle": [0.3, 0.22, 0.2], "shapeIdle": [0.5, 0.46, 0.46],
    "calmHalfAngleDeg": 65, "calmBrightness": 0.14
  }
}
```

### 2.4 Dusk Grove (the forest at dusk)

```json
{
  "format": 1,
  "id": "dusk-grove",
  "name": "Dusk Grove",
  "description": "A clearing among dark trees as the last light goes.",
  "background": [0.02, 0.03, 0.055],
  "keepClear": 4,
  "sky": {
    "gradient": [
      { "at": -5, "color": [0.10, 0.07, 0.08] },
      { "at": 3, "color": [0.34, 0.17, 0.12] },
      { "at": 16, "color": [0.14, 0.11, 0.18] },
      { "at": 50, "color": [0.03, 0.045, 0.09] },
      { "at": 90, "color": [0.012, 0.02, 0.045] }
    ],
    "stars": { "count": 900, "levelMin": 0.1, "levelMax": 0.4 },
    "bright": { "count": 3, "apartDeg": 50, "scaleMin": 0.4, "scaleMax": 0.7 }
  },
  "ground": {
    "type": "disc", "radius": 40, "color": [0.025, 0.045, 0.03],
    "edgeColor": [0.04, 0.045, 0.065], "patchiness": 0.6
  },
  "haze": { "color": [0.09, 0.07, 0.11], "start": 9, "end": 36, "amount": 0.85 },
  "geometry": [
    {
      "name": "near-trees", "shape": "tree", "size": [2, 5, 2],
      "color": [0.015, 0.035, 0.028], "color2": [0.03, 0.055, 0.035],
      "layout": { "type": "scatter", "number": 50, "innerRadius": 8, "radius": 16 },
      "jitter": { "yawDeg": 180, "tiltDeg": 3, "scaleMin": 0.7, "scaleMax": 1.3 }
    },
    {
      "name": "far-trees", "shape": "tree", "size": [2.5, 6, 2.5],
      "color": [0.012, 0.025, 0.03], "shading": "flat",
      "layout": { "type": "scatter", "number": 150, "innerRadius": 16, "radius": 34 },
      "jitter": { "yawDeg": 180, "scaleMin": 0.7, "scaleMax": 1.4 }
    },
    {
      "name": "grass", "shape": "blade", "size": [0.05, 0.25, 0.01],
      "color": [0.04, 0.09, 0.045], "color2": [0.07, 0.11, 0.05],
      "layout": { "type": "scatter", "number": 1800, "innerRadius": 4, "radius": 12 },
      "jitter": { "yawDeg": 180, "tiltDeg": 20, "scaleMin": 0.5, "scaleMax": 1.5 }
    }
  ],
  "particles": [
    {
      "kind": "firefly", "count": 120, "size": 0.035,
      "region": { "shape": "ring", "center": [0, 1, 0], "radius": 8, "thickness": 4 },
      "lifeMin": 5, "lifeMax": 12
    },
    {
      "kind": "dust", "count": 220, "size": 0.012, "color": [0.35, 0.3, 0.4],
      "region": { "shape": "box", "center": [0, 2, 0], "size": [18, 4, 18] }
    }
  ],
  "lights": {
    "ambient": [0.12, 0.13, 0.2],
    "sun": { "color": [1, 0.55, 0.4], "intensity": 0.6, "bearingDeg": -50, "elevationDeg": 8 }
  },
  "sound": [ { "bed": "crickets", "volume": 0.22 }, { "bed": "wind", "volume": 0.1 } ],
  "agents": { "terminalTop": [0.055, 0.068, 0.07], "frameIdle": [0.2, 0.26, 0.24] }
}
```

## 3. How a recipe reaches the headset

### 3.1 Files on the PC

All under the brain's folder (`~/.nthplace`, or `NTHPLACE_HOME`).

| Path | What | Who writes it |
|---|---|---|
| `brain/rooms/*.json` (in the repository) | built-in rooms | developers |
| `~/.nthplace/rooms/<id>.json` | rooms the user kept | the brain, on the user's press |
| `~/.nthplace/rooms-studio/` | a small git repository with `FORMAT.md`, examples and `room.json` | the brain sets it up |
| `~/.nthplace/work/<name>/room.json` | the draft, in the designer's own copy | the designer agent |

The headset app also carries Nebula inside it, so it has a sky with no PC.
It saves the last chosen room and its recipe, and shows it at the next start.
A kept room may not use a built-in's `id`.

### 3.2 Messages

For `docs/protocol.md`. All are new. The protocol stays version 1: today's
viewers ignore types they do not know.

#### `rooms` (brain to viewer)

Sent after `settings` on connect, and to every viewer when the list or the
draft changes.

```json
{ "type": "rooms",
  "rooms": [ { "id": "nebula", "name": "Nebula", "description": "...", "source": "builtin", "ok": true, "problem": "" } ],
  "draft": { "id": "draft", "agent": "room-maker", "revision": 4, "ok": false } }
```

`source` is `builtin` or `kept`. `draft` is `null` when no room is being made.

#### `get_room` (viewer to brain) and `room` (brain to viewer)

```json
{ "type": "get_room", "id": "ember-ring" }
```

```json
{ "type": "room", "id": "ember-ring", "revision": 1, "cost": 49,
  "warnings": ["particles[0].size 0.4 is above 0.15; using 0.15"],
  "recipe": { "format": 1, "...": "..." } }
```

`recipe` is **normalised**: every field present, defaults filled in, values
clamped. So the headset needs no defaults logic. `id` `draft` asks for the
draft.

#### `watch_room` (viewer to brain)

```json
{ "type": "watch_room", "on": true }
```

A viewer that is watching gets a `room` message for each good draft revision.
Only a viewer the user switched to watching does. It stops on disconnect.

#### `room_problem` (brain to viewer)

```json
{ "type": "room_problem", "id": "draft", "revision": 5,
  "errors": ["geometry: 4200 shape copies in total is over the cap of 3000"] }
```

#### `room_status` (viewer to brain)

What a headset found when it built a room.

```json
{ "type": "room_status", "id": "draft", "revision": 4, "ok": true,
  "level": 0, "fps": 71.8, "worstMs": 19, "problem": "" }
```

`level` is 0 for the full room, 1 without particles, 2 also without lights and
motion, 3 fallen back to Nebula. The brain passes it on to other viewers.

#### `make_room`, `keep_room`, `discard_room`, `remove_room` (viewer to brain)

```json
{ "type": "make_room", "text": "a quiet snowy hilltop at night" }
{ "type": "keep_room", "id": "snow-hill", "name": "Snow Hill", "replace": false }
{ "type": "discard_room" }
{ "type": "remove_room", "id": "snow-hill" }
```

`make_room` starts the designer, or sends the words to the one already there.
`keep_room` copies the last good draft into the library. It is refused if the
`id` exists and `replace` is false. `remove_room` works on kept rooms only.

Which room is showing belongs to each device, like Void or Desk. It is not
shared.

### 3.3 Live reload

1. The brain watches the draft file. It waits 500 ms after the last change.
2. It reads only a regular file of that name, not a link, at most 64 KB.
3. It parses and validates.
4. Good: `revision` goes up; watchers get `room`.
5. Bad: watchers get `room_problem`; the room on show stays.
6. A file that does not parse gets 2 more seconds first. It may be half
   written.
7. The headset builds the new room out of sight, a few milliseconds per frame,
   then swaps. It rebuilds only the parts that changed, so a new ember count
   does not rebuild the clouds.
8. At most one swap every 2 seconds. Only the newest revision is built.

Test live reload over the relay too: a recipe is small, so it should pass.

### 3.4 Validation and bad recipes

- The brain validates (`brain/src/rooms.ts`). It is where errors are written
  for people and agents, each with a path such as `lights.points[1].range`.
- The headset trusts nothing. It clamps every number, checks every cap and the
  budget again, and catches any error while building.
- A bad recipe is **rejected whole**. The current room stays. Nothing half
  built is shown.
- If building fails in the headset, it keeps the old room and sends
  `room_status` with `ok: false`.
- If a saved room fails at start, the headset shows its built-in Nebula.
- In the library, a broken file is listed with `ok: false` and its problem.
- A command to get out, "Back to Nebula", is always in the command list. It
  needs no brain.

### 3.5 Without a headset

The dashboard must do all of it:

- List rooms, show name, description, cost and problems.
- Show the draft's recipe text and its errors as it changes.
- Ask for a room, keep, discard and remove.
- A **preview**: a plain WebGL canvas, no framework, that draws sky, ground,
  geometry and particles. Drag to look around.
- Show what the headset reported (`room_status`).

The preview is a second builder, so it will differ. It says "approximate" on
screen. It does not measure frame rate and cannot judge comfort or glare.

## 4. Asking for a room

### 4.1 In the headset

1. Home gets a tile, **Rooms**. The command list gets "Rooms".
2. A panel lists rooms as buttons. Pinch one to stand in it.
3. **Make a room**: type what you want on the keyboard, press Start.
4. The headset starts watching. The designer appears as an agent, selected.
5. The room changes as it works. The panel has **Keep**, **Back** (to the room
   before; stops watching), **Stop** and **Change it** (type more words).
6. If the user is in Desk mode, the panel says rooms show in the Void and
   offers to switch.

The dock's "Room" button keeps its meaning today: Void or Desk.

There is no voice input today. Describing by voice is later work.

### 4.2 The designer agent

`make_room` makes the brain:

1. Create `~/.nthplace/rooms-studio` if missing.
2. Start an agent named `room-maker` with its own copy of it.
3. Use a mid model at medium effort (changeable on its card).
4. Send the brief, then the user's words.

When its turn ends, if the draft has errors or the headset reported a problem,
the brain sends them back as one short prompt. After three such rounds in a row
it stops and tells the user. Each round costs one short turn.

The brief:

> You design rooms inside Nthplace. The user is standing in a headset and sees
> your room as you write it. Your only job is to edit the file room.json in
> this folder. FORMAT.md describes every field and limit; the examples folder
> shows complete rooms. Read FORMAT.md first.
>
> Write valid JSON each time you save. Start with a simple whole room within
> your first save (sky and ground), then add to it in small saves.
>
> Stay inside the caps and the budget of 100. Keep the space ahead calm and
> dim: the user reads text there. Move things slowly. Never ask for flashing.
>
> You cannot add models, pictures, shaders or sounds that are not listed. If
> the user asks for one, say so in one line and offer the closest thing.
>
> Do not run commands. Do not change any other file. Reply in a few short
> plain lines, with no markdown; it is read in a headset. End by asking what
> to change.

### 4.3 Approval tiers

| Step | Tier under `CLAUDE.md` | Why |
|---|---|---|
| Choosing a room | none: the user's own action | it is not an agent request |
| `make_room` starting the designer | none: the user's own action | like adding an agent |
| Designer editing `room.json` in its copy | **1, rules** | a change inside its own copy; today's rule covers it |
| Designer reading its folder | **1** for read-only commands | listed read-only commands |
| Designer running anything, or touching another file outside its copy | **3, the user** | it has no lead; the brief tells it not to |
| Showing a draft | none: the brain reads data and sends it | only to a viewer the user set to watching |
| Keep, replace, remove | **3, the user**: their own press | changes Nebula's own saved things |
| Building a phase below and pushing it | **3** | merge, headset push, brain restart |

- No new rule goes into `rules.ts`.
- The designer never writes the library. Only a viewer's message does.
- Showing a draft is new: an agent's file changes what the user sees with
  nobody asked. It is safe only because the file is data, validated, capped
  and one press from undone. The user should agree to this (question 1).
- If the brain runs with `--ask-everything`, each save asks. That is correct.

## 5. What a recipe cannot express

| Not possible | What it would need later | Honest limit |
|---|---|---|
| Custom meshes (a statue, a house) | built 2026-12-02 as data: `mesh` (vertex and triangle lists, capped), `tube`, `terrain`; glTF is still not loaded | a hand-written mesh is small (2,000 points a layer) |
| Textures and pictures | send image files, decode in the headset | memory, transfer size over the relay, and glare behind text |
| 360 photos | one image on the sky sphere, dimmed in the calm zone | the easiest of these; it is flat, with no depth |
| New shaders (water, ray marched effects, portals) | a new app build | the app cannot compile shaders at run time as set up here |
| Real mirrors and reflections | a second view per mirror | likely too costly on this headset; not measured |
| Shadows | shadow maps | cost; baked `shaded` faces only |
| Bloom, depth of field | post-processing | breaks passthrough today |
| Behaviour ("embers when an agent finishes") | a fixed list of events and reactions in a later format | no scripts, ever, without a safe design |
| Room over the real desk | placement, and knowing where the desk is | rooms are off in Desk mode in format 1 |
| Walking through a large world | haze and mirrors recomputed as you move | built for someone seated or nearly still |
| Your own sounds or music | audio files from the PC | the brain already sends speech as raw sound, so possible |

Also: a forest here is simple shapes in rows of the same three trees. It will
read as stylised, not as a photograph. A fire is glowing cones and sparks, not
fluid flame. Show the user an example early so expectations match.

## 6. Build order

Each phase is one worker and one headset build. Stop after each for "go".
New headset files go in `body/Assets/Scripts/Rooms/`. Unity writes a `.meta`
file for each; commit those too.

| Phase | Result | New files | Files touched |
|---|---|---|---|
| 0. Measure | caps become real numbers | `RoomBench.cs`, materials in `body/Assets/Resources/Rooms/` | maybe `Settings/PC_RPAsset.asset` |
| 1. Sky from data | Nebula is built from a recipe, and looks the same | `RoomRecipe.cs`, `RoomHost.cs`, `RoomSky.cs`, `Resources/Rooms/nebula.json` | `VoidSky.cs`, `Menus.cs` |
| 2. Delivery | rooms on the PC show in headset and dashboard list; live reload; bad files refused | `brain/src/rooms.ts`, `brain/rooms/`, `brain/test/rooms.test.mjs`, `RoomLink.cs` | `protocol.ts`, `server.ts`, `docs/protocol.md`, `public/index.html`, `BrainClient.cs`, `package.json` |
| 3. Shapes | ground, haze, geometry, mirror, caps, guard; Silver Lattice | `RoomGeometry.cs`, `RoomGround.cs`, `RoomGuard.cs` | `RoomHost.cs`, `rooms.ts` |
| 4. Life | particles, motion, lights, sound; Ember Ring, Dusk Grove | `RoomParticles.cs`, `RoomMotion.cs`, `RoomLights.cs`, `RoomSound.cs` | `RoomHost.cs` |
| 5. Tints | agents take the room's colours; calm zone checked | `RoomLook.cs` | `AgentView.cs`, `Ui.cs` |
| 6. Dashboard preview | see a room with no headset | `brain/public/room-preview.js` | `public/index.html`, `server.ts` |
| 7. The designer | ask for a room and watch it appear | `brain/src/roomstudio.ts`, `RoomsPanel.cs` | `server.ts`, `index.ts`, `Home.cs`, `Menus.cs`, `Tutorial.cs`, `CLAUDE.md` |

Notes per phase:

- **0.** A build only includes the shader variants it sees. Add materials for
  Unlit, additive Unlit and Lit with point lights, and prove they draw on the
  headset, not just in the editor. `RoomBench` raises one load at a time.
- **1.** The Stars skin becomes a second built-in recipe, `stars.json`, so
  "Change the sky" still works. Keep the old sky code until pictures match. Freeze drift and shooting
  stars, take `adb exec-out screencap` of both, compare. Also check the build
  time. `Resources` is how the app carries Nebula.
- **2.** Run a second brain for testing, never the live one. The test covers
  every cap, bad JSON, links and oversize files. A new route or message must
  keep today's connection checks.
- **3.** Until this ships, the validator refuses sections the app cannot build.
  It must never accept what the headset will silently drop.
- **4.** If this is too big for one build, split sound into its own.
- **5.** Idle colours only.
- **7.** The designer is last because it needs everything before it, and the
  preview so it can be checked without a headset.

**Riskiest existing file: `AgentView.cs`** (phase 5). It draws every terminal,
including approvals. Several agents edit it. A mistake can hide what the user
is approving. Keep the change to reading colours from `RoomLook`, and test the
approval card in all four rooms. Next riskiest: `BrainClient.cs`, where a
mistake cuts the headset off from the PC, and `server.ts`, which guards who may
connect.

If time is short, phases 0 to 3 already give the user rooms they can pick, and
an ordinary agent could write their files by hand with the user copying them
into the library.

## 7. Open questions

1. May a draft room appear around you as the designer writes it, with no
   approval for each change? The plan says yes, only while you are watching.
2. Which matters more first: rooms that look rich, or an agent that builds them
   live? The order above builds the looks first.
3. Should a room be able to cover your real desk in passthrough (embers or snow
   over the room you are in), or stay Void only? The plan says Void only.
4. Is a stylised look (simple shapes, glow) good enough for "art", or do you
   expect photos and real models soon? That changes what comes after phase 4.
5. Will rooms be shared with other people? If so, the format needs an author, a
   version rule and a check on text and names.
