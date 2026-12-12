#!/usr/bin/env node
// WorldBox MCP server. Game tools are declared by the mod and passed through;
// this process adds the tools that must live outside the game (launching it, recording it).
import { Server } from "@modelcontextprotocol/sdk/server/index.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import {
  CallToolRequestSchema,
  ListResourcesRequestSchema,
  ListToolsRequestSchema,
  ReadResourceRequestSchema,
} from "@modelcontextprotocol/sdk/types.js";
import { execFile, spawn } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { callTool, GameNotRunning, isUp, manifest, type Manifest, type ToolInfo } from "./game.js";

const STEAM_APP_ID = "1206560";
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const recorder = process.env.WORLDBOX_MCP_RECORDER ?? path.join(root, "recorder", "wbrec");
const inputHelper = process.env.WORLDBOX_MCP_INPUT ?? path.join(root, "recorder", "wbinput");
const outDir = process.env.WORLDBOX_MCP_OUT ?? path.join(root, "out");
// The mod's tool list is cached so tools stay visible while the game is closed.
const cacheFile = path.join(os.homedir(), ".cache", "worldbox-mcp", "manifest.json");

const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

const localTools: ToolInfo[] = [
  {
    name: "launch_game",
    description: "Start WorldBox through Steam and wait until the mod answers and a world is loaded. Does nothing if it is already running.",
    inputSchema: { type: "object", properties: { timeout: { type: "number", description: "Seconds to wait (default 180)." } } },
  },
  {
    name: "record",
    description: "Record the game window with its sound to an MP4 for a fixed number of seconds. For smooth video the game must be the frontmost app.",
    inputSchema: {
      type: "object",
      properties: {
        seconds: { type: "number", description: "Length of the recording." },
        name: { type: "string", description: "File name without extension (default: a timestamp)." },
      },
      required: ["seconds"],
    },
  },
  {
    name: "record_start",
    description: "Start recording the game window with its sound. Returns once recording has really begun. Stop it with record_stop. For smooth video keep the game frontmost (focus_game).",
    inputSchema: {
      type: "object",
      properties: {
        name: { type: "string", description: "File name without extension (default: a timestamp)." },
        cursor: { type: "boolean", description: "Show the mouse cursor in the video (default false)." },
        max_seconds: { type: "number", description: "Safety limit; the recording stops by itself after this long (default 600)." },
      },
    },
  },
  {
    name: "record_stop",
    description: "Stop the recording started with record_start and return the finished MP4 file.",
    inputSchema: { type: "object", properties: { constant_fps: { type: "number", description: "Rewrite the video with evenly spaced frames at this rate (for example 60). Needs ffmpeg." } } },
  },
  {
    name: "focus_game",
    description: "Bring the WorldBox window to the front. Needed for smooth recording: in the background the game drops to about 18 frames per second.",
    inputSchema: { type: "object", properties: {} },
  },
  {
    name: "real_input",
    description: "Send real mouse and keyboard input to the game, for the things that only react to the real mouse: magnet, bowling_ball, finger_flick, Crabzilla and possessed units. The game is brought to the front and the real cursor moves, so nobody should be using the computer meanwhile. Positions are map tiles and must be on screen (set the camera first). Steps run in order. Recipes: magnet = power 'magnet' + [{\"drag\":[[x1,y1],[x2,y2]],\"seconds\":2}] (picks units up at the start, carries them, drops them at the end; a fast drag throws them). bowling_ball = power 'bowling_ball' + a drag: press where the ball starts and pull back like a slingshot; it rolls the opposite way. finger_flick = power 'finger_flick' + [{\"click\":[x,y]}] next to a unit. Crabzilla = use_power id=crabzilla, then keys w a s d walk, the mouse aims the claws, hold the left button for the beam. Possession = possess, then w a s d, mouse to aim, left button attacks, right button kicks. It is also the way to show the hand at work in a video: any ordinary power can be clicked into place (power + a move to the spot + a click there), and power 'inspect' + a click on a unit opens that unit's page (pause first so the unit stays put). In run_shot pass cursor=true so the pointer is in the video.",
    inputSchema: {
      type: "object",
      properties: {
        steps: { type: "array", items: { type: "object" }, description: "Each step is one of: {\"move\":[x,y],\"seconds\":0.5} glide the cursor to a tile; {\"click\":[x,y]} left click (add \"button\":\"right\" for right); {\"drag\":[[x,y],[x,y],...],\"seconds\":2} press at the first tile, pass through the rest, release; {\"press\":\"left\"} / {\"release\":\"left\"} hold or let go of a button; {\"key\":\"w\",\"seconds\":1} hold a key for a time; {\"key_down\":\"w\"} / {\"key_up\":\"w\"}; {\"wait\":0.5}. For the interface instead of the map: {\"click_ui\":\"id\"} and {\"move_ui\":\"id\"} aim at a button, tab or trait icon by its id from ui_elements (for example a power button on the toolbar, or a trait in an open editor); {\"click_px\":[px,py]} and {\"move_px\":[px,py]} aim at a pixel of the game picture. {\"scroll\":-200} turns the mouse wheel at the cursor (pixels; negative is down, \"scroll_x\" for sideways) and {\"drag_px\":[[px,py],[px,py]]} drags across the picture, for lists and toolbars with parts out of view. Keys: letters, digits, space, shift, control, alt, escape, enter, tab, up, down, left, right." },
        power: { type: "string", description: "Toolbar power to select first (for example magnet). It is unselected again afterwards." },
        brush: { type: "string", description: "Brush to use with the power (sets the game's current brush)." },
      },
      required: ["steps"],
    },
  },
  {
    name: "run_shot",
    description: "Record one video shot: brings the game to the front, starts recording, runs a timed sequence of tool calls inside the game (camera moves, powers, speed changes, each on its exact second), then stops and returns the MP4 plus what each step did. Set the scene up first (world, camera start, UI, window shape); the shot records only what happens during it.",
    inputSchema: {
      type: "object",
      properties: {
        steps: { type: "array", items: { type: "object" }, description: "Timed steps: {\"at\": seconds from the start of the video, \"tool\": tool name, \"args\": {...}}. Put {\"at\":0,\"tool\":\"pause\",\"args\":{\"paused\":false}} first if the world should run." },
        duration: { type: "number", description: "Length of the video in seconds." },
        name: { type: "string", description: "File name without extension (default: a timestamp)." },
        cursor: { type: "boolean", description: "Show the mouse cursor in the video (default false)." },
        pause_after: { type: "boolean", description: "Pause the world when the shot ends (default true)." },
        constant_fps: { type: "number", description: "Rewrite the video with evenly spaced frames at this rate (for example 60). The capture has slightly uneven frame timing, which TikTok and most players accept but some editing software handles badly. Needs ffmpeg." },
        input: { type: "array", items: { type: "object" }, description: "Real mouse and keyboard input during the shot: [{\"at\": seconds, \"steps\": [...], \"power\": ..., \"brush\": ...}], each entry like a real_input call, started at its second. Entries must not overlap in time." },
      },
      required: ["steps", "duration"],
    },
  },
];

