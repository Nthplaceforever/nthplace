import { projectsFolderProblem } from "./newproject.ts";
import type { Setting, TextSetting } from "./protocol.ts";

// The settings every viewer shares, so a change made on the dashboard shows up
// in the headset straight away. Most are a number with a range. Viewers draw
// their controls from this list, so adding a row here is enough for it to appear
// on the dashboard; the headset also needs code that acts on the new key.
//
// Things that belong to one device (Void or Desk, sharpness, the paired PC)
// are not here: the headset keeps those itself.
type Definition = Omit<Setting, "value"> & { fallback: number };

const DEFINITIONS: Definition[] = [
  { key: "distance", group: "Layout", label: "Distance to the agents", unit: "m", min: 0.8, max: 2.5, step: 0.05, fallback: 1.3 },
  { key: "height", group: "Layout", label: "Height of the terminals", unit: "m", min: 0.6, max: 1.6, step: 0.05, fallback: 1.05 },
  { key: "spread", group: "Layout", label: "Spread between agents", unit: "°", min: 20, max: 50, step: 1, fallback: 32 },
  { key: "terminalSize", group: "Terminals", label: "Terminal size", unit: "%", min: 70, max: 160, step: 5, fallback: 100 },
  { key: "selectedSize", group: "Terminals", label: "Size of the selected terminal", unit: "%", min: 100, max: 160, step: 5, fallback: 125 },
  { key: "hoverAngle", group: "Selection", label: "How close you must look to highlight", unit: "°", min: 6, max: 25, step: 1, fallback: 13 },
  { key: "volume", group: "Sound", label: "Volume", unit: "%", min: 0, max: 100, step: 5, fallback: 100 },
];

// Settings that are words rather than numbers. Empty means "not set". Each is
// checked before it is kept.
type TextDefinition = Omit<TextSetting, "value"> & { problem: (value: string) => string | null };

const TEXT_DEFINITIONS: TextDefinition[] = [
  // The check is called, not copied here: newproject.ts and store.ts load each other through this file.
  { key: "projectsFolder", group: "Projects", label: "Folder for new projects", hint: "empty: where most of your projects are", problem: (value) => projectsFolderProblem(value) },
];

export type SettingValues = Record<string, number | string>;

export function isTextSetting(key: unknown): boolean {
  return TEXT_DEFINITIONS.some((d) => d.key === key);
}

export function textSetting(values: SettingValues, key: string): string {
  const value = values[key];
  return typeof value === "string" ? value : "";
}

// Keeps a value inside its range and on its step.
function fit(d: Definition, value: number): number {
  const clamped = Math.min(d.max, Math.max(d.min, value));
  const stepped = d.min + Math.round((clamped - d.min) / d.step) * d.step;
  return Math.min(d.max, Number(stepped.toFixed(4)));
}

// Turns whatever was saved into a full, valid set of values.
export function cleanSettings(saved: unknown): SettingValues {
  const from = saved && typeof saved === "object" ? (saved as Record<string, unknown>) : {};
  const values: SettingValues = {};
  for (const d of DEFINITIONS) {
    const v = from[d.key];
    values[d.key] = typeof v === "number" && Number.isFinite(v) ? fit(d, v) : d.fallback;
  }
  for (const d of TEXT_DEFINITIONS) {
    const v = from[d.key];
    values[d.key] = typeof v === "string" && v && !d.problem(v) ? v : "";
  }
  return values;
}

export function listSettings(values: SettingValues): Setting[] {
  return DEFINITIONS.map(({ fallback, ...rest }) => {
    const value = values[rest.key];
    return { ...rest, value: typeof value === "number" ? value : fallback };
  });
}

export function listTextSettings(values: SettingValues): TextSetting[] {
  return TEXT_DEFINITIONS.map(({ problem, ...rest }) => ({ ...rest, value: textSetting(values, rest.key) }));
}

// Returns true if the value changed. Throws a readable error for a bad request.
export function setSetting(values: SettingValues, key: unknown, value: unknown): boolean {
  const words = TEXT_DEFINITIONS.find((x) => x.key === key);
  if (words) {
    if (typeof value !== "string") throw new Error(`${words.key} needs text`);
    const next = value.trim();
    const bad = next ? words.problem(next) : null;
    if (bad) throw new Error(bad);
    if (textSetting(values, words.key) === next) return false;
    values[words.key] = next;
    return true;
  }
  const d = DEFINITIONS.find((x) => x.key === key);
  if (!d) throw new Error(`no setting named ${String(key)}`);
  if (typeof value !== "number" || !Number.isFinite(value)) throw new Error(`${d.key} needs a number`);
  const next = fit(d, value);
  if (values[d.key] === next) return false;
  values[d.key] = next;
  return true;
}

// The sliders only: where projects go is not a matter of taste to be reset.
export function resetSettings(values: SettingValues): void {
  for (const d of DEFINITIONS) values[d.key] = d.fallback;
}
