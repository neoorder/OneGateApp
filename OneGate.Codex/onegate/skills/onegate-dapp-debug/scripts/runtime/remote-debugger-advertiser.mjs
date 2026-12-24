import dgram from "node:dgram";
import os from "node:os";

const IPV4_MULTICAST_ADDRESS = "224.0.0.251";
const IPV6_MULTICAST_ADDRESS = "ff02::fb";
const MULTICAST_PORT = 5353;
const SERVICE_NAME = "_onegate-debug._tcp.local";
const DNS_A = 1;
const DNS_PTR = 12;
const DNS_TXT = 16;
const DNS_SRV = 33;
const DNS_ANY = 255;

function u16(value) {
  const result = Buffer.alloc(2);
  result.writeUInt16BE(value);
  return result;
}

function u32(value) {
  const result = Buffer.alloc(4);
  result.writeUInt32BE(value);
  return result;
}

function dnsName(value) {
  const labels = value.replace(/\.$/u, "").split(".");
  const parts = [];
  for (const label of labels) {
    const bytes = Buffer.from(label, "utf8");
    if (bytes.length === 0 || bytes.length > 63) throw new Error(`Invalid DNS label: ${label}`);
    parts.push(Buffer.from([bytes.length]), bytes);
  }
  parts.push(Buffer.from([0]));
  return Buffer.concat(parts);
}

function record(name, type, data, ttl = 60) {
  // PTR is shared. Cache-flush replaces stale SRV, TXT and address records when the debugger restarts.
  const recordClass = type === DNS_PTR ? 1 : 0x8001;
  return Buffer.concat([dnsName(name), u16(type), u16(recordClass), u32(ttl), u16(data.length), data]);
}

function readName(message, offset) {
  const labels = [];
  let nextOffset;
  let length = 0;
  let pointers = 0;
  while (offset < message.length) {
    const size = message[offset++];
    if (size === 0) return [labels.join(".").toLowerCase(), nextOffset ?? offset];
    if ((size & 0xc0) === 0xc0) {
      if (offset >= message.length || ++pointers > 16) return null;
      nextOffset ??= offset + 1;
      offset = ((size & 0x3f) << 8) | message[offset];
    } else {
      length += size + 1;
      if (size > 63 || length >= 255 || offset + size > message.length) return null;
      labels.push(message.toString("utf8", offset, offset + size));
      offset += size;
    }
  }
  return null;
}

function queriesAdvertisedRecord(message, instanceName, hostName) {
  if (message.length < 12 || (message.readUInt16BE(2) & 0xf800) !== 0) return false;
  const count = message.readUInt16BE(4);
  let matches = false;
  let offset = 12;
  for (let i = 0; i < count; i++) {
    const question = readName(message, offset);
    if (!question || question[1] + 4 > message.length) return false;
    const [name, nextOffset] = question;
    const type = message.readUInt16BE(nextOffset);
    const recordClass = message.readUInt16BE(nextOffset + 2) & 0x7fff;
    offset = nextOffset + 4;
    if (recordClass !== 1) continue;
    // Keep parsing after a match so an incomplete later question invalidates the packet.
    matches ||= name === SERVICE_NAME && (type === DNS_PTR || type === DNS_ANY)
      || name === instanceName && (type === DNS_SRV || type === DNS_TXT || type === DNS_ANY)
      || name === hostName && (type === DNS_A || type === DNS_ANY);
  }
  return matches;
}

function ipv6ScopesFor(addresses) {
  const scopes = [];
  for (const [name, interfaces] of Object.entries(os.networkInterfaces())) {
    if (!interfaces.some((entry) => addresses.includes(entry.address))) continue;
    const linkLocal = interfaces.find((entry) => entry.family === "IPv6" && entry.scopeid > 0);
    if (linkLocal) scopes.push(process.platform === "win32" ? String(linkLocal.scopeid) : name);
  }
  return scopes;
}

async function bindMulticast(channel) {
  const socket = dgram.createSocket({ type: channel.type, reuseAddr: true, ipv6Only: channel.type === "udp6" });
  socket.on("error", () => undefined);
  try {
    await new Promise((resolve, reject) => {
      socket.once("error", reject);
      socket.bind(MULTICAST_PORT, channel.type === "udp6" ? "::" : "0.0.0.0", () => {
        socket.off("error", reject);
        resolve();
      });
    });
  } catch (error) {
    try { socket.close(); } catch {}
    throw error;
  }
  try {
    socket.setMulticastTTL(255);
  } catch {
    // QR pairing uses the invitation's TCP endpoint.
  }
  for (const address of channel.interfaces) {
    try {
      socket.addMembership(channel.group, address);
    } catch {
      // The interface may have gone offline. Other interfaces can still advertise.
    }
  }
  return socket;
}

