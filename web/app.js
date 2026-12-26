// SPDX-License-Identifier: GPL-3.0-or-later
// Giao diện HOLO Clean. Khóa dịch là câu tiếng Việt gốc: t('...'), bản tiếng Anh ở en.js.
'use strict';
const S = {
  page: 'home', drives: [], settings: { Lang: 'vi' }, summary: null, junk: null, junkSel: new Set(), lists: {}, sel: new Set(),
  dup: { tab: 'all', q: '', sort: 'size', pick: 'all', view: localStorage.getItem('cl.dupview') || 'list', pg: 1, id: 0, opt: false, secs: 0 },
  big: { drive: 'all', kind: 'all', tag: 'all', q: '', sort: 'size', view: localStorage.getItem('cl.bigview') || 'list', pg: 1, id: 0, opt: false },
  old: { drive: 'all', kind: 'all', tag: 'all', q: '', sort: 'old', view: localStorage.getItem('cl.oldview') || 'list', pg: 1, id: 0, opt: false },
  mv: { tab: 'tip', id: '', size: new Map(), to: {} },
  dv: { tab: 'all', q: '', pg: 1, id: '', sort: 'size', proj: '', age: '', view: localStorage.getItem('cl.devview') || 'list' },
  st: { tab: 'all', q: '', pg: 1, id: '', sort: 'mem', view: localStorage.getItem('cl.startview') || 'list' },
  app: { tab: 'all', q: '', pg: 1, id: 0 }, appIcons: new Map(),
  busy: null, bg: null, panel: false, up: null, upBusy: false, more: false, menu: false, path: '', folder: null, q: '', shown: 200, sort: localStorage.getItem('cl.sort') || 'size',
};
const $ = (q) => document.querySelector(q);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
const t = (k, p) => {
  let s = S.settings.Lang === 'en' ? (window.EN[k] ?? k) : k;
  for (const n in p) s = s.replaceAll(`{${n}}`, p[n]);
  return s;
};
const size = (b) => {
  if (b < 1024) return `${Math.max(0, b)} B`;
  let i = 0; do { b /= 1024; i++; } while (b >= 1024 && i < 4);
  return `${b >= 100 || i === 1 ? Math.round(b) : b.toFixed(1)} ${['KB', 'MB', 'GB', 'TB'][i - 1]}`;
};
const num = (n) => Number(n).toLocaleString(S.settings.Lang === 'en' ? 'en-US' : 'vi-VN');
const date = (ms) => (ms ? new Date(ms).toLocaleDateString(S.settings.Lang === 'en' ? 'en-GB' : 'vi-VN') : '');
const stamp = (ms) => new Date(ms).toLocaleString(S.settings.Lang === 'en' ? 'en-GB' : 'vi-VN', { dateStyle: 'short', timeStyle: 'short' });
const icon = (n) => `<img src="icons/${n}.png" alt="">`;

/* ---------- gọi lõi ---------- */
let seq = 0; const waits = new Map();
const post = (method, args) => window.chrome.webview.postMessage({ method, args });
const call = (method, args) => new Promise((ok, no) => { const id = ++seq; waits.set(id, [ok, no]); window.chrome.webview.postMessage({ id, method, args }); });
window.chrome.webview.addEventListener('message', ({ data: m }) => {
  if (m.ev === 'progress') { if (m.slot === 'update') drawUp(m.data); else if (S.busy && S.busy.slot === m.slot) { S.busy.p = m.data; drawBusy(); } else if (S.bg && m.slot === 'index') { S.bg.p = m.data; drawBg(); } return; }
  const w = waits.get(m.id); if (!w) return; waits.delete(m.id);
  if (m.ok) w[0](m.data); else w[1](new Error(m.error));
});
const reason = (s) => {
  const b = s.match(/^(.*): bỏ qua vì (.*) đang chạy$/);
  if (b) return `${t(b[1])}: ${t('Hãy đóng {n} trước', { n: b[2] })}`;
  const i = s.lastIndexOf(': '); return i < 0 ? t(s) : `${t(s.slice(0, i))}: ${t(s.slice(i + 2))}`; };
function toast(msg, err) {
  const d = document.createElement('div'); d.className = `toast${err ? ' err' : ''}`; d.textContent = msg;
  $('#toasts').append(d); setTimeout(() => d.remove(), err ? 7000 : 4000);
}
async function guard(fn) { try { return await fn(); } catch (e) { toast(t(e.message), true); return undefined; } }
// Việc người dùng đang chờ. slot 'index' dùng chung kết quả quét nên phải nhường nhau với việc chạy nền
async function job(title, slot, fn, page = S.page) {
  if (S.busy) { toast(t('Đang có việc khác chạy, hãy chờ xong hoặc bấm Dừng.'), true); return undefined; }
  if (slot === 'index' && S.bg?.kind === 'scan') { toast(t('Đang quét ổ đĩa, hãy chờ xong hoặc bấm Dừng.'), true); return undefined; }
  S.busy = { title, slot, page, p: null };
  const paused = slot === 'index' && S.bg; // đang đo nền: tạm dừng rồi đo tiếp sau
  if (paused) { paused.quiet = true; post('cancel', { slot: 'index' }); await paused.done; }
  draw();
  try { return await guard(fn); } finally { S.busy = null; draw(); if (paused) setTimeout(measure); }
}
// Việc chạy nền: quét và đo thư mục tự sinh. Các trang vẫn dùng được bình thường
async function background(kind, method) {
  if (S.bg || S.busy?.slot === 'index') { toast(t('Đang có việc khác chạy, hãy chờ xong hoặc bấm Dừng.'), true); return undefined; }
  let end; const me = S.bg = { kind, p: null, t0: Date.now(), rest: 0, pausedAt: 0, done: new Promise((ok) => { end = ok; }) };
  draw();
  const r = await guard(() => call(method));
  S.bg = null; if (r) S.summary = r;
  end(); if (!me.quiet) draw();
  return r;
}

/* ---------- khung ---------- */
const NAV = () => [
  ['home', 'n-home', t('Trang chủ')], ['junk', 'n-junk', t('Dọn dẹp rác'), S.junk && junkTotal() ? size(junkTotal()) : ''],
  ['analyze', 'n-disk', t('Phân tích dung lượng')], ['dup', 'n-dup', t('Tệp trùng lặp'), S.summary?.dup > 0 ? size(S.summary.dup) : ''],
  ['large', 'n-large', t('Tệp dung lượng lớn')], ['old', 'n-old', t('Tệp lâu không dùng')],
  ['apps', 'n-apps', t('Gỡ cài đặt ứng dụng')], ['startup', 'n-startup', t('Quản lý khởi động')], ['move', 'open', t('Di chuyển dữ liệu')], ['dev', 'n-dev', t('Dọn dẹp cho lập trình')],
];
const MORE = () => [['ai', t('Dữ liệu AI')], ['empty', t('Thư mục rỗng')], ['history', t('Lịch sử dọn dẹp')], ['tools', t('Công cụ Windows')]];

function draw() {
  const scroll = $('.page')?.scrollTop ?? 0, same = draw.last === S.page; draw.last = S.page;
  const focus = document.activeElement?.id;
  $('#app').innerHTML = `<div class="resize-top" data-win="top"></div><aside>
    <div class="brand" data-win="drag">${icon('app')}<div><b>HOLO <i>Clean</i></b><span>${t('Dọn đúng chỗ, xóa đúng thứ.')}</span></div></div>
    <nav>${NAV().map(([id, ic, name, badge]) => `<button data-go="${id}" class="${S.page === id ? 'on' : ''}">${icon(ic)}<span>${name}</span>${badge ? `<em>${badge}</em>` : ''}</button>`).join('')}
      <button data-act="more" aria-expanded="${S.more}">${icon('n-more')}<span>${t('Công cụ khác')}</span><i class="chev ${S.more ? 'up' : ''}"></i></button>
      ${S.more ? MORE().map(([id, name]) => `<button data-go="${id}" class="sub ${S.page === id ? 'on' : ''}"><span>${name}</span></button>`).join('') : ''}</nav>
    ${S.bg && !panelOn() ? `<div class="bgbox"><b>${bgTitle()}</b><span class="bgp">&nbsp;</span><div class="track ind ${S.bg.pausedAt ? 'held' : ''}"><i></i></div><div class="acts">${S.bg.kind === 'scan' ? `<button class="link" data-act="scanPanel">${t('Xem tiến độ')}</button>` : ''}<button class="link" data-act="bgCancel">${t('Dừng')}</button></div></div>` : ''}
    <div class="free">${icon('crown')}<div><b>HOLO Clean</b><span>${t('Miễn phí, không quảng cáo')}</span><button class="link" id="ver" data-act="checkUpdate" title="${t('Kiểm tra bản mới')}">${t('Phiên bản {v}', { v: esc(S.version || '') })}</button></div></div></aside>
  <main><div class="bar" data-win="drag"><button class="set" data-go="settings">${icon('n-settings')}${t('Cài đặt')}</button>
    <button class="win" data-win="min" aria-label="${t('Thu nhỏ')}"><svg viewBox="0 0 16 16"><path d="M1 8h14"/></svg></button>
    <button class="win" data-win="max" aria-label="${t('Phóng to')}"><svg viewBox="0 0 16 16"><rect x="1.5" y="1.5" width="13" height="13" rx="1"/></svg></button>
    <button class="win x" data-win="close" aria-label="${t('Đóng')}"><svg viewBox="0 0 16 16"><path d="M1.5 1.5l13 13m0-13l-13 13"/></svg></button></div>
  ${upBar()}<div class="page">${S.busy && S.busy.page === S.page ? (S.busy.slot === 'move' && S.busy.move ? moveView() : busyView()) : PAGES[S.page]()}</div></main>`;
  drawBg(); fillShots();
  document.querySelectorAll('[data-some]').forEach((el) => { el.indeterminate = true; });
  if (same) $('.page').scrollTop = scroll;
  if (focus) { const f = document.getElementById(focus); if (f) { f.focus(); if (f.type === 'search') f.setSelectionRange(f.value.length, f.value.length); } }
}
// Dải báo bản mới, ẩn được riêng từng phiên bản
const upBar = () => (!S.up?.newer || (S.up.latest === localStorage.getItem('cl.hideup') && !S.upBusy) ? '' : `<div class="upd" role="status"><span>${S.upBusy ? `${t('Đang tải bản {v}', { v: esc(S.up.latest) })} <span id="upp"></span>` : t('Có phiên bản mới {v}.', { v: esc(S.up.latest) })}</span>
    ${S.upBusy ? `<button class="btn sm" data-act="upCancel">${t('Dừng')}</button>` : `<button class="btn sm" data-tool="release">${S.up.canInstall ? t('Xem có gì mới') : t('Xem và tải về')}</button>${S.up.canInstall ? `<button class="btn sm pri" data-act="update">${t('Cập nhật ngay')}</button>` : ''}<button class="btn sm" data-act="upHide" aria-label="${t('Ẩn thông báo phiên bản này')}" title="${t('Ẩn thông báo phiên bản này')}">✕</button>`}</div>`);
const drawUp = (p) => { const el = $('#upp'); if (el) el.textContent = `${size(p.done)} / ${size(p.total)}`; };
const bgTitle = () => (S.bg.pausedAt ? t('Đã tạm dừng quét') : S.bg.kind === 'scan' ? t('Đang quét ổ đĩa...') : t('Đang đo thư mục tự sinh...'));
function drawBg() {
  drawClock();
  const p = S.bg?.p; if (!p) return;
  document.querySelectorAll('.bgp').forEach((el) => { el.textContent = `${num(p.files)} ${t('tệp')}, ${size(p.bytes)}`; el.title = p.path || ''; });
  const put = (id, v) => { const el = document.getElementById(id); if (el && el.textContent !== v) el.textContent = v; };
  if (!p.drives || !$('#scanbox')) return;
  put('sc-files', num(p.files)); put('sc-bytes', size(p.bytes)); put('sc-count', t('{n} ổ đĩa', { n: num(p.drives.length) }));
  const box = $('#sc-drives'), html = p.drives.map((d, i) => `<div class="sd">${icon('drive')}<div><b>${t('Ổ')} ${esc(d.name.slice(0, 2))}${d.kind ? ` (${d.kind})` : ''}</b><small id="sd-p${i}">&nbsp;</small><div class="track" id="sd-t${i}"><i></i></div></div><span class="cnt">${icon('file')}<span id="sd-f${i}"></span></span></div>`).join('');
  if (box.childElementCount !== p.drives.length) box.innerHTML = html;
  p.drives.forEach((d, i) => {
    put(`sd-p${i}`, d.done ? t('Đã quét xong') : `${S.bg.pausedAt ? t('Tạm dừng ở') : t('Đang quét')}: ${d.path}`); $(`#sd-p${i}`).title = d.path;
    put(`sd-f${i}`, `${num(d.files)} ${t('tệp')}`); $(`#sd-t${i}`).className = `track ${d.done ? 'full' : 'flow'} ${S.bg.pausedAt ? 'held' : ''}`;
  });
  put('sr-large', `${num(p.large)} ${t('tệp')}`); put('sr-largeb', size(p.largeBytes)); put('sr-old', `${num(p.old)} ${t('tệp')}`); put('sr-oldb', size(p.oldBytes));
  put('sr-empty', `≈ ${num(p.empty)} ${t('thư mục')}`); put('sr-dev', `${num(p.dev)} ${t('thư mục')}`);
}
// Đồng hồ không tính lúc tạm dừng
function drawClock() {
  const el = $('#sc-time'), b = S.bg; if (!el || !b) return;
  const s = Math.floor(((b.pausedAt || Date.now()) - b.t0 - b.rest) / 1000), two = (n) => String(n).padStart(2, '0');
  el.textContent = `${s >= 3600 ? `${Math.floor(s / 3600)}:` : ''}${two(Math.floor(s / 60) % 60)}:${two(s % 60)}`;
}
setInterval(drawClock, 500);
// Màn đang quét: hiện khi chưa có kết quả nào, hoặc khi người dùng bấm quét / xem tiến độ ở trang Phân tích dung lượng
const NEED = ['analyze', 'dup', 'large', 'old', 'empty'];
const panelOn = () => S.bg?.kind === 'scan' && !S.busy && ((S.page === 'analyze' && (S.panel || !S.summary?.live || !S.folder)) || (NEED.includes(S.page) && !S.summary?.live));
function scanPanel() {
  const st = (ic, name, id) => `<div class="st">${icon(ic)}<div><span>${name}</span><b id="${id}">${id === 'sc-time' ? '00:00' : '0'}</b></div></div>`;
  const re = (ic, name, id, sub) => `<div class="re">${icon(ic)}<div><span>${name}</span><b id="${id}">0</b>${sub}</div></div>`;
  const held = !!S.bg.pausedAt;
  return `<div class="card scan" id="scanbox"><div class="stop"><div class="pic ${held ? 'held' : ''}"><i class="orb"></i>${icon('scan')}</div>
      <div class="info"><h2>${held ? t('Đã tạm dừng quét') : t('Đang quét ổ đĩa')}</h2><p>${t('Quét chỉ đọc, không sửa hoặc xóa dữ liệu.')}</p>
      <div class="sts">${st('clock', t('Thời gian đã quét'), 'sc-time')}${st('file', t('Số tệp đã quét'), 'sc-files')}${st('data', t('Dung lượng đã phân tích'), 'sc-bytes')}${st('drive', t('Số ổ đĩa'), 'sc-count')}</div></div></div>
    <div class="sds" id="sc-drives"></div>
    <div class="go"><button class="btn pri" data-act="scanPause">${held ? `<svg class="ply" viewBox="0 0 16 16"><path d="M4 2l10 6-10 6z"/></svg>${t('Quét tiếp')}` : `<svg class="ply" viewBox="0 0 16 16"><path d="M3 2h3.500v12H3zM9.500 2H13v12H9.500z"/></svg>${t('Tạm dừng')}`}</button>
      <button class="btn" data-act="bgCancel"><i class="sq"></i>${t('Hủy quét')}</button>${S.page === 'analyze' && S.summary?.live && S.folder ? `<button class="btn" data-act="scanOld">${t('Xem kết quả trước')}</button>` : ''}</div></div>
    <div class="card tmp"><h3>${t('Kết quả tạm thời')} <small>(${t('từ dữ liệu đã quét')})</small></h3><div class="res">
      ${re('large', t('Tệp lớn'), 'sr-large', '<small id="sr-largeb">0 B</small>')}${re('old', t('Tệp cũ'), 'sr-old', '<small id="sr-oldb">0 B</small>')}
      ${re('empty', t('Thư mục rỗng'), 'sr-empty', '')}${re('dev', t('Dọn cho lập trình'), 'sr-dev', `<small>${t('Đo dung lượng sau khi quét')}</small>`)}
      <div class="re dupn">${icon('dup')}<div><b>${t('Tệp trùng lặp')}</b><small>${t('Cần kiểm tra riêng để so sánh nội dung tệp (chậm hơn).')}</small></div></div></div></div>`;
}
const busyView = () => `<div class="card busy"><h2>${S.busy.title}</h2><p id="bp">&nbsp;</p><div class="track ind" id="bt"><i></i></div><button class="btn" data-act="cancel">${t('Dừng')}</button></div>`;
function drawBusy() {
  const el = $('#bp'), p = S.busy?.p; if (!el || !p) return;
  if (S.busy.move) return drawMove(p);
  if (p.total) {
    el.textContent = `${size(p.done)} / ${size(p.total)}  ${p.path}`;
    $('#bt').className = 'track'; $('#bt i').style.width = `${Math.min(100, (p.done / p.total) * 100)}%`;
  } else el.textContent = `${num(p.files)} ${t('tệp')}, ${size(p.bytes)}${p.path ? `  ${p.path}` : p.stage ? `  ${t(p.stage)}` : ''}`;
}
const head = (ic, title, lead, acts = '') => `<div class="hd">${icon(ic)}<div><h1>${title}</h1><p class="lead">${lead}</p></div><div class="acts">${acts}</div></div>`;
const blank = (ic, title, text, btn = '') => `<div class="card empty">${icon(ic)}<h2>${title}</h2><p>${text}</p>${btn}</div>`;

/* ---------- trang ---------- */
const junkTotal = () => (S.junk || []).filter((c) => (c.group === 'system' || c.group === 'browser') && c.on && !c.busy).reduce((a, c) => a + c.size, 0);
const needScan = (ic, title, lead) => head(ic, title, lead) + (panelOn() ? scanPanel() : beforeScan());
function beforeScan() {
  const pt = (ic, a, b) => `<div class="st">${icon(ic)}<div><b>${a}</b><span>${b}</span></div></div>`;
  return `<div class="card pre"><div class="stop"><div class="pic">${icon('scan')}<i class="orb"></i></div><div class="info"><h2>${t('Cần quét ổ đĩa trước')}</h2><p>${t('Một lần quét dùng chung cho mọi mục, thường mất từ vài chục giây đến vài phút.')}</p><button class="btn pri" data-act="scan">${t('Quét ổ đĩa')}</button></div></div>
    <div class="sts">${pt('lock', t('Chỉ đọc'), t('Chỉ xem tên và dung lượng tệp, không sửa hay xóa.'))}${pt('clock', t('Chạy nền'), t('Vẫn dùng được các mục khác, tạm dừng hoặc hủy lúc nào cũng được.'))}${pt('drive', t('Ở lại trên máy'), t('Tên tệp và kết quả quét không gửi đi đâu.'))}</div>
    <div class="sds">${S.drives.map((d) => `<div class="sd">${icon('drive')}<div><b>${t('Ổ')} ${esc(d.name.slice(0, 2))}${d.label ? ` ${esc(d.label)}` : ''}</b><small>${S.settings.SkipDrives.includes(d.name) ? t('Bỏ qua khi quét, đổi trong Cài đặt') : t('Còn trống {a} trên {b}', { a: size(d.free), b: size(d.total) })}</small>${bar(((d.total - d.free) / d.total) * 100, d.free / d.total < 0.1 ? 'r' : '')}</div><span class="cnt">${Math.round(((d.total - d.free) / d.total) * 100)}%</span></div>`).join('')}</div></div>`;
}
const scanBtn = () => (S.bg?.kind === 'scan' ? '' : `<button class="btn" data-act="scan">${icon('refresh')}${t('Quét lại')}</button>`);
const stale = () => (S.summary?.stale ? `<div class="note">${icon('history')}<span>${t('Kết quả lúc {n}, chỉ để xem. Quét lại xong mới xóa được.', { n: stamp(S.summary.time) })} ${S.bg?.kind === 'scan' ? t('Đang quét lại...') : ''}</span>${S.bg ? '' : `<button class="btn sm" data-act="scan">${t('Quét lại')}</button>`}</div>` : '');
const bar = (p, c = '') => `<div class="track"><i class="${c}" style="width:${Math.min(100, p)}%"></i></div>`;

