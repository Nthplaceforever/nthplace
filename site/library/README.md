# Picture library for the site

Made on 2026-12-01 from the headset itself (build 6e97a7b, the smooth nebula).
Nothing here is used by `index.html` yet: pick what the page needs and copy it
into `site/assets`. This folder is not copied into `dist`.

Every picture is the left eye of the headset, levelled and cropped. The rooms
are real recipes drawn by the installed app. The interface pictures use the
stand-in brain (`brain/test/fakebrain.mjs`), so the agents' words are scripted
examples; the interface is the real one.

| File | What it is |
|---|---|
| `hero.jpg`, `hero-2.jpg` | 1920x1080. Deep Field's planet; the planet in a room the room maker made. |
| `social-card.jpg` | 1200x630, for `og:image`: the hero with the name and one line. |
| `rooms-grid.jpg` | Nine rooms in one picture. |
| `rooms/*.jpg` | 1920x1080, one per room: four built in, three the user kept, three made on 2026-12-01 from "make a room that represents yourself". |
| `interface/agents.jpg` | Three agents with terminals and the dock. |
| `interface/approval.jpg` | An agent asking to write a file: orange, Allow and Deny, a notice card. |
| `interface/team.jpg` | A lead, its workers and a waiting package. |
| `interface/review-request.jpg` | The review queue's card for one request. |
| `interface/catch-up.jpg` | "While you were out". |
| `interface/rooms-menu.jpg` | The room menu with "Make a new room". |
| `video/demo.mp4`, `demo-poster.jpg` | 42 s, silent, 1280x720: the finished room first, then the black room and the build, then three views with the room maker's own words. A replay of its real saves, recorded with the headset on the desk. |
| `video/loop-*.mp4` | 5 to 6 s, silent, 1280x720: one room each, for a moving background. |
| `video/interface-*.mp4` | 9 to 12 s, silent, 1200x800: agents, an approval arriving, the catch-up screen. |

Not here on purpose: the start screen (the installed build still says
"Nebula" on it) and anything with the user's real agents or projects.

How they were made: `~/.orrery/rooms-trials/` has `tour.mjs` (rooms),
`hl.mjs` (interface), `rec.mjs` and `cut4.mjs` (the demo) and `assets.mjs`
(this folder). They need the headset on USB.
