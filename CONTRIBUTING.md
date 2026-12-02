# Contributing

Nthplace is early and built by one person, so the most useful thing is to try
it and say where it broke: open an issue with what you saw.

Changes are welcome too. Before a large one, open an issue first so the work
is not wasted.

- The PC program is in `brain/` (Node 22.18 or newer, TypeScript run directly).
  `npm test` and `npm run check` in that folder should pass.
- The headset app is in `body/` (Unity 6000.6). It can only be built on a PC
  with Unity and Android build support.
- `docs/protocol.md` is the contract between the two. Change it together with
  the code.
- An agent's request is never approved on the user's behalf. A change that
  loosens that will not be merged.

This repository is published from a separate working copy, so pull requests
are not merged with the button here. An accepted change is applied there and
arrives in the next published commit, which names your pull request and thanks
you; the pull request is then closed with a link to that commit.
