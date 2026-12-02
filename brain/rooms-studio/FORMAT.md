# How to write a room

A room is one JSON file, `room.json`, at most 256 KB. The headset builds the
room from it, live, each time you save. A room is data: there is no code, no
pictures, no model files, no file names. If it is not on this page, it cannot
be asked for. But you can give your own forms as data: any mesh (`mesh`),
any curve swept into a tube or ribbon (`tube`), and land of any shape
(`terrain`), below.

## Rules

- Units: metres, degrees, seconds. `y` is up and `y = 0` is the floor. The
  user sits at `[0, 0, 0]` with their eyes about 1.2 up, looking along `+z`
  ("ahead"). `+x` is their right. A bearing is degrees right of ahead.
- A colour is `[r, g, b]`, each 0 to 1, as it should look on screen. Rooms are
  dark: most colours here are well under 0.5.
- A point or a size is `[x, y, z]`.
- Leave a field out to get its default. An unknown field or a wrong type is an
  error and the whole file is refused. A number outside its range is moved into
  range and you are told.
- Nothing may be further than 60 from the centre.
- Nothing is built inside the column the user sits in: `keepClear` metres around
  them, from 0.5 below the floor to 3.5 above it. Copies that would be are left
  out. The ground is the exception. Things higher than 3.5 may pass overhead.
- The user reads text straight ahead. Keep ahead calm and dim. Put bright or
  busy things to the sides, behind, above or below. Move things slowly. Nothing
  may flash.

## Top level

| Field | What | Range | Default |
|---|---|---|---|
| `format` | always `1` | | required |
| `id` | a short name, `a-z 0-9 -` | 1 to 32 characters | required |
| `name` | what the user sees | 1 to 40 characters | required |
| `description` | one line | up to 200 | `""` |
| `seed` | changes every random choice | 0 to 1000000 | 4477 |
| `background` | the colour of empty space | each 0 to 0.2 | `[0.012, 0.014, 0.022]` |
| `keepClear` | radius kept empty round the user | 3 to 10 | 3.5 |
| `grade` | `{ exposure 0.5-1.5, saturation 0-1.5, tint [each 0.5-1] }` applied to every colour | | no change |
| `arrive` | `{ "type": "none" / "fade" / "grow" / "rise", "seconds" 0.5-8 }` how the room comes in | | `none`, 3 |
| `sky`, `platform`, `ground`, `haze`, `geometry`, `lights`, `particles`, `sound` | below | | none |

## `arrive`

How the ground, shapes and particles come in when the user first enters the
room (the sky is there from the start). It plays once, and again whenever you
change it, not on every save.

- `fade`: everything brightens from black.
- `grow`: the room spreads outward from the user, with a bright edge.
- `rise`: the room builds from the floor up, with a bright edge.

If the user chose one, use it. Otherwise pick the one that suits the room.

## `sky`

It is infinitely far away and cannot be walked up to.

- `gradient`: up to 8 of `{ "at": elevation -90 to 90, "color": [...] }`, `at`
  rising. The sky's colour from straight down (-90) to straight up (90).
- `glow`: `{ "color", "heightDeg" 0-45 }`, a soft line at the horizon.
- `clouds`: `{ "brightness" 0-0.3 (0 is none), "detail" 0.5-5, "colours": up to
  6 of { "at": -1 to 1 rising, "color" }, "bandBoost" 0-0.4, "bandWidthDeg" 4-60 }`.
  Soft coloured clouds, thicker along the band of stars.
- `stars`: `{ "count" 0-6000, "sizeMin"/"sizeMax" 0.04-0.3, "levelMin"/"levelMax"
  0-0.7 (brightness), "tints": up to 3 of { "color", "share" 0-1 } }`.
- `band`: a river of stars like a galaxy seen edge-on: `{ "count" 0-6000,
  "bearingDeg", "tiltDeg" 0-90, "spreadDeg" 1-30 }`. `stars.count + band.count`
  may not pass 10000.
- `bright`: `{ "count" 0-24 }` a few bright stars with soft arms.
- `shooting`: `{ "enabled": true }` a shooting star now and then, never ahead.
- `turnDegPerSecond` 0-1: how fast the stars drift (0.12 is one turn in 50 minutes).
  The painted nebula, the sun and the planets drift with them.

### The painted sky: `nebula`, `sun`, `planets`

These are painted or shaded pixel by pixel, so they look like pictures, not
like shapes. They suit a room in deep space; most rooms are not that, and do
better with a `gradient` sky of their own colours, or no sky at all.
`examples/deep-field.json` shows how the fields are written.

