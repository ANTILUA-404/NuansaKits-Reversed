using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace NkHost;
/// <summary>
/// The Tauri v2 IPC shim that the recovered bundle expects before any of its own
/// code runs. Injected into the webview document; exposes
/// `__TAURI_INTERNALS__` (invoke, transformCallback, convertFileSrc, metadata),
/// `__TAURI_EVENT_PLUGIN_INTERNALS__` and `window.isTauri`.
///
/// Message contract with the host (JSON over `window.chrome.webview`):
///   → {type:"invoke", callback, command, args}
///   ← {type:"invoke-reply", callback, ok, data|error}
///   ← {type:"tauri://event", event, payload} (delivered with a per-listener id)
/// </summary>
public static class TauriShim
{
    public const string Script = """
(function () {
  if (window.__TAURI_INTERNALS__) return;
  const PENDING = new Map();
  const CALLBACKS = new Map();
  let CALLBACK_ID = 1;
  let done = false;
  const queued = [];
  const listeners = new Map();
  const post = (message) => window.chrome.webview.postMessage(message);
  const callbackKey = (id) => `__CHANNEL__:${id}`;
  function transformCallback(callback, once = false) {
    const id = CALLBACK_ID++;
    CALLBACKS.set(id, { fn: callback, once });
    if (window.__TAURI_INTERNALS__) window.__TAURI_INTERNALS__[callbackKey(id)] = (data) => {
      const entry = CALLBACKS.get(id);
      if (!entry) return;
      if (entry.once) CALLBACKS.delete(id);
      entry.fn(data);
    };
    return id;
  }
  function invoke(command, args = {}, options) {
    return new Promise((resolve, reject) => {
      const callback = CALLBACK_ID++;
      PENDING.set(callback, { resolve, reject });
      post({ type: 'invoke', callback, command, args });
    });
  }
  // Mirrors the Tauri v2 initialization script recovered from `.rdata`:
  //   const path = encodeURIComponent(filePath)
  //   `${protocolScheme}://${protocol}.localhost/${path}` (windows)
  function convertFileSrc(filePath, protocol = 'asset') {
    const path = encodeURIComponent(filePath);
    return `http://${protocol}.localhost/${path}`;
  }
  const internals = {
    invoke,
    transformCallback,
    convertFileSrc,
    metadata: {
      currentWindow: { label: 'main' },
      currentWebview: { label: 'main', windowLabel: 'main' },
      windows: [{ label: 'main' }],
      webviews: [{ label: 'main', windowLabel: 'main' }],
    },
    plugins: {},
    ipc: { postMessage: (m) => post(m) },
  };
  Object.defineProperty(window, '__TAURI_INTERNALS__', { value: internals, writable: false });
  Object.defineProperty(window, '__TAURI_EVENT_PLUGIN_INTERNALS__', {
    value: {
      unregisterListener(event, eventId) {
        const set = listeners.get(event);
        if (set) set.delete(eventId);
      },
    },
    writable: false,
  });
  Object.defineProperty(window, 'isTauri', { get: () => true });
  function emitLocal(event, payload) {
    const set = listeners.get(event);
    if (!set) return;
    for (const handler of Array.from(set)) {
      const entry = CALLBACKS.get(handler);
      if (!entry) { set.delete(handler); continue; }
      if (entry.once) { CALLBACKS.delete(handler); set.delete(handler); }
      // Tauri delivers the listener registration id in `event.id`; `once()`
      // uses that id to unlisten itself after the first delivery.
      entry.fn({ event, id: handler, payload });
    }
  }
  const registerLocal = (event, id) => {
    if (!listeners.has(event)) listeners.set(event, new Set());
    listeners.get(event).add(id);
    return id;
  };
  const originalInvoke = internals.invoke;
  internals.invoke = async (command, args = {}, options) => {
    if (command === 'plugin:event|listen') {
      return registerLocal(args.event, args.handler);
    }
    if (command === 'plugin:event|unlisten') {
      const set = listeners.get(args.event);
      if (set) set.delete(args.eventId);
      return null;
    }
    return originalInvoke(command, args, options);
  };
  window.addEventListener('chrome.webview', () => {}, { once: true });
  const dispatch = (message) => {
    if (!message || typeof message !== 'object') return;
    if (message.type === 'invoke-reply') {
      const entry = PENDING.get(message.callback);
      if (!entry) return;
      PENDING.delete(message.callback);
      if (message.ok) entry.resolve(message.data);
      else entry.reject(message.error ?? { message: 'Unknown error' });
      return;
    }
    if (message.type === 'tauri://event') {
      emitLocal(message.event, message.payload);
      return;
    }
    if (message.type === 'tauri://callback') {
      const entry = CALLBACKS.get(message.callback);
      if (entry) entry.fn(message.data);
    }
  };
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener('message', (e) => dispatch(e.data));
  }
  window.__NK_HOST_DISPATCH__ = dispatch;
})();
""";
    public static string Build() => Script;
}