const PAGES = {
  home() {
    const d = S.drives.find((x) => x.system) || S.drives[0], s = S.summary, jt = junkTotal();
    if (!d) return '';
    const used = d.total - d.free, pct = (used / d.total) * 100, C = 2 * Math.PI * 88;
    const max = s?.top?.[0]?.size || 1;
    const tiles = [
      ['junk', 'junk', t('Dọn dẹp rác'), S.junk ? t('Giải phóng {n}', { n: size(jt) }) : t('Đang tính...')],
      ['analyze', 'disk', t('Phân tích dung lượng'), ''],
      ['dup', 'dup', t('Tệp trùng lặp'), s?.dup > 0 ? size(s.dup) : ''],
      ['large', 'large', t('Tệp lớn'), `≥ ${S.settings.LargeMb} MB`],
      ['old', 'old', t('Tệp cũ'), `> ${S.settings.OldMonths} ${t('tháng')}`],
      ['dev', 'dev', t('Dọn cho lập trình'), ''],
    ];
    return `<h1>${t('Xin chào {n}!', { n: esc(S.settings.Name || S.user) })}</h1>
    <p class="lead">${!S.junk ? t('Đang tính dung lượng có thể dọn...') : jt ? t('Phát hiện có {n} dữ liệu có thể dọn dẹp, giúp giải phóng dung lượng máy tính.', { n: size(jt) }) : t('Máy của bạn đang gọn gàng, không có rác đáng kể.')}</p>
    <div class="hero"><div class="ring"><svg viewBox="0 0 206 206"><defs><linearGradient id="g" x1="1" y1="0" x2="0" y2="1"><stop stop-color="var(--accent)"/><stop offset="1" stop-color="var(--accent2)"/></linearGradient></defs>
      <circle cx="103" cy="103" r="88" stroke="var(--track)"/><circle cx="103" cy="103" r="88" stroke="url(#g)" stroke-linecap="round" stroke-dasharray="${(C * pct) / 100} ${C}"/></svg>
      <div><strong>${esc(d.name.slice(0, 2))}</strong><b>${size(d.free)}</b><span>${t('trống')} / ${size(d.total)}</span></div></div>
    <div><div class="legend"><i></i><span>${t('Đã sử dụng')}</span><span><b>${size(used)}</b> (${pct.toFixed(1)}%)</span><i class="f"></i><span>${t('Còn trống')}</span><span><b>${size(d.free)}</b> (${(100 - pct).toFixed(1)}%)</span></div>
      <div class="split"><button data-act="cleanNow" ${jt && !S.busy ? '' : 'disabled'}>${icon('broom')}${t('Dọn dẹp ngay')}${jt ? ` (${size(jt)})` : ''}</button><button data-act="menu" aria-label="${t('Tùy chọn dọn')}"><i class="chev"></i></button>
      ${S.menu ? `<div class="menu"><button data-go="junk">${t('Chọn từng mục để dọn')}</button><button data-act="junkScan">${t('Tính lại dung lượng rác')}</button><button data-act="scan">${t('Quét toàn bộ ổ đĩa')}</button></div>` : ''}</div></div>
    <div class="art"><img class="l" src="icons/hero.png" alt=""><img class="c" src="icons/check.png" alt=""></div></div>
    <div class="tiles">${tiles.map(([go, ic, n, sub]) => `<button class="card" data-go="${go}">${icon(ic)}<b>${n}</b>${sub ? `<span>${sub}</span>` : ''}</button>`).join('')}</div>
    <div class="two"><div class="card"><div class="hdr"><h2>${t('Dung lượng ổ đĩa')}</h2></div>${S.drives.map((x, i) => {
      const p = ((x.total - x.free) / x.total) * 100;
      return `<div class="drive">${icon('drive')}<div><b>${t('Ổ')} ${esc(x.name.slice(0, 2))}${x.label ? ` (${esc(x.label)})` : ''}</b><small>${size(x.total - x.free)} / ${size(x.total)}</small>${bar(p, p > 90 ? 'r' : ['', 'g', 'v'][i % 3])}</div><em>${p.toFixed(1)}%</em></div>`;
    }).join('')}</div>
    <div class="card"><div class="hdr"><h2>${t('Top thư mục chiếm dung lượng')}</h2>${s ? `<button class="link" data-go="analyze">${t('Xem chi tiết')} →</button>` : ''}</div>
    ${s ? `${s.top.slice(0, 5).map((x) => `<button class="top" data-folder="${esc(x.path)}">${icon('folder')}<span title="${esc(x.path)}">${esc(x.path)}</span><em>${size(x.size)}</em><i class="t" style="width:${(x.size / max) * 100}%"></i><i class="chev right"></i></button>`).join('')}<p class="lead" style="font-size:13px;margin-top:9px">${t('Quét lúc {n}', { n: stamp(s.time) })}</p>`
      : `<div class="empty" style="padding:22px"><p>${t('Quét ổ đĩa để biết thư mục nào đang chiếm chỗ nhiều nhất.')}</p><button class="btn pri" data-act="scan">${t('Quét ổ đĩa')}</button></div>`}</div></div>`;
  },

  junk: () => junkPage(['system', 'browser'], 'junk', t('Dọn dẹp rác'), t('File tạm và cache, ứng dụng tự tạo lại được. Xóa thẳng, không qua Thùng rác.')),
  ai: () => junkPage(['ai'], 'ai', t('Dữ liệu AI'), t('Model AI đã tải về máy. Không mục nào được tích sẵn vì tải lại rất lâu.')),

  analyze() {
    const lead = t('Bấm vào thư mục để xem bên trong.');
    if (panelOn() || !S.summary?.live || !S.folder) return needScan('disk', t('Phân tích dung lượng'), lead);
    const f = S.folder, max = Math.max(1, f.files[0]?.size || 0, ...f.kids.map((k) => k.size));
    const parts = f.path ? f.path.replace(/\\$/, '').split('\\') : [];
    return head('disk', t('Phân tích dung lượng'), lead, scanBtn()) + stale() +
      `<div class="crumb"><button data-folder="">${t('Máy này')}</button>${parts.map((p, i) => `<i class="chev right"></i><button data-folder="${esc(i ? parts.slice(0, i + 1).join('\\') : `${p}\\`)}">${esc(p)}</button>`).join('')}<span class="tag">${size(f.size)}</span><small>${t('Dung lượng thật trên đĩa')}</small></div>
      ${S.summary.devPending ? `<div class="note">${icon('warn')}<span>${t('Còn {n} thư mục tự sinh trong dự án (node_modules, vendor, build) chưa đo, nên số liệu chưa đủ.', { n: num(S.summary.devPending) })}</span>${S.bg || S.summary.stale ? '' : `<button class="btn sm" data-act="devMeasure">${t('Đo tiếp')}</button>`}</div>` : ''}
      ${f.unread ? `<div class="note">${icon('warn')}<span>${t('Một số thư mục hệ thống không đọc được nên số đo có thể thấp hơn thực tế.')}</span></div>` : ''}
      <div class="card">${f.kids.map((k) => `<div class="an">${icon(f.path ? 'folder' : 'drive')}<button class="p" style="text-align:left" data-folder="${esc(k.path)}" title="${esc(k.path)}">${esc(k.name)}${k.pending ? ` <span class="tag w">${t('Chưa đo hết')}</span>` : ''}</button>${bar((k.size / max) * 100)}<em>${size(k.size)}</em>${openBtn(k.path)}</div>`).join('')}
      ${f.files.map((k) => `<div class="an">${icon('n-large')}<span class="p">${esc(k.name)}</span>${bar((k.size / max) * 100, 'v')}<em>${size(k.size)}</em>${openBtn(`${f.path.replace(/\\$/, '')}\\${k.name}`)}</div>`).join('')}
      ${(f.gaps || []).map((g) => `<div class="an">${icon('lock')}<span class="p" title="${t('Thư mục không có quyền đọc, điểm khôi phục hệ thống và dữ liệu riêng của Windows.')}">${esc(g.name.slice(0, 2))} ${t('Windows giữ hoặc không đọc được')}</span>${bar((g.size / max) * 100, 'n')}<em>${size(g.size)}</em><span></span></div>`).join('')}
      ${f.kids.length + f.files.length ? '' : `<div class="empty"><p>${f.generated ? t('Thư mục tự sinh của dự án, không hiện chi tiết bên trong.') : t('Thư mục trống')}</p></div>`}</div>`;
  },

  dup() {
    const title = t('Tệp trùng lặp'), lead = t('Tìm các tệp cùng nội dung, luôn giữ lại ít nhất một bản. Bỏ qua dự án lập trình và dữ liệu ứng dụng.');
    if (!S.summary?.live) return needScan('dup', title, lead);
    const L = S.lists.dup, start = `<button class="btn ${L ? '' : 'pri'}" data-act="dupScan" ${S.summary.stale || S.bg?.kind === 'scan' ? 'disabled' : ''}>${L ? t('Quét lại') : t('Tìm tệp trùng lặp')}</button>`;
    if (!L) return head('dup', title, lead) + stale() + blank('dup', t('Sẵn sàng so sánh'), t('Đọc nội dung các file có cùng dung lượng, từ {n} MB trở lên. Nhiều video lớn thì sẽ lâu, bạn có thể dừng bất cứ lúc nào.', { n: S.settings.DupMb }), start);
    if (!L.rows.length) return head('dup', title, lead, start) + blank('check', t('Không có tệp trùng lặp'), '');
    return head('dup', title, lead) + stale() + dupPage(L);
  },

  large() {
    const title = t('Tệp dung lượng lớn'), lead = t('Các tệp từ {n} trở lên. Mục có nhãn khóa chỉ để xem.', { n: mbName(S.settings.LargeMb) }), L = S.lists.large;
    if (!S.summary?.live) return needScan('large', title, lead);
    return head('large', title, lead) + (L ? stale() + bigPage(L) : '');
  },
  old() {
    const title = t('Tệp lâu không dùng'), lead = t('Tệp từ 10 MB không được sửa hay mở trong hơn {n} tháng. Windows có thể không ghi đủ lần mở gần nhất, hãy xem kỹ trước khi xóa.', { n: S.settings.OldMonths }), L = S.lists.old;
    if (!S.summary?.live) return needScan('old', title, lead);
    return head('old', title, lead) + (L ? stale() + bigPage(L) : '');
  },
  empty: () => filePage('empty', t('Thư mục rỗng'), t('Không chiếm dung lượng, chỉ làm rối mắt. Bỏ qua thư mục trong dự án lập trình.'), ''),

  move() {
    const title = `${t('Di chuyển dữ liệu ứng dụng')} <span class="beta">Beta</span>`, lead = t('Giải phóng ổ hệ thống bằng cách chuyển dữ liệu sang ổ khác. Bản cũ luôn được giữ tới khi bạn tự xóa.');
    return head('open', title, lead) + (S.lists.move ? movePage(S.lists.move) : '');
  },

  dev() {
    const title = t('Dọn dẹp cho lập trình'), lead = t('Cache công cụ và thư mục tự sinh trong dự án. Không mục nào được tích sẵn.');
    return head('dev', title, lead) + (S.junk ? devPage() : blank('dev', t('Đang tính...'), ''));
  },

  apps() {
    const L = S.lists.apps, title = t('Gỡ cài đặt ứng dụng'), lead = t('Mở trình gỡ cài đặt chính thức của từng ứng dụng. Dung lượng do ứng dụng tự khai báo.');
    return head('n-apps', title, lead) + (L ? appPage(L) : '');
  },

  startup() {
    const L = S.lists.startup, title = t('Quản lý khởi động'), lead = t('Tắt bớt để máy khởi động nhanh hơn. Chỉ tắt chứ không xóa, bật lại lúc nào cũng được.');
    return head('startup', title, lead) + (L ? startPage(L) : '');
  },

  history() {
    const L = S.lists.history || [], K = { junk: t('Dọn dẹp rác'), large: t('Tệp dung lượng lớn'), old: t('Tệp lâu không dùng'), dup: t('Tệp trùng lặp'), dev: t('Dọn dẹp cho lập trình'), move: t('Di chuyển dữ liệu'), empty: t('Thư mục rỗng') };
    return head('history', t('Lịch sử dọn dẹp'), t('Chỉ lưu trên máy này.'), `<button class="btn" data-tool="bin">${t('Mở Thùng rác')}</button>${L.length ? `<button class="btn" data-act="historyClear">${t('Xóa lịch sử')}</button>` : ''}`) +
      (L.length ? `<div class="card">${L.map((h) => `<div class="row" style="grid-template-columns:minmax(0,1fr) auto"><div><b>${K[h.kind] || esc(h.kind)}</b><small>${stamp(h.time)}, ${num(h.files)} ${t('mục')}${h.skipped ? `, ${t('bỏ qua {n}', { n: num(h.skipped) })}` : ''}</small></div><span class="sz">${size(h.bytes)}</span></div>`).join('')}</div>` : blank('history', t('Chưa dọn lần nào'), ''));
  },

  tools: () => head('tools', t('Công cụ Windows'), t('Những phần cần quyền quản trị thì nên để công cụ chính thức của Windows làm.')) +
    `<div class="card">${[['cleanmgr', t('Dọn đĩa (Disk Cleanup)'), t('Dọn file cập nhật Windows, bản Windows cũ.')], ['storage', t('Bộ nhớ (Storage Sense)'), t('Tự động dọn file tạm và Thùng rác theo lịch.')], ['apps', t('Ứng dụng và tính năng'), t('Gỡ cả ứng dụng cài từ Microsoft Store.')], ['bin', t('Mở Thùng rác'), t('Xem lại, khôi phục hoặc xóa hẳn.')]]
      .map(([id, n, d]) => `<div class="row" style="grid-template-columns:minmax(0,1fr) auto"><div><b>${n}</b><small>${d}</small></div><button class="btn sm" data-tool="${id}">${t('Mở')}</button></div>`).join('')}</div>`,

  settings() {
    const s = S.settings, sel = (k, o) => `<select data-set="${k}">${o.map(([v, n]) => `<option value="${v}" ${s[k] === v ? 'selected' : ''}>${n}</option>`).join('')}</select>`;
    const f = (n, d, c) => `<div class="field"><div><b>${n}</b>${d ? `<small>${d}</small>` : ''}</div>${c}</div>`;
    const sw = (kind, v, on, label) => `<button class="sw ${on ? 'on' : ''}" role="switch" aria-checked="${!!on}" aria-label="${esc(label)}" data-${kind}="${esc(v)}"></button>`;
    const n = (k, min, max) => `<input type="number" data-set="${k}" min="${min}" max="${max}" value="${s[k]}">`;
    return head('n-settings', t('Cài đặt'), `HOLO Clean ${esc(S.version)}`) +
      `<div class="sec"><h2>${t('Giao diện')}</h2><div class="card">${f(t('Tên gọi'), t('Hiện ở lời chào trang chủ'), `<input type="text" data-set="Name" maxlength="40" value="${esc(s.Name)}" placeholder="${esc(S.user)}">`)}
      ${f(t('Ngôn ngữ'), '', sel('Lang', [['vi', 'Tiếng Việt'], ['en', 'English']]))}${f(t('Chế độ màu'), '', sel('Mode', [['system', t('Theo Windows')], ['light', t('Sáng')], ['dark', t('Tối')]]))}
      ${f(t('Màu chủ đạo'), '', `<div class="sws">${[['blue', '#1463f3'], ['green', '#0c8a4a'], ['violet', '#6d3fe0'], ['orange', '#c2500a'], ['pink', '#c42472']].map(([k, c]) => `<button data-accent="${k}" class="${s.Accent === k ? 'on' : ''}" style="background-color:${c}" aria-label="${k}"></button>`).join('')}</div>`)}</div></div>
      <div class="sec"><h2>${t('Quét và dọn')}</h2><div class="card">${f(t('Tệp lớn từ (MB)'), '', n('LargeMb', 10, 100000))}${f(t('Tệp cũ hơn (tháng)'), '', n('OldMonths', 1, 120))}${f(t('Tìm trùng từ (MB)'), t('Nhỏ hơn thì tìm kỹ hơn nhưng lâu hơn'), n('DupMb', 1, 10000))}${f(t('Di chuyển dữ liệu: chỉ hiện từ (GB)'), t('Đặt 0 để hiện tất cả'), n('MoveGb', 0, 1000))}${f(t('Giữ file tạm trong (giờ)'), t('Tối thiểu 24 giờ, để không xóa nhầm file đang dùng'), n('TempHours', 24, 8760))}</div></div>
      <div class="sec"><h2>${t('Ổ đĩa cần quét')}</h2><div class="card">${S.drives.map((x) => f(`${t('Ổ')} ${esc(x.name.slice(0, 2))}${x.label ? ` (${esc(x.label)})` : ''}`, '', sw('drive', x.name, !s.SkipDrives.includes(x.name), x.name))).join('')}</div></div>
      <div class="sec"><h2>${t('Kết quả quét')}</h2><div class="card">${f(t('Lưu kết quả quét'), t('Mở lại là thấy ngay. Tệp lưu trên máy này có tên thư mục và tên các tệp lớn. Tắt đi là xóa luôn.'), sw('flag', 'KeepScan', s.KeepScan, t('Lưu kết quả quét')))}${f(t('Tự quét lại khi mở'), t('Chạy nền sau khi hiện kết quả lần trước'), sw('flag', 'AutoScan', s.AutoScan, t('Tự quét lại khi mở')))}${f(t('Xóa kết quả đã lưu'), t('Gồm danh sách thư mục, tệp và mã so sánh tệp trùng'), `<button class="btn sm" data-act="forget">${t('Xóa')}</button>`)}</div></div>
      <div class="sec"><div class="hdr"><h2>${t('Thư mục loại trừ')}</h2><button class="btn sm" data-act="exclude">${t('Thêm thư mục')}</button></div><div class="card">${s.Excluded.map((x) => `<div class="field"><span>${esc(x)}</span><button class="btn sm" data-unexclude="${esc(x)}">${t('Bỏ')}</button></div>`).join('') || `<div class="field"><small>${t('Không bao giờ xóa gì trong các thư mục này. Chưa có thư mục nào.')}</small></div>`}</div></div>
      <div class="sec"><h2>${t('Cập nhật')}</h2><div class="card">${f(t('Phiên bản {v}', { v: esc(S.version) }), S.up?.newer ? t('Có phiên bản mới {v}.', { v: esc(S.up.latest) }) : '', `<button class="btn sm" data-act="checkUpdate">${t('Kiểm tra bản mới')}</button>`)}${f(t('Tự kiểm tra bản mới'), t('Mỗi ngày một lần khi mở ứng dụng, hỏi trang phát hành trên GitHub. Không gửi tên tệp hay kết quả quét.'), sw('flag', 'UpdateCheck', s.UpdateCheck, t('Tự kiểm tra bản mới')))}</div></div>
      <div class="sec"><h2>${t('Giới thiệu và điều khoản')}</h2><div class="card">${f(t('Phần mềm tự do, giấy phép GPL-3.0'), t('Cung cấp nguyên trạng, không bảo hành. Tác giả không chịu trách nhiệm với bản do người khác sửa hoặc đóng gói lại.'), `<button class="btn sm" data-act="terms">${t('Xem điều khoản')}</button>`)}${f(t('Dữ liệu của HOLO Clean'), t('Cài đặt, lịch sử và kết quả quét nằm trên máy này, không gửi đi đâu.'), `<button class="btn sm" data-tool="data">${t('Mở')}</button>`)}</div></div>`;
  },
};
/* ---------- tệp trùng lặp ---------- */
const KIND = () => ({ image: t('Ảnh'), video: t('Video'), audio: t('Nhạc'), doc: t('Tài liệu'), zip: t('Tệp nén'), other: t('Khác') });
const TILE = { image: 'k-image', video: 'k-video', audio: 'k-audio', zip: 'k-zip', word: 'k-word', excel: 'k-excel', ppt: 'k-ppt' };
const OFFICE = { doc: 'word', docx: 'word', rtf: 'word', odt: 'word', xls: 'excel', xlsx: 'excel', csv: 'excel', ods: 'excel', ppt: 'ppt', pptx: 'ppt' };
const kindTile = (k, path = '') => `<img class="kt" src="icons/${TILE[(k === 'doc' && OFFICE[path.slice(path.lastIndexOf('.') + 1).toLowerCase()]) || k] || 'k-doc'}.png" alt="">`;
const base = (p) => p.slice(p.lastIndexOf('\\') + 1);
// Giữ phần cuối của đường dẫn: các bản trùng thường chỉ khác nhau ở đó
const tail = (p, n) => (p.length <= n ? p : `${p.slice(0, 3)}…${p.slice(3 - n)}`);
const lead1 = (g) => g.files[g.files.length - 1]; // bản mới nhất, là bản mặc định giữ lại
const extras = (g) => g.files.slice(0, -1).map((f) => f.id);
const picked = (g) => g.files.filter((f) => S.sel.has(f.id)).length;
const typeName = (g) => typeOf(lead1(g).path, g.kind);
const typeOf = (p, kind) => { const n = base(p), i = n.lastIndexOf('.'), x = i > 0 && n.length - i < 7 ? n.slice(i + 1).toUpperCase() : ''; return `${kind === 'other' ? t('Tệp') : KIND()[kind]} ${esc(x)}`.trim(); };
const media = new Map(); // ảnh xem trước đã lấy: khóa là cỡ + đường dẫn
const keyOf = (f, big) => `${big ? 'b' : 's'}|${f.path}`;
const facts = (m) => (!m ? '' : m.w ? `${m.w} × ${m.h}` : m.kbps ? `${m.kbps} kbps` : '');
const thumb = (f, kind, big) => { const m = media.get(keyOf(f, big)); return `<span class="th" data-th="${f.id}" data-k="${kind}" data-p="${esc(f.path)}" ${big ? 'data-big' : ''}>${m?.img ? `<img src="${m.img}" alt="">` : kindTile(kind, f.path)}</span>`; };
const shot = (g, big) => thumb(lead1(g), g.kind, big);
const factOf = (f) => { const x = facts(media.get(keyOf(f, true))) || facts(media.get(keyOf(f))); return `<span data-fact="${f.id}">${x ? ` · ${x}` : ''}</span>`; };
let shotRun = 0; const asking = new Map(); // đang hỏi dở: vẽ lại màn thì chờ tiếp, không hỏi lần nữa
// Lấy lần lượt từng ảnh của trang đang xem, đổi trang thì bỏ phần còn lại
async function fillShots() {
  const run = ++shotRun; if (S.busy) return;
  for (const { id, k, p, big } of [...document.querySelectorAll('[data-th]')].map((e) => ({ id: e.dataset.th, k: e.dataset.k, p: e.dataset.p, big: 'big' in e.dataset })).sort((a, b) => b.big - a.big)) { // ảnh lớn của mục đang xem lấy trước
    if (!['image', 'video', 'audio'].includes(k)) continue;
    const key = keyOf({ path: p }, big);
    if (!media.has(key)) {
      if (media.size > 600) media.clear();
      if (!asking.has(key)) asking.set(key, call('preview', { id, big }).catch(() => null).then((got) => { media.set(key, got || {}); asking.delete(key); }));
      await asking.get(key);
      if (run !== shotRun) return;
    }
    const m = media.get(key) || {}, at = document.querySelector(`[data-th="${id}"]${big ? '[data-big]' : ':not([data-big])'}`);
    if (at && m.img && at.querySelector('.kt')) at.innerHTML = `<img src="${m.img}" alt="">`;
    if (facts(m)) document.querySelectorAll(`[data-fact="${id}"]`).forEach((x) => { x.textContent = ` · ${facts(m)}`; });
  }
}
const tabOf = (g) => (g.kind === 'zip' ? 'other' : g.kind);
function dupRows(L) {
  const D = S.dup, q = D.q.trim().toLowerCase();
  const l = L.rows.filter((g) => (D.tab === 'all' || tabOf(g) === D.tab) && (!q || g.files.some((f) => f.path.toLowerCase().includes(q))) && (D.pick === 'all' || (picked(g) > 0) === (D.pick === 'yes')));
  const total = (g) => g.size * g.files.length;
  const how = { size: (a, b) => total(b) - total(a), sizeAsc: (a, b) => total(a) - total(b), count: (a, b) => b.files.length - a.files.length || total(b) - total(a), name: (a, b) => base(lead1(a).path).localeCompare(base(lead1(b).path), 'vi', { numeric: true }), new: (a, b) => lead1(b).time - lead1(a).time };
  return l.sort(how[D.sort] || how.size);
}
const viewBtns = (attr, now) => [['list', t('Dạng danh sách'), '<path d="M2 4h12M2 8h12M2 12h12"/>'], ['grid', t('Dạng lưới'), '<path d="M2.500 2.500h4v4h-4zM9.500 2.500h4v4h-4zM2.500 9.500h4v4h-4zM9.500 9.500h4v4h-4z"/>']].map(([v, name, p]) => `<button data-${attr}="${v}" class="${now === v ? 'on' : ''}" title="${name}" aria-label="${name}"><svg viewBox="0 0 16 16">${p}</svg></button>`).join('');
function pager(n, at) {
  if (n < 2) return '';
  const set = [...new Set([1, n, at - 1, at, at + 1, ...(at < 4 ? [2, 3, 4] : []), ...(at > n - 3 ? [n - 1, n - 2, n - 3] : [])])].filter((x) => x > 0 && x <= n).sort((a, b) => a - b);
  const b = (to, text, off, label) => `<button data-pg="${to}" ${off ? 'disabled' : ''} aria-label="${label}">${text}</button>`;
  return `<div class="pgr">${b(1, '«', at === 1, t('Trang đầu'))}${b(at - 1, '‹', at === 1, t('Trang trước'))}${set.map((x, i) => `${i && x - set[i - 1] > 1 ? '<i>…</i>' : ''}<button data-pg="${x}" class="${x === at ? 'on' : ''}" ${x === at ? 'aria-current="page"' : ''}>${x}</button>`).join('')}${b(at + 1, '›', at === n, t('Trang sau'))}${b(n, '»', at === n, t('Trang cuối'))}</div>`;
}
function dupPage(L) {
  const D = S.dup, off = S.summary.stale, list = dupRows(L), per = D.view === 'grid' ? 12 : 8, pages = Math.max(1, Math.ceil(list.length / per));
  D.pg = Math.min(Math.max(1, D.pg), pages);
  const rows = list.slice((D.pg - 1) * per, D.pg * per);
  if (!rows.some((g) => g.id === D.id)) D.id = rows[0]?.id || 0;
  const cur = rows.find((g) => g.id === D.id), n = (k) => L.rows.filter((g) => tabOf(g) === k).length;
  const st = (ic, name, v) => `<div class="st">${icon(ic)}<div><span>${name}</span><b>${v}</b></div></div>`;
  const opt = (v, now, name) => `<option value="${v}" ${now === v ? 'selected' : ''}>${name}</option>`;
  const box = (g) => { const p = picked(g); return `<input type="checkbox" data-grp="${g.id}" ${p >= g.files.length - 1 ? 'checked' : ''} ${p && p < g.files.length - 1 ? 'data-some' : ''} ${off ? 'disabled' : ''} aria-label="${t('Chọn bản thừa, giữ bản mới nhất')}" title="${t('Chọn bản thừa, giữ bản mới nhất')}">`; };
  let bytes = 0; L.rows.forEach((g) => { bytes += picked(g) * g.size; });
  const allOn = list.length > 0 && list.every((g) => picked(g) >= g.files.length - 1), bin = (b, ids, id) => `<button class="btn pri" data-trash="dup" data-bytes="${b}" ${id ? `data-only="${id}"` : ''} ${ids ? '' : 'disabled'}>${ids ? t('Đưa {n} tệp vào Thùng rác ({s})', { n: num(ids), s: size(b) }) : t('Đưa vào Thùng rác')}</button>`;
  const names = KIND(), secs = D.secs ? `. ${t('Thời gian')}: ${String(Math.floor(D.secs / 60)).padStart(2, '0')}:${String(D.secs % 60).padStart(2, '0')}` : '';
  return `<div class="card dsum"><div class="stop"><div class="pic">${icon('dupdone')}<i class="orb"></i></div><div class="info"><h2>${t('Đã tìm thấy {n} nhóm tệp trùng lặp', { n: num(L.total) })}</h2><p>${t('Tổng {n} tệp ({s}) có nội dung giống nhau.', { n: num(L.files), s: size(L.bytes + L.keep) })}</p>
      <div class="sts">${st('folder', t('Nhóm trùng lặp'), num(L.total))}${st('file', t('Tổng số tệp'), num(L.files))}${st('data', t('Dung lượng có thể dọn'), size(L.bytes))}${st('leaf', t('Còn lại sau khi dọn'), size(L.keep))}</div></div></div>
      <div class="ddone">${icon('check')}<div><b>${t('Quét hoàn tất')}</b><small>${t('Đã so sánh nội dung bằng SHA-256')}${secs}</small></div>
        <button class="btn" data-act="dupScan" ${off || S.bg?.kind === 'scan' ? 'disabled' : ''}>${icon('refresh')}${t('Quét lại')}</button>
        <div class="dopt"><button class="btn" data-act="dupOpt" aria-expanded="${D.opt}">${icon('sliders')}${t('Tùy chọn quét')}<i class="chev ${D.opt ? 'up' : ''}"></i></button>${D.opt ? `<div class="menu"><p>${t('Chỉ so tệp từ dung lượng này trở lên. Áp dụng khi quét lại.')}</p>${[1, 5, 10, 50, 100].map((m) => `<button data-dupmb="${m}" aria-pressed="${S.settings.DupMb === m}">${m} MB${S.settings.DupMb === m ? ' ✓' : ''}</button>`).join('')}</div>` : ''}</div></div></div>
  <div class="dgrid"><div class="card dlist"><div class="tabs">${[['all', t('Tất cả'), L.rows.length], ...Object.keys(names).map((k) => [k, names[k], n(k)])].filter((x) => x[2]).map(([k, name, c]) => `<button data-dtab="${k}" class="${D.tab === k ? 'on' : ''}">${k === 'all' ? '' : kindTile(k)}${name} (${num(c)})</button>`).join('')}</div>
    <div class="dfil"><input type="search" id="dq" value="${esc(D.q)}" placeholder="${t('Tìm tên tệp, thư mục...')}" aria-label="${t('Tìm tên tệp, thư mục...')}">
      <select id="dsort" aria-label="${t('Sắp xếp')}">${opt('size', D.sort, t('Dung lượng: lớn nhất'))}${opt('sizeAsc', D.sort, t('Dung lượng: nhỏ nhất'))}${opt('count', D.sort, t('Nhiều bản nhất'))}${opt('new', D.sort, t('Mới sửa nhất'))}${opt('name', D.sort, t('Tên: A đến Z'))}</select>
      <select id="dpick" aria-label="${t('Lọc nhóm')}">${opt('all', D.pick, t('Mọi nhóm'))}${opt('yes', D.pick, t('Đã chọn'))}${opt('no', D.pick, t('Chưa chọn'))}</select>
      <div class="vw">${viewBtns('dview', D.view)}</div></div>
    <div class="dr dh"><input type="checkbox" id="dall" ${allOn ? 'checked' : ''} ${off || !list.length ? 'disabled' : ''} aria-label="${t('Chọn bản thừa của mọi nhóm đang lọc')}" title="${t('Chọn bản thừa của mọi nhóm đang lọc')}"><span style="grid-column:span 2">${t('Nhóm tệp trùng lặp')}</span>${D.view === 'grid' ? '' : `<span class="c">${t('Số tệp')}</span><span class="c">${t('Dung lượng')}</span><span>${t('Vị trí')}</span><span></span>`}</div>
    <div class="${D.view === 'grid' ? 'dtiles' : ''}">${rows.map((g) => { const f = lead1(g), nm = esc(base(f.path)); return D.view === 'grid'
      ? `<div class="dt ${g.id === D.id ? 'on' : ''}" data-grow="${g.id}">${box(g)}${shot(g)}<button data-grow="${g.id}" title="${nm}">${nm}</button><small>${num(g.files.length)} ${t('tệp')}, ${size(g.size * g.files.length)}</small></div>`
      : `<div class="dr ${g.id === D.id ? 'on' : ''}" data-grow="${g.id}">${box(g)}${shot(g)}<div class="p"><b class="p" title="${nm}">${nm}</b><small class="p">${typeName(g)}${factOf(lead1(g))}</small></div><span class="c">${num(g.files.length)} ${t('tệp')}</span><b class="c">${size(g.size * g.files.length)}</b><div class="p loc">${g.files.slice(0, 2).map((x) => `<small class="p" title="${esc(x.path)}">${esc(tail(x.path.slice(0, x.path.lastIndexOf('\\')) || x.path, 24))}</small>`).join('')}</div><button class="exp" data-grow="${g.id}" aria-label="${t('Xem chi tiết nhóm')}"><i class="chev right"></i></button></div>`; }).join('') || `<div class="empty"><p>${t('Không tìm thấy')}</p></div>`}</div>
    <div class="dfoot"><span>${S.sel.size ? t('Đã chọn {n} tệp, {s}', { n: num(S.sel.size), s: size(bytes) }) : t('{n} nhóm', { n: num(list.length) })}</span>${pager(pages, D.pg)}${S.sel.size ? `<div class="acts"><button class="btn sm" data-act="none">${t('Bỏ chọn')}</button><button class="btn sm pri" data-trash="dup" data-bytes="${bytes}">${t('Đưa tất cả đã chọn vào Thùng rác')}</button></div>` : ''}</div></div>
  <div class="card dinfo" id="dinfo">${!cur ? `<div class="empty"><p>${t('Chọn một nhóm để xem chi tiết.')}</p></div>` : `<h3>${t('Xem chi tiết nhóm')}</h3><div class="dprev">${shot(cur, true)}<div><b title="${esc(base(lead1(cur).path))}">${esc(base(lead1(cur).path))}</b><small>${typeName(cur)}${factOf(lead1(cur))}</small><small>${t('Dung lượng')}: ${size(cur.size)}</small><small>${t('Số tệp trùng')}: ${num(cur.files.length)}</small></div></div>
    <h3>${t('Danh sách tệp trong nhóm ({n} tệp)', { n: num(cur.files.length) })}</h3><div class="dfs">${cur.files.map((f) => { const on = S.sel.has(f.id), last = !on && cur.files.length - picked(cur) <= 1; return `<div class="df ${on ? 'on' : ''}"><input type="checkbox" data-id="${f.id}" ${on ? 'checked' : ''} ${off || last ? 'disabled' : ''} aria-label="${esc(f.path)}"><div class="fp" title="${esc(f.path)}">${esc(tail(f.path, 90))}<small>${t('Sửa')} ${date(f.time)}${last ? ` <span class="tag">${t('Bản giữ lại')}</span>` : ''}</small></div>${openBtn(f.path)}</div>`; }).join('')}</div>
    ${off ? '' : `<div class="dact">${bin(picked(cur) * cur.size, picked(cur), cur.id)}<button class="btn" data-act="dupNone" ${picked(cur) ? '' : 'disabled'}>${t('Bỏ chọn')}</button></div>`}`}</div></div>`;
}
/* ---------- tệp dung lượng lớn ---------- */
const canPick = (f) => !f.locked;
const mbName = (m) => (m >= 1000 ? `${String(m / 1000).replace('.', ',')} GB` : `${m} MB`);
const tagOf = (f) => (f.locked ? 'lock' : f.project ? 'project' : f.linked ? 'linked' : f.kind);
const tagName = (f) => (f.locked ? LOCK()[f.locked] : f.project ? t('Dự án') : f.linked ? t('Có tên khác') : KIND()[f.kind]);
const LOCK1 = () => ({ system: t('Hệ thống'), app: t('Ứng dụng'), data: t('Quan trọng'), excluded: t('Đã loại trừ') });
const tagHtml = (f) => `<span class="lb l-${tagOf(f)}" title="${tagName(f)}">${f.locked ? icon('lock') : ''}<span class="p">${f.locked ? LOCK1()[f.locked] : tagName(f)}</span></span>`;
const big = () => (S.page === 'old' ? S.old : S.big); // hai màn dùng chung khung, mỗi màn nhớ bộ lọc riêng
const monthName = (m) => (m % 12 ? t('{n} tháng', { n: m }) : t('{n} năm', { n: m / 12 }));
const ago = (ms) => { const m = Math.max(1, Math.floor((Date.now() - ms) / 2629800000)); return t('hơn {n}', { n: m < 12 ? t('{n} tháng', { n: m }) : t('{n} năm', { n: Math.floor(m / 12) }) }); };
function bigRows(L) {
  const B = big(), q = B.q.trim().toLowerCase();
  const l = L.rows.filter((f) => (B.kind === 'all' || f.kind === B.kind) && (B.drive === 'all' || f.path.toUpperCase().startsWith(B.drive)) && (!q || f.path.toLowerCase().includes(q))
    && (B.tag === 'all' || (B.tag === 'sel' ? S.sel.has(f.id) : B.tag === 'open' ? canPick(f) : tagOf(f) === B.tag)));
  const how = { size: (a, b) => b.size - a.size, sizeAsc: (a, b) => a.size - b.size, old: (a, b) => a.time - b.time, new: (a, b) => b.time - a.time, name: (a, b) => base(a.path).localeCompare(base(b.path), 'vi', { numeric: true }) };
  return l.sort(how[B.sort] || how.size);
}
function bigPage(L) {
  const B = big(), isOld = S.page === 'old', off = S.summary.stale, names = KIND(), min = isOld ? S.settings.OldMonths : S.settings.LargeMb, sizes = isOld ? [3, 6, 12, 24] : [100, 500, 1000, 5000, 10000], minName = isOld ? monthName : mbName, when = isOld ? t('Lần dùng cuối') : t('Ngày sửa');
  if (!L.kinds.some((k) => k.kind === B.kind)) B.kind = 'all';
  if (!L.drives.some((d) => d.name === B.drive)) B.drive = 'all';
  const list = bigRows(L), per = B.view === 'grid' ? 12 : 10, pages = Math.max(1, Math.ceil(list.length / per));
  B.pg = Math.min(Math.max(1, B.pg), pages);
  const rows = list.slice((B.pg - 1) * per, B.pg * per); if (!rows.some((f) => f.id === B.id)) B.id = rows[0]?.id || 0;
  const cur = rows.find((f) => f.id === B.id), pickable = list.filter(canPick), allOn = pickable.length > 0 && pickable.every((f) => S.sel.has(f.id)), some = !allOn && pickable.some((f) => S.sel.has(f.id));
  let bytes = 0; L.rows.forEach((f) => { if (S.sel.has(f.id)) bytes += f.size; });
  const pc = (a, b) => `${(b ? (a / b) * 100 : 0).toFixed(1)}%`;
  const st = (ic, v, name) => `<div class="st">${icon(ic)}<div><b>${v}</b><span>${name}</span></div></div>`, opt = (v, now, name) => `<option value="${v}" ${now === v ? 'selected' : ''}>${name}</option>`;
  const box = (f) => `<input type="checkbox" data-id="${f.id}" ${S.sel.has(f.id) ? 'checked' : ''} ${off || !canPick(f) ? 'disabled' : ''} aria-label="${esc(f.path)}">`, dir = (f) => f.path.slice(0, f.path.lastIndexOf('\\') + 1);
  const ext = (f) => { const n = base(f.path), i = n.lastIndexOf('.'); return i > 0 && n.length - i < 7 ? esc(n.slice(i + 1).toUpperCase()) : ''; };
  const line = (ic, name, v) => `<div>${ic}<span>${name}</span><b>${v}</b></div>`;
  return `<div class="card dsum bsum"><div class="stop"><div class="pic fold">${icon(isOld ? 'old' : 'folder')}<i class="orb"></i>${icon(isOld ? 'clock' : 'lens')}</div><div class="info"><h2>${!L.total ? (isOld ? t('Không có tệp nào không dùng trong hơn {n}', { n: monthName(min) }) : t('Không có tệp nào từ {n} trở lên', { n: mbName(min) })) : isOld ? t('Tìm thấy {n} tệp lâu không dùng', { n: num(L.total) }) : t('Tìm thấy {n} tệp lớn', { n: num(L.total) })}</h2><p>${t('Tổng dung lượng')}: ${size(L.bytes)} (${t('chiếm {n} dung lượng đã quét', { n: pc(L.bytes, L.scanned) })})</p>
      <div class="sts">${st('large', `${num(L.total)} ${t('tệp')}`, `≥ ${isOld ? '10 MB' : mbName(min)}`)}${st('data', size(L.bytes), t('Tổng dung lượng'))}${L.drives.slice().sort((a, b) => b.size - a.size).slice(0, 2).sort((a, b) => (a.name < b.name ? -1 : 1)).map((d) => st('drive', `${t('Ổ')} ${esc(d.name.slice(0, 2))}`, `${size(d.size)} (${pc(d.size, L.bytes)})`)).join('')}</div></div></div></div>
  <div class="bmin"><b>${isOld ? t('Thời gian không dùng') : t('Kích thước tối thiểu')}:</b>${sizes.map((m) => `<button data-bigmb="${m}" class="${min === m ? 'on' : ''}" aria-pressed="${min === m}">≥ ${minName(m)}</button>`).join('')}
    <div class="dopt"><button data-act="bigOpt" class="${sizes.includes(min) ? '' : 'on'}" aria-expanded="${B.opt}">${sizes.includes(min) ? t('Tùy chỉnh...') : `≥ ${minName(min)}`}</button>${B.opt ? `<div class="menu"><p>${isOld ? t('Không dùng trong bao nhiêu tháng (1 đến 120)') : t('Từ bao nhiêu MB trở lên (10 đến 100.000)')}</p><div class="bset"><input type="number" id="bmb" min="${isOld ? 1 : 10}" max="${isOld ? 120 : 100000}" value="${min}" aria-label="${isOld ? t('tháng') : 'MB'}"><button class="btn sm pri" data-act="bigApply">${t('Áp dụng')}</button></div></div>` : ''}</div>
    <span class="gap"></span><select id="bsort" aria-label="${t('Sắp xếp')}">${opt('size', B.sort, t('Dung lượng: lớn nhất'))}${opt('sizeAsc', B.sort, t('Dung lượng: nhỏ nhất'))}${opt('new', B.sort, isOld ? t('Mới dùng nhất') : t('Mới sửa nhất'))}${opt('old', B.sort, isOld ? t('Lâu không dùng nhất') : t('Lâu không sửa nhất'))}${opt('name', B.sort, t('Tên: A đến Z'))}</select><div class="vw">${viewBtns('bview', B.view)}</div></div>
  <div class="dgrid"><div class="card dlist"><div class="dfil"><input type="search" id="bq" value="${esc(B.q)}" placeholder="${t('Tìm tên tệp, thư mục...')}" aria-label="${t('Tìm tên tệp, thư mục...')}">
      <select id="bdrive" aria-label="${t('Ổ đĩa')}">${opt('all', B.drive, t('Mọi ổ đĩa'))}${L.drives.map((d) => opt(esc(d.name), B.drive, `${t('Ổ')} ${esc(d.name.slice(0, 2))}`)).join('')}</select>
      <select id="bkind" aria-label="${t('Loại')}">${opt('all', B.kind, t('Mọi loại tệp'))}${L.kinds.map((k) => opt(k.kind, B.kind, `${names[k.kind]} (${num(k.count)})`)).join('')}</select>
      <select id="btag" aria-label="${t('Nhãn')}">${opt('all', B.tag, t('Mọi nhãn'))}${isOld ? opt('linked', B.tag, t('Có tên khác')) : opt('open', B.tag, t('Có thể dọn')) + opt('lock', B.tag, t('Bị khóa')) + opt('project', B.tag, t('Dự án'))}${opt('sel', B.tag, t('Đã chọn'))}</select>
      ${S.bg?.kind === 'scan' ? '' : `<button class="btn ref" data-act="scan" title="${t('Quét lại')}" aria-label="${t('Quét lại')}">${icon('refresh')}</button>`}</div>
    <div class="dr br dh"><input type="checkbox" id="ball" ${allOn ? 'checked' : ''} ${some ? 'data-some' : ''} ${off || !pickable.length ? 'disabled' : ''} aria-label="${t('Chọn mọi tệp đang lọc')}" title="${t('Chọn mọi tệp đang lọc')}"><span style="grid-column:span 2">${t('Tên tệp')}</span>${B.view === 'grid' ? '' : `<span class="cp">${t('Đường dẫn')}</span><span class="c">${t('Dung lượng')}</span><span>${t('Loại')}</span><span>${when}</span><span>${t('Nhãn')}</span>`}</div>
    <div class="${B.view === 'grid' ? 'dtiles' : ''}">${rows.map((f) => { const nm = esc(base(f.path)); return B.view === 'grid'
      ? `<div class="dt ${f.id === B.id ? 'on' : ''}" data-brow="${f.id}">${box(f)}${thumb(f, f.kind)}<button data-brow="${f.id}" title="${nm}">${nm}</button><small>${size(f.size)}</small>${f.locked || f.project ? tagHtml(f) : ''}</div>`
      : `<div class="dr br ${f.id === B.id ? 'on' : ''}" data-brow="${f.id}">${box(f)}${thumb(f, f.kind)}<div class="p"><button class="p bn" data-brow="${f.id}" title="${nm}">${nm}</button><small class="p sp" title="${esc(f.path)}">${esc(tail(dir(f), 40))}</small></div><span class="p cp" title="${esc(f.path)}">${esc(tail(dir(f), 34))}</span><b class="c">${size(f.size)}</b><span class="p">${ext(f)}</span><span>${date(f.time)}</span>${tagHtml(f)}</div>`; }).join('') || `<div class="empty"><p>${t('Không tìm thấy')}</p></div>`}</div></div>
  <div class="card dinfo" id="dinfo">${!cur ? `<div class="empty"><p>${t('Chọn một tệp để xem chi tiết.')}</p></div>` : `<h3>${t('Xem chi tiết tệp')}</h3><div class="bprev">${thumb(cur, cur.kind, true)}</div><b class="bname">${esc(base(cur.path))}</b>
    <div class="bdl">${line(icon('data'), t('Dung lượng'), `${size(cur.size)} <small>(${num(cur.size)} byte)</small>`)}${line(icon('n-old'), when, isOld ? `${date(cur.time)} <small>(${ago(cur.time)})</small>` : stamp(cur.time))}${line(icon('folder'), t('Vị trí'), esc(dir(cur)))}${line(kindTile(cur.kind, cur.path), t('Loại'), `${typeOf(cur.path, cur.kind)}${factOf(cur)}`)}${line(icon(cur.locked ? 'lock' : 'n-large'), t('Nhãn'), tagName(cur))}</div>
    ${cur.locked ? `<div class="note">${icon('lock')}<span>${t('Tệp này bị khóa để tránh xóa nhầm, chỉ để xem.')}</span></div>` : cur.linked ? `<div class="note">${icon('warn')}<span>${t('File này còn tên khác trên ổ đĩa. Xóa một tên không giải phóng dung lượng.')}</span></div>` : cur.project ? `<div class="note">${icon('warn')}<span>${t('Tệp nằm trong dự án lập trình, xóa có thể làm hỏng dự án.')}</span></div>` : ''}
    <div class="dact"><button class="btn" data-open="${esc(cur.path)}">${icon('open')}${t('Mở vị trí')}</button>${!cur.locked && ['image', 'video', 'audio'].includes(cur.kind) ? `<button class="btn" data-play="${cur.id}">${kindTile(cur.kind)}${cur.kind === 'image' ? t('Xem ảnh') : t('Phát')}</button>` : ''}</div>`}</div></div>
  <div class="foot bfoot"><span>${S.sel.size ? t('Đã chọn {n} tệp, {s}', { n: num(S.sel.size), s: size(bytes) }) : `${num(list.length)} ${t('tệp')}${L.total > L.rows.length ? `. ${t('Chỉ hiện {n} tệp lớn nhất', { n: num(L.rows.length) })}` : ''}`}</span>${pager(pages, B.pg)}<div class="acts">${S.sel.size ? `<button class="btn" data-act="none">${t('Bỏ chọn')}</button>` : ''}<button class="btn pri" data-trash="${isOld ? 'old' : 'large'}" data-bytes="${bytes}" ${S.sel.size && !off ? '' : 'disabled'}>${S.sel.size ? t('Đưa {n} tệp vào Thùng rác ({s})', { n: num(S.sel.size), s: size(bytes) }) : t('Đưa vào Thùng rác')}</button></div></div>`;
}
async function bigMin(m) {
  const page = S.page, B = big(), clamp = (a, b, d) => Math.max(a, Math.min(b, Math.round(m) || d));
  B.opt = false; B.pg = 1; await save(page === 'old' ? { OldMonths: clamp(1, 120, 6) } : { LargeMb: clamp(10, 100000, 100) });
  const i = await call('init'); if (i.summary && S.summary?.live) S.summary = i.summary;
  await load(page);
}
/* ---------- di chuyển dữ liệu ứng dụng ---------- */
const MVTILE = { ...DEVTOOL0(), ollama: ['AI', '#111827'], hf: ['HF', '#ca8a04'], androidsdk: ['SDK', '#15803d'], avd: ['AVD', '#15803d'], docker: ['Dkr', '#1d63ed'] };
function DEVTOOL0() { return { gradle: ['Gradle', '#0f766e'], npm: ['npm', '#cb3837'], composer: ['PHP', '#7a5c3e'], pip: ['pip', '#3572a5'], pub: ['Dart', '#0284c7'], nuget: ['.NET', '#6d28d9'] }; }
const mvMin = () => S.settings.MoveGb * 1073741824; // nhỏ hơn mức này thì ẩn, chỉnh trong Cài đặt
const mvAuto = (x) => x.kind === 'env' || x.kind === 'folder';
const mvCan = (x) => mvAuto(x) && !x.state && !x.why && mvDrives(x).length > 0;
const mvSize = (x) => S.mv.size.get(x.id)?.size ?? 0;
const mvDrives = (x) => S.drives.filter((d) => d.name[0].toUpperCase() !== x.path[0].toUpperCase()).sort((a, b) => b.free - a.free);
const mvDrive = (x) => { const l = mvDrives(x); return l.find((d) => d.name === S.mv.to[x.id]) || l[0]; };
const mvSys = (x) => S.drives.some((d) => d.system && d.name[0].toUpperCase() === x.path[0].toUpperCase());
const mvDone = (x) => x.state === 'moved' || x.state === 'cleaned';
const MVTAB = { tip: (x) => x.state === 'copying' || x.state === 'switching' || x.state === 'moved' || (!x.state && !x.why && x.kind !== 'info' && mvSys(x)), all: () => true, chat: (x) => x.group === 'chat', media: (x) => x.group === 'media', dev: (x) => x.group === 'dev', ai: (x) => x.group === 'ai', other: (x) => x.group === 'other', done: mvDone };
const mvPic = (x) => (x.icon ? `<span class="ai"><img src="${x.icon}" alt=""></span>` : x.kind === 'folder' ? `<span class="ai">${icon('folder')}</span>` : `<span class="vt" style="--c:${(MVTILE[x.id] || [])[1] || '#64748b'}">${esc((MVTILE[x.id] || [x.name.slice(0, 3)])[0])}</span>`);
const mvWay = (x) => (mvDone(x) ? [t('Đã chuyển'), 'dupdone'] : x.kind === 'env' ? [t('Tự động'), 'sliders'] : x.kind === 'folder' ? [t('Thư mục Windows'), 'folder'] : x.kind === 'guide' ? [t('Hướng dẫn chính thức'), 'file'] : [t('Chưa hỗ trợ'), 'warn']);
const mvBtn = (x, big = '') => { const c = `btn ${big || 'sm'}`; return x.state === 'copying' || x.state === 'switching' ? `<button class="${c} pri" data-mvrec="${x.id}">${t('Khôi phục')}</button>` : x.state === 'moved' ? `<button class="${c}" data-mvclean="${x.id}">${t('Xóa bản cũ')}</button>` : mvCan(x) ? `<button class="${c} ${big ? 'pri' : ''}" data-mvrun="${x.id}">${t('Di chuyển')}</button>` : big ? '' : `<button class="${c}" data-mvrow="${x.id}">${x.kind === 'guide' ? t('Hướng dẫn') : t('Chi tiết')}</button>`; };
function movePage(every) {
  const A = S.mv, sys = S.drives.find((d) => d.system), ready = every.every((x) => A.size.has(x.id)), L = every.filter((x) => x.state || mvSize(x) >= mvMin()), rowsAll = [...L].sort((a, b) => mvSize(b) - mvSize(a)), n = (k) => L.filter(MVTAB[k]).length;
  const tip = L.filter((x) => MVTAB.tip(x) && !x.state), sum = (l) => l.reduce((v, x) => v + mvSize(x), 0), rows = rowsAll.filter(MVTAB[A.tab]);
  const cur = rows.find((x) => x.id === A.id) || rows[0], free = rows.filter(mvCan), sel = L.filter((x) => S.sel.has(x.id) && mvCan(x)), allOn = free.length > 0 && free.every((x) => S.sel.has(x.id)), some = !allOn && free.some((x) => S.sel.has(x.id));
  const best = S.drives.filter((d) => !d.system).sort((a, b) => b.free - a.free)[0], low = sys && sys.free / sys.total < 0.1;
  const into = (d) => sel.filter((x) => mvDrive(x)?.name === d.name).reduce((v, x) => v + mvSize(x), 0), out = (d) => sel.filter((x) => x.path[0].toUpperCase() === d.name[0].toUpperCase()).reduce((v, x) => v + mvSize(x), 0);
  const drive = (d) => { const after = d.free - into(d) + out(d), used = (d.total - d.free) / d.total * 100; return `<div class="st mvd">${icon('drive')}<div><b>${t('Ổ')} ${esc(d.name.slice(0, 2))} <small>${d.system ? t('Hệ thống') : esc(d.label || t('Dữ liệu'))}</small></b><span>${t('Còn trống {a} trên {b}', { a: size(d.free), b: size(d.total) })}</span>${bar(used, d.free / d.total < 0.1 ? 'r' : '')}${after !== d.free ? `<span class="mva">${t('Dự kiến còn {n}', { n: size(after) })}</span>` : ''}</div></div>`; };
  const st = (ic, v, name) => `<div class="st">${icon(ic)}<div><b>${v}</b><span>${name}</span></div></div>`, sz = (x) => (A.size.has(x.id) ? size(mvSize(x)) : `<small>${t('Đang đo...')}</small>`);
  const tabs = [['tip', t('Đề xuất')], ['all', t('Tất cả')], ['chat', t('Giao tiếp')], ['media', t('Đồ họa, video')], ['dev', t('Lập trình')], ['ai', t('Dữ liệu AI')], ['other', t('Thư mục Windows')], ['done', t('Đã chuyển')]].filter(([k]) => k === 'tip' || k === A.tab || n(k));
  return `<div class="card dsum bsum"><div class="stop"><div class="pic fold">${icon('drive')}<i class="orb"></i>${icon('open')}</div><div class="info"><h2 class="${low ? 'low' : ''}">${low ? t('Ổ {n} sắp hết dung lượng', { n: esc(sys.name.slice(0, 2)) }) : ready ? t('Có thể chuyển {s} khỏi ổ {n}', { s: size(sum(tip)), n: esc((sys?.name || 'C:').slice(0, 2)) }) : t('Đang đo dữ liệu ứng dụng...')}</h2><p>${best ? (low && ready ? t('Có thể chuyển {s} khỏi ổ {n}', { s: size(sum(tip)), n: esc(sys.name.slice(0, 2)) }) : t('Chọn mục để xem dung lượng dự kiến sau khi chuyển.')) : t('Máy chỉ có một ổ đĩa nên chưa có nơi để chuyển.')}</p>
      <div class="sts mvs">${sys ? drive(sys) : ''}${best ? drive(best) : ''}${st('data', ready ? size(sum(tip.filter(mvAuto))) : '...', t('Tự chuyển được'))}</div></div></div></div>
  <div class="bmin">${tabs.map(([k, name]) => `<button data-mvtab="${k}" class="${A.tab === k ? 'on' : ''}" aria-pressed="${A.tab === k}">${name} (${num(n(k))})</button>`).join('')}<span class="gap"></span><button class="btn ref" data-act="reload" title="${t('Tải lại')}" aria-label="${t('Tải lại')}">${icon('refresh')}</button></div>
  <div class="dgrid"><div class="card dlist"><div class="dr mr dh"><input type="checkbox" id="mvall" ${allOn ? 'checked' : ''} ${some ? 'data-some' : ''} ${free.length ? '' : 'disabled'} aria-label="${t('Chọn các mục tự chuyển được')}" title="${t('Chọn các mục tự chuyển được')}"><span style="grid-column:span 2">${t('Ứng dụng')}</span><span class="c">${t('Dung lượng')}</span><span>${t('Ổ đích')}</span><span class="cp">${t('Phương án')}</span><span></span></div>
    ${rows.map((x) => { const w = mvWay(x), d = mvDrive(x); return `<div class="dr mr ${x === cur ? 'on' : ''}" data-mvrow="${x.id}"><input type="checkbox" data-mvid="${x.id}" ${S.sel.has(x.id) && mvCan(x) ? 'checked' : ''} ${mvCan(x) ? '' : 'disabled'} aria-label="${esc(t(x.name))}">${mvPic(x)}<div class="p"><button class="p bn" data-mvrow="${x.id}">${esc(t(x.name))}</button><small class="p">${esc(t(x.note))}</small><small class="p sp">${w[0]}</small></div><b class="c">${sz(x)}</b>${mvCan(x) ? `<select data-mvto="${x.id}" aria-label="${t('Ổ đích')}">${mvDrives(x).map((o) => `<option value="${esc(o.name)}" ${o.name === d.name ? 'selected' : ''}>${esc(o.name.slice(0, 2))}</option>`).join('')}</select>` : `<span class="dim">${mvDone(x) ? esc(x.to.slice(0, 2)) : ''}</span>`}<span class="tip cp">${icon(w[1])}${w[0]}</span>${mvBtn(x)}</div>`; }).join('')}${rows.length ? '' : `<div class="empty"><p>${ready ? t('Không có mục nào từ {n} GB trở lên.', { n: S.settings.MoveGb }) : t('Đang đo dữ liệu ứng dụng...')}</p></div>`}</div>
  <div class="card dinfo" id="dinfo">${cur ? mvInfo(cur, sz(cur)) : `<div class="empty"><p>${t('Chọn một mục để xem chi tiết.')}</p></div>`}</div></div>
  <div class="foot bfoot"><span>${sel.length ? t('Đã chọn {n} mục, {s}', { n: num(sel.length), s: size(sum(sel)) }) : `${S.settings.MoveGb ? t('Chỉ hiện dữ liệu từ {n} GB trở lên', { n: S.settings.MoveGb }) : t('Đang hiện mọi mức dung lượng')} <button class="link" data-go="settings">${t('Đổi mức')}</button>`}</span><div class="acts">${sel.length ? `<button class="btn" data-act="none">${t('Bỏ chọn')}</button>` : ''}<button class="btn pri" data-act="mvRunAll" ${sel.length ? '' : 'disabled'}>${t('Chuyển đã chọn')}${sel.length ? ` (${num(sel.length)})` : ''}</button></div></div>`;
}
function mvInfo(x, sz) {
  const line = (ic, name, v) => `<div>${icon(ic)}<span>${name}</span><b>${v}</b></div>`, note = (ic, text) => `<div class="note">${icon(ic)}<span>${text}</span></div>`, d = mvDrive(x), broken = x.state === 'copying' || x.state === 'switching';
  return `<h3>${x.kind === 'guide' ? t('Hướng dẫn di chuyển') : t('Chi tiết')}</h3><div class="ahd">${mvPic(x)}<div><b>${esc(t(x.name))}</b><small>${esc(t(x.note))}</small><span class="tip">${icon(mvWay(x)[1])}${mvWay(x)[0]}</span></div></div>
    <div class="bdl">${line('data', t('Dung lượng'), sz)}${line('folder', mvDone(x) ? t('Vị trí cũ') : t('Vị trí'), esc(mvDone(x) ? x.from : x.path))}${mvDone(x) ? line('open', t('Vị trí mới'), esc(x.to)) : mvCan(x) ? line('open', t('Chuyển tới'), esc(d.name + x.sub)) : ''}</div>
    ${broken ? note('warn', t('Lần chuyển trước bị gián đoạn. Bấm Khôi phục để trả về như cũ, dữ liệu gốc vẫn còn.')) : ''}
    ${x.state === 'moved' ? note('warn', `${t('Hãy mở ứng dụng kiểm tra. Ổ cũ chỉ trống thêm sau khi xóa bản cũ.')} ${x.after ? esc(t(x.after)) : ''}`) : ''}
    ${x.why ? note('lock', esc(t(x.why))) : ''}${x.kind === 'info' ? note('lock', t('Chưa có cách chuyển đã kiểm chứng nên app chỉ hiện dung lượng. Đừng tự cắt dán thư mục này.')) : ''}
    ${x.kind === 'guide' ? `<ol class="mvo">${x.steps.map((v) => `<li>${esc(t(v))}</li>`).join('')}</ol><p class="does">${x.id === 'zalo' ? t('Tên menu có thể khác theo phiên bản Zalo. HOLO Clean không đụng vào dữ liệu tin nhắn.') : t('HOLO Clean không tự sửa dữ liệu của ứng dụng này.')}</p>` : ''}
    ${mvCan(x) ? `<ol class="mvo"><li>${t('Chép sang ổ mới, bản gốc giữ nguyên.')}</li><li>${x.kind === 'folder' ? t('So từng tệp với bản gốc.') : t('Đối chiếu số tệp và dung lượng.')}</li><li>${x.kind === 'folder' ? t('Báo Windows dùng vị trí mới.') : t('Đặt biến môi trường để công cụ dùng vị trí mới.')}</li><li>${t('Bạn kiểm tra xong thì xóa bản cũ, hoặc quay lại như trước.')}</li></ol>` : ''}
    ${x.busy.length && (mvCan(x) || x.state === 'moved') ? note('warn', t('Cần đóng trước: {n}', { n: esc(x.busy.join(', ')) })) : ''}
    <div class="dact">${mvBtn(x, 'big')}${x.state === 'moved' ? `<button class="btn" data-mvundo="${x.id}">${t('Quay lại như cũ')}</button>` : ''}${x.kind === 'guide' && x.launch ? `<button class="btn pri" data-mvapp="${x.id}">${t('Mở ứng dụng')}</button>` : ''}${x.kind === 'guide' ? `<button class="btn" data-mvcheck="${x.id}">${t('Kiểm tra lại')}</button>` : ''}</div>
    <div class="dact"><button class="btn" data-open="${esc(mvDone(x) ? x.to : x.path)}">${icon('open')}${t('Mở vị trí')}</button>${x.help ? `<button class="btn" data-mvhelp="${x.id}">${icon('browser')}${t('Trang hướng dẫn')}</button>` : ''}</div>`;
}
const mvOf = (id) => S.lists.move.find((x) => x.id === id);
let mvRun = 0;
async function mvMeasure() {
  const run = ++mvRun;
  for (const x of S.lists.move || []) {
    if (S.mv.size.has(x.id)) continue;
    const v = await call('moveSize', { id: x.id }).catch(() => ({ size: 0, files: 0 }));
    if (run !== mvRun) return; S.mv.size.set(x.id, v); if (S.page === 'move' && !S.busy) draw();
  }
}
const mvLoad = async (ids = []) => { ids.forEach((id) => S.mv.size.delete(id)); S.drives = await call('drives'); await load('move'); };
async function mvStart(list) {
  const one = list.length === 1, x = list[0], total = list.reduce((n, y) => n + mvSize(y), 0);
  const wait = ask(one ? t('Di chuyển {n}?', { n: esc(t(x.name)) }) : t('Di chuyển {n} mục, {s}?', { n: num(list.length), s: size(total) }),
    `<ul>${list.map((y) => `<li><b>${esc(t(y.name))}</b>, ${size(mvSize(y))}<br><small>${esc(y.path)} → ${esc(mvDrive(y).name + y.sub)}</small></li>`).join('')}</ul><p>${t('Bản gốc được giữ lại. Ổ cũ chỉ trống thêm sau khi bạn kiểm tra và bấm Xóa bản cũ.')}</p><label class="ck"><input type="checkbox" id="mvack">${t('Tôi đã đóng các ứng dụng đang dùng dữ liệu này')}</label>`, t('Bắt đầu di chuyển'));
  const yes = $('#modal [data-y]'); yes.disabled = true; $('#mvack').onchange = (e) => { yes.disabled = !e.target.checked; };
  if (!await wait) return;
  let done = 0, last;
  for (const y of list) {
    const r = await mvJob(y, () => call('moveRun', { id: y.id, drive: mvDrive(y).name })); if (!r) break;
    done++; last = y; S.mv.size.delete(y.id);
  }
  if (done) { S.mv.tab = 'done'; S.mv.id = last.id; }
  await mvLoad(); if (done) toast(t('Đã chuyển {n} mục. Hãy kiểm tra ứng dụng rồi xóa bản cũ.', { n: num(done) }));
}
async function mvJob(x, fn) {
  if (S.busy) { toast(t('Đang có việc khác chạy, hãy chờ xong hoặc bấm Dừng.'), true); return undefined; }
  S.busy = { title: t('Đang di chuyển {n}', { n: esc(t(x.name)) }), slot: 'move', page: 'move', move: x, p: null, t0: Date.now(), held: false }; draw();
  try { return await guard(fn); } finally { S.busy = null; draw(); }
}
const moveView = () => { const b = S.busy; return `<div class="card busy mvb">${mvPic(b.move)}<h2>${b.title}</h2><p>${esc(b.move.path)}</p><div class="mvp"><b id="mvpc">0%</b><span id="bp">&nbsp;</span></div><div class="track" id="bt"><i></i></div><p class="p" id="mvf">&nbsp;</p>
  <div class="mvst"><span id="mvs0" class="on">${t('Sao chép')}</span><span id="mvs1">${t('Đối chiếu')}</span><span id="mvs2">${t('Đổi vị trí')}</span></div><div class="acts"><button class="btn" id="mvhold" data-act="mvHold">${b.held ? t('Tiếp tục') : t('Tạm dừng')}</button><button class="btn" data-act="cancel">${t('Hủy di chuyển')}</button></div><small>${t('Hủy lúc nào cũng được, dữ liệu gốc không đổi.')}</small></div>`; };