async function loadManifest(): Promise<Manifest | null> {
  try {
    const m = await manifest();
    fs.mkdirSync(path.dirname(cacheFile), { recursive: true });
    fs.writeFileSync(cacheFile, JSON.stringify(m));
    return m;
  } catch {
    try { return JSON.parse(fs.readFileSync(cacheFile, "utf8")) as Manifest; } catch { return null; }
  }
}

async function launchGame(timeoutSec: number) {
  if (!(await isUp())) {
    await new Promise<void>((resolve, reject) =>
      execFile("open", [`steam://rungameid/${STEAM_APP_ID}`], (e) => (e ? reject(e) : resolve())));
    const deadline = Date.now() + timeoutSec * 1000;
    while (!(await isUp())) {
      if (Date.now() > deadline)
        throw new Error("WorldBox started but the mod did not answer. Check that Experimental mode is on in the game's Settings (it turns itself off after a game update).");
      await sleep(1000);
    }
  }
  await callTool("wait_ready", { timeout: timeoutSec });
  const res = await callTool("close_windows");
  await loadManifest();
  await server.sendToolListChanged().catch(() => {});
  return res;
}

function outFile(name?: string) {
  if (!fs.existsSync(recorder)) throw new Error(`recorder helper not found at ${recorder}; build it with scripts/build.sh`);
  fs.mkdirSync(outDir, { recursive: true });
  return path.join(outDir, `${(name ?? new Date().toISOString().replace(/[:.]/g, "-")).replace(/[^\w.-]/g, "_")}.mp4`);
}

