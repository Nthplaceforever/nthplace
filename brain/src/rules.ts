import { lstatSync, realpathSync } from "node:fs";
import { basename, dirname, isAbsolute, join, resolve, sep } from "node:path";

// Tier 1: requests that are allowed by rule, with nobody asked.
//
// These apply only to an agent working in its own copy of a repository. The
// test for every rule is: can this, at worst, damage anything outside that
// copy, run code, or reach the network? If it can, it is not here, and the
// request goes on to the lead agent or to the user.
//
//   - Changing a file inside the agent's own copy, following any links, and
//     not one of the files that decide what runs (PROTECTED).
//   - Commands that only read, from a short fixed list, alone or joined with
//     "&&", ";" or "|", with no paths that leave the copy.
//
// A command may be run by bash or by PowerShell, and the request does not say
// which, so everything here has to be harmless under both. Anything the two
// might read differently is refused.
//
// Keep this list short and boring. Running a script, a test, a build or an
// installer is never tier 1: those run code.

const PLAIN = new Set(["ls", "dir", "pwd", "cat", "type", "head", "tail", "wc", "grep", "rg", "findstr", "tree", "which", "where", "date", "echo", "sort", "uniq", "cut", "nl", "find", "sed"]);
const POWERSHELL = new Set(["get-childitem", "get-content", "select-object", "select-string", "measure-object", "sort-object", "where-object", "get-location"]);
const GIT_READ_ONLY = new Set(["status", "diff", "log", "show", "rev-parse", "ls-files", "blame", "describe", "shortlog"]);
// git options that write a file or run a program. git accepts a long option cut
// short, so the beginnings of these are refused too.
const GIT_REFUSED = ["--output", "--ext-diff", "--textconv", "--show-signature", "--help"];
// Commands whose arguments PowerShell may read as provider paths ("env:",
// "HKLM:", "FileSystem::\\server\share").
const PROVIDER_PATHS = new Set(["cd", "ls", "dir", "cat", "type", "tree", ...POWERSHELL]);
// A {a,b} list is a script block to PowerShell, so it is taken only for
// commands that are not also short names of PowerShell commands.
const BRACE_LISTS = new Set(["wc", "head", "tail", "grep", "nl"]);
const FIND_TESTS = new Set(["-name", "-iname", "-path", "-ipath", "-regex", "-iregex", "-type", "-maxdepth", "-mindepth", "-size", "-mtime", "-mmin", "-newer", "-empty", "-prune", "-print", "-print0", "-not", "-a", "-o", "-and", "-or"]);
const SORT_OPTION = /^(-(?=.)[bcCdfghiMmnRrsuVz]*(k[0-9.,bdfghiMnRrV]*|t.?)?|--(reverse|unique|numeric-sort|human-numeric-sort|version-sort|ignore-case|key=[0-9.,bdfghiMnRrV]+|field-separator=.))$/;
const UNIQ_OPTION = /^(-[cdiu]+|-[fsw][0-9]+|--(count|repeated|unique|ignore-case))$/;
const SIMPLE_LIST = /^\{[A-Za-z0-9_.-]+(,[A-Za-z0-9_.-]+)+\}/;
// Given something through a pipe, PowerShell may take it as the path to read.
const NOT_PIPED_INTO = new Set(["ls", "dir", "get-childitem", "get-content"]);
// The only redirect taken: errors to the same place as output. "2>/dev/null"
// is not, because to PowerShell it is a file outside the copy.
const HARMLESS_REDIRECT = /^2>&1(?=$|[ \t;|]|&&)/;
const LONGEST = 1500;

function inside(folder: string, target: string): boolean {
  const base = resolve(folder).toLowerCase();
  const path = resolve(folder, target).toLowerCase();
  return path === base || path.startsWith(base + sep);
}

// Parts of a path no rule or lead may change: git's own files and Claude Code's
// settings and tool servers decide what runs, and node_modules is a link into
// the main project.
const PROTECTED = new Set([".git", ".claude", ".mcp.json", "node_modules"]);
// A Windows short name ("GIT~1", "NODE_M~1") can stand for any of them.
const SHORT_NAME = /^[^.]{1,8}~\d+(\.[^.]{0,3})?$/;

