import test from "node:test";
import assert from "node:assert/strict";
import dgram from "node:dgram";
import os from "node:os";
import { setImmediate } from "node:timers/promises";
import { EventEmitter } from "node:events";
import { ONEGATE_MDNS_SERVICE, RemoteDebuggerAdvertiser } from "../../OneGate.Codex/onegate/skills/onegate-dapp-debug/scripts/runtime/remote-debugger-advertiser.mjs";

function question(name, type, dnsClass = 1) {
  const labels = name.split(".").map(label => Buffer.from(String.fromCharCode(label.length) + label));
  return Buffer.concat([...labels, Buffer.from([0, 0, type, dnsClass >> 8, dnsClass & 255])]);
}

function query(...questions) {
  const header = Buffer.alloc(12);
  header.writeUInt16BE(questions.length, 4);
  return Buffer.concat([header, ...questions]);
}

async function startAdvertiser(t) {
  const socket = new EventEmitter();
  const sent = [];
  socket.bind = (_, __, callback) => callback();
  socket.addMembership = socket.setMulticastTTL = socket.setMulticastInterface = () => {};
  socket.send = (packet, _, __, callback) => { sent.push(packet); callback(); };
  socket.close = callback => callback();
  t.mock.method(os, "networkInterfaces", () => ({}));
  t.mock.method(dgram, "createSocket", () => socket);
  const advertiser = new RemoteDebuggerAdvertiser({
    debuggerId: "Test", debuggerName: "Test", port: 12345, addresses: ["192.168.1.2"],
  });
  t.after(() => advertiser.stop());
  await advertiser.start();
  await setImmediate();
  assert.equal(sent.length, 1);
  return { socket, sent };
}

test("ignore announcements, unrelated traffic and incomplete questions", async t => {
  const { socket, sent } = await startAdvertiser(t);
  const service = question(ONEGATE_MDNS_SERVICE, 12);
  for (const packet of [
    sent[0],
    Buffer.from("_onegate-debug garbage"),
    query(question("_other._tcp.local", 12)),
    query(question(ONEGATE_MDNS_SERVICE, 1)),
    query(question(ONEGATE_MDNS_SERVICE, 12, 3)),
    query(service).subarray(0, -1),
    query(service, Buffer.from([0xc0])),
    query(Buffer.from([0xc0, 12, 0, 12, 0, 1])),
  ]) {
    socket.emit("message", packet);
    await setImmediate();
    assert.equal(sent.length, 1);
  }
});

test("answer service, instance and host questions once per packet", async t => {
  const { socket, sent } = await startAdvertiser(t);
  const service = question(ONEGATE_MDNS_SERVICE, 12);
  const instance = "test." + ONEGATE_MDNS_SERVICE;
  // The second question points back to the service name at offset 12.
  const compressed = Buffer.from([4, 116, 101, 115, 116, 0xc0, 12, 0, 33, 0, 1]);
  for (const packet of [
    query(service),
    query(question(ONEGATE_MDNS_SERVICE.toUpperCase(), 255, 0x8001)),
    query(question(instance, 33), question(instance, 16)),
    query(question(instance, 16)),
    query(question("onegate-debugger-test.local", 1)),
    query(question(ONEGATE_MDNS_SERVICE, 1), compressed),
  ]) {
    const before = sent.length;
    socket.emit("message", packet);
    await setImmediate();
    assert.equal(sent.length, before + 1);
  }
});