type Recording = { child: ReturnType<typeof spawn>; file: string; done: Promise<Record<string, unknown>> };
let current: Recording | null = null;

// With the game's vsync off, its frames reach the screen out of step with the display and the capture misses
// about one in twenty. Recording therefore turns vsync on (not saved) and puts it back afterwards.
let vsyncToRestore = false;
async function vsyncForRecording(on: boolean) {
  try {
    if (on) {
      const r = (await callTool("list_settings", { contains: "vsync" })) as { settings: Array<{ id: string; on: boolean }> };
      const v = r.settings.find((x) => x.id === "vsync");
      if (v && !v.on) { await callTool("set_setting", { id: "vsync", on: true }); vsyncToRestore = true; await sleep(600); }
    } else if (vsyncToRestore) { vsyncToRestore = false; await callTool("set_setting", { id: "vsync", on: false }); }
  } catch { /* the game may be closed; recording still works */ }
}

// Starts the recorder and resolves once it reports that frames are being written.
async function recordStart(name?: string, cursor = false, maxSeconds = 600): Promise<Recording> {
  if (current) throw new Error("a recording is already running; call record_stop first");
  await vsyncForRecording(true);
  const file = outFile(name);
  // Tell the recorder the exact size of the game picture, so a windowed game is cropped to it precisely.
  let content: string[] = [];
  try {
    const w = (await callTool("get_window")) as { width: number; height: number; fullscreen: boolean };
    if (!w.fullscreen) content = ["--content", String(w.width), String(w.height)];
  } catch { /* game closed: the recorder reports that itself */ }
  const child = spawn(recorder, [file, String(maxSeconds), ...(cursor ? [] : ["--no-cursor"]), ...content]);
  let out = "", err = "";
  child.stdout!.on("data", (d) => (out += d));
  const done = new Promise<Record<string, unknown>>((resolve, reject) => {
    child.on("error", reject);
    child.on("close", (code) => {
      if (current?.child === child) current = null;
      void vsyncForRecording(false);
      if (code !== 0) return reject(new Error(`recording failed: ${err.trim() || `exit code ${code}`}`));
      try { resolve(JSON.parse(out)); } catch { resolve({ file }); }
    });
  });
  done.catch(() => {});
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { child.kill("SIGKILL"); reject(new Error(`the recorder did not start: ${err.trim()}`)); }, 15000);
    child.stderr!.on("data", (d) => {
      err += d;
      if (err.includes("recording started")) { clearTimeout(timer); current = { child, file, done }; resolve(current); }
    });
    child.on("close", () => { clearTimeout(timer); reject(new Error(`recording failed to start: ${err.trim()}`)); });
  });
}

async function recordStop() {
  if (!current) throw new Error("no recording is running");
  const rec = current;
  rec.child.kill("SIGINT");
  return rec.done;
}

function focusGame(): Promise<void> {
  return new Promise((resolve, reject) => execFile("open", ["-b", "com.mkarpenko.worldbox"], (e) => (e ? reject(e) : resolve())));
}


// ---- real mouse and keyboard input ----
const KEYS: Record<string, number> = {
  a: 0, s: 1, d: 2, f: 3, h: 4, g: 5, z: 6, x: 7, c: 8, v: 9, b: 11, q: 12, w: 13, e: 14, r: 15, y: 16, t: 17,
  "1": 18, "2": 19, "3": 20, "4": 21, "6": 22, "5": 23, "9": 25, "7": 26, "8": 28, "0": 29,
  o: 31, u: 32, i: 34, p: 35, l: 37, j: 38, k: 40, n: 45, m: 46,
  enter: 36, tab: 48, space: 49, escape: 53, shift: 56, control: 59, alt: 58, left: 123, right: 124, down: 125, up: 126,
};
function keyCode(k: unknown): number {
  const c = KEYS[String(k).toLowerCase()];
  if (c === undefined) throw new Error(`unknown key '${k}'`);
  return c;
}