function drawMove(p) {
  const b = S.busy, now = Date.now(), pc = p.total ? Math.min(100, Math.floor(p.bytes / p.total * 100)) : 0;
  if (b.stage !== p.stage) { b.stage = p.stage; b.t0 = now; }
  const sp = p.bytes / Math.max(1, (now - b.t0) / 1000);
  $('#mvpc').textContent = `${pc}%`; $('#bt i').style.width = `${pc}%`; $('#mvf').textContent = p.path || '';
  $('#bp').textContent = `${size(p.bytes)} / ${size(p.total)}, ${num(p.files)} / ${num(p.count)} ${t('tệp')}${now - b.t0 > 1500 && !b.held ? `, ${size(sp)}/s` : ''}`;
  $('#mvs1').className = p.stage === 'verify' ? 'on' : ''; 
}

/* ---------- dọn dẹp cho lập trình ---------- */
// Hai nguồn gộp chung: cache công cụ (id "j:...", xóa hẳn) và thư mục tự sinh trong dự án (id số, vào Thùng rác)
const DEVTOOL = { gradle: ['Gradle', '#0f766e'], npm: ['npm', '#cb3837'], yarn: ['Yarn', '#2188b6'], pnpm: ['pnpm', '#d97706'], composer: ['PHP', '#7a5c3e'], pip: ['pip', '#3572a5'], pub: ['Dart', '#0284c7'], nuget: ['.NET', '#6d28d9'], vscode: ['VS', '#0b72c4'] };
const DEVDIR = { node_modules: ['npm', '#cb3837'], '.next': ['Next', '#334155'], '.nuxt': ['Nuxt', '#059669'], vendor: ['PHP', '#7a5c3e'], '.dart_tool': ['Dart', '#0284c7'], '.gradle': ['Gradle', '#0f766e'], target: ['Rust', '#b45309'], build: ['build', '#2563eb'] };
const DEVTAB = [['all', 'n-more'], ['node_modules', 'folder'], ['vendor', 'n-apps'], ['build', 'n-dev'], ['cache', 'data']];
function devItems() {
  const junk = S.junk.filter((c) => c.group === 'dev').map((c) => ({ id: `j:${c.id}`, junk: c.id, name: t(c.name), note: t(c.note), tile: DEVTOOL[c.id] || [c.name.slice(0, 4), ''], type: 'cache', path: c.path, project: '', size: c.size, files: c.files, busy: c.busy, ok: !c.busy }));
  const rows = (S.summary?.live && S.lists.dev?.rows || []).map((d) => {
    const name = d.path.slice(d.path.lastIndexOf('\\') + 1), type = ['node_modules', 'vendor'].includes(name) ? name : ['.dart_tool', '.gradle'].includes(name) ? 'cache' : 'build';
    return { id: d.id, name, tile: DEVDIR[name] || [name.slice(0, 5), ''], type, path: d.path, project: d.project, psize: d.psize, size: d.size, files: d.files, time: d.time, restore: d.restore, sure: d.sure, shared: d.shared, measured: d.measured, ok: d.measured && !S.summary.stale };
  });
  return [...junk, ...rows];
}
const devLimit = () => { const d = new Date(); d.setMonth(d.getMonth() - S.settings.OldMonths); return d.getTime(); };
const devRecent = (x) => x.project && x.time && x.time > Date.now() - 1209600000; // dự án sửa trong 14 ngày
const devKey = (v) => (v.startsWith('j:') ? v : Number(v));
const baseName = (p) => p.slice(p.lastIndexOf('\\') + 1) || p;
function devRows(all) {
  const A = S.dv, q = A.q.trim().toLowerCase(), old = devLimit(), by = { size: (a, b) => b.size - a.size, sizeAsc: (a, b) => a.size - b.size, files: (a, b) => b.files - a.files, name: (a, b) => a.name.localeCompare(b.name, 'vi') || b.size - a.size, old: (a, b) => (!a.time - !b.time) || a.time - b.time };
  return all.filter((x) => (A.tab === 'all' || x.type === A.tab) && (!A.proj || (A.proj === '-' ? !x.project : x.project === A.proj)) && (!A.age || (x.time && x.time < old)) && `${x.name} ${x.path}`.toLowerCase().includes(q)).sort(by[A.sort]);
}
const devTile = (x) => `<span class="vt" style="--c:${x.tile[1] || '#64748b'}">${esc(x.tile[0])}</span>`;
const devTip = (x) => (x.busy ? `${icon('warn')}${t('Đóng {n} trước', { n: esc(x.busy) })}` : x.junk ? `${icon('leaf')}${t('Có thể dọn')}` : !x.measured ? `${icon('clock')}${t('Chưa đo')}` : !x.sure ? `${icon('warn')}${t('Nên xem kỹ')}` : devRecent(x) ? `${icon('warn')}${t('Mới sửa')}` : `${icon('leaf')}${t('Có thể dọn')}`);
const devSub = (x) => (x.junk ? t('Cache công cụ') : `${t('Dự án')} ${esc(baseName(x.project))}`);
const devSize = (x) => (x.junk || x.measured ? size(x.size) : t('Chưa đo'));
function devRing(cur, all) {
  const parts = cur.junk ? [[cur.name, cur.size], [t('Cache công cụ khác'), all.filter((x) => x.junk && x !== cur).reduce((n, x) => n + x.size, 0)]]
    : (() => { const kin = all.filter((x) => x.project === cur.project && x !== cur).reduce((n, x) => n + x.size, 0); return [[cur.name, cur.size], [t('Thư mục tự sinh khác'), kin], [t('Mã nguồn và tệp khác'), Math.max(0, cur.psize - cur.size - kin)]]; })();
  const sum = parts.reduce((n, p) => n + p[1], 0) || 1, color = ['#1764f5', '#a78bfa', '#94a3b8']; let at = 0;
  const ring = parts.map(([, v], i) => { const from = at; at += v / sum * 100; return `${color[i]} ${from}% ${at}%`; }).join(',');
  return `<div class="vdo"><div class="vring" style="background:conic-gradient(${ring})"><b>${size(sum)}</b></div><div>${parts.map(([n, v], i) => `<p><i style="background:${color[i]}"></i><span class="p">${esc(n)}</span><b>${size(v)}</b></p>`).join('')}</div></div>`;
}
function devPage() {
  const A = S.dv, all = devItems(), list = devRows(all), live = S.summary?.live, pages = Math.max(1, Math.ceil(list.length / 10)); A.pg = Math.min(Math.max(1, A.pg), pages);
  const rows = list.slice((A.pg - 1) * 10, A.pg * 10); if (!rows.some((x) => x.id === A.id)) A.id = rows[0]?.id ?? '';
  const cur = rows.find((x) => x.id === A.id), sum = (l) => l.reduce((n, x) => n + x.size, 0), sel = all.filter((x) => S.sel.has(x.id) && x.ok), free = rows.filter((x) => x.ok);
  const allOn = free.length > 0 && free.every((x) => S.sel.has(x.id)), some = !allOn && free.some((x) => S.sel.has(x.id)), projects = [...new Set(all.map((x) => x.project).filter(Boolean))].sort((a, b) => baseName(a).localeCompare(baseName(b), 'vi'));
  const total = live && S.lists.dev ? S.lists.dev.total + all.filter((x) => x.junk).length : all.length, bytes = live && S.lists.dev ? S.lists.dev.bytes + sum(all.filter((x) => x.junk)) : sum(all), wait = all.filter((x) => !x.junk && !x.measured).length;
  const st = (ic, v, name) => `<div class="st">${icon(ic)}<div><b>${v}</b><span>${name}</span></div></div>`, line = (ic, name, v) => `<div>${icon(ic)}<span>${name}</span><b>${v}</b></div>`, opt = (v, now, name) => `<option value="${esc(v)}" ${v === now ? 'selected' : ''}>${esc(name)}</option>`;
  const box = (x) => `<input type="checkbox" data-dvid="${x.id}" ${S.sel.has(x.id) && x.ok ? 'checked' : ''} ${x.ok ? '' : 'disabled'} aria-label="${esc(x.path || x.name)}">`, label = (x) => `<span class="lb">${x.type}</span>`;
  const does = cur && (cur.junk ? esc(cur.note) : `${t('Tạo lại được bằng lệnh {n}, cần mạng.', { n: `<b>${esc(cur.restore)}</b>` })}${cur.sure ? '' : ` ${t('Không thấy file khóa phiên bản, có thể đây là ruột của một phần mềm đã cài. Hãy xem kỹ trước khi dọn.')}`}${cur.shared ? ` ${t('Dùng chung kho pnpm nên thực tế giải phóng ít hơn')}.` : ''}${devRecent(cur) ? ` ${t('Dự án vừa sửa gần đây, dọn xong phải cài lại mới chạy được.')}` : ''}`);
  return `${live ? stale() : ''}<div class="card dsum bsum"><div class="stop"><div class="pic fold">${icon('dev')}<i class="orb"></i>${icon('broom')}</div><div class="info"><h2>${t('Tìm thấy {n} mục có thể dọn', { n: num(total) })}</h2><p>${t('Tổng {s}. Đều là dữ liệu tự sinh, có thể tải hoặc build lại.', { s: size(bytes) })}${wait ? ` ${t('Còn {n} mục chưa đo xong.', { n: num(wait) })}` : ''}</p>
      <div class="sts">${st('data', size(bytes), t('Có thể dọn dẹp'))}${st('folder', num(total), t('Mục dọn dẹp'))}${st('n-dev', live ? num(projects.length) : '?', live ? t('Dự án phát hiện') : t('Dự án, cần quét ổ đĩa'))}${st('n-old', live ? num(new Set(all.filter((x) => x.time && x.time < devLimit()).map((x) => x.project)).size) : '?', t('Dự án không sửa trong {n} tháng', { n: S.settings.OldMonths }))}</div></div></div></div>
  ${live ? '' : `<div class="note" style="margin-top:14px">${icon('scan')}<span>${t('Quét ổ đĩa để tìm node_modules, vendor, build... trong các dự án.')}</span>${S.bg ? '' : `<button class="btn sm" data-act="scan">${t('Quét ổ đĩa')}</button>`}</div>`}
  <div class="vtabs">${DEVTAB.map(([k, ic]) => { const l = k === 'all' ? all : all.filter((x) => x.type === k); return `<button data-dvtab="${k}" class="${A.tab === k ? 'on' : ''}" aria-pressed="${A.tab === k}">${icon(ic)}<div><b>${k === 'all' ? t('Tất cả') : k}</b><small>${t('{n} mục', { n: num(l.length) })} · ${l.length && !l.some((x) => x.junk || x.measured) ? t('Chưa đo') : size(sum(l))}</small></div></button>`; }).join('')}</div>
  <div class="bmin"><input type="search" id="dvq" placeholder="${t('Tìm công cụ, dự án, đường dẫn')}" aria-label="${t('Tìm công cụ, dự án, đường dẫn')}" value="${esc(A.q)}" style="flex:1 1 200px"><select id="dvproj" style="max-width:190px" aria-label="${t('Dự án')}">${opt('', A.proj, t('Tất cả dự án'))}${opt('-', A.proj, t('Cache công cụ'))}${projects.map((p) => opt(p, A.proj, baseName(p))).join('')}</select><select id="dvage" aria-label="${t('Lần sửa cuối')}">${opt('', A.age, t('Mọi thời gian'))}${opt('old', A.age, t('Không sửa trong {n} tháng', { n: S.settings.OldMonths }))}</select><select id="dvsort" aria-label="${t('Sắp xếp')}">${opt('size', A.sort, t('Dung lượng lớn nhất'))}${opt('sizeAsc', A.sort, t('Dung lượng nhỏ nhất'))}${opt('files', A.sort, t('Nhiều tệp nhất'))}${opt('old', A.sort, t('Dự án lâu không sửa'))}${opt('name', A.sort, t('Tên A đến Z'))}</select><div class="vw">${viewBtns('dvview', A.view)}</div></div>
  <div class="dgrid"><div class="card dlist"><div class="dr vr dh"><input type="checkbox" id="dvall" ${allOn ? 'checked' : ''} ${some ? 'data-some' : ''} ${free.length ? '' : 'disabled'} aria-label="${t('Chọn các mục trong trang này')}" title="${t('Chọn các mục trong trang này')}"><span style="grid-column:span 2">${t('Công cụ, thư mục')}</span>${A.view === 'grid' ? '' : `<span class="cp">${t('Đường dẫn')}</span><span class="c cp">${t('Số tệp')}</span><span class="c">${t('Dung lượng')}</span><span>${t('Loại')}</span><span>${t('Gợi ý')}</span>`}</div>
    ${A.view === 'grid' ? `<div class="dtiles">${rows.map((x) => `<div class="dt stt ${x.id === A.id ? 'on' : ''}" data-dvrow="${x.id}">${box(x)}${devTile(x)}<button class="p bn" data-dvrow="${x.id}" title="${esc(x.path)}">${esc(x.project ? baseName(x.project) : x.name)}</button><small class="p">${esc(x.project ? x.name : t('Cache công cụ'))}</small><b>${devSize(x)}</b></div>`).join('')}</div>` : rows.map((x) => `<div class="dr vr ${x.id === A.id ? 'on' : ''}" data-dvrow="${x.id}">${box(x)}${devTile(x)}<div class="p"><button class="p bn" data-dvrow="${x.id}" title="${esc(x.path)}">${esc(x.name)}</button><small class="p">${devSub(x)}</small><small class="p sp" title="${esc(x.path)}">${esc(x.path)}</small></div><span class="p cp" title="${esc(x.path)}">${esc(x.path)}</span><span class="c cp">${x.junk || x.measured ? num(x.files) : ''}</span><b class="c">${devSize(x)}</b>${label(x)}<span class="tip">${devTip(x)}</span></div>`).join('')}${rows.length ? '' : `<div class="empty"><p>${t('Không tìm thấy')}</p></div>`}</div>
  <div class="card dinfo" id="dinfo">${!cur ? `<div class="empty"><p>${t('Chọn một mục để xem chi tiết.')}</p></div>` : `<h3>${t('Chi tiết')}</h3><div class="ahd">${devTile(cur)}<div><b>${esc(cur.name)}</b><small>${devSub(cur)}</small><span class="tip">${devTip(cur)}</span></div></div>${cur.junk || cur.measured ? devRing(cur, all) : ''}
    <div class="bdl">${line('folder', t('Đường dẫn'), esc(cur.path))}${cur.junk || cur.measured ? line('file', t('Số tệp'), num(cur.files)) : ''}${cur.time ? line('n-old', t('Dự án sửa lần cuối'), date(cur.time)) : ''}</div><p class="does">${does}</p>
    <div class="dact">${cur.path ? `<button class="btn" data-open="${esc(cur.path)}">${icon('open')}${t('Mở vị trí')}</button>` : ''}</div>`}</div></div>
  <div class="foot bfoot"><span>${sel.length ? t('Đã chọn {n} mục, {s}', { n: num(sel.length), s: size(sum(sel)) }) : t('{n} mục, {s}', { n: num(list.length), s: size(sum(list)) })}</span>${pager(pages, A.pg)}<div class="acts">${sel.length ? `<button class="btn" data-act="none">${t('Bỏ chọn')}</button>` : ''}<button class="btn pri" data-act="devClean" ${sel.length ? '' : 'disabled'}>${t('Dọn dẹp')}${sel.length ? ` (${num(sel.length)})` : ''}</button></div></div>`;
}
async function devClean() {
  const sel = devItems().filter((x) => S.sel.has(x.id) && x.ok), junk = sel.filter((x) => x.junk), dirs = sel.filter((x) => !x.junk), sum = (l) => l.reduce((n, x) => n + x.size, 0); if (!sel.length) return;
  const part = (l, title) => (l.length ? `<p><b>${title}</b></p><ul>${l.slice(0, 8).map((x) => `<li>${esc(x.junk ? x.name : x.path)}: ${size(x.size)}</li>`).join('')}${l.length > 8 ? `<li>${t('và {n} mục khác', { n: num(l.length - 8) })}</li>` : ''}</ul>` : '');
  if (!await ask(t('Dọn {n} mục, {s}?', { n: num(sel.length), s: size(sum(sel)) }), part(junk, t('Cache công cụ: xóa hẳn, không vào Thùng rác')) + part(dirs, t('Thư mục trong dự án: đưa vào Thùng rác')) + (dirs.length ? `<p>${t('Muốn chạy lại dự án thì phải cài hoặc build lại, cần mạng.')}</p>` : ''), t('Dọn dẹp'), true)) return;
  if (dirs.length) {
    const r = await job(t('Đang đưa vào Thùng rác...'), 'index', () => call('trash', { kind: 'dev', ids: dirs.map((x) => x.id) })); if (!r) return;
    const init = await call('init'); if (init.summary) S.summary = init.summary; await report(r, true);
  }
  if (junk.length) { const r = await job(t('Đang dọn dẹp...'), 'junk', () => call('junkClean', { ids: junk.map((x) => x.junk) })); await report(r); }
  await load('dev'); await junkScan(); draw();
}

