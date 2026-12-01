# The phone and web app, and the relay (`relay/`)

Read the repository's own `CLAUDE.md` first. How the relay itself works is in
`docs/relay.md`.

## The web app (`relay/public/index.html`)

- One page, no frameworks, nothing loaded from elsewhere. The relay serves it
  at its own address for a phone or any browser; the brain serves the same
  file at `/app`. Through the relay it is a viewer exactly like the headset:
  the pairing code is typed in once, stays in that browser, and seals the link
  end to end (its crypto must match `brain/src/relaycrypto.ts`).
- It is built for short visits, phone first: what needs the user is at the
  top, a conversation shows words with the steps folded away, the workspace
  pane (changes) stays closed until asked for. Keep it that way; the bar for
  how it looks and feels is the best agent products, not a dashboard.
- Never put text from an agent on the page as HTML.
- Check it without a phone: `node tools/webtest/stack.mjs` (a relay, the
  stand-in brain and the page on this PC), then
  `node tools/webtest/shoot.mjs <folder> 390x844 "http://127.0.0.1:8790/#k=TESTCODE" wait:2000 shot:home`.
  Only one stack at a time: two cut each other off.
- A change to the page reaches phones only when the relay folder is copied to
  the server again; the user does that.