class InputSession {
  private child = spawn(inputHelper);
  private buffer = "";
  private waiting: Array<(line: string) => void> = [];
  private exited = "";
  constructor() {
    this.child.stdout!.on("data", (d) => {
      this.buffer += d;
      let i;
      while ((i = this.buffer.indexOf("\n")) >= 0) {
        const line = this.buffer.slice(0, i); this.buffer = this.buffer.slice(i + 1);
        this.waiting.shift()?.(line);
      }
    });
    this.child.on("close", () => { this.exited = "the input helper stopped"; this.waiting.splice(0).forEach((w) => w("error the input helper stopped")); });
    this.child.on("error", () => { this.exited = "the input helper could not start"; });
  }
  async cmd(text: string): Promise<string[]> {
    if (this.exited) throw new Error(this.exited);
    const line = await new Promise<string>((resolve) => { this.waiting.push(resolve); this.child.stdin!.write(text + "\n"); });
    if (!line.startsWith("ok")) throw new Error(line.replace(/^error /, "real input: "));
    return line.split(" ").slice(1);
  }
  async close() { try { await this.cmd("reset"); } catch { /* already gone */ } this.child.stdin!.end(); }
}

async function realInput(args: Record<string, unknown>) {
  if (!fs.existsSync(inputHelper)) throw new Error(`input helper not found at ${inputHelper}; build it with scripts/build.sh`);
  const steps = args.steps as Array<Record<string, unknown>>;
  if (!Array.isArray(steps) || steps.length === 0) throw new Error("steps must be a non-empty list");
  await focusGame();
  let status = (await callTool("status")) as Record<string, unknown>;
  for (let i = 0; i < 20 && !status.focused; i++) { await sleep(100); status = (await callTool("status")) as Record<string, unknown>; }
  if (!status.focused) throw new Error("the game window is not in front, so real input would go to another app; nothing was sent");
  if (args.brush) await callTool("set_brush", { id: args.brush });
  if (args.power) await callTool("select_power", { id: args.power });
  const session = new InputSession();
  const done: Array<Record<string, unknown>> = [];
  // Converts a map tile to a point on the real screen, using where the camera is at this moment.
  const point = async (tile: unknown) => {
    const [x, y] = tile as number[];
    if (typeof x !== "number" || typeof y !== "number") throw new Error("a position must be [x, y]");
    const p = (await callTool("screen_point", { x, y })) as Record<string, number | boolean>;
    if (!p.focused) throw new Error("the game lost focus; input stopped");
    if (!p.on_screen) throw new Error(`tile ${x},${y} is not on screen; move the camera first`);
    const [wx, wy, ww, wh] = (await session.cmd("window")).map(Number);
    return [wx + (Number(p.px) * ww) / Number(p.screen_width), wy + (Number(p.py) * wh) / Number(p.screen_height)];
  };
  // Converts a position in the game picture (pixels from its top-left) to a point on the real screen.
  const pixel = async (px: number, py: number, sw: number, sh: number) => {
    const [wx, wy, ww, wh] = (await session.cmd("window")).map(Number);
    return [wx + (px * ww) / sw, wy + (py * wh) / sh];
  };
  // Finds an interface element (button, tab, trait icon) by its id from ui_elements.
  const element = async (id: unknown) => {
    type Found = { elements: Array<Record<string, unknown>>; screen_width: number; screen_height: number; focused: boolean; open_window: string | null };
    const look = async () => (await callTool("ui_elements", { id: String(id), only_clickable: false })) as Found;
    let r = await look();
    // Out of view (a scrolled toolbar or list): turn the wheel towards it, a few times if needed.
    for (let tries = 0; tries < 8 && r.elements.length > 0 && !r.elements.some((x) => x.clickable); tries++) {
      if (!r.focused) throw new Error("the game lost focus; input stopped");
      const e = r.elements[0], px = Number(e.px), py = Number(e.py), sw = r.screen_width, sh = r.screen_height;
      const sideways = px < 0 || px > sw;
      const from = sideways ? [sw / 2, Math.min(Math.max(py, 20), sh - 20)] : [Math.min(Math.max(px, 20), sw - 20), sh / 2];
      await glide(await pixel(from[0], from[1], sw, sh), 0.2);
      const amount = -Math.round(((sideways ? px - sw / 2 : py - sh / 2)) / 2.6);
      await session.cmd(sideways ? `scroll ${amount} 0` : `scroll 0 ${amount}`);
      await sleep(350);
      r = await look();
    }
    if (!r.focused) throw new Error("the game lost focus; input stopped");
    const e = r.elements.find((x) => x.clickable);
    if (!e) throw new Error(r.elements.length ? `'${id}' is in the interface but covered or out of view, and scrolling did not bring it into view` : `nothing called '${id}' can be clicked right now (open window: ${r.open_window ?? "none"}); see ui_elements`);
    return pixel(Number(e.px), Number(e.py), r.screen_width, r.screen_height);
  };
  const target = async (s: Record<string, unknown>, tileKey: string, uiKey: string, pxKey: string) => {
    if (s[uiKey] !== undefined) return element(s[uiKey]);
    if (s[pxKey] !== undefined) {
      const [px, py] = s[pxKey] as number[];
      const w = (await callTool("get_window")) as { width: number; height: number };
      return pixel(px, py, w.width, w.height);
    }
    return point(s[tileKey]);
  };
  const glide = async (g: number[], seconds: number) => { await session.cmd(`move ${g[0].toFixed(1)} ${g[1].toFixed(1)} ${seconds}`); };
  const moveTo = async (tile: unknown, seconds: number) => glide(await point(tile), seconds);
  try {
    for (const s of steps) {
      if (s.move || s.move_ui !== undefined || s.move_px) await glide(await target(s, "move", "move_ui", "move_px"), Number(s.seconds ?? 0.3));
      else if (s.click || s.click_ui !== undefined || s.click_px) {
        const b = s.button === "right" ? "right" : "left";
        await glide(await target(s, "click", "click_ui", "click_px"), Number(s.seconds ?? 0.15));
        await sleep(60); await session.cmd(`down ${b}`); await sleep(90); await session.cmd(`up ${b}`);
      } else if (s.drag) {
        const pts = s.drag as unknown[];
        if (!Array.isArray(pts) || pts.length < 2) throw new Error("drag needs at least two positions");
        const b = s.button === "right" ? "right" : "left";
        const per = Number(s.seconds ?? 1) / (pts.length - 1);
        await moveTo(pts[0], 0.15);
        await sleep(60); await session.cmd(`down ${b}`); await sleep(Number(s.hold_before ?? 0.15) * 1000);
        for (const p of pts.slice(1)) await moveTo(p, per);
        await sleep(Number(s.hold_after ?? 0.05) * 1000); await session.cmd(`up ${b}`);
      } else if (s.scroll !== undefined || s.scroll_x !== undefined) await session.cmd(`scroll ${Number(s.scroll_x ?? 0)} ${Number(s.scroll ?? 0)}`);
      else if (s.drag_px) {
        const pts = s.drag_px as number[][];
        if (!Array.isArray(pts) || pts.length < 2) throw new Error("drag_px needs at least two positions");
        const w = (await callTool("get_window")) as { width: number; height: number };
        const per = Number(s.seconds ?? 1) / (pts.length - 1);
        await glide(await pixel(pts[0][0], pts[0][1], w.width, w.height), 0.15);
        await sleep(60); await session.cmd("down left"); await sleep(150);
        for (const p of pts.slice(1)) await glide(await pixel(p[0], p[1], w.width, w.height), per);
        await sleep(80); await session.cmd("up left");
      }
      else if (s.press) await session.cmd(`down ${s.press === "right" ? "right" : "left"}`);
      else if (s.release) await session.cmd(`up ${s.release === "right" ? "right" : "left"}`);
      else if (s.key) { const c = keyCode(s.key); await session.cmd(`keydown ${c}`); await sleep(Number(s.seconds ?? 0.1) * 1000); await session.cmd(`keyup ${c}`); }
      else if (s.key_down) await session.cmd(`keydown ${keyCode(s.key_down)}`);
      else if (s.key_up) await session.cmd(`keyup ${keyCode(s.key_up)}`);
      else if (s.wait !== undefined) await sleep(Number(s.wait) * 1000);
      else throw new Error("unknown step: " + JSON.stringify(s));
      done.push(s);
    }
  } finally {
    await session.close();   // lets go of every button and key still held
    await sleep(120);
    if (args.power) await callTool("select_power", {}).catch(() => {});
  }
  return { steps_done: done.length, power: args.power ?? null };
}