/* ---------- quản lý khởi động ---------- */
const STTAB = { all: () => true, on: (s) => s.on, off: (s) => !s.on, tip: (s) => s.on && s.advice === 'off', system: (s) => s.kind === 'system' };
const stName = (s) => s.name.replace(/_[0-9A-F]{16,}$/i, '').replace(/\.exe$/i, '');
const stIcon = (s) => `<span class="ai">${s.icon ? `<img src="${s.icon}" alt="">` : `<i>${esc((stName(s).match(/[\p{L}\d]/u) || ['?'])[0].toUpperCase())}</i>`}</span>`;
const stLevel = (s) => (s.mem >= 209715200 ? 3 : s.mem >= 52428800 ? 2 : s.mem ? 1 : 0);
const stBars = (s) => { const v = stLevel(s); return `<span class="lv v${v}"><i></i><i></i><i></i></span><span class="${v ? '' : 'dim'}">${[t('Chưa chạy'), t('Thấp'), t('Trung bình'), t('Cao')][v]}</span>`; };
const stKind = (s) => `<span class="lb k-${s.kind}">${{ system: t('Hệ thống'), update: t('Cập nhật'), user: t('Người dùng') }[s.kind]}</span>`;
const stTip = (s) => (s.advice === 'gone' ? `${icon('warn')}${t('Tệp không còn')}` : s.advice === 'off' ? `${icon('leaf')}${s.on ? t('Có thể tắt') : t('Không cần bật')}` : `${icon('lock')}${t('Nên giữ')}`);
const stSwitch = (s) => `<button class="sw ${s.on ? 'on' : ''}" role="switch" aria-checked="${s.on}" aria-label="${esc(s.name)}" data-startup="${esc(s.id)}" ${s.admin ? `disabled title="${t('Do quản trị viên đặt, đổi trong Task Manager')}"` : ''}></button>`;
const stRows = (L) => {
  const A = S.st, q = A.q.trim().toLowerCase(), name = (a, b) => stName(a).localeCompare(stName(b), 'vi', { sensitivity: 'base' });
  const by = { mem: (a, b) => b.mem - a.mem || name(a, b), name, on: (a, b) => b.on - a.on || name(a, b), publisher: (a, b) => (!a.publisher - !b.publisher) || a.publisher.localeCompare(b.publisher, 'vi') || name(a, b) };
  return L.filter((s) => STTAB[A.tab](s) && `${s.name} ${s.publisher} ${s.command}`.toLowerCase().includes(q)).sort(by[A.sort]);
};
const stPageRows = () => stRows(S.lists.startup).slice((S.st.pg - 1) * 10, S.st.pg * 10);
function startPage(L) {
  const A = S.st, list = stRows(L), pages = Math.max(1, Math.ceil(list.length / 10)); A.pg = Math.min(Math.max(1, A.pg), pages);
  const rows = list.slice((A.pg - 1) * 10, A.pg * 10); if (!rows.some((s) => s.id === A.id)) A.id = rows[0]?.id || '';
  const cur = rows.find((s) => s.id === A.id), n = (k) => L.filter(STTAB[k]).length, sel = L.filter((s) => S.sel.has(s.id)), free = rows.filter((s) => !s.admin);
  const allOn = free.length > 0 && free.every((s) => S.sel.has(s.id)), some = !allOn && free.some((s) => S.sel.has(s.id)), hint = t('Tính theo bộ nhớ chương trình đang dùng lúc này: Cao từ 200 MB, Trung bình từ 50 MB.');
  const st = (pic, v, name) => `<div class="st">${pic}<div><b>${v}</b><span>${name}</span></div></div>`, line = (ic, name, v) => `<div>${icon(ic)}<span>${name}</span><b>${v}</b></div>`;
  const tabs = [['all', t('Tất cả')], ['on', t('Đang bật')], ['off', t('Đang tắt')], ['tip', t('Khuyến nghị tắt')], ['system', t('Hệ thống')]];
  const opts = [['mem', t('Mức ảnh hưởng: cao nhất')], ['on', t('Đang bật trước')], ['name', t('Tên A đến Z')], ['publisher', t('Nhà phát hành')]];
  const box = (s) => `<input type="checkbox" data-sid="${esc(s.id)}" ${S.sel.has(s.id) ? 'checked' : ''} ${s.admin ? 'disabled' : ''} aria-label="${esc(s.name)}">`;
  const does = cur && (cur.advice === 'gone' ? t('Tệp chạy không còn trên máy nên mục này không làm gì.') : cur.kind === 'system' ? t('Thuộc Windows hoặc driver, nên để bật.') : cur.advice === 'guard' ? t('Bộ gõ hoặc phần mềm bảo vệ, nên để bật.') : cur.kind === 'update' ? t('Tìm bản mới cho ứng dụng. Tắt thì ứng dụng vẫn chạy, chỉ có thể cập nhật chậm hơn.') : t('Tắt thì chưa nhận thông báo hay đồng bộ cho tới khi bạn tự mở ứng dụng.'));
  const can = (on) => sel.some((s) => s.on !== on);
  return `<div class="card dsum bsum"><div class="stop"><div class="pic fold">${icon('startup')}<i class="orb"></i>${icon('leaf')}</div><div class="info"><h2>${t('Có {n} mục khởi động', { n: num(L.length) })}</h2><p>${n('tip') ? t('Đang bật {n} mục, trong đó {m} mục có thể tắt để máy khởi động nhẹ hơn.', { n: num(n('on')), m: num(n('tip')) }) : t('Đang bật {n} mục. Không có mục nào cần tắt thêm.', { n: num(n('on')) })}</p>
      <div class="sts">${st(icon('n-startup'), num(L.length), t('Mục khởi động'))}${st('<i class="sw on"></i>', num(n('on')), t('Đang bật'))}${st('<i class="sw"></i>', num(n('off')), t('Đang tắt'))}${st(icon('data'), size(L.filter((s) => s.on).filter((s, i, l) => l.findIndex((x) => x.exe === s.exe) === i).reduce((x, s) => x + s.mem, 0)), t('Bộ nhớ các mục đang bật'))}</div></div></div></div>
  <div class="bmin">${tabs.map(([k, name]) => `<button data-stab="${k}" class="${A.tab === k ? 'on' : ''}" aria-pressed="${A.tab === k}">${name} (${num(n(k))})</button>`).join('')}<span class="gap"></span><button class="btn ref" data-act="reload" title="${t('Tải lại')}" aria-label="${t('Tải lại')}">${icon('refresh')}</button><button class="btn" data-act="stAdd">+ ${t('Thêm ứng dụng')}</button></div>
  <div class="bmin"><input type="search" id="stq" class="wide" placeholder="${t('Tìm ứng dụng, đường dẫn')}" aria-label="${t('Tìm ứng dụng, đường dẫn')}" value="${esc(A.q)}"><span class="gap"></span><select id="stsort" aria-label="${t('Sắp xếp')}">${opts.map(([v, name]) => `<option value="${v}" ${A.sort === v ? 'selected' : ''}>${name}</option>`).join('')}</select><div class="vw">${viewBtns('stview', A.view)}</div></div>
  <div class="dgrid"><div class="card dlist"><div class="dr sr dh"><input type="checkbox" id="stall" ${allOn ? 'checked' : ''} ${some ? 'data-some' : ''} ${free.length ? '' : 'disabled'} aria-label="${t('Chọn các mục trong trang này')}" title="${t('Chọn các mục trong trang này')}"><span style="grid-column:span 2">${t('Ứng dụng')}</span>${A.view === 'grid' ? '' : `<span class="cp">${t('Đường dẫn')}</span><span>${t('Trạng thái')}</span><span title="${hint}">${t('Mức ảnh hưởng')} ⓘ</span><span>${t('Loại')}</span><span class="ct">${t('Khuyến nghị')}</span>`}</div>
    ${A.view === 'grid' ? `<div class="dtiles">${rows.map((s) => `<div class="dt stt ${s.id === A.id ? 'on' : ''}" data-strow="${esc(s.id)}">${box(s)}${stIcon(s)}<button class="p bn" data-strow="${esc(s.id)}" title="${esc(s.name)}">${esc(stName(s))}</button><span class="imp">${stBars(s)}</span>${stSwitch(s)}</div>`).join('')}</div>` : rows.map((s) => `<div class="dr sr ${s.id === A.id ? 'on' : ''}" data-strow="${esc(s.id)}">${box(s)}${stIcon(s)}<div class="p"><button class="p bn" data-strow="${esc(s.id)}" title="${esc(s.name)}">${esc(stName(s))}</button><small class="p sp" title="${esc(s.command)}">${esc(s.exe || s.command)}</small></div><span class="p cp" title="${esc(s.command)}">${esc(s.exe || s.command)}</span><span class="swc">${stSwitch(s)}${s.admin ? `<span title="${t('Do quản trị viên đặt, đổi trong Task Manager')}">${icon('lock')}</span>` : ''}</span><span class="imp" title="${hint}">${stBars(s)}</span>${stKind(s)}<span class="tip ct">${stTip(s)}</span></div>`).join('')}${rows.length ? '' : `<div class="empty"><p>${t('Không tìm thấy')}</p></div>`}</div>
  <div class="card dinfo" id="dinfo">${!cur ? `<div class="empty"><p>${t('Chọn một ứng dụng để xem chi tiết.')}</p></div>` : `<h3>${t('Chi tiết ứng dụng')}</h3><div class="ahd">${stIcon(cur)}<div><b>${esc(stName(cur))}</b><small>${esc(cur.publisher || t('Không rõ nhà phát hành'))}</small>${cur.about ? `<small>${esc(cur.about)}</small>` : ''}</div></div>
    <div class="bdl">${line('folder', t('Đường dẫn'), esc(cur.exe || cur.command))}${line('n-startup', t('Trạng thái'), cur.on ? t('Đang bật') : t('Đang tắt'))}${line('data', t('Bộ nhớ'), cur.mem ? size(cur.mem) : t('Chưa chạy'))}${line('n-more', t('Loại'), stKind(cur))}${line('leaf', t('Khuyến nghị'), `<span class="tip">${stTip(cur)}</span>`)}</div><p class="does">${does}</p>
    ${cur.admin ? `<div class="note">${icon('lock')}<span>${t('Do quản trị viên đặt cho mọi người dùng, nên chỉ đổi được trong Task Manager.')}</span></div><div class="dact"><button class="btn" data-tool="taskmgr">${t('Mở Task Manager')}</button></div>` : `<div class="dact"><button class="btn pri" data-startup="${esc(cur.id)}">${cur.on ? t('Tắt khởi động') : t('Bật khởi động')}</button></div>`}
    <div class="dact">${cur.exe && !cur.gone ? `<button class="btn" data-open="${esc(cur.exe)}">${icon('open')}${t('Mở vị trí')}</button>` : ''}${cur.app ? `<button class="btn" data-sthome="${esc(cur.id)}" title="${esc(cur.app.url)}">${icon('browser')}${t('Trang web')}</button>` : ''}${cur.mine ? `<button class="btn" data-strm="${esc(cur.name)}">${t('Bỏ khỏi danh sách')}</button>` : ''}</div>`}</div></div>
  <div class="foot bfoot"><span>${sel.length ? t('Đã chọn {n} mục', { n: num(sel.length) }) : t('{n} mục', { n: num(list.length) })}</span>${pager(pages, A.pg)}<div class="acts">${sel.length ? `<button class="btn" data-act="none">${t('Bỏ chọn')}</button>` : ''}<button class="btn" data-act="stOff" ${can(false) ? '' : 'disabled'}>${t('Tắt đã chọn')}</button><button class="btn pri" data-act="stOn" ${can(true) ? '' : 'disabled'}>${t('Bật đã chọn')}</button></div></div>`;
}
async function stSet(list, on) {
  let done = 0;
  for (const s of list) { if ((await guard(() => call('startupSet', { id: s.id, on }))) === undefined) break; done++; }
  await load('startup', true); if (done) toast(on ? t('Đã bật {n} mục, có hiệu lực từ lần mở máy sau.', { n: num(done) }) : t('Đã tắt {n} mục, có hiệu lực từ lần mở máy sau.', { n: num(done) }));
}
const stPicked = (on) => S.lists.startup.filter((s) => S.sel.has(s.id) && !s.admin && s.on !== on);