function isProtected(path: string): boolean {
  return path.split(/[\\/]/).some((part) => {
    // Windows ignores case and trailing dots and spaces; ":" names a stream.
    const name = part.replace(/:.*$/, "").replace(/[. ]+$/, "").toLowerCase();
    return PROTECTED.has(name) || SHORT_NAME.test(name);
  });
}

// Where a path really leads: the nearest part of it that exists with its links
// followed, then the rest. Null if that cannot be told, as with a link to
// something that is not there.
function realPath(path: string): string | null {
  try {
    return realpathSync.native(path);
  } catch {
    try {
      lstatSync(path);
      return null; // it is there, but where it leads is not
    } catch (e) {
      const code = (e as { code?: string }).code;
      if (code !== "ENOENT" && code !== "ENOTDIR") return null;
    }
    const parent = dirname(path);
    if (parent === path) return path;
    const real = realPath(parent);
    return real === null ? null : join(real, basename(path));
  }
}

// May this file in the copy be changed as an ordinary change?
function ordinaryFile(folder: string, target: string): boolean {
  // Judged as written first, so nothing outside the copy is even looked at.
  if (!inside(folder, target) || isProtected(resolve(folder, target).slice(resolve(folder).length))) return false;
  const home = realPath(resolve(folder));
  const real = realPath(resolve(folder, target));
  return home !== null && real !== null && inside(home, real) && !isProtected(real.slice(home.length));
}

// A file called HEAD is what can turn a folder into a repository of its own,
// with its own settings, which a later "git status" there would obey.
function isRepositoryHead(target: string): boolean {
  return /(^|[\\/])head[. ]*(:[^\\/]*)?$/i.test(target);
}

type Word = {
  values: string[]; // what the shell would pass on: more than one for a {a,b} list
  quoted: boolean; // some of it was in quotes
  bare: boolean; // holds a backslash outside quotes, which bash would remove
  glob: boolean; // holds * ? or [ outside quotes
  list: boolean; // holds a {a,b} list
};
type Segment = { words: Word[]; piped: boolean }; // piped: reads what the one before wrote