// Screen capture delivers frames at slightly uneven times (a variable frame rate). Most players and TikTok accept
// that; some editing software does not. This rewrites the file with evenly spaced frames, keeping the sound as it is.
function constantFps(file: string, fps: number): Promise<Record<string, unknown>> {
  if (!(fps >= 24 && fps <= 60)) throw new Error("constant_fps must be between 24 and 60");
  const tmp = file.replace(/\.mp4$/, ".cfr.mp4");
  return new Promise((resolve, reject) => {
    execFile("ffmpeg", ["-v", "error", "-y", "-i", file, "-vf", `fps=${fps}`, "-c:v", "h264_videotoolbox", "-b:v", "30M", "-c:a", "copy", tmp], (e, _out, err) => {
      if (e) {
        const missing = (e as NodeJS.ErrnoException).code === "ENOENT";
        return reject(new Error(missing ? "constant_fps needs ffmpeg installed (brew install ffmpeg); the recording itself is saved at " + file : "frame rate conversion failed: " + String(err).trim()));
      }
      fs.renameSync(tmp, file);
      resolve({ constant_fps: fps });
    });
  });
}

async function runShot(args: Record<string, unknown>) {
  const duration = Number(args.duration);
  if (!(duration > 0) || duration > 600) throw new Error("duration must be between 0 and 600 seconds");
  await focusGame();
  await callTool("close_windows");   // an open window pauses the world and covers the map
  // In the background the game runs at about 18 frames per second and needs a moment to speed up again.
  // Start filming only once it has been running smoothly for half a second, or the first second of video stutters.
  let before = (await callTool("status")) as Record<string, unknown>;
  for (let waited = 0, smooth = 0; waited < 5000 && smooth < 500; waited += 100) {
    await sleep(100);
    before = (await callTool("status")) as Record<string, unknown>;
    smooth = before.focused && Number(before.fps) >= 50 ? smooth + 100 : 0;
  }
  await recordStart(args.name as string | undefined, Boolean(args.cursor), duration + 30);
  let timeline: unknown, failure: unknown;
  const inputs = (args.input as Array<Record<string, unknown>> | undefined) ?? [];
  const inputReports: Array<Record<string, unknown>> = [];
  const started = Date.now();
  // Real input runs from this process, alongside the in-game timeline, one entry after another.
  const inputRun = (async () => {
    for (const entry of [...inputs].sort((p, q) => Number(p.at ?? 0) - Number(q.at ?? 0))) {
      const wait = Number(entry.at ?? 0) * 1000 - (Date.now() - started);
      if (wait > 0) await sleep(wait);
      const report: Record<string, unknown> = { at: entry.at ?? 0, ran_at: (Date.now() - started) / 1000 };
      try { Object.assign(report, await realInput(entry), { ok: true }); }
      catch (e) { report.ok = false; report.error = e instanceof Error ? e.message : String(e); }
      inputReports.push(report);
    }
  })();
  try {
    timeline = await callTool("run_timeline", { steps: args.steps, duration, pause_after: args.pause_after ?? true });
  } catch (e) { failure = e; }
  await inputRun;
  let video = await recordStop();
  if (failure) throw failure;
  if (args.constant_fps) video = { ...video, ...(await constantFps(String(video.file), Number(args.constant_fps))) };
  const after = (await callTool("status")) as Record<string, unknown>;
  return { ...video, focused_at_start: before.focused, focused_at_end: after.focused, timeline, ...(inputs.length ? { input: inputReports } : {}) };
}