- `nebula`: real-looking clouds of glowing gas with dark dust lanes, painted
  once over the whole sky when the room is built (about a second). Use it
  instead of `clouds`, not with it.
  `{ "brightness" 0-1.5 (0 is none; 0.7 to 1 is rich), "scale" 0.5-4 (small is
  a few huge clouds, large is many small ones), "warp" 0-2 (how much they
  curl), "cover" 0-1 (how much of the sky has gas at all; 0.3 leaves dark
  sky between clouds), "dust" 0-1 (dark lanes), "starDust" 0-1 (tiny faint
  stars inside the gas), "colours": 1 to 4 of { "color" } (the gas runs through
  them in order; neighbours on the colour wheel look natural, such as teal,
  blue, violet, pink), "bandBearingDeg", "bandTiltDeg" 0-90, "bandWidthDeg"
  4-60, "bandBoost" 0-1 (more gas along a band across the sky; give it the same
  bearing and tilt as the stars' `band`), "core": { "bearingDeg",
  "elevationDeg", "widthDeg" 3-80, "strength" 0-1.5 (0 is none), "color" } (one
  warm glowing heart; put the sun in it), "calmAheadDeg" 20-80, "calm" 0-1 (how
  much the gas is dimmed straight ahead, where text is read; leave near 0.6) }`.
  Nebula colours may be bright: 0.5 to 1 in their strongest channel.
- `sun`: `{ "bearingDeg", "elevationDeg" -90 to 90, "sizeDeg" 0-30 (0 is
  none; 10 to 16 with its halo and spikes), "glare" 0-1, "color" }`. A small
  bright disc with a halo. It is also what lights the planets, so place it
  first: a planet's day side faces it. Never within 50 degrees of ahead.
- `planets`: up to 2 of `{ "kind": "gas" | "rock", "bearingDeg",
  "elevationDeg", "sizeDeg" 1-45 (how wide it looks: 3 is a moon, 20 to 35 is a
  giant that owns that side of the sky), "tiltDeg" -90 to 90, "rollDeg" -90 to
  90 (how its axis and rings lean), "bands" 2-24 (a gas planet's stripes),
  "spinDegPerSecond" 0-3, "color", "color2", "color3" (its three surface
  colours), "atmosphere" (the thin glow at its edge), "rings": { "inner"
  1.05-3.4, "outer" up to 3.5 (in planet radii; leave "outer" out for no
  rings), "opacity" 0-1, "color" } }`. `gas` has stripes and storms; `rock`
  has craters and plains. They have a day and a night side, and rings cast a
  shadow. One big planet to one side, and perhaps a small moon near it, is
  stronger than two the same size. Never put one within 45 degrees of ahead.

## `platform`

`{ "radius" 0-40 (0 is none), "reflect" 0-1, "blur" 0-6, "spacing" 0.25-5,
"lineWidth" 0.004-0.1, "color" (each 0-0.35), "lineColor" (each 0-0.5) }`. A
round sheet of dark glass under the user that mirrors the painted nebula, with
a faint grid on it. It is the best floor for a room in space: the sky
continues under the user's feet. It needs a `nebula` to have anything to
mirror. Use it instead of a `ground`, or with a `ground` of `type: "none"`.

## `ground`

`{ "type": "none" | "disc" | "grid", "radius" 5-60, ... }`

- `disc`: a solid floor. `color` (each 0-0.35), `edgeColor` at the rim,
  `patchiness` 0-1 for uneven colour.
- `grid`: lines only, nothing between them. `lineColor` (each 0-0.5),
  `spacing` 0.5-5, `lineWidth` 0.01-0.1.

## `haze`

`{ "color" (each 0-0.35), "start" 3-60, "end", "amount" 0-1 }`. Things fade to
`color` between `start` and `end` metres from the user. With `amount` 1 and
`color` equal to `background`, things fade out completely, which is how a room
looks endless: nothing has an edge.

## `geometry`: up to 16 layers

Each layer is one shape, copied by a layout.