/* ---------- gỡ cài đặt ứng dụng ---------- */
const appLocked = (a) => a.system || a.keep;
const APPTAB = { all: () => true, large: (a) => a.size >= 1073741824, rare: (a) => a.used && a.used < Date.now() - 7889400000, system: (a) => a.system, user: (a) => !a.system };
const appKey = (a) => `${a.name}|${a.version}`;
const appIcon = (a) => { const i = S.appIcons.get(appKey(a)); return `<span class="ai">${i ? `<img src="${i}" alt="">` : `<i>${esc((a.name.match(/[\p{L}\d]/u) || ['?'])[0].toUpperCase())}</i>`}</span>`; };
const appDay = (a) => (a.date ? `${a.guess ? '≈ ' : ''}${a.date.slice(6)}/${a.date.slice(4, 6)}/${a.date.slice(0, 4)}` : t('Không rõ'));
const appRows = (L) => { const q = S.app.q.trim().toLowerCase(); return sortApps(L.filter((a) => APPTAB[S.app.tab](a) && `${a.name} ${a.publisher}`.toLowerCase().includes(q)), S.sort); };
function appPage(L) {
  const A = S.app, list = appRows(L), per = 10, pages = Math.max(1, Math.ceil(list.length / per)); A.pg = Math.min(Math.max(1, A.pg), pages);
  const rows = list.slice((A.pg - 1) * per, A.pg * per); if (!rows.some((a) => a.id === A.id)) A.id = rows[0]?.id || 0;
  const cur = rows.find((a) => a.id === A.id), sum = (l) => l.reduce((x, a) => x + a.size, 0), sel = L.filter((a) => S.sel.has(a.id)), n = (k) => L.filter(APPTAB[k]).length;
  const st = (ic, v, name) => `<div class="st">${icon(ic)}<div><b>${v}</b><span>${name}</span></div></div>`, line = (ic, name, v) => `<div>${icon(ic)}<span>${name}</span><b>${v}</b></div>`;
  const used = (a) => (a.used ? date(a.used) : t('Không rõ')), why = t('Mục này được bảo vệ. Nếu chắc chắn, hãy gỡ trong Cài đặt Windows.');
  const opts = [['size', t('Dung lượng lớn nhất')], ['sizeAsc', t('Dung lượng nhỏ nhất')], ['unused', t('Lâu không dùng nhất')], ['used', t('Mới dùng nhất')], ['new', t('Mới cài nhất')], ['old', t('Cài lâu nhất')], ['name', t('Tên A đến Z')], ['nameDesc', t('Tên Z đến A')], ['publisher', t('Nhà phát hành')]];
  const tabs = [['all', t('Tất cả')], ['large', t('Lớn')], ['rare', t('Ít dùng')], ['system', t('Hệ thống')], ['user', t('Người dùng cài')]];
  const free = rows.filter((a) => !appLocked(a)), allOn = free.length > 0 && free.every((a) => S.sel.has(a.id)), some = !allOn && free.some((a) => S.sel.has(a.id));
  return `<div class="card dsum bsum"><div class="stop"><div class="pic fold">${icon('apps')}<i class="orb"></i>${icon('junk')}</div><div class="info"><h2>${t('{n} ứng dụng, {s}', { n: num(L.length), s: size(sum(L)) })}</h2><p>${t('Gỡ ứng dụng không cần thiết để giải phóng dung lượng.')}</p>
      <div class="sts five">${st('n-more', num(L.length), t('Ứng dụng'))}${st('data', size(sum(L)), t('Tổng dung lượng'))}${st('large', num(n('large')), t('Lớn, từ 1 GB'))}${st('old', num(n('rare')), t('Ít dùng, hơn 3 tháng'))}${st('lock', num(n('system')), t('Hệ thống, được bảo vệ'))}</div></div></div></div>
  <div class="bmin">${tabs.map(([k, name]) => `<button data-atab="${k}" class="${A.tab === k ? 'on' : ''}" aria-pressed="${A.tab === k}">${name} (${num(n(k))})</button>`).join('')}<span class="gap"></span>
    <input type="search" id="aq" placeholder="${t('Tìm ứng dụng')}" aria-label="${t('Tìm ứng dụng')}" value="${esc(A.q)}"><select id="sort" aria-label="${t('Sắp xếp')}">${opts.map(([v, name]) => `<option value="${v}" ${S.sort === v ? 'selected' : ''}>${name}</option>`).join('')}</select><button class="btn ref" data-act="reload" title="${t('Tải lại')}" aria-label="${t('Tải lại')}">${icon('refresh')}</button></div>
  <div class="dgrid"><div class="card dlist"><div class="dr ar dh"><input type="checkbox" id="aall" ${allOn ? 'checked' : ''} ${some ? 'data-some' : ''} ${free.length ? '' : 'disabled'} aria-label="${t('Chọn các ứng dụng trong trang này')}" title="${t('Chọn các ứng dụng trong trang này')}"><span style="grid-column:span 2">${t('Ứng dụng')}</span><span class="cp">${t('Nhà phát hành')}</span><span class="cp">${t('Phiên bản')}</span><span class="c">${t('Dung lượng')}</span><span class="c">${t('Ngày cài')}</span><span class="c">${t('Lần dùng cuối')}</span></div>
    ${rows.map((a) => `<div class="dr ar ${a.id === A.id ? 'on' : ''}" data-arow="${a.id}"><input type="checkbox" data-id="${a.id}" ${S.sel.has(a.id) ? 'checked' : ''} ${appLocked(a) ? `disabled title="${why}"` : ''} aria-label="${esc(a.name)}">${appIcon(a)}<div class="p"><button class="p bn" data-arow="${a.id}" title="${esc(a.name)}">${esc(a.name)}</button><small class="p sp">${esc([a.publisher, a.version].filter(Boolean).join(' · '))}</small></div><span class="p cp" title="${esc(a.publisher)}">${esc(a.publisher)}</span><span class="p cp" title="${esc(a.version)}">${esc(a.version)}</span><b class="c">${a.size ? size(a.size) : `<small>${t('Không rõ')}</small>`}</b><span class="c">${appDay(a)}</span><span class="c ${a.used ? '' : 'dim'}">${used(a)}</span></div>`).join('') || `<div class="empty"><p>${t('Không tìm thấy')}</p></div>`}</div>
  <div class="card dinfo" id="dinfo">${!cur ? `<div class="empty"><p>${t('Chọn một ứng dụng để xem chi tiết.')}</p></div>` : `<h3>${t('Thông tin ứng dụng')}</h3><div class="ahd">${appIcon(cur)}<div><b>${esc(cur.name)}</b><small>${esc(cur.publisher)}</small>${cur.version ? `<small>${t('Phiên bản')} ${esc(cur.version)}</small>` : ''}</div></div>
    <div class="bdl">${line('data', t('Dung lượng'), cur.size ? size(cur.size) : t('Không rõ'))}${line('n-old', t('Ngày cài'), appDay(cur))}${line('clock', t('Lần dùng cuối'), cur.used ? `${date(cur.used)} <small>(${Date.now() - cur.used > 2629800000 ? ago(cur.used) : t('gần đây')})</small>` : `${t('Không rõ')} <small>(${t('Windows không ghi lại')})</small>`)}${cur.folder ? line('folder', t('Vị trí'), esc(cur.folder)) : ''}</div>
    ${appLocked(cur) ? `<div class="note">${icon('lock')}<span>${cur.system ? t('Thư viện, bản vá hoặc driver mà ứng dụng khác hay thiết bị đang cần.') : t('Windows không cho gỡ ứng dụng này theo cách thông thường.')}</span></div><div class="dact"><button class="btn" data-tool="apps">${t('Mở Cài đặt Windows')}</button></div>` : `<div class="dact"><button class="btn pri" data-uninstall="${cur.id}">${t('Gỡ cài đặt')}</button></div>`}
    ${cur.folder || cur.url ? `<div class="dact">${cur.folder ? `<button class="btn" data-open="${esc(cur.folder)}">${icon('open')}${t('Mở vị trí')}</button>` : ''}${cur.url ? `<button class="btn" data-home="${cur.id}" title="${esc(cur.url)}">${icon('browser')}${t('Trang web')}</button>` : ''}</div>` : ''}`}</div></div>
  <div class="foot bfoot"><span>${sel.length ? t('Đã chọn {n} ứng dụng, {s}', { n: num(sel.length), s: size(sum(sel)) }) : t('{n} ứng dụng, {s}', { n: num(list.length), s: size(sum(list)) })}</span>${pager(pages, A.pg)}<div class="acts">${sel.length ? `<button class="btn" data-act="none">${t('Bỏ chọn')}</button>` : ''}<button class="btn pri" data-act="appQueue" ${sel.length ? '' : 'disabled'}>${t('Gỡ cài đặt')}${sel.length ? ` (${num(sel.length)})` : ''}</button></div></div>`;
}
async function loadIcons() {
  const L = S.lists.apps; if (!L || L.every((a) => S.appIcons.has(appKey(a)))) return;
  const got = new Map((await call('appIcons').catch(() => [])).map((x) => [x.id, x.img]));
  L.forEach((a) => S.appIcons.set(appKey(a), got.get(a.id) || '')); if (S.page === 'apps') draw();
}
// Mỗi lần chỉ mở một trình gỡ, vì Windows không cho hai trình gỡ chạy cùng lúc
async function uninstall(list) {
  let opened = 0;
  for (const [i, a] of list.entries()) {
    const text = i ? t('Hãy làm xong trình gỡ của {n} trước, rồi mới mở tiếp.', { n: esc(list[i - 1].name) }) : t('Trình gỡ cài đặt của ứng dụng sẽ mở ra. Làm theo hướng dẫn trong đó.');
    if (!await ask(`${t('Gỡ {n}?', { n: esc(a.name) })}${list.length > 1 ? ` (${i + 1}/${list.length})` : ''}`, `<p>${text}</p>`, t('Mở trình gỡ'))) break;
    if (await guard(() => call('uninstall', { id: a.id, name: a.name }))) opened++;
  }
  if (opened) toast(t('Gỡ xong thì bấm Tải lại để cập nhật danh sách.'));
}
// Ứng dụng thiếu số liệu (dung lượng, ngày, nhà phát hành) luôn nằm cuối, dù xếp chiều nào
function sortApps(list, how) {
  const name = (a, b) => a.name.localeCompare(b.name, 'vi', { sensitivity: 'base', numeric: true });
  const by = (key, dir) => (a, b) => (!a[key] - !b[key]) || (a[key] < b[key] ? -dir : a[key] > b[key] ? dir : 0) || name(a, b);
  const how2 = { size: by('size', -1), sizeAsc: by('size', 1), new: by('date', -1), old: by('date', 1), unused: by('used', 1), used: by('used', -1), name, nameDesc: (a, b) => name(b, a),
    publisher: (a, b) => (!a.publisher - !b.publisher) || a.publisher.localeCompare(b.publisher, 'vi', { sensitivity: 'base' }) || name(a, b) };
  return [...list].sort(how2[how] || how2.size);
}
const LOCK = () => ({ system: t('Windows hoặc chương trình'), app: t('Ứng dụng quản lý'), data: t('Dữ liệu quan trọng'), excluded: t('Đã loại trừ') });
const openBtn = (p) => `<button class="exp" data-open="${esc(p)}" title="${t('Mở trong Explorer')}" aria-label="${t('Mở trong Explorer')}">${icon('open')}</button>`;
function row(f, sz, on, lock, sub) {
  const i = f.path.lastIndexOf('\\');
  return `<div class="row ${lock ? 'off' : ''}"><input type="checkbox" data-id="${esc(f.id)}" ${on ? 'checked' : ''} ${lock || S.summary?.stale ? 'disabled' : ''} aria-label="${esc(f.path)}"><div class="p" title="${esc(f.path)}"><b>${esc(f.path.slice(i + 1))}</b>${lock ? `<span class="tag w">${icon('lock')}${lock}</span>` : ''}${f.project ? `<span class="tag">${t('Trong dự án')}</span>` : ''}${f.linked ? `<span class="tag w" title="${t('File này còn tên khác trên ổ đĩa. Xóa một tên không giải phóng dung lượng.')}">${t('Có tên khác')}</span>` : ''}<small class="p">${esc(f.path.slice(0, i))}</small>${sub ? `<small>${sub}</small>` : f.time ? `<small>${date(f.time)}</small>` : ''}</div><span class="sz">${sz ? size(sz) : ''}</span>${openBtn(f.path)}</div>`;
}
const more = (n) => (n > S.shown ? `<p style="text-align:center;margin:14px"><button class="btn" data-act="showMore">${t('Hiện thêm')}</button></p>` : '');
function foot(kind, by) {
  if (S.summary?.stale) return '';
  let b = 0; S.sel.forEach((id) => { b += by.get(id) || 0; });
  return `<div class="foot"><span>${S.sel.size ? t('Đã chọn {n} mục, {s}', { n: num(S.sel.size), s: size(b) }) : t('Chưa chọn mục nào')}</span><button class="btn danger" data-trash="${kind}" data-bytes="${b}" ${S.sel.size ? '' : 'disabled'}>${kind === 'empty' ? t('Xóa thư mục rỗng') : t('Đưa vào Thùng rác')}</button></div>`;
}
function filePage(kind, title, lead, timeLabel) {
  const ic = kind;
  if (!S.summary?.live) return needScan(ic, title, lead);
  const L = S.lists[kind]; if (!L) return head(ic, title, lead);
  if (!L.rows.length) return head(ic, title, lead, scanBtn()) + stale() + blank('check', t('Không tìm thấy'), '');
  const by = new Map(L.rows.map((r) => [r.id, r.size]));
  return head(ic, title, lead, `${kind === 'empty' ? `<button class="btn" data-act="all">${t('Chọn tất cả')}</button>` : ''}<button class="btn" data-act="none">${t('Bỏ chọn')}</button>${scanBtn()}`) + stale() +
    `<p class="lead" style="margin-bottom:12px">${num(L.total)} ${t('mục')}${L.bytes ? `, ${size(L.bytes)}` : ''}</p>
    <div class="card">${L.rows.slice(0, S.shown).map((r) => row(r, r.size, S.sel.has(r.id), r.locked ? LOCK()[r.locked] : '', r.time ? `${timeLabel} ${date(r.time)}` : '')).join('')}</div>${more(L.rows.length)}${foot(kind, by)}`;
}
function junkPage(groups, ic, title, lead) {
  const G = { system: t('Hệ thống'), browser: t('Trình duyệt'), dev: t('Cache công cụ'), ai: t('Model đã tải') };
  const again = `<button class="btn" data-act="junkScan">${t('Tính lại')}</button>`;
  if (!S.junk) return head(ic, title, lead) + blank(ic, t('Đang tính...'), '');
  const l = S.junk.filter((c) => groups.includes(c.group)), pick = l.filter((c) => S.junkSel.has(c.id) && !c.busy);
  if (!l.length) return head(ic, title, lead, again) + blank('check', t('Không có gì để dọn'), '');
  return head(ic, title, lead, `${again}<button class="btn pri" data-act="junkClean" data-ids="${pick.map((c) => c.id).join(',')}" ${pick.length ? '' : 'disabled'}>${t('Dọn dẹp')} ${pick.length ? `(${size(pick.reduce((a, c) => a + c.size, 0))})` : ''}</button>`) +
    groups.map((g) => { const x = l.filter((c) => c.group === g); return x.length ? `<div class="sec"><h2>${g === 'browser' ? icon('browser') : ''}${G[g]}</h2><div class="card">${x.map((c) => `<label class="row ${c.busy ? 'off' : ''}"><input type="checkbox" data-junk="${c.id}" ${S.junkSel.has(c.id) && !c.busy ? 'checked' : ''} ${c.busy ? 'disabled' : ''}><div><b>${esc(t(c.name))}</b>${c.busy ? `<span class="tag w">${t('Hãy đóng {n} trước', { n: esc(c.busy) })}</span>` : ''}<small>${esc(t(c.note))} ${num(c.files)} ${t('tệp')}.</small></div><span class="sz">${size(c.size)}</span>${c.path ? openBtn(c.path) : '<span></span>'}</label>`).join('')}</div></div>` : ''; }).join('');
}