// Sent to the AI client when it connects. The full guide is served as the worldbox://guide resource (docs/AI_GUIDE.md).
const instructions = [
  "Controls and films the game WorldBox through an in-game mod.",
  "Read the worldbox://guide resource for full workflows, filming recipes, coordinate rules, real input patterns and traps, and worldbox://tools for the full tool reference.",
  "Start with launch_game, then status. Take every id (powers, creatures, traits, laws, speeds, windows) from list_powers, list_libraries and list_assets; never guess one.",
  "Positions are map tiles: x=0 is the left edge, y=0 is the BOTTOM edge. Pixel positions count from the top-left of the game picture.",
  "To film: set the scene first (world, camera, set_window for the picture size, ui_set to show or hide the interface), look at a screenshot, then call run_shot with a timeline of timed tool calls; put pause paused=false at second 0. The video is exactly the size of the game picture.",
  "magnet, bowling_ball, finger_flick, Crabzilla and possessed units react only to the real mouse and keyboard: use real_input, or the input list of run_shot. ui_elements lists what can be clicked in the interface.",
  "Unknown option names are refused with the valid ones listed. Slow calls answer when the work is done.",
  "Never touch the premium purchase. At the end of a session call restore_settings.",
].join("\n");
const server = new Server(
  { name: "worldbox-mcp", version: "0.1.0" },
  { capabilities: { tools: { listChanged: true }, resources: {} }, instructions },
);