| Field | What | Default |
|---|---|---|
| `name` | unique, 1 to 32 characters | required |
| `shape` | see below | required |
| `size` | `[x, y, z]`, each 0.01 to 40 (a `terrain`'s x and z to 120) | `[1, 1, 1]` |
| `segments` | roundness, 3 to 16 (`ring` to 64) | 8 |
| `thickness` | bars of `frame`, tube of `ring`: 0.005 to 1 | 0.05 |
| `color`, `color2` | each copy is a mix of the two | grey |
| `shading` | `flat` (one colour), `shaded` (lit by the sun), `lit` (also by point lights) | `shaded` |
| `blend` | `solid`, or `add` to glow (light added to what is behind) | `solid` |
| `pattern` | colours painted over the surface, below | none |
| `mesh`, `tube`, `terrain` | the data for those shapes, below | |
| `layout`, `jitter`, `mirror`, `motion` | below | |

Named shapes, with triangles per copy: `box` 12, `frame` (the 12 edges of a
box as bars) 144, `cylinder` 4 x segments, `cone` 2 x segments, `ball` 2 x
segments x (segments / 2), `crystal` 8, `ring` (an upright hoop, a gate) 8 x
segments, `card` (a flat upright rectangle) 2, `blade` (one upright triangle)
1, `tree` 48. They fill `size` and stand on their base. A long thin `box` is a
beam, a rail or a line. A wide flat `box` is a slab, a tile or a platform.

Shapes you make yourself, from data: `mesh`, `tube`, `terrain`. These are how
a room gets forms of its own: rock, crystal, arches, vines, rivers, ribbons of
light, dunes, mountains, canyons, sculptures, a cave around the user. A copy of
one of these is placed with its own `[0, 0, 0]` at the layout's position (it
is not stood on its base). Copies, `jitter`, `mirror`, `motion`, `shading`,
`blend` and `pattern` work on them as on any shape, and their triangles count
toward the same limits. A copy of a `mesh` or `tube` that comes anywhere
inside the user's column (`keepClear`) is left out whole, so a river or a
ring of rails must pass outside it; a `terrain` makes room by itself.

### `mesh`: your own geometry

`"mesh": { "vertices": [x, y, z, x, y, z, ...], "triangles": [a, b, c, a, b,
c, ...], "colors": [r, g, b, ...], "smooth": false }`

- `vertices`: one flat list of numbers, three per point, each -40 to 40
  metres, up to 2,000 points. `size` multiplies them (`[1, 1, 1]` keeps them as
  written). Write `[0, 0, 0, 1, 0, 0]`, never `[[0, 0, 0], [1, 0, 0]]`.
- `triangles`: one flat list of whole numbers, three per triangle, each the
  index of a point (0 is the first), up to 4,000 triangles.
- `colors` (optional): one `[r, g, b]` per point, flat like the points. Left
  out, the mesh takes `color` and `color2` like other shapes.
- `smooth`: `true` shades smoothly across edges (stone, a hill); `false` shows
  every facet (crystal, cut gems).
- The corners of a triangle may be in either order: each face is turned to
  look away from the middle of the mesh. A mesh is seen from both sides.
- A wrong list is refused whole, with the place of the first bad number: not
  a multiple of three, an index past the last point, a number out of range.
- Small shapes copied many times (a crystal scattered 60 times) are cheap to
  write and strong; one large hand-made mesh (a cave, a statue, a shell
  around the user) is the other good use. Write the numbers with two decimals.

### `tube`: a path swept into a tube or a ribbon

`"tube": { "path": [x, y, z, ...], "radius": 0.1, "ribbon": false, "width": 1,
"steps": 6, "closed": false, "taper": 0 }`

- `path`: 2 to 64 points, one flat list like `vertices`, each -60 to 60. The
  tube runs smoothly through every point (a curve, not straight pieces).
  `size` multiplies the path.
- Round: `radius` 0.005 to 5, `segments` 3 to 16 sides; open ends are capped.
  Triangles: 2 x segments x steps x (points - 1), plus 2 x segments.
- `"ribbon": true`: a flat band `width` 0.01 to 20 wide, lying across the
  path (a path along the floor gives a band on the floor: a river, a road).
  Triangles: 2 x steps x (points - 1). Seen from both sides.
- `steps` 1 to 16: smoothness between two points. `closed`: the path joins
  back to its start (a hoop, a halo; at least 3 points). `taper` 0 to 1: it
  narrows toward the end (1 comes to a point): horns, vines, tails.
- Its colour runs from `color` at the start to `color2` at the end.
- Arches, vines, rails, cables, roots, rivers, roads, halos, ribbons of light.

### `terrain`: land

`"terrain": { "resolution": 32, "octaves": 4, "scale": 20, "ridges": 0,
"terraces": 0, "bowl": 0, "colors": [ { "at": 0, "color": [...] }, ... ],
"cliffColor": [r, g, b] }`

- A round piece of land from noise, centred on the layout's position, its
  lowest point at that height and its highest `size` y (up to 40) above.
  `size` x and z are its width and depth, up to 120 (a disc 60 out from the
  user reaches the edge of the room). Default size `[60, 6, 60]`.
- `resolution` 8 to 64: detail. Triangles: 4 x resolution x (2 x resolution
  - 1): 32 is 8,064, 64 is 32,512. It is finest near the middle.