// Splits a command into the commands joined by "&&", ";" and "|", and those
// into words, reading quotes as the shell does. Null for anything that could do
// more than that: redirects, substitution, variables, "&", groups, comments.
function parse(command: string): Segment[] | null {
  // Plain characters on one line only: PowerShell takes curly quotes and long
  // dashes for the real ones. Backticks, "<" and %VAR% are refused even quoted.
  if (/[^\x20-\x7e\t]|[`<]|%[A-Za-z_][A-Za-z0-9_()]*%/.test(command)) return null;

  const segments: Segment[] = [];
  let segment: Word[] = [];
  let piped = false;
  let word: Word | null = null;
  const current = (): Word => (word ??= { values: [""], quoted: false, bare: false, glob: false, list: false });
  const add = (text: string) => {
    const w = current();
    w.values = w.values.map((value) => value + text);
  };
  const endWord = () => {
    if (word) segment.push(word);
    word = null;
  };
  const endSegment = (): boolean => {
    endWord();
    if (!segment.length) return false;
    segments.push({ words: segment, piped });
    segment = [];
    return true;
  };

  for (let i = 0; i < command.length; i++) {
    const c = command[i]!;
    if (!word && c === "2" && HARMLESS_REDIRECT.test(command.slice(i))) {
      i += "2>&1".length - 1;
    } else if (c === " " || c === "\t") endWord();
    else if (c === ";" || c === "|" || (c === "&" && command[i + 1] === "&")) {
      if (!endSegment()) return null;
      piped = c === "|";
      if (c === "&") i++;
    } else if (c === "'" || c === '"') {
      current().quoted = true;
      let text = "";
      let end = i + 1;
      for (; end < command.length && command[end] !== c; end++) {
        const q = command[end]!;
        const next = command[end + 1] ?? "";
        if (q === ">") return null;
        text += q;
        if (c !== '"') continue;
        // In double quotes a "$" is only text at the end of a pattern.
        if (q === "$" && !['"', "|", ")"].includes(next)) return null;
        // \" ends the string for PowerShell but not for bash.
        if (q === "\\" && next === '"') return null;
        if (q === "\\" && next === "\\") end++;
      }
      if (end >= command.length) return null; // the quote is never closed
      add(text);
      i = end;
    } else if (c === "{") {
      const list = SIMPLE_LIST.exec(command.slice(i))?.[0];
      if (!list) return null;
      const w = current();
      w.values = w.values.flatMap((value) => list.slice(1, -1).split(",").map((item) => value + item));
      if (w.values.length > 50) return null;
      w.list = true;
      i += list.length - 1;
    } else if ("&<>$(){}".includes(c) || (!word && (c === "#" || c === "@"))) return null;
    else if (c === "\\") {
      // Taken only as the separator in a Windows path, never to escape something.
      if (!/[A-Za-z0-9_.\\-]/.test(command[i + 1] ?? "")) return null;
      current().bare = true;
      add(c);
    } else {
      if ("*?[".includes(c)) {
        // A word beginning with a wildcard could turn into a file named like an option.
        if (!word) return null;
        current().glob = true;
      }
      add(c);
    }
  }
  return endSegment() ? segments : null;
}

// A word that could be a path must stay inside the copy. A comma makes a list
// of paths in PowerShell, so each part is judged.
function staysInside(folder: string, value: string): boolean {
  return value.split(",").every((part) => {
    const path = withoutOwnCopy(folder, part);
    if (path.includes("..") || path.startsWith("~")) return false;
    if (isAbsolute(path) || /^[A-Za-z]:/.test(path) || path.startsWith("/") || path.startsWith("\\")) return inside(folder, path);
    return true;
  });
}

function safeWord(folder: string, command: string, word: Word, value: string): boolean {
  // As bash would read it, with the backslashes gone.
  if (word.bare && value.replace(/\\/g, "").includes("..")) return false;
  // In bash ".*" also matches "..".
  if (word.glob && value.split(/[\\/]/).some((part) => part.startsWith(".") && /[*?[]/.test(part))) return false;
  if (value.startsWith("-")) {
    if (word.glob || word.bare) return false;
    if (PROVIDER_PATHS.has(command) && value.includes(":")) return false;
    if (command === "cut") return true; // none of its options names a file, and -d may be any character
    const equals = value.indexOf("=");
    const name = equals < 0 ? value : value.slice(0, equals);
    // A path stuck to an option ("-f/etc/x") would otherwise go unseen.
    if (value.includes("..") || value.includes("~") || /[\\/]/.test(name)) return false;
    if (command === "findstr" && value.includes(":")) return false;
    return equals < 0 || staysInside(folder, value.slice(equals + 1));
  }
  if (PROVIDER_PATHS.has(command) && withoutOwnCopy(folder, value).replace(/^[A-Za-z]:(?=[\\/])/, "").includes(":")) return false;
  return staysInside(folder, value);
}

function readOnlySegment(folder: string, segment: Segment): boolean {
  const [first, ...words] = segment.words;
  if (!first || first.quoted || first.bare || first.glob || first.list) return false;
  const name = first.values[0]!;
  const command = name.toLowerCase();
  if (words.some((w) => w.list) && !BRACE_LISTS.has(command)) return false;
  if (segment.piped && NOT_PIPED_INTO.has(command)) return false;
  if (!words.every((w) => w.values.every((value) => safeWord(folder, command, w, value)))) return false;
  const rest = words.flatMap((w) => w.values);
  const options = rest.filter((value) => value.startsWith("-"));

  if (name === "cd") return rest.length === 1 && !words[0]!.glob && rest[0] !== "" && !rest[0]!.startsWith("-") && inside(folder, withoutOwnCopy(folder, rest[0]!));
  if (name === "git") {
    // No options before the subcommand: -c and -C can run or redirect things.
    const sub = rest[0];
    if (!sub || !GIT_READ_ONLY.has(sub)) return false;
    if (rest.some((value) => value.includes("%G"))) return false; // checks signatures, which runs gpg
    return !options.some((value) => {
      const option = value.split("=")[0]!;
      return option === "-o" || GIT_REFUSED.some((bad) => option.startsWith(bad) || (option.length > 2 && bad.startsWith(option)));
    });
  }
  if (POWERSHELL.has(command)) return true;
  if (!PLAIN.has(command)) return false;
  switch (command) {
    case "sed": // only printing numbered lines: other scripts can write files and run commands
      return rest[0] === "-n" && /^\d+(,\d+)?p$/.test(rest[1] ?? "") && !rest.slice(2).some((value) => value.startsWith("-"));
    case "find": // anything else, such as -exec, -delete or -fprint, is refused
      return options.every((value) => FIND_TESTS.has(value) || /^-\d+[ckMG]?$/.test(value));
    case "sort": // -o writes a file and --compress-program runs one
      return options.every((value) => SORT_OPTION.test(value));
    case "uniq": // a second file name is written to
      return options.every((value) => UNIQ_OPTION.test(value)) && rest.length - options.length <= 1 && !words.some((w) => w.glob);
    case "rg": // these run other programs
      return !options.some((value) => /^(--pre|--hostname-bin|--search-zip)|^-[^-]*z/.test(value));
    case "grep":
      return !options.some((value) => value.startsWith("--pre"));
    case "wc": // would read whatever files are listed in a file
      return !options.some((value) => value.startsWith("--files"));
    case "tree": // -o and -R write files
      return !options.some((value) => /^-[^-]*[oR]|^--o/.test(value));
    case "date": // anything else can set the clock
      return rest.every((value) => value.startsWith("+") || value === "-u");
    default:
      return true;
  }
}

export function isReadOnlyCommand(folder: string, command: string): boolean {
  if (!command.trim() || command.length > LONGEST) return false;
  const segments = parse(command.trim());
  if (!segments) return false;
  // To PowerShell a script block, a sub-expression or a variable runs code.
  if (segments.some((segment) => POWERSHELL.has(segment.words[0]!.values[0]!.toLowerCase())) && /[{($]/.test(command)) return false;
  return segments.every((segment) => readOnlySegment(folder, segment));
}

// Tier 3: must this request go to the user, whatever a lead thinks? True for
// anything that is not a command or a file change, for changes outside the
// copy, and for commands that delete, install, push, use the network, touch
// Nthplace itself, or name a path outside the copy. When in doubt it is true.
//
// For commands this is a BLOCK LIST, AND IT CAN NEVER BE COMPLETE. A script, an
// alias, an encoded or assembled command, or simply the code a test runs can do
// any of these things without the words appearing here. It stops the plain forms
// from being cleared by a lead; it does not confine anything.
const USER_ONLY = /\b(push|publish|install|uninstall|rm|del|erase|rmdir|rd|format|shutdown|curl|wget|ssh|scp|ftp|winget|choco|pip|pip3|invoke-webrequest|invoke-restmethod|remove-item|start-process|reg|schtasks|netsh|taskkill|sudo|runas)\b/i;
const NTHPLACE_ITSELF = /\.nthplace|\.orrery|4477|push\.mjs|supervise\.mjs|(nthplace|nebula|orrery)\.cmd/i;

// The command with every mention of the worker's own copy replaced by ".".
// A worker's copy lives inside Nthplace's own folder (~/.nthplace/work/<name>), and
// its shell often writes paths as /c/Users/..., so without this a worker that
// names its own folder in full would always be sent to the user, even to run
// its tests. Only the copy itself is taken out: its neighbours, the rest of
// Nthplace's folder, and anything reached with ".." are still caught below.
function withoutOwnCopy(folder: string, command: string): string {
  const windows = resolve(folder);
  const forward = windows.replace(/\\/g, "/");
  const posix = forward.replace(/^([A-Za-z]):/, (_all, drive: string) => "/" + drive.toLowerCase());
  let out = command;
  for (const form of [windows, forward, posix]) {
    const escaped = form.replace(/[.*+?^${}()|[\]\\]/g, (character) => "\\" + character);
    // Only when the path ends there or goes on into the copy, never when it is
    // the start of a longer name such as ...\work\w10.
    out = out.replace(new RegExp(escaped + "(?=$|[\\\\/\\s\"';&|)])", "gi"), ".");
  }
  return out;
}

// A command that names a file of git's, or Claude Code's settings or tool servers.
const NAMES_PROTECTED = /(^|[^A-Za-z0-9_])\.(git|claude|mcp\.json)(?![A-Za-z0-9_-])|(^|[\\/\s"'=])(git|claude|mcp)~\d/i;

// git subcommands that move other branches, change the shared repository or its
// settings, reach the network, or throw work away.
const GIT_FOR_USER = new Set(["update-ref", "symbolic-ref", "config", "worktree", "remote", "push", "send-pack", "fetch", "fetch-pack", "pull", "clone", "ls-remote", "submodule", "filter-branch", "filter-repo", "gc", "prune", "clean"]);
const MAIN_BRANCH = /^((refs\/)?heads\/|(refs\/)?remotes\/[^/]+\/|origin\/)?(main|master)($|[~^@:])/i;

function gitForUser(args: string[]): boolean {
  const [sub, ...rest] = args;
  if (sub === undefined) return false;
  if (sub.startsWith("-")) return true; // -c, -C and the like change what git does, or where
  if (GIT_FOR_USER.has(sub)) return true;
  if (sub === "branch") {
    // Forcing, moving or deleting. git accepts a long option cut short.
    return rest.some((word) => /^-[A-Za-z]*[fdDmMC]/.test(word) || (word.length > 3 && ["--force", "--move", "--delete"].some((long) => long.startsWith(word))));
  }
  if (sub === "checkout" || sub === "switch" || sub === "reset") {
    // -B and -C move a branch that already exists.
    if (sub !== "reset" && rest.some((word) => /^(-[A-Za-z]*[BC]|--force-c)/.test(word))) return true;
    return rest.some((word) => MAIN_BRANCH.test(word));
  }
  return false;
}

// Package managers where anything at all is for the user...
const ALWAYS_INSTALLS = new Set(["npx", "pnpx", "bunx", "pip", "pip3", "pipx", "uv", "uvx", "winget", "choco", "scoop", "corepack", "nuget", "gem", "apt", "apt-get", "yum", "dnf", "pacman", "brew", "msiexec"]);
// ...and those where these subcommands are: the ones that add, remove or fetch.
const NODE_INSTALLS = ["i", "in", "ins", "inst", "insta", "instal", "install", "isnt", "isnta", "isntal", "isntall", "add", "ci", "ic", "it", "cit", "install-test", "install-ci-test", "clean-install", "uninstall", "unlink", "un", "remove", "rm", "r", "link", "ln", "update", "up", "upgrade", "udpate", "dedupe", "ddp", "exec", "x", "dlx", "create", "init", "global", "publish"];
const INSTALLS: Record<string, string[]> = {
  npm: NODE_INSTALLS,
  pnpm: NODE_INSTALLS,
  yarn: NODE_INSTALLS,
  bun: NODE_INSTALLS,
  deno: ["add", "install", "remove", "uninstall"],
  cargo: ["install", "uninstall", "add", "remove"],
  go: ["install", "get"],
  dotnet: ["tool", "add", "remove", "workload", "new"],
  composer: ["install", "require", "remove", "update", "global"],
  poetry: ["install", "add", "remove", "update"],
  conda: ["install", "create", "remove", "update"],
  mamba: ["install", "create", "remove", "update"],
};

function installForUser(program: string, args: string[]): boolean {
  if (ALWAYS_INSTALLS.has(program)) return true;
  if (!Object.hasOwn(INSTALLS, program)) return false;
  // "yarn" on its own installs.
  if (program === "yarn" && args.every((word) => word.startsWith("-"))) return true;
  for (const word of args) {
    // What follows is the name of a script and its own arguments.
    if (["run", "run-script", "test", "--"].includes(word)) return false;
    if (INSTALLS[program]!.includes(word.toLowerCase())) return true;
  }
  return false;
}

const SHELLS = new Set(["bash", "sh", "zsh", "cmd", "powershell", "pwsh", "wsl", "eval", "iex", "invoke-expression", "xargs"]);

// Roughly the commands in a command line, each as its words, with quotes taken
// off. Quoted text stays one word, so a commit message is not read as commands.
function roughCommands(command: string): string[][] {
  const commands: string[][] = [[]];
  let word: string | null = null;
  const endWord = () => {
    if (word !== null) commands[commands.length - 1]!.push(word);
    word = null;
  };
  for (let i = 0; i < command.length; i++) {
    const c = command[i]!;
    if (c === '"' || c === "'") {
      const close = command.indexOf(c, i + 1);
      const end = close < 0 ? command.length : close;
      word = (word ?? "") + command.slice(i + 1, end);
      i = end;
    } else if (/[;|&\r\n(){}`]/.test(c)) {
      endWord();
      commands.push([]);
    } else if (/[\s<>]/.test(c)) endWord();
    else word = (word ?? "") + c;
  }
  endWord();
  return commands;
}

