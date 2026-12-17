#!/usr/bin/env node
// Minimal ACP agent used to verify the clone's agent runtime without needing a
// vendor CLI. Speaks exactly the methods NuansaKits uses:
//   initialize -> session/new -> session/prompt (streams session/update)
//   session/load, session/cancel, session/set_mode, session/set_model,
//   session/set_config_option, fs/read_text_file, fs/write_text_file
// Run as: node verify/mock_acp_agent.mjs
import readline from 'node:readline';

const send = (msg) => process.stdout.write(JSON.stringify(msg) + '\n');
const reply = (id, result) => send({ jsonrpc: '2.0', id, result });
const update = (sessionId, payload) => send({ jsonrpc: '2.0', method: 'session/update', params: { sessionId, update: payload } });

const sessions = new Map();
let rl;

const handler = {
  initialize(id, params) {
    reply(id, {
      protocolVersion: 1,
      agentCapabilities: {
        loadSession: true,
        promptCapabilities: { image: true, audio: false, embeddedContext: true },
        mcpServers: true,
      },
      agentInfo: { name: 'Mock ACP', version: '0.0.1' },
      authMethods: [{ id: 'none', name: 'No sign-in required' }],
    });
  },
  'session/new'(id, params) {
    const sessionId = 'mock-' + Math.random().toString(36).slice(2, 10);
    sessions.set(sessionId, { cwd: params.cwd ?? '', model: 'mock-1', mode: 'agent' });
    reply(id, {
      sessionId,
      modes: {
        currentModeId: 'agent',
        availableModes: [
          { id: 'agent', name: 'Agent' },
          { id: 'plan', name: 'Plan' },
        ],
      },
      models: {
        currentModelId: 'mock-1',
        availableModels: [
          { id: 'mock-1', name: 'Mock 1', contextSize: 200000 },
          { id: 'mock-2', name: 'Mock 2', contextSize: 200000 },
        ],
      },
    });
  },
  'session/load'(id, params) {
    if (!sessions.has(params.sessionId)) sessions.set(params.sessionId, { cwd: params.cwd ?? '' });
    reply(id, {});
  },
  'session/set_mode'(id, params) {
    const s = sessions.get(params.sessionId);
    if (s) s.mode = params.modeId;
    reply(id, {});
  },
  'session/set_model'(id, params) {
    const s = sessions.get(params.sessionId);
    if (s) s.model = params.modelId;
    reply(id, {});
  },
  'session/set_config_option'(id) {
    reply(id, {});
  },
  'session/prompt'(id, params) {
    const sessionId = params.sessionId;
    const text = (params.prompt || [])
      .filter((c) => c.type === 'text')
      .map((c) => c.text)
      .join('\n');
    // Echo the composed prompt so the harness can diff it, then stream a reply.
    update(sessionId, {
      sessionUpdate: 'agent_thought_chunk',
      content: { type: 'text', text: 'mock thinking' },
    });
    const chunks = ['NK-MOCK-OK', ' ' + text.length + ' chars'];
    for (const chunk of chunks) {
      update(sessionId, {
        sessionUpdate: 'agent_message_chunk',
        content: { type: 'text', text: chunk },
      });
    }
    update(sessionId, {
      sessionUpdate: 'usage_update',
      used: 42,
      size: 200000,
    });

    // Exercise the bidirectional permission flow once per session.
    const callId = Math.random();
    send({
      jsonrpc: '2.0',
      id: 'perm-' + Math.round(callId * 1e6),
      method: 'session/request_permission',
      params: {
        sessionId,
        toolCall: { toolCallId: 'tool-1', title: 'mcp__Roblox_Studio__execute_luau', status: 'pending' },
        options: [
          { optionId: 'allow_once', name: 'Allow', kind: 'allow_once' },
          { optionId: 'deny', name: 'Deny', kind: 'reject_once' },
        ],
      },
    });
    setTimeout(() => reply(id, { stopReason: 'end_turn' }), 150);
  },
  'session/cancel'(id) {
    if (id !== undefined) reply(id, {});
  },
  'fs/read_text_file'(id, params) {
    import('node:fs').then(({ readFileSync }) => {
      try {
        reply(id, { content: readFileSync(params.path, 'utf8') });
      } catch (e) {
        send({ jsonrpc: '2.0', id, error: { code: -32000, message: e.message } });
      }
    });
  },
  'fs/write_text_file'(id, params) {
    import('node:fs').then(({ writeFileSync }) => {
      try {
        writeFileSync(params.path, params.content ?? '');
        reply(id, {});
      } catch (e) {
        send({ jsonrpc: '2.0', id, error: { code: -32000, message: e.message } });
      }
    });
  },
  authenticate(id) {
    reply(id, {});
  },
  'notifications/initialized'() {
    /* no reply */
  },
};

rl = readline.createInterface({ input: process.stdin });
rl.on('line', (line) => {
  let msg;
  try {
    msg = JSON.parse(line);
  } catch {
    return;
  }
  const fn = handler[msg.method];
  if (fn) fn(msg.id, msg.params ?? {});
  else if (msg.id !== undefined) {
    send({ jsonrpc: '2.0', id: msg.id, error: { code: -32601, message: 'Method not found' } });
  }
});
