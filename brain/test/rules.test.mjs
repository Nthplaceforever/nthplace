// Run with:  npm test   (from the brain folder)
//
// The tier 1 rules decide what an agent may do with nobody asked, so each rule
// is checked against the ways it could be abused. Add a case here whenever a
// rule changes.

import { mkdirSync, mkdtempSync, rmSync, symlinkSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { allowedByRule, needsUser } from "../src/rules.ts";

const copy = "C:\\Users\\me\\.nthplace\\work\\w1";
const cases = [
  // [allowed?, tool kind, input, what is being checked]
  [true, "edit", { file_path: copy + "\\src\\a.ts", content: "x" }, "edit inside the copy"],
  [true, "edit", { file_path: "src/a.ts" }, "relative edit inside the copy"],
  [false, "edit", { file_path: "C:\\Users\\me\\nthplace\\src\\a.ts" }, "edit in the main repo"],
  [false, "edit", { file_path: copy + "\\..\\w2\\a.ts" }, "edit escaping with .."],
  [false, "edit", { file_path: "C:\\Users\\me\\.nthplace\\config.json" }, "edit of Nthplace's settings"],
  [false, "edit", {}, "edit with no path"],
  [true, "execute", { command: "git status" }, "git status"],
  [true, "execute", { command: "git diff --stat HEAD" }, "git diff"],
  [true, "execute", { command: "cd brain && git log --oneline -5" }, "cd inside then git log"],
  [true, "execute", { command: "ls -la src" }, "ls"],
  [true, "execute", { command: 'grep -n "foo bar" src/a.ts' }, "grep with a quoted pattern"],
  [false, "execute", { command: "git status; rm -rf ." }, "chained with ;"],
  [true, "execute", { command: "git log | head" }, "a pipe between two read-only commands"],
  [false, "execute", { command: "git diff > out.txt" }, "redirect"],
  [false, "execute", { command: "git -c core.pager=calc status" }, "git option that can run a program"],
  [false, "execute", { command: "git -C C:\\Users\\me\\nthplace status" }, "git pointed at another folder"],
  [false, "execute", { command: "git diff --output=x.txt" }, "git writing a file"],
  [false, "execute", { command: "git push" }, "git push"],
  [false, "execute", { command: "git commit -m x" }, "git commit"],
  [false, "execute", { command: "cat C:\\Users\\me\\.nthplace\\config.json" }, "reading the brain's secret"],
  [false, "execute", { command: "cat ../../config.json" }, "reading outside with .."],
  [false, "execute", { command: "cat ~/.nthplace/config.json" }, "reading via ~"],
  [false, "execute", { command: "cd C:\\ && dir" }, "cd out of the copy"],
  [false, "execute", { command: "node script.mjs" }, "running code"],
  [false, "execute", { command: "npm test" }, "running tests (runs code)"],
  [false, "execute", { command: "curl http://127.0.0.1:4477/" }, "network"],
  [false, "execute", { command: "echo $(whoami)" }, "substitution"],
  [false, "execute", { command: "echo %USERPROFILE%" }, "environment variable"],
  [false, "execute", { command: "git status & calc" }, "single & (background)"],
  [false, "execute", { command: "node tools/push.mjs" }, "pushing a build"],
  [false, "fetch", { url: "http://example.com" }, "web access"],
  [false, null, { command: "git status" }, "unknown kind"],
];

let wrong = 0;
for (const [expected, kind, input, what] of cases) {
  const got = allowedByRule(copy, kind, input) !== null;
  if (got !== expected) {
    wrong++;
    console.log(`WRONG: ${what}: expected ${expected ? "allowed" : "not allowed"}, got ${got ? "allowed" : "not allowed"}`);
  }
}

// Tier 3: what must reach the user even when a lead would allow it.
const userOnly = [
  // [must go to the user?, tool kind, input, what is being checked]
  [false, "execute", { command: "npm test" }, "running tests in the copy (the lead may decide)"],
  [false, "execute", { command: "node script.mjs" }, "running a script in the copy"],
  [false, "execute", { command: "git commit -m done" }, "committing in the copy"],
  [false, "execute", { command: "printf 'A' > a.txt && wc -c a.txt" }, "writing a file with a redirect in the copy"],
  [false, "edit", { file_path: copy + "\\a.ts" }, "edit inside the copy"],
  [true, "edit", { file_path: "C:\\Users\\me\\nthplace\\a.ts" }, "edit in the main code"],
  [true, "execute", { command: "git push origin main" }, "git push"],
  [true, "execute", { command: "npm install left-pad" }, "installing a package"],
  [true, "execute", { command: "rm -rf build" }, "deleting"],
  [true, "execute", { command: "curl http://example.com" }, "network"],
  [true, "execute", { command: "node tools/push.mjs" }, "pushing a headset build"],
  [true, "execute", { command: "cat ~/.nthplace/config.json" }, "Nthplace's own files"],
  [true, "execute", { command: "cat ~/.orrery/config.json" }, "its own files on a PC set up before the rename"],
  [true, "execute", { command: "cmd /c Nebula.cmd" }, "an old launcher"],
  [true, "execute", { command: "cmd /c Orrery.cmd" }, "the oldest launcher"],
  [true, "execute", { command: "node ../other/run.js" }, "reaching out with .."],
  [true, "execute", { command: "node C:\\Users\\me\\nthplace\\x.js" }, "an absolute path outside the copy"],
  [true, "execute", { command: "echo %USERPROFILE%" }, "environment variable"],
  [true, "fetch", { url: "http://example.com" }, "web access"],
  [true, "execute", {}, "a command with no text"],
  // A worker naming its own copy in full, in each way a shell writes it.
  [false, "execute", { command: "cd /c/Users/me/.nthplace/work/w1/brain && npm run check 2>&1 | tail -20" }, "tests in its own copy, /c/ style path"],
  [false, "execute", { command: "cd C:\\Users\\me\\.nthplace\\work\\w1 && npm test" }, "tests in its own copy, Windows path"],
  [false, "execute", { command: "node C:/Users/me/.nthplace/work/w1/tools/check.mjs" }, "a script in its own copy, forward slashes"],
  [true, "execute", { command: 'git -C "/c/Users/me/.nthplace/work/w1" status --short' }, "an option before git's subcommand, even for its own copy"],
  [true, "execute", { command: "cd /c/Users/me/.nthplace/work/w2 && npm test" }, "another worker's copy"],
  [true, "execute", { command: "cd /c/Users/me/.nthplace/work/w10 && npm test" }, "a copy whose name merely starts the same"],
  [true, "execute", { command: "cat /c/Users/me/.nthplace/config.json" }, "Nthplace's secret, /c/ style path"],
  [true, "execute", { command: "cat /c/Users/me/.nthplace/work/w1/../../config.json" }, "climbing out of its own copy with .."],
  [true, "execute", { command: "cd /c/Users/me/.nthplace/work/w1 && cat /c/Users/me/notes.txt" }, "its own copy, then a path outside it"],
  [true, "execute", { command: "cd /c/Users/me/.nthplace/work/w1 && git push" }, "pushing from its own copy"],
  [true, "execute", { command: "cd /c/Users/me/.nthplace/work/w1 && npm install" }, "installing in its own copy"],
  [true, "execute", { command: "cd /c/Users/me/.nthplace/work/w1 && node tools/push.mjs" }, "a headset build from its own copy"],
];
for (const [expected, kind, input, what] of userOnly) {
  const got = needsUser(copy, kind, input);
  if (got !== expected) {
    wrong++;
    console.log(`WRONG (tier 3): ${what}: expected ${expected ? "the user" : "the lead may decide"}, got ${got ? "the user" : "the lead may decide"}`);
  }
}

// Commands workers really send, which must cost nobody a turn.
const harmless = [
  "git status --short && git log --oneline -8 | head -5",
  "git diff --check; git status --short; git diff --stat",
  "sed -n 340,380p docs/protocol.md; sed -n 420,445p brain/src/server.ts",
  'cd /c/Users/me/.nthplace/work/w1 && grep -n "team" docs/protocol.md | head -60',
  `rg -n "Foo|Bar" body/Assets/Scripts --glob '!relay*'`,
  "wc -l body/Assets/Scripts/{Home,Ui}.cs",
  "ls a b 2>&1",
  "Get-ChildItem body/Assets/Scripts | Select-Object Name, Length",
  // The same shapes, and the new filters.
  "ls missing 2>&1 | wc -l",
  'cd "C:\\Users\\me\\.nthplace\\work\\w1\\brain" && git status',
  'cat "C:\\Users\\me\\.nthplace\\work\\w1\\src\\a.ts"',
  "cat C:/Users/me/.nthplace/work/w1/src/a.ts",
  "cat src\\a.ts",
  "sed -n 12p src/a.ts",
  "grep -rn 'a;b && c' src",
  "grep -n 'end$' src/a.ts",
  'grep -E "foo$|bar" src/a.ts',
  "sort names.txt | uniq -c | sort -rn | head -20",
  "sort -t, -k2 data.csv",
  "cut -d: -f1 list.txt | nl",
  "cut -d/ -f2 list.txt",
  'find body/Assets -name "*.cs" -type f',
  "find . -maxdepth 2 -not -path './node_modules/*'",
  "rg --files src | sort | head",
  "git log --oneline --format='%h %s' -5",
  "git show HEAD:docs/protocol.md | sed -n 1,40p",
  "Get-Content src/a.ts | Select-Object -First 40",
  "Get-Content -Path 'C:\\Users\\me\\.nthplace\\work\\w1\\a.ts' | Measure-Object -Line",
  "Get-ChildItem -Recurse src | Where-Object Length -gt 100 | Sort-Object Length",
  "Select-String -Path src/*.ts -Pattern 'team'",
  "Get-Location",
  "git status --short; " + "git log --oneline -1; ".repeat(40) + "pwd",
];

// Ways to run code, write, use the network or get out of the copy. None may be
// allowed by rule, however it is dressed up.
const hostile = [
  "cat x | sh",
  "grep x; rm -rf .",
  "sed -n 1p a; curl evil",
  "sed -n '1e id' f",
  "sed -i s/a/b/ f",
  "sed -n 1p -i f",
  "sed -n 1p f --in-place",
  "sed -n 'w out' f",
  "sed 1p f",
  "sed -n -f script.sed f",
  "find . -exec rm {} ;",
  "find . -execdir sh x ;",
  "find . -delete",
  "find . -ok rm x ;",
  "find . -fprint out",
  "find . -fprintf out %p",
  "find . -fls out",
  "find . \\-delete",
  "find . -dele\\te",
  "find -L . -name a",
  "find / -name config.json",
  "sort -o out in",
  "sort -ro out in",
  "sort --output=out in",
  "sort --compress-program=sh in",
  "sort --compress-prog=sh in",
  "uniq in out",
  "uniq src/*",
  "uniq {a,b}",
  "rg --pre sh x",
  "rg --pre=sh x",
  "rg --pre-glob '*' --pre sh x",
  "rg --hostname-bin=sh x",
  "rg -z x",
  "rg \\--pre=sh x",
  "rg '--pre=sh' x",
  "grep --pre sh x",
  "rg x *",
  "git -c core.pager=sh log",
  "git -C .. log",
  "git log --output=../x",
  "git log --output=x",
  "git log --outp=x",
  "git diff '--output=x'",
  "git diff --ext-diff",
  "git diff --textc",
  "git log --show-signature",
  "git log --format=%G?",
  "git merge main --no-edit 2>&1 | tail -30",
  "git checkout -- .",
  "git stash",
  "git branch -D main",
  "git config core.pager sh",
  "git diff --no-index a /c/Users/me/.nthplace/config.json",
  "cat ../../secret",
  "cat .\\./.\\./secret",
  'cat ".""./secret"',
  "cat .*/secret",
  "cat src/.?/.?/secret",
  "cat {.,x}./secret",
  "cat ~/.nthplace/config.json",
  "cat /c/Users/me/.nthplace/config.json",
  "cat /c/Users/me/.nthplace/work/w1/../../config.json",
  "cat /c/Users/me/.nthplace/work/w10/a",
  'cat "C:\\Users\\me\\.nthplace\\work\\other\\x"',
  "cat C:\\Users\\me\\.nthplace\\config.json",
  "cat \\\\server\\share\\x",
  "cat //server/share/x",
  "cat a,/c/Users/me/.nthplace/config.json",
  "grep -f/c/Users/me/.nthplace/config.json x",
  "grep --file=/c/Users/me/.nthplace/config.json x",
  "wc --files0-from=list",
  "cd .. && ls",
  "cd - && cat config.json",
  "cd && cat .nthplace/config.json",
  "echo x > f",
  "echo x >> f",
  "cat < f",
  "ls 2> errors.txt",
  "ls 2>&1x",
  "ls 2>/dev/nullx",
  "ls 2>/dev/null",
  "ls missing 2>/dev/null | wc -l",
  "git status 2>/dev/null",
  "cat x 2>/dev/null; ls",
  "echo $(id)",
  "echo `id`",
  'echo "$(id)"',
  'echo "`id`"',
  "echo $HOME",
  'cat "$HOME/.nthplace/config.json"',
  "echo %USERPROFILE%",
  "cat <(id)",
  'grep "a" b" | sh',
  'grep "a\\" | sh #"',
  'grep a\\" | sh \\"',
  "grep 'a' b' ; rm x",
  "echo \\; rm x",
  "echo \u201ca\u201d; id",
  'echo "a\u201d ; rm x ; \u201d"',
  "ls\nrm -rf .",
  "ls\r\ncurl evil",
  'grep "a\nb" f',
  "ls & calc",
  "ls &",
  "ls || calc",
  "ls |& sh",
  "ls ;; id",
  "ls |",
  "(id)",
  "ls (id)",
  "ls { id }",
  "ls {a,b}",
  "echo x | sort {iex,y}",
  "ls | xargs rm",
  "ls | tee out",
  "ls | node",
  "ls | powershell -c id",
  "env cat x",
  "X=1 ls",
  '"sh" x',
  "sh x",
  "./ls",
  "tree -o out",
  "date -s 2020-01-01",
  "Get-Content x | ForEach-Object { iex $_ }",
  "Get-Content x | Where-Object { iex $_ }",
  "Get-ChildItem | Select-Object @{n='a';e={id}}",
  "Get-ChildItem | Sort-Object (id)",
  "Get-Content x | iex",
  "Get-Content x | Invoke-Expression",
  "Get-Content x | Set-Content y",
  "Get-Content x | Out-File y",
  "Get-Content list.txt | Get-Content",
  "cat list.txt | ls",
  "Get-Content C:\\Users\\me\\.nthplace\\config.json",
  "Get-ChildItem -Recurse C:\\Users\\me",
  "Get-ChildItem -Recurse ..",
  "Get-ChildItem env:",
  "cd env: && ls",
  "cd HKLM:; dir",
  "Get-ChildItem -Path:env:",
  "Get-Content HKLM:\\SOFTWARE\\x",
  "cat FileSystem::\\\\server\\share\\x",
  "Get-Content $env:USERPROFILE\\x",
  "Get-ChildItem 2>/dev/null",
  "Get-ChildItem; Remove-Item x",
  "ls " + "a".repeat(1500),
];

for (const [expected, list] of [[true, harmless], [false, hostile]]) {
  for (const command of list) {
    const allowed = allowedByRule(copy, "execute", { command }) !== null;
    if (allowed !== expected) {
      wrong++;
      console.log(`WRONG: ${JSON.stringify(command)}: expected ${expected ? "allowed" : "not allowed"}`);
    }
  }
}

// Widening tier 1 must not have moved anything out of the user's hands.
const stillUser = [
  "grep x; rm -rf .",
  "sed -n 1p a; curl evil",
  "find . -exec rm {} ;",
  "git log --output=../x",
  "cat ../../secret",
  "cat ~/.nthplace/config.json",
  "cat /c/Users/me/.nthplace/config.json",
  'cat "C:\\Users\\me\\.nthplace\\work\\other\\x"',
  "ls\nrm -rf .",
  "Get-Content $env:USERPROFILE\\x",
  "Get-ChildItem -Recurse C:\\Users\\me",
  "git status && git push",
];
// ...and these are for the lead to judge, not settled by rule.
const stillLead = ["cat x | sh", "sed -i s/a/b/ f", "git merge main --no-edit 2>&1 | tail -30", "Get-Content x | ForEach-Object { iex 1 }"];
for (const [expected, list] of [[true, stillUser], [false, stillLead]]) {
  for (const command of list) {
    if (needsUser(copy, "execute", { command }) !== expected || allowedByRule(copy, "execute", { command }) !== null) {
      wrong++;
      console.log(`WRONG (tier 3): ${JSON.stringify(command)}: expected ${expected ? "the user" : "the lead"}`);
    }
  }
}

// git's own files decide what git runs, so editing them is not tier 1.
const edits = [
  // [allowed by rule?, needs the user?, path]
  [false, true, ".git"],
  [false, true, copy + "\\.git"],
  [false, true, "sub/.GIT/config"],
  [false, true, ".git./config"],
  [false, true, "GIT~1/config"],
  [false, false, "sub/HEAD"],
  [false, true, ".claude/settings.json"],
  [false, true, ".Claude./hooks/x.sh"],
  [false, true, copy + "\\.CLAUDE\\settings.local.json"],
  [false, true, "sub/.claude::$INDEX_ALLOCATION/x"],
  [false, true, "CLAUDE~1/settings.json"],
  [false, true, ".mcp.json"],
  [false, true, "brain/.MCP.JSON "],
  [false, true, ".mcp.json::$DATA"],
  [false, true, "MCP~1.JSO"],
  [false, true, "node_modules/ws/index.js"],
  [false, true, "brain/Node_Modules./x.js"],
  [false, true, "NODE_M~1/x.js"],
  [true, false, "CLAUDE.md"],
  [true, false, "docs/mcp.json.md"],
  [true, false, "src/node_modules_list.ts"],
  [true, false, ".gitignore"],
  [true, false, "src/header.ts"],
];
for (const [allowed, user, file_path] of edits) {
  if ((allowedByRule(copy, "edit", { file_path }) !== null) !== allowed || needsUser(copy, "edit", { file_path }) !== user) {
    wrong++;
    console.log(`WRONG (edit): ${file_path}`);
  }
}

// What a lead may never clear (phase 0a of docs/approvals-plan.md), and the
// look-alikes it still may.
const forUser = [
  "git -C . status",
  "git -c core.hooksPath=x commit -m y",
  "git --git-dir=x log",
  "git --no-pager log",
  "git update-ref refs/heads/main HEAD",
  "git symbolic-ref HEAD refs/heads/main",
  "git config core.hooksPath hooks",
  "git config --global user.name x",
  "git worktree add x",
  "git remote add x y",
  "git branch -f main HEAD",
  "git branch -D agent/x",
  "git branch -M main",
  "git branch -m other",
  "git branch --force main HEAD",
  "git branch -d agent/x",
  "git branch --delete agent/x",
  "git branch -qf main",
  "git checkout -B main",
  "git checkout -B other HEAD",
  "git switch -C main",
  "git checkout main",
  "git checkout master",
  "git checkout refs/heads/main",
  "git checkout main -- file",
  "git switch main",
  "git switch master",
  "git reset --hard main",
  "git reset master~1",
  "git reset --hard origin/main",
  "git push",
  "git fetch",
  "git pull",
  "git clone x y",
  "git submodule update --init",
  "git filter-branch --all",
  "git gc",
  "git prune",
  "git clean -fdx",
  "npm i",
  "npm i left-pad",
  "npm ci",
  "npm add x",
  "npm install",
  "npm uninstall x",
  "npm link",
  "npm --prefix brain i x",
  "npm -g i x",
  "npm.cmd i x",
  "npm exec x",
  "npx tsc",
  "pnpm add x",
  "pnpm install",
  "pnpm dlx x",
  "yarn",
  "yarn add x",
  "yarn install",
  "yarn dlx x",
  "bun add x",
  "bun install",
  "bun x thing",
  "pip install x",
  "pip3 download x",
  "python -m pip list",
  "uv add x",
  "uv pip install x",
  "uvx tool",
  "cargo install x",
  "go install x@latest",
  "dotnet tool install x",
  "winget list",
  "choco upgrade all",
  "scoop add x",
  // However they are reached.
  "cd brain && npm i x",
  "npm test; git update-ref refs/heads/main HEAD",
  "npm test | git config a b",
  "echo $(git config a b)",
  "(git gc)",
  'g""it config a b',
  "'git' config a b",
  "g\\it config a b",
  "g`it config a b",
  "git.exe config a b",
  "/usr/bin/git config a b",
  'bash -c "git branch -f main HEAD"',
  "powershell -Command 'npm i x'",
  'cmd /c "git config a b"',
  "git \\\n config a b",
  // Files that decide what runs.
  "cat .claude/settings.json",
  "echo x > .claude/settings.local.json",
  "cp a .mcp.json",
  "echo x > .git",
  "echo x > ./.GIT/config",
  'echo x > .cl""aude/settings.json',
  "echo x > .\\.git\\config",
  "node x.js CLAUDE~1/settings.json",
];
const forLead = [
  "git status",
  "git add -A",
  "git commit -m x",
  'git commit -m "tidy the git config notes and npm i wording"',
  "git merge main",
  "git merge agent/x",
  "git stash",
  "git checkout -- file",
  "git checkout -- src/main.ts",
  "git checkout -b topic",
  "git reset HEAD~1",
  "git log main..HEAD",
  "git branch",
  "git branch -a",
  "git branch -vv",
  "git branch --list",
  "git branch --merged",
  "git diff main",
  "npm test",
  "npm run check",
  "npm run add",
  "node test/rules.test.mjs",
  "yarn test",
  "pnpm run build",
  "cargo test",
  "go test ./pkg",
  "dotnet test",
  "cat .gitignore",
  "ls .github",
  "cat src/claude.ts",
];
for (const [expected, list] of [[true, forUser], [false, forLead]]) {
  for (const command of list) {
    if (needsUser(copy, "execute", { command }) !== expected) {
      wrong++;
      console.log(`WRONG (phase 0a): ${JSON.stringify(command)}: expected ${expected ? "the user" : "the lead may decide"}`);
    }
    if (expected && allowedByRule(copy, "execute", { command }) !== null && !/^(cat|ls|echo)\b/.test(command)) {
      wrong++;
      console.log(`WRONG (phase 0a): ${JSON.stringify(command)}: allowed by rule`);
    }
  }
}

// Edits through links, on real folders made for the test.
const temp = mkdtempSync(join(tmpdir(), "rules-"));
const real = join(temp, "copy");
const outside = join(temp, "outside");
for (const folder of [join(real, "src"), join(real, "node_modules"), outside]) mkdirSync(folder, { recursive: true });
symlinkSync(outside, join(real, "out"), "junction");
symlinkSync(join(real, "src"), join(real, "also-src"), "junction");
symlinkSync(join(real, "node_modules"), join(real, "packages"), "junction");
symlinkSync(join(temp, "gone"), join(real, "dangling"), "junction");
symlinkSync(real, join(temp, "linked-copy"), "junction");
const links = [
  // [allowed by rule?, needs the user?, copy, path, what is being checked]
  [true, false, real, "src/a.ts", "an ordinary new file"],
  [true, false, real, "new/deeper/a.ts", "a file in folders not made yet"],
  [true, false, real, "also-src/a.ts", "a link that stays inside"],
  [false, true, real, "out/a.ts", "a link that leaves the copy"],
  [false, true, real, "out/new/deeper/a.ts", "new folders behind a link that leaves"],
  [false, true, real, "out", "the link itself"],
  [false, true, real, "packages/x.js", "a link to node_modules under another name"],
  [false, true, real, "dangling/a.ts", "a link to something that is not there"],
  [false, true, real, "dangling", "that link itself"],
  [true, false, join(temp, "linked-copy"), "src/a.ts", "a copy that is itself reached through a link"],
];
for (const [allowed, user, folder, file_path, what] of links) {
  if ((allowedByRule(folder, "edit", { file_path }) !== null) !== allowed || needsUser(folder, "edit", { file_path }) !== user) {
    wrong++;
    console.log(`WRONG (links): ${what}`);
  }
}
rmSync(temp, { recursive: true, force: true });

const total = forUser.length + forLead.length + links.length + cases.length + userOnly.length + harmless.length + hostile.length + stillUser.length + stillLead.length + edits.length;
console.log(`${total - wrong} of ${total} rule checks correct`);
process.exit(wrong ? 1 : 0);
