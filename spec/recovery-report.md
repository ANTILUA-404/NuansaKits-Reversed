# Laporan Pemulihan Source — NuansaKits 0.2.36

## Tujuan

Memulihkan source aplikasi `D:\REVERSE\NuansaKits` ke
`D:\REVERSE\NuansaKits_REVERSED` tanpa rekonstruksi tebakan, memakai REA dan
Ghidra 12.2 dari repo NSA.

## Target

| Item | Nilai |
|---|---|
| File | `D:\REVERSE\NuansaKits\nuansakits.exe` (asli, tidak diubah) |
| Ukuran | 16.615.424 byte |
| SHA-256 | `fc2ab8ec7d62caf9d6f4357f6f3ca89dddf43b2fa3b862445791b75e9bc1cfa4` |
| Format | PE32+ (x86-64) |
| Framework | Rust + Tauri 2.12.5 |
| Versi | 0.2.36 — Nuansa Studio (2026) |
| Entry RVA | `0x00A81F08` |

## Hasil

**121 file sumber byte-exact (4.370.213 byte)** dipulihkan ke
[`recovered/`](recovered/README.md), semuanya dengan offset + SHA-256 di
`recovered/manifest.json`:

| Kategori | File | Byte |
|---|---:|---:|
| Frontend web (React/Vite + CSS + HTML + PNG/WebP) | 19 | 3.396.902 |
| Skill Roblox (24 × SKILL.md + reference) | 48 | 668.257 |
| Skill NuansaKits (25 SKILL.md) | 25 | 114.086 |
| Skill Blender (SKILL.md + 6 referensi + 16 skrip bpy) | 23 | 145.165 |
| Bridge JS (`nk-convert.js`, `nk-hook.js`) | 2 | 17.987 |
| Rig JSON (R15, R6) | 2 | 6.560 |
| Halaman HTML return-to-app | 1 | 434 |
| Skrip Luau bridge (rig creature Claude Design) | 1 | 20.822 |

Validasi yang sudah lolos:

- 121/121 hash manifest cocok.
- `index-By9nNiUQ.js` dan `webview-B2UfkkNv.js` lolos kompilasi ES module.
- `nk-convert.js` lolos kompilasi async/ESM; `nk-hook.js` lolos `vm.Script`.
- 96 file `.md`/`.py` berakhir di batas yang wajar (tidak terpotong).
- `prompts/bridge-rig.luau` persis string NUL-terminated (20.822 B) dan berakhir
  `return list\nend\n`.
- Magic PNG (`89504e47…`) dan WebP (`52494646…57454250`) benar.

## Arsitektur yang terbukti dari binary

- **28 modul backend** (string `src\*.rs`): `account`, `accounts`, `agent`,
  `animxfer` (Animation Transfer), `assets`, `avatar`, `capture`, `cdbridge`
  (Claude Design bridge), `checkpoint`, `eyes`, `lib`, `memory`, `native`,
  `objattach`, `obsidian`, `platform`, `presence`, `providers`, `remote`,
  `rigs`, `rpc`, `settings`, `shots`, `skillimport`, `skills`, `studio`,
  `uistyle`, `voice`.
- **Crate root** `nuansakits_lib` (dari simbol `nuansakits_lib::AppState`).
- **116 crate** terdeteksi, termasuk Tauri/wry, hyper, rustls, image,
  brotli-decompressor, discord-rich-presence, cpal, encoding_rs.
- **26 perintah Tauri** yang dipanggil frontend, mis. `agent_start`,
  `agent_prompt`, `list_roblox_studios`, `search_game_tree`,
  `inspect_instance`, `start_stop_play`, `blender_mcp`, `skill_save`,
  `update_install`.
- **Jembatan Claude Design**: `nk-convert.js` (16.103 B) dan `nk-hook.js`
  (1.884 B), dengan kontrak `window.__nk = { THREE, model, name, bones, moves,
  rest }`.

## Batas yang jujur

Source Rust **tidak dapat** dipulihkan persis dari binary. Ghidra 12.2
menganalisis 16 MB menjadi 12.115 fungsi anonim dan 5.521 string terdefinisi;
simbol Rust di-strip. Decompiled Rust hanyalah aproksimasi, jadi tidak
disajikan sebagai source asli. Yang disajikan sebagai "source asli" hanya
materi yang memang tersimpan verbatim di binary (frontend, skill, skrip,
template, rig, prompt).

## Tooling

- REA 7.0.0 (MCP) — orkestrasi analisis, tabel aset, provider Ghidra.
- Ghidra 12.2 PUBLIC (NSA, rilis resmi) — import & analisis native.
- Temurin JDK 25 — runtime Ghidra.
- Node v24.22.1 — skrip ekstraksi/validasi.

## Lokasi deliverable

- [`recovered/`](recovered/) — 121 file sumber exact + `manifest.json`.
- [`recovered/README.md`](recovered/README.md) — inventaris & provenance rinci.
- [`recovered/rust-src-modules.txt`](recovered/rust-src-modules.txt) — modul backend.
- [`recovered/rust-crates.txt`](recovered/rust-crates.txt) — dependency.
- [`recovered/frontend/invoke-commands.txt`](recovered/frontend/invoke-commands.txt) — perintah Tauri.
- `_triage/` — skrip dan data bukti mentah.