const docsResources = [
  {
    uri: "worldbox://guide",
    name: "WorldBox MCP AI Guide",
    description: "Workflow guide for AI models: discovery order, tile/pixel coordinates, filming shots, real mouse/keyboard input, common traps, and safety rules.",
    mimeType: "text/markdown",
    file: path.join(root, "docs", "AI_GUIDE.md"),
  },
  {
    uri: "worldbox://tools",
    name: "WorldBox MCP Tool Reference",
    description: "Complete reference of all WorldBox MCP tools and parameter schemas, readable even before the game is launched.",
    mimeType: "text/markdown",
    file: path.join(root, "docs", "TOOLS.md"),
  },
];

server.setRequestHandler(ListResourcesRequestSchema, async () => ({
  resources: docsResources.map(({ uri, name, description, mimeType }) => ({ uri, name, description, mimeType })),
}));

server.setRequestHandler(ReadResourceRequestSchema, async (req) => {
  const entry = docsResources.find((r) => r.uri === req.params.uri);
  if (!entry) throw new Error(`unknown resource: ${req.params.uri}`);
  if (!fs.existsSync(entry.file)) throw new Error(`resource file missing: ${path.basename(entry.file)}`);
  return {
    contents: [{ uri: entry.uri, mimeType: entry.mimeType, text: fs.readFileSync(entry.file, "utf8") }],
  };
});

server.setRequestHandler(ListToolsRequestSchema, async () => {
  const m = await loadManifest();
  return { tools: [...localTools, ...(m?.tools ?? [])] };
});

server.setRequestHandler(CallToolRequestSchema, async (req) => {
  const name = req.params.name;
  const args = (req.params.arguments ?? {}) as Record<string, unknown>;
  try {
    let result: unknown;
    if (name === "launch_game") result = await launchGame(Number(args.timeout ?? 180));
    else if (name === "record") result = await (await recordStart(args.name as string | undefined, false, Number(args.seconds))).done;
    else if (name === "record_start") {
      const rec = await recordStart(args.name as string | undefined, Boolean(args.cursor), Number(args.max_seconds ?? 600));
      result = { recording: true, file: rec.file };
    }
    else if (name === "record_stop") {
      result = await recordStop();
      if (args.constant_fps) result = { ...(result as object), ...(await constantFps(String((result as { file: string }).file), Number(args.constant_fps))) };
    }
    else if (name === "focus_game") { await focusGame(); await sleep(700); result = await callTool("status"); }
    else if (name === "run_shot") result = await runShot(args);
    else if (name === "real_input") result = await realInput(args);
    else result = await callTool(name, args);

    const content: Array<Record<string, unknown>> = [{ type: "text", text: JSON.stringify(result, null, 2) }];
    // Let the model see images (screenshots, the minimap) directly, not just a file path.
    if (result && typeof result === "object" && "file" in result) {
      const file = String((result as { file: string }).file);
      const mimeType = file.endsWith(".png") ? "image/png" : file.endsWith(".jpg") ? "image/jpeg" : null;
      if (mimeType && fs.existsSync(file)) content.push({ type: "image", data: fs.readFileSync(file).toString("base64"), mimeType });
    }
    return { content };
  } catch (e) {
    const message = e instanceof GameNotRunning ? e.message : e instanceof Error ? e.message : String(e);
    return { content: [{ type: "text", text: message }], isError: true };
  }
});

await server.connect(new StdioServerTransport());