/* ---------- hộp thoại ---------- */
function ask(title, body, yes, danger) {
  return new Promise((ok) => {
    const back = document.activeElement;
    $('#modal').innerHTML = `<div class="dlg" role="dialog" aria-modal="true"><h2>${title}</h2>${body}<div class="acts"><button class="btn" data-x>${t('Hủy')}</button><button class="btn ${danger ? 'danger' : 'pri'}" data-y>${yes}</button></div></div>`;
    const end = (v) => { $('#modal').innerHTML = ''; document.removeEventListener('keydown', key); back?.focus?.(); ok(v); };
    const key = (e) => { if (e.key === 'Escape') end(false); };
    document.addEventListener('keydown', key);
    $('#modal [data-x]').onclick = () => end(false); $('#modal [data-y]').onclick = () => end(true); $('#modal [data-x]').focus();
  });
}
const TERMS = () => `<ul><li>${t('Phần mềm được cung cấp nguyên trạng, không bảo hành. Bạn tự chịu trách nhiệm khi xóa file.')}</li><li>${t('Hãy sao lưu dữ liệu quan trọng và xem kỹ danh sách trước khi dọn.')}</li><li>${t('File rác và cache bị xóa thẳng. File bạn tự chọn được đưa vào Thùng rác.')}</li><li>${t('Tác giả chỉ chịu trách nhiệm với bản phát hành chính thức, không chịu trách nhiệm với bản do người khác sửa hoặc đóng gói lại.')}</li><li>${t('Toàn văn nằm trong file MIEN-TRU-TRACH-NHIEM.md và LICENSE cạnh chương trình.')}</li></ul>`;
function welcome() {
  $('#modal').innerHTML = `<div class="dlg" role="dialog" aria-modal="true"><h2>${t('Chào mừng đến với HOLO Clean')}</h2><p>${t('Trước khi bắt đầu, hãy đọc và đồng ý các điều sau.')}</p>${TERMS()}<label class="ck"><input type="checkbox" id="agree">${t('Tôi đã đọc và đồng ý')}</label><div class="acts"><button class="btn" data-lang>${S.settings.Lang === 'en' ? 'Tiếng Việt' : 'English'}</button><button class="btn pri" id="start" disabled>${t('Bắt đầu')}</button></div></div>`;
  $('#agree').onchange = (e) => { $('#start').disabled = !e.target.checked; };
  $('#modal [data-lang]').onclick = async () => { await save({ Lang: S.settings.Lang === 'en' ? 'vi' : 'en' }); welcome(); };
  $('#start').onclick = async () => { await call('accept'); S.settings.Accepted = S.terms; $('#modal').innerHTML = ''; checkUpdate(); };
}
async function report(r, toBin) {
  if (!r) return;
  S.drives = await call('drives');
  if (!r.skipped && !r.notes.length) { toast(r.bytes ? (toBin ? t('Đã đưa {n} mục ({s}) vào Thùng rác. Đổ Thùng rác để lấy lại dung lượng.', { n: num(r.files), s: size(r.bytes) }) : t('Đã giải phóng {s}', { s: size(r.bytes) })) : t('Đã xong, {n} mục', { n: num(r.files) })); return; }
  await ask(toBin ? t('Đã đưa {n} mục ({s}) vào Thùng rác', { n: num(r.files), s: size(r.bytes) }) : t('Đã giải phóng {s}', { s: size(r.bytes) }),
    `<p>${t('Bỏ qua {n} mục đang được dùng hoặc không đủ điều kiện xóa.', { n: num(r.skipped) })}</p>${r.notes.length ? `<ul>${r.notes.map((x) => `<li>${esc(reason(x))}</li>`).join('')}</ul>` : ''}`, t('Đã hiểu'));
}

