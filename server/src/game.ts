// Connection to the in-game mod: one JSON object per line over a loopback TCP socket.
import net from "node:net";

export const MOD_PORT = Number(process.env.WORLDBOX_MCP_PORT ?? 47017);

export class GameNotRunning extends Error {
  constructor() {
    super("WorldBox is not running with the mod loaded. Call launch_game, or start the game with Experimental mode on.");
  }
}

interface Reply { id: number; ok: boolean; result?: unknown; error?: string }

/** Send one request and wait for its reply. A new socket per call keeps the mod side simple. */
export function request(body: Record<string, unknown>, timeoutMs = 10 * 60 * 1000): Promise<unknown> {
  return new Promise((resolve, reject) => {
    const socket = net.createConnection({ host: "127.0.0.1", port: MOD_PORT });
    let buffer = "";
    let settled = false;
    const finish = (fn: () => void) => {
      if (settled) return;
      settled = true;
      socket.destroy();
      fn();
    };
    socket.setTimeout(timeoutMs, () => finish(() => reject(new Error("the game did not answer in time"))));
    socket.on("connect", () => socket.write(JSON.stringify({ id: 1, ...body }) + "\n"));
    socket.on("data", (chunk) => {
      buffer += chunk.toString("utf8");
      const end = buffer.indexOf("\n");
      if (end < 0) return;
      finish(() => {
        const reply = JSON.parse(buffer.slice(0, end)) as Reply;
        if (reply.ok) resolve(reply.result);
        else reject(new Error(reply.error ?? "unknown error from the game"));
      });
    });
    socket.on("error", (e: NodeJS.ErrnoException) =>
      finish(() => reject(e.code === "ECONNREFUSED" ? new GameNotRunning() : e)));
    socket.on("close", () => finish(() => reject(new Error("the game closed the connection"))));
  });
}

export const callTool = (tool: string, args: Record<string, unknown> = {}) => request({ cmd: "call", tool, args });

export interface ToolInfo { name: string; description: string; inputSchema: Record<string, unknown> }
export interface Manifest { mod_version: string; game_version: string; tools: ToolInfo[] }

export const manifest = () => request({ cmd: "manifest" }, 5000) as Promise<Manifest>;

export async function isUp(): Promise<boolean> {
  try { await manifest(); return true; } catch { return false; }
}