// Does any command in this line change git beyond the copy's own work, or install?
function changesOrInstalls(command: string, depth = 0): boolean {
  const joined = command.replace(/[\\`^]\r?\n/g, " ");
  // Also as read with the shells' escape characters gone ("g`it", "n\pm").
  const readings = new Set([joined, joined.replace(/[`^]/g, ""), joined.replace(/\\(?=[A-Za-z-])/g, "")]);
  return [...readings].some((reading) =>
    roughCommands(reading).some((words) => {
      const programs = words.map((word) => word.split(/[\\/]/).pop()!.toLowerCase().replace(/\.(exe|cmd|bat|ps1)$/, ""));
      // A command handed to another shell as one piece of text.
      if (depth < 3 && programs.some((program) => SHELLS.has(program)) && words.some((word) => /\s/.test(word) && changesOrInstalls(word, depth + 1))) return true;
      return programs.some((program, i) => (program === "git" ? gitForUser(words.slice(i + 1)) : installForUser(program, words.slice(i + 1))));
    }),
  );
}

export function needsUser(folder: string, toolKind: string | null, rawInput: unknown): boolean {
  const input = (rawInput && typeof rawInput === "object" ? rawInput : {}) as Record<string, unknown>;
  const kind = (toolKind ?? "").toLowerCase();
  if (kind === "edit") {
    const path = input.file_path ?? input.path ?? input.notebook_path;
    return !(typeof path === "string" && path && ordinaryFile(folder, path));
  }
  if (kind !== "execute") return true;
  const command = input.command;
  if (typeof command !== "string" || !command.trim()) return true;
  if (USER_ONLY.test(command)) return true;
  // From here on, the worker's own copy counts as ".".
  const rest = withoutOwnCopy(folder, command);
  if (NTHPLACE_ITSELF.test(rest)) return true;
  // As written, and with the characters a shell would drop taken out.
  if ([rest, rest.replace(/["'`^]/g, ""), rest.replace(/["'`^\\]/g, "")].some((reading) => NAMES_PROTECTED.test(reading))) return true;
  if (changesOrInstalls(rest)) return true;
  if (/\.\.[\\/]|(^|[\s"'=])~|%[A-Za-z_]+%|\$[A-Za-z_{(]|\$env:/i.test(rest)) return true;
  // Every other absolute path it names must be inside the copy.
  for (const match of rest.matchAll(/[A-Za-z]:[\\/][^\s"'|;&<>]*/g)) if (!inside(folder, match[0])) return true;
  if (/(^|[\s"'=])\/[A-Za-z]/.test(rest)) return true; // a Unix-style absolute path
  return false;
}

// Why this request is allowed by rule, or null if it is not.
export function allowedByRule(folder: string, toolKind: string | null, rawInput: unknown): string | null {
  const input = (rawInput && typeof rawInput === "object" ? rawInput : {}) as Record<string, unknown>;
  const kind = (toolKind ?? "").toLowerCase();

  if (kind === "edit") {
    const path = input.file_path ?? input.path ?? input.notebook_path;
    if (typeof path === "string" && path && ordinaryFile(folder, path) && !isRepositoryHead(path)) return "a change inside its own copy";
    return null;
  }
  if (kind === "execute") {
    const command = input.command;
    if (typeof command === "string" && isReadOnlyCommand(folder, command)) return "a read-only command";
    return null;
  }
  return null;
}
