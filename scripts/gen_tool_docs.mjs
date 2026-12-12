// Writes docs/TOOLS.md: every tool the MCP server offers, with its options, read from the running game.
// Usage: node scripts/gen_tool_docs.mjs   (the game must be running with the mod loaded)
import { Client } from "../server/node_modules/@modelcontextprotocol/sdk/dist/esm/client/index.js";
import { StdioClientTransport } from "../server/node_modules/@modelcontextprotocol/sdk/dist/esm/client/stdio.js";
import { writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const client = new Client({ name: "docs", version: "0" });
await client.connect(new StdioClientTransport({ command: "node", args: [join(root, "server/dist/index.js")] }));
const { tools } = await client.listTools();
const status = JSON.parse((await client.callTool({ name: "status", arguments: {} })).content[0].text);
await client.close();

const cell = (s) => String(s ?? "").replace(/\|/g, "\\|").replace(/\s*\n\s*/g, " ");
const typeOf = (p) => (p.enum ? p.enum.map((e) => `\`${e}\``).join(" / ") : Array.isArray(p.type) ? p.type.join(" or ") : p.type ?? "any");
let out = `# Tool reference\n\nEvery tool the server offers, generated from the running game by \`scripts/gen_tool_docs.mjs\` `;
out += `(game version ${status.game_version ?? "unknown"}, ${tools.length} tools). The same names, descriptions and options reach an AI client through MCP by themselves; this page is for reading. Start with [AI_GUIDE.md](AI_GUIDE.md).\n\n`;
out += tools.map((t) => `[\`${t.name}\`](#${t.name})`).join(" · ") + "\n";
for (const t of tools) {
  out += `\n## ${t.name}\n\n${t.description ?? ""}\n`;
  const props = t.inputSchema?.properties ?? {};
  const required = new Set(t.inputSchema?.required ?? []);
  const names = Object.keys(props);
  if (!names.length) { out += "\nNo options.\n"; continue; }
  out += "\n| Option | Type | Required | Meaning |\n|---|---|---|---|\n";
  for (const n of names) out += `| \`${n}\` | ${cell(typeOf(props[n]))} | ${required.has(n) ? "yes" : ""} | ${cell(props[n].description)} |\n`;
}
writeFileSync(join(root, "docs/TOOLS.md"), out);
console.log(`${tools.length} tools written to docs/TOOLS.md`);
