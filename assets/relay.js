import { DurableObject } from "cloudflare:workers";

// Connects one PC and one phone that share a room, and passes their messages on.
// Messages are encrypted with a key that only those two hold, so the relay cannot read them.
// The room name comes from the same key, so nobody can find a room by guessing.

const ROOM = /^\/(pc|phone)\/([A-Za-z0-9_-]{22})$/;
const LARGEST = 8 * 1024 * 1024;

export default {
  async fetch(request, env) {
    const match = ROOM.exec(new URL(request.url).pathname);
    if (!match) return new Response("LaunchWick relay", { status: 404 });
    if (request.headers.get("Upgrade") !== "websocket") return new Response("Expected a WebSocket", { status: 426 });
    return env.ROOMS.get(env.ROOMS.idFromName(match[2])).fetch(request);
  },
};

export class Room extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    // Answers pings while the room sleeps, so an idle connection costs nothing
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair("ping", "pong"));
  }

  async fetch(request) {
    const role = ROOM.exec(new URL(request.url).pathname)[1];
    // A reconnecting device takes over from its own old connection
    for (const old of this.ctx.getWebSockets(role)) old.close(4000, "replaced");
    const [client, server] = Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server, [role]);
    // Text frames say whether the other side is there; binary frames are the encrypted messages
    const others = this.others(role);
    server.send(others.length ? "on" : "off");
    for (const ws of others) ws.send("on");
    return new Response(null, { status: 101, webSocket: client });
  }

  open(role, except) {
    return this.ctx.getWebSockets(role).filter((ws) => ws !== except && ws.readyState === WebSocket.OPEN);
  }

  others(role) {
    return this.open(role === "pc" ? "phone" : "pc");
  }

  webSocketMessage(ws, message) {
    if (typeof message === "string") return;
    if (message.byteLength > LARGEST) return ws.close(1009, "too large");
    for (const other of this.others(this.ctx.getTags(ws)[0])) other.send(message);
  }

  webSocketClose(ws) {
    this.left(ws);
  }

  webSocketError(ws) {
    this.left(ws);
  }

  left(ws) {
    const role = this.ctx.getTags(ws)[0];
    try { ws.close(); } catch {}
    if (this.open(role, ws).length) return; // already replaced by a newer connection
    for (const other of this.others(role)) other.send("off");
  }
}