/* ---------- hành động ---------- */
let junkRun = null, junkAgain = false; // đang quét rác dở thì quét lại một lần nữa khi xong, không báo lỗi
async function junkScan() {
  if (junkRun) { junkAgain = true; return junkRun; }
  junkRun = (async () => { do { junkAgain = false; await junkOnce(); } while (junkAgain); })();
  try { await junkRun; } finally { junkRun = null; }
}
async function junkOnce() {
  const r = await guard(() => call('junkScan')); if (!r) return;
  S.junk = r; S.junkSel = new Set(r.filter((c) => c.on).map((c) => c.id)); draw();
}
async function junkClean(ids) {
  const l = S.junk.filter((c) => ids.includes(c.id)); if (!l.length) return;
  const ok = await ask(t('Dọn {s}?', { s: size(l.reduce((a, c) => a + c.size, 0)) }), `<p>${t('Các mục sau sẽ bị xóa hẳn, không vào Thùng rác:')}</p><ul>${l.map((c) => `<li>${esc(t(c.name))}: ${size(c.size)}</li>`).join('')}</ul>`, t('Dọn dẹp'), l.some((c) => !c.on));
  if (!ok) return;
  const r = await job(t('Đang dọn dẹp...'), 'junk', () => call('junkClean', { ids }));
  await junkScan(); await report(r); draw();
}
async function load(page, keep) {
  if (!keep) { S.sel = new Set(); S.shown = 200; }
  if (page === 'analyze' && S.summary?.live) { try { S.folder = await call('folder', { path: S.path }); } catch { S.path = ''; S.folder = await guard(() => call('folder', { path: '' })); } }
  if (['large', 'old', 'dup', 'dev', 'empty'].includes(page) && S.summary?.live && !S.busy) S.lists[page] = await guard(() => call('list', { kind: page }));
  if (['apps', 'startup', 'history'].includes(page)) S.lists[page] = await guard(() => call(page));
  if (page === 'move') S.lists.move = await guard(() => call('moveList'));
  if (S.page === page) draw();
  if (page === 'move') mvMeasure();
  if (page === 'apps') loadIcons();
}
async function go(page) { S.page = page; S.menu = false; if (page === 'move') S.mv.size.clear(); if (MORE().some(([id]) => id === page)) S.more = true; draw(); await load(page); }
async function scan(auto) {
  S.menu = false; S.panel = auto !== true;
  if (S.panel && S.page === 'home') S.page = 'analyze';
  if (S.bg?.kind === 'measure') { S.bg.quiet = true; post('cancel', { slot: 'index' }); await S.bg.done; }
  if (!await background('scan', 'scan')) { if (S.page === 'analyze' && S.summary?.live && !S.folder) await load('analyze'); return; }
  S.lists = { apps: S.lists.apps, startup: S.lists.startup, history: S.lists.history }; S.folder = null;
  await load(S.page);
  if (S.summary.devPending) await measure();
}
// Rất nhiều file nhỏ nên đo sau khi đã có kết quả chính
async function measure() {
  if (S.bg || S.busy?.slot === 'index' || !S.summary?.devPending || S.summary.stale) return;
  const r = await background('measure', 'devMeasure');
  if (r && ['analyze', 'dev'].includes(S.page)) await load(S.page, true);
}
async function folder(p) {
  S.path = p; S.page = 'analyze';
  if (!S.summary?.live) { draw(); return; }
  const f = await guard(() => call('folder', { path: p })); if (f) S.folder = f;
  draw(); $('.page').scrollTop = 0;
}
async function save(patch) { const s = await guard(() => call('save', { settings: { ...S.settings, ...patch } })); if (s) S.settings = s; theme(); draw(); }
const dark = matchMedia('(prefers-color-scheme: dark)');
function theme() {
  const s = S.settings, e = document.documentElement;
  e.dataset.theme = s.Mode === 'dark' || (s.Mode === 'system' && dark.matches) ? 'dark' : 'light'; e.dataset.accent = s.Accent; e.lang = s.Lang;
}
dark.addEventListener('change', theme);