function ipv4Bytes(address) {
  const parts = address.split(".").map((part) => Number.parseInt(part, 10));
  if (parts.length !== 4 || parts.some((part) => !Number.isInteger(part) || part < 0 || part > 255)) {
    throw new Error(`Invalid IPv4 address: ${address}`);
  }
  return Buffer.from(parts);
}

function txtData(values) {
  return Buffer.concat(values.map((value) => {
    const bytes = Buffer.from(value, "utf8");
    if (bytes.length > 255) throw new Error("mDNS TXT entries are limited to 255 bytes.");
    return Buffer.concat([Buffer.from([bytes.length]), bytes]);
  }));
}

export class RemoteDebuggerAdvertiser {
  constructor({ debuggerId, debuggerName, port, addresses }) {
    this.debuggerId = debuggerId;
    this.debuggerName = debuggerName;
    this.port = port;
    this.addresses = addresses.filter((address) => /^\d+\.\d+\.\d+\.\d+$/u.test(address));
    this.instanceName = `${debuggerId}.${SERVICE_NAME}`.toLowerCase();
    this.hostName = `onegate-debugger-${debuggerId}.local`.toLowerCase();
    this.channels = [];
  }

  start() {
    this.starting ??= this.startChannels().catch((error) => {
      this.starting = undefined;
      throw error;
    });
    return this.starting;
  }

  async startChannels() {
    const channels = [{ type: "udp4", group: IPV4_MULTICAST_ADDRESS, interfaces: this.addresses }];
    const scopes = ipv6ScopesFor(this.addresses);
    if (scopes.length) {
      channels.push({ type: "udp6", group: IPV6_MULTICAST_ADDRESS, interfaces: scopes.map((scope) => `::%${scope}`) });
    }
    let bindError;
    for (const channel of channels) {
      try {
        channel.socket = await bindMulticast(channel);
      } catch (error) {
        bindError = error;
        continue;
      }
      this.channels.push(channel);
      channel.socket.on("message", (message) => {
        if (queriesAdvertisedRecord(message, this.instanceName, this.hostName)) {
          void this.announceOn(channel);
        }
      });
    }
    if (!this.channels.length) throw bindError;
    void this.announce();
    this.timer = setInterval(() => void this.announce(), 30_000);
    this.timer.unref?.();
  }

  async announce() {
    await Promise.all(this.channels.map((channel) => this.announceOn(channel)));
  }

  async announceOn(channel) {
    if (channel.announcing) return;
    const { socket, group, interfaces } = channel;
    const records = [
      record(SERVICE_NAME, DNS_PTR, dnsName(this.instanceName)),
      record(this.instanceName, DNS_SRV, Buffer.concat([u16(0), u16(0), u16(this.port), dnsName(this.hostName)])),
      record(this.instanceName, DNS_TXT, txtData([
        "v=1",
        `debuggerId=${this.debuggerId}`,
        `debuggerName=${this.debuggerName}`,
      ])),
      ...this.addresses.map((address) => record(this.hostName, DNS_A, ipv4Bytes(address))),
    ];
    const header = Buffer.concat([
      u16(0),
      u16(0x8400),
      u16(0),
      u16(records.length),
      u16(0),
      u16(0),
    ]);
    const packet = Buffer.concat([header, ...records]);
    channel.announcing = true;
    try {
      for (const address of interfaces) {
        if (!this.channels.includes(channel)) break;
        try {
          socket.setMulticastInterface(address);
          await new Promise((resolve) => socket.send(packet, MULTICAST_PORT, group, resolve));
        } catch {
          // A different interface can still deliver the response.
        }
      }
    } finally {
      channel.announcing = false;
    }
  }

  async stop() {
    await this.starting?.catch(() => {});
    this.starting = undefined;
    clearInterval(this.timer);
    const channels = this.channels.splice(0);
    await Promise.all(channels.map(({ socket }) => new Promise((resolve) => socket.close(resolve))));
  }
}

export { SERVICE_NAME as ONEGATE_MDNS_SERVICE };