- `octaves` 1 to 6: how rough (more is more small detail). `scale` 2 to 100:
  metres across a typical hill. `ridges` 0 to 1: rounded hills to sharp
  ridges and peaks. `terraces` 0 to 16: steps, like mesas or rice fields.
  `bowl` 0 to 1: low in the middle, rising toward the rim, so the user stands
  in a valley, a crater or a canyon.
- `colors`: up to 6 stops by height, `at` 0 (lowest) to 1 (highest), rising.
  Left out: `color` at the bottom to `color2` at the top. `cliffColor`: the
  colour of the steep parts (rock showing through grass, sand or snow).
- Round the user it settles flat to the floor by itself (about `keepClear` +
  4 m out), so they are never inside a hill. It cannot `drift` or `rotate`.
- Mountains, dunes, canyons, craters, islands, alien land, a sea of slow
  rolling hills (with haze). Smaller terrains copied in a `ring` far out make
  a mountain range; one with `bowl` makes the user's valley.

### `pattern`: colour on any shape

`"pattern": { "type": "stripes" | "checker" | "noise" | "rings" | "gradient",
"scale": 1, "color": [...], "color2": [...], "axis": "y" }`

- Paints the surface between two colours. `scale` 0.05 to 40: metres for one
  repeat. `axis` x, y or z: which way stripes run across, what rings circle
  round, and which way a gradient goes.
- `stripes` (bands, strata), `checker` (tiles), `rings` (circles round the
  axis: tree rings, ripples), `noise` (soft blotches: stone, moss, rust),
  `gradient` (one colour at the bottom of the shape to the other at the top).
- `color` left out: the shape's own colour. `color2` left out: that, darker.
  So `{ "type": "noise", "scale": 3 }` alone gives a surface some life.
- It is baked into the corners of the triangles, so it is only as fine as
  the triangles are: stripes on a 12-triangle box come out as a few patches,
  on a tube with many steps as real bands. On a terrain the bands are soft
  (ripples, strata), so give them a `scale` of a metre or more. It costs
  nothing to draw.

`layout`:

- `{ "type": "single", "center": [x, y, z] }` one copy.
- `{ "type": "grid", "center", "count": [nx, ny, nz] each 1-40, "spacing":
  [x, y, z] each 0.1-30 }` a block of copies centred on `center`.
- `{ "type": "ring", "center", "number" 1-2000, "radius" 3-60, "bearingDeg",
  "arcDeg" 10-360, "faceCenter": true }` copies round the user, standing on
  `center`'s height. An arc of 220 at bearing 180 is behind and to the sides.
- `{ "type": "scatter", "center", "number", "radius", "innerRadius" }` copies
  strewn between two radii, standing on `center`'s height.

`jitter`: `{ "position": [x, y, z] each 0-5, "yawDeg" 0-180, "tiltDeg" 0-30,
"scaleMin"/"scaleMax" 0.25-4 }` random change per copy.

`mirror`: `{ "axes": "x" | "y" | "z" or a mix like "xy", "at": [x, y, z],
"dim" 0-1 }` adds reflected, dimmer copies. Each axis doubles the layer.

`motion`: up to 2 of `{ "type", "axis": [x, y, z], "speed", "amount", "phase" 0-1 }`,
moving or dimming the whole layer:

- `drift`: slides along `axis` and wraps. `speed` 0-0.2 m/s, `amount` 0.5-20 m
  (make it a multiple of the layout's spacing so the wrap does not show).
- `rotate`: turns about `axis` through the layout's centre. `speed` 0-6 deg/s.
- `pulse`: breathes dimmer and back. `speed` 0-1 per second, `amount` 0-0.5.
- `flicker`: uneven dimming, like flame. `speed` 0-3, `amount` 0-0.35.

## `lights`

`{ "ambient": [...], "sun": { "color", "intensity" 0-1.5, "bearingDeg",
"elevationDeg" -10 to 90 }, "points": up to 2 of { "position": [x, y, z],
"color", "intensity" 0-3, "range" 0.5-15, "flicker" 0-0.35, "speed" 0-3 } }`.
The sun and ambient colour `shaded` and `lit` layers. Point lights reach only
`lit` layers and a `disc` ground. There are no shadows.

## `particles`: up to 6 emitters, 1500 particles in all

`{ "kind": "ember" | "firefly" | "snow" | "dust", "count" 0-800, "size"
0.005-0.15, "color", "region": { "shape": "box" | "ring" | "disc", "center",
"size" (box), "radius", "thickness" }, "velocity": [x, y, z] each -1 to 1,
"wander" 0-0.5, "lifeMin"/"lifeMax" 1-30, "twinkle" 0-1 }`. Small soft lights
in the air. Each kind has its own colour and way of moving if you leave those out.

## `sound`: up to 2

`{ "bed": "wind" | "fire" | "crickets" | "rain" | "stream" | "hum" | "chimes",
"volume" 0-0.5 }`. A quiet loop all around.

## Limits on the whole room

A room over any of these is refused, and you are told which:

- 120,000 triangles in all the geometry (20,000 of them `lit`), 3,000 copies.
  A layer's triangles are its triangles per copy times its copies (times 2
  per mirror axis), for your own shapes as for the named ones.