async function checkUpdate(force) {
  const u = await (force ? guard(() => call('updateCheck', { force: true })) : call('updateCheck').catch(() => null));
  if (!u) return;
  S.up = u;
  if (force) { localStorage.removeItem('cl.hideup'); if (!u.newer) toast(t('Bạn đang dùng bản mới nhất.')); }
  draw();
}
async function update() {
  if (!await ask(t('Cập nhật lên bản {v}?', { v: esc(S.up.latest) }), `<p>${t('HOLO Clean tải bộ cài từ trang phát hành trên GitHub, kiểm tra mã SHA-256, tự đóng rồi mở bộ cài. Cài đặt và lịch sử được giữ nguyên.')}</p>`, t('Cập nhật ngay'))) return;
  S.upBusy = true; draw();
  const ok = await guard(() => call('updateStart'));
  S.upBusy = false; draw();
  if (ok) await guard(() => call('updateInstall'));
}
const ACT = {
  checkUpdate: () => checkUpdate(true), update, upCancel: () => post('cancel', { slot: 'update' }), upHide: () => { localStorage.setItem('cl.hideup', S.up.latest); draw(); },
  scanPause: () => { const b = S.bg; if (!b) return; if (b.pausedAt) { b.rest += Date.now() - b.pausedAt; b.pausedAt = 0; } else b.pausedAt = Date.now(); post('pause', { slot: 'index', on: !!b.pausedAt }); draw(); },
  scanPanel: () => { S.panel = true; S.page = 'analyze'; draw(); }, scanOld: () => { S.panel = false; draw(); },
  devMeasure: measure, bgCancel: () => post('cancel', { slot: 'index' }),
  forget: async () => { if (await guard(() => call('forget'))) toast(t('Đã xóa kết quả quét đã lưu.')); },
  more: () => { S.more = !S.more; draw(); }, menu: () => { S.menu = !S.menu; draw(); }, cancel: () => post('cancel', { slot: S.busy?.slot || '' }), scan,
  junkScan: () => { S.menu = false; S.junk = null; draw(); junkScan(); },
  cleanNow: () => junkClean(S.junk.filter((c) => c.on && !c.busy && (c.group === 'system' || c.group === 'browser')).map((c) => c.id)),
  junkClean: (el) => junkClean(el.dataset.ids.split(',')),
  dupScan: async () => { S.dup.opt = false; const t0 = Date.now(), r = await job(t('Đang so sánh nội dung...'), 'index', () => call('dupScan')); if (r) { S.dup.secs = Math.max(1, Math.round((Date.now() - t0) / 1000)); S.dup.pg = 1; S.lists.dup = await call('list', { kind: 'dup' }); S.summary.dup = S.lists.dup.bytes; S.sel = new Set(); draw(); } },
  stOff: () => stSet(stPicked(false), false), stOn: () => stSet(stPicked(true), true),
  stAdd: async () => { const id = await guard(() => call('startupAdd')); if (id) { Object.assign(S.st, { tab: 'all', q: '', sort: 'name', id }); await load('startup', true); S.st.pg = Math.floor(stRows(S.lists.startup).findIndex((x) => x.id === id) / 10) + 1; S.st.id = id; draw(); } },
  appQueue: () => uninstall(appRows(S.lists.apps).concat(S.lists.apps).filter((a, i, l) => S.sel.has(a.id) && l.indexOf(a) === i)),
  bigOpt: () => { big().opt = !big().opt; draw(); }, bigApply: () => bigMin(Number($('#bmb').value)),
  dupOpt: () => { S.dup.opt = !S.dup.opt; draw(); }, dupNone: () => { S.lists.dup.rows.find((g) => g.id === S.dup.id).files.forEach((f) => S.sel.delete(f.id)); draw(); },
  devClean: () => devClean(),
  mvRunAll: () => mvStart(S.lists.move.filter((x) => S.sel.has(x.id) && mvCan(x) && mvSize(x) >= mvMin()).sort((a, b) => mvSize(a) - mvSize(b))),
  mvHold: () => { const b = S.busy; if (!b?.move) return; b.held = !b.held; post('pause', { slot: 'move', on: b.held }); $('#mvhold').textContent = b.held ? t('Tiếp tục') : t('Tạm dừng'); },
  none: () => { S.sel = new Set(); draw(); }, all: () => { S.sel = new Set(S.lists[S.page].rows.map((r) => r.id)); draw(); },
  showMore: () => { S.shown += 300; draw(); }, reload: () => load(S.page),
  exclude: async () => { const s = await guard(() => call('pickFolder')); if (s) { S.settings = s; draw(); } },
  historyClear: async () => { if (await ask(t('Xóa lịch sử?'), '', t('Xóa lịch sử'), true)) { await call('historyClear'); load('history'); } },
  terms: () => ask(t('Điều khoản sử dụng'), TERMS(), t('Đã hiểu')),
};
document.addEventListener('mousedown', (e) => {
  const w = e.target.closest('[data-win]'); if (!w || e.button || e.target.closest('button')) return;
  if (w.dataset.win === 'drag' && e.detail === 2) post('window', { cmd: 'max' }); else post('window', { cmd: w.dataset.win });
});
document.addEventListener('click', async (e) => {
  const b = e.target.closest('button');
  if (S.menu && !e.target.closest('.split')) { S.menu = false; draw(); }
  if ((S.dup.opt || big().opt) && !e.target.closest('.dopt')) { S.dup.opt = false; big().opt = false; if (!b) draw(); }
  const mvrow = e.target.closest('[data-mvrow]');
  if (mvrow && !e.target.closest('input,select,[data-mvrun],[data-mvrec],[data-mvclean]')) { S.mv.id = mvrow.dataset.mvrow; draw(); if (innerWidth <= 1230) $('#dinfo').scrollIntoView({ block: 'nearest' }); return; }
  const dvrow = e.target.closest('[data-dvrow]');
  if (dvrow && !e.target.closest('input')) { S.dv.id = devKey(dvrow.dataset.dvrow); draw(); if (innerWidth <= 1230) $('#dinfo').scrollIntoView({ block: 'nearest' }); return; }
  const strow = e.target.closest('[data-strow]');
  if (strow && !e.target.closest('input,.sw')) { S.st.id = strow.dataset.strow; draw(); if (innerWidth <= 1230) $('#dinfo').scrollIntoView({ block: 'nearest' }); return; }
  const arow = e.target.closest('[data-arow]');
  if (arow && !e.target.closest('input')) { S.app.id = Number(arow.dataset.arow); draw(); if (innerWidth <= 1230) $('#dinfo').scrollIntoView({ block: 'nearest' }); return; }
  const brow = e.target.closest('[data-brow]');
  if (brow && !e.target.closest('input')) { big().id = Number(brow.dataset.brow); draw(); if (innerWidth <= 1230) $('#dinfo').scrollIntoView({ block: 'nearest' }); return; }
  const grow = e.target.closest('[data-grow]');
  if (grow && !e.target.closest('input')) { S.dup.id = Number(grow.dataset.grow); draw(); if (innerWidth <= 1230) $('#dinfo').scrollIntoView({ block: 'nearest' }); return; }
  if (!b || b.disabled) return;
  const d = b.dataset;
  if (b.closest('label')) e.preventDefault();
  if (d.win) post('window', { cmd: d.win });
  else if (d.go) go(d.go);
  else if (d.act) ACT[d.act](b);
  else if ('folder' in d) folder(d.folder);
  else if (d.open) guard(() => call('open', { path: d.open }));
  else if (d.tool) guard(() => call('tool', { name: d.tool }));
  else if (d.flag) save({ [d.flag]: S.settings[d.flag] ? 0 : 1 });
  else if (d.drive) save({ SkipDrives: S.settings.SkipDrives.includes(d.drive) ? S.settings.SkipDrives.filter((x) => x !== d.drive) : [...S.settings.SkipDrives, d.drive] });
  else if (d.dtab) { S.dup.tab = d.dtab; S.dup.pg = 1; draw(); }
  else if (d.pg) { (S.page === 'dev' ? S.dv : S.page === 'startup' ? S.st : S.page === 'apps' ? S.app : S.page === 'dup' ? S.dup : big()).pg = Number(d.pg); draw(); }
  else if (d.play) guard(() => call('play', { id: d.play }));
  else if (d.bview) { big().view = d.bview; big().pg = 1; localStorage.setItem(S.page === 'old' ? 'cl.oldview' : 'cl.bigview', d.bview); draw(); }
  else if (d.bigmb) bigMin(Number(d.bigmb));
  else if (d.dview) { S.dup.view = d.dview; S.dup.pg = 1; localStorage.setItem('cl.dupview', d.dview); draw(); }
  else if (d.dupmb) { S.dup.opt = false; save({ DupMb: Number(d.dupmb) }); }
  else if (d.accent) save({ Accent: d.accent });
  else if (d.unexclude) save({ Excluded: S.settings.Excluded.filter((x) => x !== d.unexclude) });
  else if (d.startup) { const it = S.lists.startup.find((x) => x.id === d.startup); stSet([it], !it.on); }
  else if (d.mvtab) { S.mv.tab = d.mvtab; draw(); }
  else if (d.mvrun) mvStart([mvOf(d.mvrun)]);
  else if (d.mvrec) { await guard(() => call('moveRecover', { id: d.mvrec })); mvLoad([d.mvrec]); }
  else if (d.mvundo) { const x = mvOf(d.mvundo); if (await ask(t('Quay lại vị trí cũ?'), `<p>${t('{n} sẽ dùng lại dữ liệu cũ trên ổ {o}. Bản trên ổ mới vẫn để nguyên, thay đổi sau khi chuyển chỉ có ở bản đó.', { n: esc(t(x.name)), o: esc(x.from.slice(0, 2)) })}</p>`, t('Quay lại như cũ')) && await guard(() => call('moveUndo', { id: x.id }))) toast(t('Đã quay lại vị trí cũ.')); mvLoad([x.id]); }
  else if (d.mvclean) { const x = mvOf(d.mvclean); if (await ask(t('Xóa bản cũ của {n}?', { n: esc(t(x.name)) }), `<p>${esc(x.backup)}, ${size(x.bytes)}</p><p>${x.kind === 'folder' ? t('Bản cũ được đưa vào Thùng rác. Đổ Thùng rác xong ổ cũ mới trống thêm.') : t('Bản cũ bị xóa hẳn, không vào Thùng rác. Sau đó không quay lại được nữa.')}</p>`, t('Xóa bản cũ'), true)) { const v = await job(t('Đang xóa bản cũ...'), 'move', () => call('moveClean', { id: x.id })); if (v) await report(v, x.kind === 'folder'); mvLoad([x.id]); } }
  else if (d.mvapp) guard(() => call('moveOpen', { id: d.mvapp }));
  else if (d.mvhelp) guard(() => call('moveOpen', { id: d.mvhelp, help: true }));
  else if (d.mvcheck) { const x = mvOf(d.mvcheck), was = mvSize(x); S.mv.size.delete(x.id); await mvLoad(); const v = await guard(() => call('moveSize', { id: x.id })); if (v) toast(v.size < was * 0.5 ? t('Dữ liệu ở vị trí cũ đã giảm từ {a} còn {b}.', { a: size(was), b: size(v.size) }) : t('Vị trí cũ vẫn còn {b}.', { b: size(v.size) })); }
  else if (d.dvtab) { S.dv.tab = d.dvtab; S.dv.pg = 1; draw(); }
  else if (d.dvview) { S.dv.view = d.dvview; localStorage.setItem('cl.devview', d.dvview); draw(); }
  else if (d.stab) { S.st.tab = d.stab; S.st.pg = 1; draw(); }
  else if (d.stview) { S.st.view = d.stview; localStorage.setItem('cl.startview', d.stview); draw(); }
  else if (d.sthome) { const a = S.lists.startup.find((x) => x.id === d.sthome).app; guard(() => call('appHome', { id: a.id, name: a.name })); }
  else if (d.strm) { if (await ask(t('Bỏ {n} khỏi danh sách khởi động?', { n: esc(d.strm) }), `<p>${t('Chỉ bỏ mục tự chạy, chương trình vẫn còn trên máy.')}</p>`, t('Bỏ khỏi danh sách')) && await guard(() => call('startupRemove', { name: d.strm }))) load('startup'); }
  else if (d.atab) { S.app.tab = d.atab; S.app.pg = 1; draw(); }
  else if (d.uninstall) uninstall(S.lists.apps.filter((a) => a.id === Number(d.uninstall)));
  else if (d.home) { const a = S.lists.apps.find((x) => x.id === Number(d.home)); guard(() => call('appHome', { id: a.id, name: a.name })); }
  else if (d.trash) {
    const kind = d.trash, only = d.only && S.lists.dup.rows.find((g) => g.id === Number(d.only)), ids = only ? only.files.map((f) => f.id).filter((x) => S.sel.has(x)) : [...S.sel], bin = kind !== 'empty';
    const ok = await ask(bin ? t('Đưa {n} mục vào Thùng rác?', { n: num(ids.length) }) : t('Xóa {n} thư mục rỗng?', { n: num(ids.length) }), bin ? `<p>${t('Tổng {s}. Bạn có thể khôi phục từ Thùng rác, dung lượng chỉ thật sự trống sau khi đổ Thùng rác. File trong OneDrive cũng sẽ mất trên các máy khác.', { s: size(Number(d.bytes)) })}</p>` : '', bin ? t('Đưa vào Thùng rác') : t('Xóa thư mục rỗng'), true);
    if (!ok) return;
    const r = await job(t('Đang đưa vào Thùng rác...'), 'index', () => call('trash', { kind, ids }));
    const init = await call('init'); if (init.summary) S.summary = init.summary;
    if (only) ids.forEach((x) => S.sel.delete(x)); // giữ lựa chọn ở các nhóm khác
    await load(kind, !!only); await report(r, bin); junkScan();
  }
});
document.addEventListener('change', (e) => {
  const d = e.target.dataset, c = e.target.checked;
  if (d.junk) { if (c) S.junkSel.add(d.junk); else S.junkSel.delete(d.junk); draw(); }
  else if (d.id) { const id = S.page === 'empty' ? d.id : Number(d.id); if (c) S.sel.add(id); else S.sel.delete(id); draw(); }
  else if (d.grp) { const g = S.lists.dup.rows.find((x) => x.id === Number(d.grp)); g.files.forEach((f) => S.sel.delete(f.id)); if (c) extras(g).forEach((x) => S.sel.add(x)); S.dup.id = g.id; draw(); }
  else if (e.target.id === 'dall') { dupRows(S.lists.dup).forEach((g) => { g.files.forEach((f) => S.sel.delete(f.id)); if (c) extras(g).forEach((x) => S.sel.add(x)); }); draw(); }
  else if (d.mvid) { S.mv.id = d.mvid; if (c) S.sel.add(d.mvid); else S.sel.delete(d.mvid); draw(); }
  else if (d.mvto) { S.mv.to[d.mvto] = e.target.value; draw(); }
  else if (e.target.id === 'mvall') { S.lists.move.filter((x) => MVTAB[S.mv.tab](x) && mvCan(x) && mvSize(x) >= mvMin()).forEach((x) => { if (c) S.sel.add(x.id); else S.sel.delete(x.id); }); draw(); }
  else if (d.dvid) { const k = devKey(d.dvid); if (c) S.sel.add(k); else S.sel.delete(k); draw(); }
  else if (e.target.id === 'dvall') { devRows(devItems()).slice((S.dv.pg - 1) * 10, S.dv.pg * 10).filter((x) => x.ok).forEach((x) => { if (c) S.sel.add(x.id); else S.sel.delete(x.id); }); draw(); }
  else if (['dvproj', 'dvage', 'dvsort'].includes(e.target.id)) { S.dv[e.target.id.slice(2)] = e.target.value; S.dv.pg = 1; draw(); }
  else if (e.target.dataset.sid !== undefined) { if (c) S.sel.add(e.target.dataset.sid); else S.sel.delete(e.target.dataset.sid); draw(); }
  else if (e.target.id === 'stall') { stPageRows().filter((x) => !x.admin).forEach((x) => { if (c) S.sel.add(x.id); else S.sel.delete(x.id); }); draw(); }
  else if (e.target.id === 'stsort') { S.st.sort = e.target.value; S.st.pg = 1; draw(); }
  else if (e.target.id === 'aall') { appRows(S.lists.apps).slice((S.app.pg - 1) * 10, S.app.pg * 10).filter((a) => !appLocked(a)).forEach((a) => { if (c) S.sel.add(a.id); else S.sel.delete(a.id); }); draw(); }
  else if (e.target.id === 'ball') { bigRows(S.lists[S.page]).filter(canPick).forEach((f) => { if (c) S.sel.add(f.id); else S.sel.delete(f.id); }); draw(); }
  else if (['bsort', 'bdrive', 'bkind', 'btag'].includes(e.target.id)) { big()[e.target.id.slice(1)] = e.target.value; big().pg = 1; draw(); }
  else if (e.target.id === 'dsort' || e.target.id === 'dpick') { S.dup[e.target.id === 'dsort' ? 'sort' : 'pick'] = e.target.value; S.dup.pg = 1; draw(); }
  else if (e.target.id === 'sort') { S.sort = e.target.value; S.app.pg = 1; localStorage.setItem('cl.sort', S.sort); draw(); $('.page').scrollTop = 0; }
  else if (d.set) save({ [d.set]: e.target.type === 'number' ? Number(e.target.value) || 0 : e.target.value });
});
document.addEventListener('input', (e) => { if (e.target.id === 'q') { S.q = e.target.value; draw(); } else if (e.target.id === 'dvq') { S.dv.q = e.target.value; S.dv.pg = 1; draw(); } else if (e.target.id === 'stq') { S.st.q = e.target.value; S.st.pg = 1; draw(); } else if (e.target.id === 'aq') { S.app.q = e.target.value; S.app.pg = 1; draw(); } else if (e.target.id === 'bq') { big().q = e.target.value; big().pg = 1; draw(); } else if (e.target.id === 'dq') { S.dup.q = e.target.value; S.dup.pg = 1; draw(); } });
document.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.id === 'bmb') ACT.bigApply(); if ((e.ctrlKey && 'rpfRPF+-='.includes(e.key)) || e.key === 'F5' || e.key === 'F3') e.preventDefault(); });
document.addEventListener('dragover', (e) => e.preventDefault()); document.addEventListener('drop', (e) => e.preventDefault());

(async () => {
  const i = await call('init');
  Object.assign(S, { version: i.version, user: i.user, settings: i.settings, drives: i.drives, summary: i.summary, terms: i.terms });
  if (S.summary) S.summary.live = false; // số liệu lần trước chỉ để xem, muốn xóa phải quét lại
  theme(); draw();
  if (S.settings.Accepted < i.terms) welcome();
  junkScan(); checkUpdate();
  const seen = !!S.summary, old = await guard(() => call('loadIndex'));
  if (old && !S.bg && !S.summary?.live) { S.summary = old; await load(S.page); }
  if (seen && S.settings.AutoScan && !S.bg) scan(true); // chỉ tự quét nếu người dùng đã từng quét
})();