- A `mesh` has at most 2,000 points and 4,000 triangles; a `tube` 64 path
  points; a `terrain` resolution 64. The file is at most 256 KB.
- 24 separately drawn pieces: 1 per layer (4 for a layer over 10,000
  triangles), 1 per emitter, 1 for the ground, up to 4 for the sky, 6 for a
  painted nebula, 1 for the sun, 1 per planet (2 with rings), 1 for the
  platform.
- Glowing layers (`blend: add`) may not cover too much of the view: keep them
  small, few or far.
- A budget of 100 points: 1 per 2,000 triangles, 1 more per 1,000 `lit`
  triangles, 1 per drawn piece, 1 per 50 particles, 8 per point light, 5 for
  clouds, 5 for a painted nebula, 2 per planet, 1 per 1,000 stars. Most good rooms cost 10 to 40.

## How to work

1. Save a small whole room first: a background, a sky or a ground. The user
   sees it at once.
2. Add to it in small saves, one idea at a time. Every save must be a whole,
   valid file.
3. If a save is refused you are told why, with the field's name. The room the
   user sees stays as it was until you save a good one.
4. Rough out the big forms first (the land, the walls, the one large thing),
   then light and colour, then small detail and life.

## What makes a room beautiful

The user will judge the room by how it looks in the first five seconds, and
by whether it is the place they asked for. Every room should look like no
other room. There is no house style.

- **Invent the look from the words.** Before writing anything, decide what
  this place is: where the light comes from, what the user stands on, what
  surrounds them, how far they can see, what the air is like, what the one
  thing is that makes it this place. A canyon at dusk, the inside of a seed
  pod, a flooded cathedral, a field of glass wheat, a calm made of nothing
  but two colours: each wants its own sky, ground, forms and palette.
- **The examples show the file format only.** Never copy their colours,
  layouts, sizes, skies or ideas. Do not reach for a nebula, a sun, a ringed
  planet or a glass platform unless the user asked for space; most rooms are
  not in space.
- **The sky is one choice among many.** A `gradient` sky in the room's own
  colours (dusk, dawn, overcast pearl, deep sea, a sodium-orange night), with
  a horizon `glow`; soft `clouds`; stars or none; a plain `background` for an
  abstract space; no sky at all when the room is enclosed (a cave, a hall, a
  shell made with `mesh`). The painted `nebula`, `sun` and `planets` are for
  deep space.
- **Make your own forms.** The named shapes are a starting kit; your own
  `mesh`, `tube` and `terrain` are what make a room specific. Land the user
  stands in (a `terrain` with `bowl`, `ridges`, `terraces`), curves that sweep
  round them (`tube`), shapes nobody else has (`mesh`), copied, jittered and
  patterned. A few large, considered forms beat many small scattered ones.
- **Depth.** Something near (within 5 to 15 m to the sides and behind),
  something middle, something far, with `haze` tying the far into the sky's
  colour. Depth is what makes the headset feel like a place.
- **Few colours, chosen.** Two or three hues that belong to this place, and
  one accent. Give the sky, the haze, the land and the forms the same family
  so the room is one picture. Use `pattern` and per-point colours so surfaces
  are not flat: noise on stone, stripes as strata, a gradient up a crystal.
- **Light it.** `lights.sun` sets the mood: low and warm, high and white, cold
  from behind. `ambient` lifts the shadows. Two point lights and `lit` shading
  for a glow in a dark place.
- **Not too dark.** The headset's screen cannot show the darkest shades: they
  all turn the same murky grey. Keep `background` near black if you like, but
  make what you want seen clearly brighter than 0.06. A room that is all dim
  reads as empty.
- **Slow life.** A few things that move very slowly (a layer turning, dust
  drifting, a pulse) and one or two quiet sound beds.
- **Ahead stays calm**, but calm is not empty: a far horizon, dim land, the
  edge of something. Bright and busy go to the sides, behind and above.

The files in `examples/` are complete rooms that work, kept to show how the
fields are written.
